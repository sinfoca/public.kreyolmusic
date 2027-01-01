using System.Net;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace KreyolMusic.Tests.Integration;

/// <summary>Fans talking to each other (database/fans/041_fan_connections.sql): notifications, fan pages, following, blocking,
/// reports, and replies of trusted fans that go live at once and are checked afterwards.</summary>
public sealed class FanConnectionTests : IAsyncLifetime
{
    private const string Bell = "/en/account/notifications";
    private const string MyPage = "/en/account/page";
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _nadege = null!, _marie = null!, _tijo = null!;
    private HttpClient? _admin;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _nadege = await Fans.SignUpAsync(_factory, "nadege@example.com", "Nadège");
        _marie = await Fans.SignUpAsync(_factory, "marie@example.com", "Marie-Claire");
        _tijo = await Fans.SignUpAsync(_factory, "tijo@example.com", "Ti Jo");
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static async Task<Guid> IdAsync(string name) => (Guid)(await Fans.ScalarAsync($"select member_id from fans.member where email = '{name}@example.com'"))!;
    private static async Task<string> PageOfAsync(string name) => $"/en/fans/{await IdAsync(name):N}";

    private async Task<HttpClient> AdminAsync()
    {
        if (_admin is not null) return _admin;
        _admin = _factory.Browser();
        await _admin.AdminSignInAsync(_factory, new() { ["email"] = "owner@example.com", ["password"] = "owner-pass-1" });
        return _admin;
    }

    private async Task<long> ThreadAsync(HttpClient fan, string title, bool approve = true)
    {
        var r = await fan.SubmitFormAsync("/en/community", new() { ["Title"] = title, ["Body"] = "Tell me more.", ["TopicKey"] = "music" });
        Assert.StartsWith("/en/community/", r.Location());
        var id = long.Parse(r.Location().Split('/')[3]);
        if (approve) await ApproveAsync("thread", id);
        return id;
    }

    private async Task ApproveAsync(string kind, long id, string status = "active") => Assert.Equal(HttpStatusCode.Redirect,
        (await (await AdminAsync()).SubmitFormAsync("/admin/business", new() { ["kind"] = kind, ["id"] = id.ToString(), ["status"] = status }, "/admin/community?handler=set")).StatusCode);

    private static async Task<long> ReplyAsync(HttpClient fan, long thread, string body)
    {
        var page = (await fan.GetAsync($"/en/community/{thread}")).Location();
        var r = await fan.SubmitFormAsync(page, new() { ["body"] = body, ["returnUrl"] = page }, $"/en/social/thread/{thread}/comment");
        Assert.Contains("#comment-", r.Location());
        return long.Parse(r.Location().Split("#comment-")[1]);
    }

    private static async Task<string> TextAsync(HttpClient c, string url)
    {
        var html = WebUtility.HtmlDecode(await c.GetStringAsync(url));
        return System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(html, "<(script|style)[^>]*>.*?</\\1>|<[^>]+>", "", System.Text.RegularExpressions.RegexOptions.Singleline), @"\s+", " ");
    }

    private static Task<HttpResponseMessage> ActAsync(HttpClient fan, string page, string act, bool on, string? from = null) =>
        fan.SubmitFormAsync(from ?? "/en/account", new() { ["on"] = on ? "true" : "false" }, $"{page}/do/{act}");

    [DbFact]
    public async Task The_bell_says_who_replied_reacted_and_followed()
    {
        var thread = await ThreadAsync(_nadege, "Which konpa album first?");
        var anon = _factory.Browser();
        Assert.DoesNotContain("class=\"bell", await anon.GetStringAsync("/en/community"));
        Assert.Equal("/en/sign-in", (await anon.GetAsync(Bell)).Location().Split('?')[0]);

        // A reply counts once it is approved, not before.
        var reply = await ReplyAsync(_marie, thread, "The one my uncle played every Christmas.");
        Assert.Contains("Nothing yet", await _nadege.GetStringAsync(Bell));
        await ApproveAsync("comment", reply);
        var path = (await _tijo.GetAsync($"/en/community/{thread}")).Location();
        await _tijo.SubmitFormAsync(path, new() { ["emoji"] = "fire" }, $"/en/social/thread/{thread}/react");
        await ActAsync(_tijo, await PageOfAsync("nadege"), "follow", true);

        Assert.Contains("Notifications, 3 new", await _nadege.GetStringAsync("/en/music"));
        var text = await TextAsync(_nadege, Bell);
        Assert.Contains("Marie-Claire replied to your thread Which konpa album first?", text);
        Assert.Contains("“The one my uncle played every Christmas.”", text);
        Assert.Contains("Ti Jo reacted to your thread", text);
        Assert.Contains("Ti Jo started following you", text);
        Assert.Contains("Follow back", text);
        Assert.Contains("See all", await _nadege.GetStringAsync(Bell + "?handler=panel"));

        // Someone else reacts: still one line.
        _factory.Time.Advance(TimeSpan.FromMinutes(1));
        await _marie.SubmitFormAsync(path, new() { ["emoji"] = "love" }, $"/en/social/thread/{thread}/react");
        Assert.Contains("Marie-Claire and 1 other reacted to your thread", await TextAsync(_nadege, Bell));
        Assert.Contains("Notifications, 3 new", await _nadege.GetStringAsync("/en/music"));

        // Opening a line goes to the reply; reading the thread settles everything about it. Only the follower stays new.
        var line = (long)(await Fans.ScalarAsync("select notification_id from fans.notification where kind = 'reply'"))!;
        Assert.Equal(HttpStatusCode.Redirect, (await _marie.GetAsync($"{Bell}/{line}")).StatusCode);
        Assert.Equal(3L, await Fans.ScalarAsync("select count(*) from fans.notification where seen_at is null and kind <> 'also'")); // not Marie-Claire's to mark
        Assert.Equal($"{path}#comment-{reply}", (await _nadege.GetAsync($"{Bell}/{line}")).Location());
        await _nadege.GetStringAsync(path);
        Assert.Contains("Notifications, 1 new", await _nadege.GetStringAsync("/en/music"));
        await _nadege.SubmitFormAsync(Bell, [], Bell);
        Assert.DoesNotContain("bell-count", await _nadege.GetStringAsync("/en/music"));

        // Taken down: nothing is said about it any more. Put back: not new again.
        await ApproveAsync("comment", reply, "inactive");
        Assert.DoesNotContain("replied to your thread", await TextAsync(_nadege, Bell));
        await ApproveAsync("comment", reply);
        Assert.Contains("replied to your thread", await TextAsync(_nadege, Bell));
        Assert.DoesNotContain("bell-count", await _nadege.GetStringAsync("/en/music"));
    }

    [DbFact]
    public async Task Fans_hear_about_replies_where_they_replied_and_threads_of_who_they_follow()
    {
        var thread = await ThreadAsync(_nadege, "Live music in Montreal");
        await ApproveAsync("comment", await ReplyAsync(_marie, thread, "Come with us!"));
        await ApproveAsync("comment", await ReplyAsync(_tijo, thread, "Count me in."));
        Assert.Contains("Ti Jo replied in the thread Live music in Montreal", await TextAsync(_marie, Bell));
        Assert.Contains("Nothing yet", await _tijo.GetStringAsync(Bell)); // nobody hears about their own

        await ActAsync(_marie, await PageOfAsync("tijo"), "follow", true);
        var next = await ThreadAsync(_tijo, "My first kadans record", approve: false);
        Assert.DoesNotContain("who you follow", await TextAsync(_marie, Bell));
        await ApproveAsync("thread", next);
        Assert.Contains("Ti Jo, who you follow, started a thread My first kadans record", await TextAsync(_marie, Bell));
        Assert.DoesNotContain("who you follow", await TextAsync(_nadege, Bell));
    }

    [DbFact]
    public async Task A_fan_page_shows_only_what_the_fan_chose()
    {
        var thread = await ThreadAsync(_nadege, "Which konpa album first?");
        await ThreadAsync(_nadege, "Still waiting", approve: false);
        await Fans.ExecAsync("update fans.member set site_id = 1, genres = '{konpa,rasin}', city = 'Jacmel' where email = 'nadege@example.com'");
        await Fans.ExecAsync($"insert into fans.artist_follow (member_id, artist_id) values ('{await IdAsync("nadege")}', 7)");
        var page = await PageOfAsync("nadege");
        Assert.Equal(page + "/nadege", (await _marie.GetAsync(page)).Location());
        page += "/nadege";

        foreach (var visitor in new[] { _marie, _factory.Browser() })
        {
            var text = await TextAsync(visitor, page);
            Assert.Contains("Member since December 2026", text);
            Assert.Contains("Which konpa album first?", text);
            foreach (var hidden in new[] { "Still waiting", "nadege@example.com", "Jacmel", "Rasin", "Woklo", "Favourite music" }) Assert.DoesNotContain(hidden, text);
        }
        Assert.Contains("name=\"robots\" content=\"noindex\"", await _marie.GetStringAsync(page));
        // The name leads to it from the community.
        Assert.Contains($"href=\"{page}\"", WebUtility.HtmlDecode(await _marie.GetStringAsync("/en/community")));
        Assert.Contains($"href=\"{page}\"", WebUtility.HtmlDecode(await _marie.GetStringAsync((await _marie.GetAsync($"/en/community/{thread}")).Location())));

        var settings = await TextAsync(_nadege, MyPage);
        Assert.Contains("Konpa, Rasin", settings);
        Assert.Contains("Woklo", settings);
        var all = new Dictionary<string, string> { ["IsOpen"] = "true", ["CanFollow"] = "true", ["ShowCulture"] = "true", ["ShowGenres"] = "true", ["ShowArtists"] = "true" };
        Assert.Equal(MyPage, (await _nadege.SubmitFormAsync(MyPage, all)).Location());
        var shown = await TextAsync(_marie, page);
        foreach (var x in new[] { "Haiti", "Rasin", "Woklo", "Artists Nadège follows" }) Assert.Contains(x, shown);
        Assert.Contains("+ Follow", shown);

        // No followers: no button, and a request sent anyway changes nothing.
        all.Remove("CanFollow");
        await _nadege.SubmitFormAsync(MyPage, all);
        Assert.DoesNotContain("+ Follow", await TextAsync(_marie, page));
        await ActAsync(_marie, page[..page.LastIndexOf('/')], "follow", true);
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.fan_follow"));

        // Closed: the name leads nowhere, and only the fan still opens it.
        all.Remove("IsOpen");
        await _nadege.SubmitFormAsync(MyPage, all);
        Assert.Equal(HttpStatusCode.NotFound, (await _marie.GetAsync(page)).StatusCode);
        Assert.DoesNotContain("/en/fans/", await _marie.GetStringAsync("/en/community"));
        Assert.Contains("Only you can see it", await _nadege.GetStringAsync(page));
        Assert.Contains("fan_page_and_connections", await _nadege.GetStringAsync("/en/account/data"));
    }

    [DbFact]
    public async Task A_blocked_fan_cannot_follow_or_notify()
    {
        var thread = await ThreadAsync(_nadege, "Which konpa album first?");
        var tijo = await PageOfAsync("tijo");
        var nadege = await PageOfAsync("nadege");
        await ActAsync(_tijo, nadege, "follow", true);
        await ApproveAsync("comment", await ReplyAsync(_tijo, thread, "First!"));
        Assert.Contains("Ti Jo", await TextAsync(_nadege, Bell));

        await ActAsync(_nadege, tijo, "block", true);
        Assert.DoesNotContain("Ti Jo", await TextAsync(_nadege, Bell));
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.fan_follow"));
        await ActAsync(_tijo, nadege, "follow", true);
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.fan_follow"));
        await ApproveAsync("comment", await ReplyAsync(_tijo, thread, "Second!"));
        Assert.DoesNotContain("bell-count", await _nadege.GetStringAsync("/en/music"));

        Assert.Contains("Unblock Ti Jo", await TextAsync(_nadege, MyPage));
        await ActAsync(_nadege, tijo, "block", false);
        Assert.DoesNotContain("Unblock Ti Jo", await TextAsync(_nadege, MyPage));
        await ActAsync(_tijo, nadege, "follow", true);
        Assert.Equal(1L, await Fans.ScalarAsync("select count(*) from fans.fan_follow"));
    }

    [DbFact]
    public async Task A_trusted_fans_replies_go_live_and_the_team_checks_them_afterwards()
    {
        var admin = await AdminAsync();
        var thread = await ThreadAsync(_nadege, "Callaloo");
        for (var i = 0; i < 3; i++)
        {
            var waiting = await ReplyAsync(_marie, thread, $"Reply {i}");
            Assert.Equal("inactive", await Fans.ScalarAsync($"select status from fans.comment where comment_id = {waiting}"));
            await ApproveAsync("comment", waiting);
        }
        Assert.Contains("Your replies now appear right away.", await TextAsync(_marie, Bell));
        Assert.Contains("Trusted since 21 Dec 2026.", await TextAsync(admin, $"/admin/fans/{await IdAsync("marie")}"));

        var live = await ReplyAsync(_marie, thread, "Ours has crab in it, since 1998-2004.");
        Assert.Contains("Your reply is live", await _marie.GetStringAsync((await _marie.GetAsync($"/en/community/{thread}")).Location()));
        Assert.Contains("crab", await _factory.Browser().GetStringAsync($"/api/social/thread/{thread}"));
        // A link still waits, and so does a new thread.
        var link = await ReplyAsync(_marie, thread, "Look at example.com/crab");
        Assert.Equal("inactive", await Fans.ScalarAsync($"select status from fans.comment where comment_id = {link}"));
        var mine = await ThreadAsync(_marie, "My own thread", approve: false);
        Assert.Equal("inactive", await Fans.ScalarAsync($"select status from fans.thread where thread_id = {mine}"));

        // Ti Jo reports an older reply: it comes first.
        var older = (long)(await Fans.ScalarAsync("select min(comment_id) from fans.comment"))!;
        var report = $"/en/report/comment/{older}";
        Assert.Equal(HttpStatusCode.NotFound, (await _marie.GetAsync(report)).StatusCode); // her own
        Assert.Equal(HttpStatusCode.NotFound, (await _tijo.GetAsync($"/en/report/comment/{link}")).StatusCode); // not public
        await _tijo.SubmitFormAsync(report, new() { ["reason"] = "insult" });
        await _tijo.SubmitFormAsync(report, new() { ["reason"] = "spam" }); // once per fan
        await _tijo.SubmitFormAsync($"/en/report/fan/{await IdAsync("marie"):N}", new() { ["reason"] = "other" });

        var list = await TextAsync(admin, "/admin/community?status=check");
        Assert.Contains("To check 3", list);
        Assert.Contains("Reported by 1 fan: Insulting or hateful", list);
        Assert.True(list.IndexOf("Reply 0", StringComparison.Ordinal) < list.IndexOf("crab", StringComparison.Ordinal));
        Assert.Contains("Report about Marie-Claire", await TextAsync(admin, "/admin/todo?kind=check"));
        Assert.Contains("Keep it", await admin.GetStringAsync($"/admin/todo?kind=check&item=live-comment-{older}"));

        // Keep the reported one from the To do page, and the report about the fan from the tab.
        Assert.Equal(HttpStatusCode.Redirect, (await admin.SubmitFormAsync($"/admin/todo?kind=check&item=live-comment-{older}",
            new() { ["item"] = $"live-comment-{older}", ["answer"] = "yes" }, "/admin/todo?kind=check")).StatusCode);
        await admin.SubmitFormAsync("/admin/community?status=check", new() { ["kind"] = "fan", ["id"] = "0", ["fan"] = (await IdAsync("marie")).ToString() }, "/admin/community?handler=check");
        list = await TextAsync(admin, "/admin/community?status=check");
        Assert.DoesNotContain("Reported by", list);
        Assert.Contains("crab", list);

        // Taken down: trust is gone, and the next reply waits again.
        await admin.SubmitFormAsync("/admin/community?status=check", new() { ["kind"] = "comment", ["id"] = live.ToString(), ["status"] = "inactive" }, "/admin/community?handler=set&tab=check");
        Assert.Contains("Nothing here", await admin.GetStringAsync("/admin/community?status=check"));
        var again = await ReplyAsync(_marie, thread, "And now?");
        Assert.Equal("inactive", await Fans.ScalarAsync($"select status from fans.comment where comment_id = {again}"));

        // An admin can decide otherwise, both ways.
        var fan = $"/admin/fans/{await IdAsync("marie")}";
        await admin.SubmitFormAsync(fan, new() { ["mode"] = "never" }, fan + "?handler=trust");
        var free = await ReplyAsync(_marie, thread, "Free again");
        Assert.Equal("active", await Fans.ScalarAsync($"select status from fans.comment where comment_id = {free}"));
        await admin.SubmitFormAsync(fan, new() { ["mode"] = "always" }, fan + "?handler=trust");
        _factory.Time.Advance(TimeSpan.FromDays(100)); // long enough to earn it back
        Assert.Equal(true, await Fans.ScalarAsync($"select fans.has_earned_trust('{await IdAsync("marie")}', '2027-04-01')"));
    }

    [DbFact]
    public async Task A_warning_takes_trust_away_and_moderators_check_too()
    {
        var thread = await ThreadAsync(_nadege, "Callaloo");
        for (var i = 0; i < 3; i++) await ApproveAsync("comment", await ReplyAsync(_marie, thread, $"Reply {i}"));
        var live = await ReplyAsync(_marie, thread, "Live at once");

        Assert.Equal(HttpStatusCode.Forbidden, (await _tijo.GetAsync("/en/moderation?status=check")).StatusCode);
        await Fans.SetRoleAsync("tijo@example.com", "moderator");
        var list = await TextAsync(_tijo, "/en/moderation?status=check");
        Assert.Contains("To check (1)", list);
        Assert.Contains("Live at once", list);
        await _tijo.SubmitFormAsync("/en/moderation?status=check", new() { ["kind"] = "comment", ["id"] = live.ToString() }, "/en/moderation?handler=check");
        Assert.DoesNotContain("Live at once", await TextAsync(_tijo, "/en/moderation?status=check"));
        Assert.Equal("active", await Fans.ScalarAsync($"select status from fans.comment where comment_id = {live}"));

        var fan = $"/admin/fans/{await IdAsync("marie")}";
        await (await AdminAsync()).SubmitFormAsync(fan, new() { ["act"] = "warn", ["reason"] = "Please stay kind." }, fan + "?handler=act");
        Assert.Contains("Not trusted yet", await TextAsync(await AdminAsync(), fan));
        var after = await ReplyAsync(_marie, thread, "After the warning");
        Assert.Equal("inactive", await Fans.ScalarAsync($"select status from fans.comment where comment_id = {after}"));
    }

    [DbFact]
    public async Task The_reply_email_is_asked_once_and_goes_out_once_a_day()
    {
        var thread = await ThreadAsync(_nadege, "Which konpa album first?");
        var path = (await _nadege.GetAsync($"/en/community/{thread}")).Location();
        Assert.DoesNotContain("replies-ask", await _nadege.GetStringAsync(path)); // emails are switched off

        _factory.Time.Advance(TimeSpan.FromHours(3)); // 10 in the morning in Toronto
        await Fans.ExecAsync("update fans.email_setting set enabled = true, mailing_address = 'PO Box 12, Toronto, ON M5V 1A1, Canada', daily_cap = 80");
        await ReplyAsync(_nadege, thread, "Mine was a cassette.");
        Assert.Contains("replies-ask", await _nadege.GetStringAsync(path));
        Assert.DoesNotContain("replies-ask", await _nadege.GetStringAsync(path)); // only right after posting
        await _nadege.SubmitFormAsync(path, new() { ["list"] = "replies", ["on"] = "true", ["back"] = path }, "/en/account/emails");
        Assert.Contains("We can email you when fans reply", (string)(await Fans.ScalarAsync("select wording from fans.email_consent where list = 'replies'"))!);
        await ReplyAsync(_marie, thread, "x");
        await _marie.SubmitFormAsync(path, new() { ["list"] = "replies", ["on"] = "false", ["back"] = path }, "/en/account/emails");
        await ReplyAsync(_marie, thread, "y");
        Assert.DoesNotContain("replies-ask", await _marie.GetStringAsync(path)); // she said no

        _factory.Time.Advance(TimeSpan.FromMinutes(1));
        var first = await ReplyAsync(_marie, thread, "The one my uncle played <b>every</b> Christmas.");
        await ApproveAsync("comment", first);
        await ActAsync(_tijo, await PageOfAsync("nadege"), "follow", true);
        _factory.Email.Sent.Clear();
        Assert.Equal(0, await RunAsync(5)); // she may still be on the page
        Assert.Equal(1, await RunAsync(20));
        var mail = Assert.Single(_factory.Email.Sent);
        Assert.Equal("nadege@example.com", mail.To);
        Assert.Equal("Marie-Claire replied to your thread", mail.Subject);
        Assert.Contains("Hi Nadège, fans are talking to you", mail.Text);
        Assert.Contains("every</b> Christmas", mail.Text);
        Assert.Contains("&lt;b&gt;every", mail.Html);
        Assert.Contains("Also new: Ti Jo started following you", mail.Text);
        Assert.Contains($"{path}#comment-{first}", mail.Text);
        Assert.Contains("PO Box 12", mail.Text);
        Assert.Contains("/replies", mail.UnsubscribeUrl);

        // Another reply the same day waits for the next one; what was read in the meantime is not sent.
        _factory.Time.Advance(TimeSpan.FromMinutes(1));
        await ApproveAsync("comment", await ReplyAsync(_tijo, thread, "Same here."));
        Assert.Equal(0, await RunAsync(60));
        Assert.Equal(1, await RunAsync(24 * 60));
        _admin = null; // signed out after a day
        Assert.DoesNotContain("uncle", _factory.Email.Sent[^1].Text);
        _factory.Time.Advance(TimeSpan.FromMinutes(1));
        await ApproveAsync("comment", await ReplyAsync(_tijo, thread, "One more."));
        await _nadege.GetStringAsync(path);
        Assert.Equal(0, await RunAsync(24 * 60));

        var stop = new Uri(mail.UnsubscribeUrl!).AbsolutePath;
        Assert.Contains("Stop the emails about replies", await _factory.Browser().GetStringAsync(stop));
        await _factory.Browser().PostAsync(stop, new FormUrlEncodedContent([]));
        Assert.Equal(false, await Fans.ScalarAsync($"select replies from fans.email_pref where member_id = '{await IdAsync("nadege")}'"));
    }

    private async Task<int> RunAsync(int minutes)
    {
        _factory.Time.Advance(TimeSpan.FromMinutes(minutes));
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<FanEmails>().RunAsync();
    }

    [DbFact]
    public async Task The_database_script_can_run_twice_and_be_undone()
    {
        async Task Run(string file)
        {
            await using var conn = new NpgsqlConnection(KreyolWebFactory.ConnectionString);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Database", file)), conn);
            await cmd.ExecuteNonQueryAsync();
        }
        await Run("041_fan_connections.sql");
        await ThreadAsync(_nadege, "Before");
        await Run("041_fan_connections.down.sql");
        Assert.Equal(2L, await Fans.ScalarAsync("select count(*) from information_schema.routines r join information_schema.parameters p using (specific_name) where routine_name = 'fn_public_email_pref_get' and parameter_mode = 'OUT'"));
        await Run("041_fan_connections.sql");
        Assert.Contains("Nothing yet", await _nadege.GetStringAsync(Bell));
    }

    [Theory]
    [InlineData("Ours has crab in it. Is that only a family thing?", true)]
    [InlineData("I was there from 1998-2004, with 3 friends and 12 songs.", true)]
    [InlineData("That was good...so good.Thanks!", true)]
    [InlineData("See https://example.org/x", false)]
    [InlineData("go to www.example.de now", false)]
    [InlineData("mysite.com has it", false)]
    [InlineData("write me: ti.jo@example.com", false)]
    [InlineData("WhatsApp +509 37 12 34 56", false)]
    [InlineData("call 514-555-0199", false)]
    [InlineData("follow @tijo_music", false)]
    public void Links_phones_and_addresses_always_wait(string text, bool plain) => Assert.Equal(plain, SocialService.IsPlain(text));
}

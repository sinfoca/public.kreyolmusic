using System.Net;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace KreyolMusic.Tests.Integration;

/// <summary>Warning, pausing and suspending fans at /admin/fans, and refused posts (database/fans/039_fan_moderation.sql).</summary>
public sealed class FanModerationTests : IAsyncLifetime
{
    private const string Article = "/en/news/1538/makaya-the-sacred-power-of-leaves";
    private const string EditorId = "00000000-0000-0000-0000-000000000006";
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _fan = null!, _team = null!, _anon = null!;
    private string _id = "", _page = "";

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _fan = await Fans.SignUpAsync(_factory, "fan@example.com", "Hélène Fan");
        _id = (await Fans.ScalarAsync("select member_id from fans.member where email = 'fan@example.com'"))!.ToString()!;
        _page = "/admin/fans/" + _id;
        _anon = _factory.Browser();
        _team = await AdminAsync("owner");
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<HttpClient> AdminAsync(string who)
    {
        var client = _factory.Browser();
        await client.AdminSignInAsync(_factory, new() { ["email"] = $"{who}@example.com", ["password"] = $"{who}-pass-1" });
        return client;
    }

    private static async Task<string> Html(HttpClient c, string url)
    {
        var r = await c.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return WebUtility.HtmlDecode(await r.Content.ReadAsStringAsync());
    }

    private Task<HttpResponseMessage> Comment(string body) =>
        _fan.SubmitFormAsync(Article, new() { ["body"] = body, ["returnUrl"] = Article }, "/en/social/news/1538/comment");

    private async Task<string> Act(string act, string? reason = null, bool takeDown = false)
    {
        var fields = new Dictionary<string, string> { ["act"] = act };
        if (reason is not null) fields["reason"] = reason;
        if (takeDown) fields["takeDown"] = "true";
        // A suspended fan's page has the undo form; a moderator's has none, so the token comes from the list.
        var r = await _team.SubmitFormAsync("/admin/fans", fields, _page + "?handler=act");
        Assert.Equal(_page, r.Location());
        return await Html(_team, _page);
    }

    private static Task<object?> Count(string sql) => Fans.ScalarAsync("select count(*) from " + sql);

    [DbFact]
    public async Task A_warning_is_emailed_and_kept_and_the_fan_can_still_post()
    {
        await Comment("Rude words");
        Assert.Contains("Hélène Fan", await Html(_team, "/admin/fans?q=helene"));
        Assert.Contains("No fans here.", await Html(_team, "/admin/fans?q=nobody"));
        Assert.Contains("No fans here.", await Html(_team, "/admin/fans?show=warned"));
        Assert.Contains($"href=\"{_page}\"", await Html(_team, "/admin/community"));
        Assert.Contains("Rude words", await Html(_team, _page));

        Assert.Contains("write the reason first", await Act("warn", " "));
        Assert.Equal(0L, await Count("fans.member_action"));
        var page = await Act("warn", "Please don't insult <others>.\nThank you.");
        Assert.Contains("Hélène Fan was warned. We emailed them.", page);
        Assert.Contains("1 warning", page);
        Assert.Contains("Please don't insult <others>.", page);
        Assert.Contains("Hélène Fan", await Html(_team, "/admin/fans?show=warned"));
        Assert.Contains("No fans here.", await Html(_team, "/admin/fans?show=limited"));

        var mail = _factory.Email.Sent.Last();
        Assert.Equal("fan@example.com", mail.To);
        Assert.Contains("Please don't insult <others>.", mail.Text);
        Assert.Contains("insult &lt;others&gt;.<br>Thank you.", mail.Html);
        Assert.Contains("/en/community-guidelines", mail.Text);
        Assert.Equal("fan.warn", await Fans.ScalarAsync("select action from fans.admin_log order by log_id desc limit 1"));

        Assert.EndsWith("#comment-2", (await Comment("Sorry!")).Location());
        var data = await (await _fan.GetAsync("/en/account/data")).Content.ReadAsStringAsync();
        Assert.Contains("warnings_and_pauses", data);
        Assert.Contains("Thank you.", data);
    }

    [DbFact]
    public async Task A_paused_fan_reads_but_cannot_post_react_or_vote_until_it_ends()
    {
        await _fan.SubmitFormAsync("/en/community", new()
        {
            ["Title"] = "Best album?", ["Body"] = "Pick", ["TopicKey"] = "music", ["PollOptions[0]"] = "One", ["PollOptions[1]"] = "Two",
        });
        await Fans.ExecAsync("update fans.thread set status = 'active'");
        var option = (await Fans.ScalarAsync("select min(option_id) from fans.poll_option"))!.ToString()!;
        const string thread = "/en/community/1/best-album";
        Assert.Contains("choose what to do", await Act("pause-3650", "Too long"));
        Assert.Contains("can't post until 28 Dec 2026", await Act("pause-7", "Take a break"));
        Assert.Contains("28 December 2026, ", _factory.Email.Sent.Last().Text);
        Assert.Contains("Hélène Fan", await Html(_team, "/admin/fans?show=limited"));

        var html = await Html(_fan, Article);
        Assert.Contains("can't post, react or vote for now", html);
        Assert.DoesNotContain("comment-form", html);
        Assert.DoesNotContain("react-form", html);
        html = await Html(_fan, "/en/community");
        Assert.Contains("can't post, react or vote for now", html);
        Assert.DoesNotContain("name=\"Title\"", html);

        // Sending the forms anyway changes nothing. The poll's page still carries a form token.
        async Task Post(string url, Dictionary<string, string> f) => await _fan.SubmitFormAsync(thread, f, url);
        await Post("/en/social/news/1538/comment", new() { ["body"] = "sneaky" });
        await Post("/en/social/news/1538/react", new() { ["emoji"] = "fire" });
        await Post("/en/social/thread/1/vote", new() { ["optionId"] = option });
        await Post("/en/community", new() { ["Title"] = "Sneaky", ["Body"] = "b", ["TopicKey"] = "music" });
        Assert.Equal(0L, await Count("fans.comment"));
        Assert.Equal(0L, await Count("fans.reaction"));
        Assert.Equal(0L, await Count("fans.poll_vote"));
        Assert.Equal(1L, await Count("fans.thread"));

        // It ends by itself, or when an admin ends it.
        _factory.Time.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(1));
        Assert.Null(await Fans.ScalarAsync("select fans.fn_public_social_pause_until(@id::uuid, @now)", ("id", _id), ("now", _factory.Time.GetUtcNow())) as DateTime?);
        _team = await AdminAsync("owner");
        Assert.Contains("can't post until", await Act("pause-30", "Again"));
        Assert.Contains("can post again", await Act("restore"));
        Assert.Contains("can already post", await Act("restore"));
        Assert.Contains("post on Kreyol Music again", _factory.Email.Sent.Last().Subject);
        _fan = await SignInAgainAsync();
        Assert.EndsWith("#comment-1", (await Comment("I'm back")).Location());
    }

    private async Task<HttpClient> SignInAgainAsync()
    {
        var c = _factory.Browser();
        await c.SubmitFormAsync("/en/sign-in", new() { ["Email"] = "fan@example.com" });
        var r = await c.SubmitFormAsync("/en/sign-in/verify", new() { ["Code"] = _factory.Email.LastCodeFor("fan@example.com") });
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        return c;
    }

    [DbFact]
    public async Task A_suspended_fan_is_out_with_their_posts_until_it_is_undone()
    {
        await Comment("Live one");
        await Fans.ExecAsync("update fans.comment set status = 'active'");
        await Comment("Waiting one");
        Assert.Contains("Live one", await Html(_anon, Article));
        var page = await Act("suspend", "Threats", takeDown: true);
        Assert.Contains("is suspended. Their posts were taken down.", page);
        Assert.Contains("2 refused", page);
        Assert.DoesNotContain("Live one", await Html(_anon, Article));
        Assert.Contains("Nothing here.", await Html(_team, "/admin/community"));

        Assert.Equal(0L, await Count("fans.refresh_token where revoked_at is null"));
        // A page that was already open still knows the fan for up to 15 minutes, but can't post. Nor delete the account:
        // the same email could then start over.
        var open = _factory.Browser();
        var member = await _factory.Services.GetRequiredService<IFanStore>().GetMemberByEmailAsync("fan@example.com");
        open.DefaultRequestHeaders.Add("Cookie", "km_at=" + _factory.Services.GetRequiredService<FanTokenService>().CreateAccessToken(member!).Token);
        Assert.EndsWith("#comments", (await open.SubmitFormAsync("/en/account/delete", new() { ["body"] = "more" }, "/en/social/news/1538/comment")).Location());
        Assert.Equal(2L, await Count("fans.comment"));
        Assert.Contains("suspended", await (await open.SubmitFormAsync("/en/account/delete", new() { ["ConfirmEmail"] = "fan@example.com" })).Content.ReadAsStringAsync());
        Assert.Equal("suspended", await Fans.ScalarAsync("select status from fans.member where email = 'fan@example.com'"));
        var r = await _factory.Browser().SubmitFormAsync("/en/sign-in", new() { ["Email"] = "fan@example.com" });
        Assert.Contains("suspended", await r.Content.ReadAsStringAsync());
        Assert.Contains("already suspended", await Act("warn", "Again"));

        Assert.Contains("can post again", await Act("restore"));
        _fan = await SignInAgainAsync();
        Assert.EndsWith("#comment-3", (await Comment("Hello again")).Location());
        Assert.Equal(2L, await Count("fans.member_action"));
    }

    [DbFact]
    public async Task A_failed_email_is_said_and_the_action_stays()
    {
        _factory.Email.Refuse = true;
        Assert.Contains("was warned. The email to them could not be sent.", await Act("warn", "Be kind"));
        Assert.Equal(1L, await Count("fans.member_action"));
    }

    [DbFact]
    public async Task Moderators_and_admins_without_the_section_are_kept_out()
    {
        await Fans.SetRoleAsync("fan@example.com", "moderator");
        Assert.Contains("is a moderator", await Act("suspend", "No"));
        Assert.Equal("active", await Fans.ScalarAsync("select status from fans.member where email = 'fan@example.com'"));

        await Fans.SetRoleAsync("fan@example.com", "fan");
        await Fans.ExecAsync("update fans.admin_access set sections = '{news}' where user_id = @id::uuid", ("id", EditorId));
        var editor = await AdminAsync("editor");
        Assert.DoesNotContain("href=\"/admin/fans\"", await Html(editor, "/admin"));
        Assert.Equal("/admin", (await editor.GetAsync("/admin/fans")).Location());
        Assert.Equal("/admin", (await editor.GetAsync(_page)).Location());
        Assert.Equal("not_allowed", await Fans.ScalarAsync(
            $"select fans.fn_public_admin_fan_act('{EditorId}', 'E', '{_id}', 'warn', 'reason', null, false, now())"));
        Assert.Equal(0L, await Count($"fans.fn_public_admin_fan_list('{EditorId}', null, null, null, now(), 50, 0)"));
        Assert.Equal(0L, await Count($"fans.fn_public_admin_fan_post_list('{EditorId}', '{_id}', 50)"));
        Assert.Equal(HttpStatusCode.NotFound, (await _team.GetAsync("/admin/fans/" + Guid.NewGuid())).StatusCode);
    }

    [DbFact]
    public async Task A_refused_post_leaves_the_waiting_list_and_its_author_is_told()
    {
        await Comment("Buy my watches");
        var mod = await Fans.SignUpAsync(_factory, "mod@example.com", "Mod");
        await Fans.SetRoleAsync("mod@example.com", "moderator");
        Assert.Contains(">Refuse<", await Html(mod, "/en/moderation"));
        var r = await mod.SubmitFormAsync("/en/moderation", new() { ["kind"] = "comment", ["id"] = "1", ["status"] = "inactive" },
            "/en/moderation?handler=set&tab=inactive");
        Assert.Equal("/en/moderation?status=inactive", r.Location());
        Assert.DoesNotContain("Buy my watches", await Html(mod, "/en/moderation"));
        Assert.Contains("Buy my watches", await Html(mod, "/en/moderation?status=refused"));
        Assert.Contains("Buy my watches", await Html(_team, "/admin/community?status=refused"));

        var mine = await Html(_fan, Article);
        Assert.Contains("Not approved. Only you can see this.", mine);
        Assert.DoesNotContain("Waiting for approval. Only you", mine[mine.IndexOf("<ol class=\"comments\"", StringComparison.Ordinal)..]);
        Assert.DoesNotContain("Buy my watches", await Html(_anon, Article));

        // A second thought publishes it, from the fan's own page in the admin.
        r = await _team.SubmitFormAsync(_page, new() { ["kind"] = "comment", ["id"] = "1", ["status"] = "active" }, _page + "?handler=set&was=refused");
        Assert.Equal(_page + "#posts", r.Location());
        Assert.Contains("Buy my watches", await Html(_anon, Article));
    }

    [DbFact]
    public async Task Changing_the_poll_does_not_put_a_refused_thread_back_in_the_list()
    {
        await _fan.SubmitFormAsync("/en/community", new() { ["Title"] = "Refused one", ["Body"] = "b", ["TopicKey"] = "music" });
        await _team.SubmitFormAsync("/admin/community", new() { ["kind"] = "thread", ["id"] = "1", ["status"] = "inactive" }, "/admin/community?handler=set");
        const string page = "/en/community/1/refused-one";
        Assert.DoesNotContain("handler=poll", await Html(_fan, page));
        await _fan.SubmitFormAsync(page, new() { ["PollOptions[0]"] = "One", ["PollOptions[1]"] = "Two" }, page + "?handler=poll");
        Assert.Equal(0L, await Count("fans.poll_option"));
        Assert.Contains("Not approved", await Html(_fan, "/en/community"));
    }

    [DbFact]
    public async Task Emails_are_complete_in_every_language()
    {
        await Task.CompletedTask;
        foreach (var lang in Languages.All)
            foreach (var action in new[] { "warn", "pause", "suspend", "restore" })
            {
                var mail = FanDesk.Build("a@example.com", lang, action, action == "restore" ? null : "Why", action == "pause" ? _factory.Time.GetUtcNow() : null,
                    "https://x.test/", "team@example.com");
                Assert.DoesNotContain("fan.mail.", mail.Text + mail.Subject);
                Assert.DoesNotContain("{0}", mail.Text);
                Assert.Contains("team@example.com", mail.Text);
            }
    }

    [DbFact]
    public async Task The_script_runs_twice_and_rolls_back()
    {
        await Comment("Kept");
        await Fans.ExecAsync("update fans.comment set refused_at = now()");
        var dir = Path.Combine(AppContext.BaseDirectory, "Database");
        await using var conn = new NpgsqlConnection(KreyolWebFactory.ConnectionString);
        await conn.OpenAsync();
        async Task Run(string file) { await using var c = new NpgsqlCommand(await File.ReadAllTextAsync(Path.Combine(dir, file)), conn); await c.ExecuteNonQueryAsync(); }
        await Run("039_fan_moderation.sql");
        Assert.Equal(1L, await Count("fans.fn_public_social_moderation_list('refused', 10)"));
        await Run("041_fan_connections.down.sql"); // the newer script goes first: its triggers watch refused_at
        await Run("039_fan_moderation.down.sql");
        Assert.Equal(1L, await Count("fans.fn_public_social_moderation_list('inactive', 10)"));
        await Run("039_fan_moderation.sql");
        Assert.Equal(1L, await Count("fans.fn_public_social_moderation_list('inactive', 10)"));
    }
}

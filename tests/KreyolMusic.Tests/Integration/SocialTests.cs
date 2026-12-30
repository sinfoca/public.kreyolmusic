using System.Net;
using System.Text.Json;

namespace KreyolMusic.Tests.Integration;

public sealed class SocialTests : IAsyncLifetime
{
    private const string Article = "/en/news/1538/makaya-the-sacred-power-of-leaves";
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _fan = null!;
    private HttpClient _mod = null!;
    private HttpClient _anon = null!;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _fan = await Fans.SignUpAsync(_factory, "fan@example.com", "Ti Fan");
        _mod = await Fans.SignUpAsync(_factory, "mod@example.com", "Admin Jeff");
        await Fans.SetRoleAsync("mod@example.com", "admin");
        _anon = _factory.Browser();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private Task<HttpResponseMessage> Comment(HttpClient c, string body, string page = Article, string target = "news/1538") =>
        c.SubmitFormAsync(page, new() { ["body"] = body, ["returnUrl"] = page }, $"/en/social/{target}/comment");

    private Task<HttpResponseMessage> SetStatus(string kind, long id, string status) =>
        _mod.SubmitFormAsync(Article, new() { ["kind"] = kind, ["id"] = id.ToString(), ["status"] = status },
            "/en/moderation?handler=set&tab=inactive");

    private async Task<string> Html(HttpClient c, string url) => await (await c.GetAsync(url)).Content.ReadAsStringAsync();

    private async Task<JsonElement> Feed(HttpClient c, string target = "news/1538")
    {
        var r = await c.GetAsync($"/api/social/{target}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
    }

    [DbFact]
    public async Task New_comments_are_inactive_until_an_admin_activates_them()
    {
        var r = await Comment(_fan, "Bèl atik! Mèsi.");
        Assert.Equal(Article + "#comment-1", r.Location());

        // The author sees it, marked as waiting; the public does not.
        var mine = await Html(_fan, Article);
        Assert.Contains("Bèl atik! Mèsi.", mine);
        Assert.Contains("Waiting for approval", mine);
        Assert.Contains("will appear once a moderator approves it", mine);
        Assert.DoesNotContain("Bèl atik", await Html(_anon, Article));
        Assert.Equal(0, (await Feed(_anon)).GetProperty("comments").GetArrayLength());

        // The admin sees it in the moderation queue, with the author's email.
        var queue = await Html(_mod, "/en/moderation");
        Assert.Contains("Bèl atik! Mèsi.", queue);
        Assert.Contains("fan@example.com", queue);

        Assert.Equal("/en/moderation?status=inactive", (await SetStatus("comment", 1, "active")).Location());
        Assert.Contains("Bèl atik! Mèsi.", await Html(_anon, Article));
        var feed = await Feed(_anon);
        Assert.Equal("Ti Fan", feed.GetProperty("comments")[0].GetProperty("author").GetString());
        Assert.DoesNotContain("fan@example.com", feed.GetRawText());

        // ...and can switch it back off at any moment.
        await SetStatus("comment", 1, "inactive");
        Assert.DoesNotContain("Bèl atik", await Html(_anon, Article));
        Assert.Equal("moderation.inactive",
            await Fans.ScalarAsync("select event from fans.audit_log order by log_id desc limit 1"));
    }

    [DbFact]
    public async Task Regular_fans_cannot_moderate()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await _fan.GetAsync("/en/moderation")).StatusCode);
        await Comment(_fan, "hello");
        var r = await _mod.GetAsync("/en/moderation"); // get a page with a token, then post as the fan
        var html = await r.Content.ReadAsStringAsync();
        Assert.Contains("hello", html);
        var token = System.Text.RegularExpressions.Regex.Match(await Html(_fan, Article),
            "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var post = await _fan.PostAsync("/en/moderation?handler=set", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["kind"] = "comment", ["id"] = "1", ["status"] = "active", ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
        Assert.Equal("inactive", await Fans.ScalarAsync("select status from fans.comment where comment_id = 1"));
    }

    [DbFact]
    public async Task Comments_are_plain_text()
    {
        await Comment(_fan, "<script>alert(1)</script>\n\n\n\nsecond line");
        var html = await Html(_fan, Article);
        Assert.DoesNotContain("<script>alert(1)", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.Equal("<script>alert(1)</script>\n\nsecond line",
            await Fans.ScalarAsync("select body from fans.comment where comment_id = 1"));
    }

    [DbFact]
    public async Task Reactions_toggle_and_show_immediately()
    {
        var r = await _fan.SubmitFormAsync(Article, new() { ["emoji"] = "fire" }, "/en/social/news/1538/react", "application/json");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(1, json.GetProperty("counts").GetProperty("fire").GetInt32());
        Assert.Equal("fire", json.GetProperty("mine")[0].GetString());

        await _mod.SubmitFormAsync(Article, new() { ["emoji"] = "fire" }, "/en/social/news/1538/react", "application/json");
        Assert.Equal(2, (await Feed(_anon)).GetProperty("counts").GetProperty("fire").GetInt32());

        // Same fan again: removes it. Without JavaScript the form redirects back.
        r = await _fan.SubmitFormAsync(Article, new() { ["emoji"] = "fire", ["returnUrl"] = Article }, "/en/social/news/1538/react");
        Assert.Equal(Article + "#comments", r.Location());
        Assert.Equal(1, (await Feed(_anon)).GetProperty("counts").GetProperty("fire").GetInt32());

        r = await _fan.SubmitFormAsync(Article, new() { ["emoji"] = "poop" }, "/en/social/news/1538/react", "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [DbFact]
    public async Task Visitors_must_sign_in_to_comment()
    {
        var html = await Html(_anon, Article);
        Assert.Contains("comment-form", html); // they can write first
        Assert.Contains("sign in when you post", html);
        var r = await _anon.PostAsync("/en/social/news/1538/comment", new FormUrlEncodedContent([]));
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.StartsWith("/en/sign-in?returnUrl=", r.Location());
    }

    [DbFact]
    public async Task Unknown_or_unpublished_targets_are_rejected()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await Comment(_fan, "x", target: "news/1600")).StatusCode); // pending article
        Assert.Equal(HttpStatusCode.NotFound, (await Comment(_fan, "x", target: "news/999999")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Comment(_fan, "x", target: "event/1")).StatusCode); // no event pages yet
        Assert.Equal(HttpStatusCode.NotFound, (await Comment(_fan, "x", target: "bogus/1")).StatusCode);
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.comment"));
    }

    [DbFact]
    public async Task Fans_can_post_ten_times_per_ten_minutes()
    {
        for (var i = 0; i < 10; i++) Assert.EndsWith($"#comment-{i + 1}", (await Comment(_fan, $"c{i}")).Location());
        Assert.EndsWith("#comments", (await Comment(_fan, "one too many")).Location());
        Assert.Contains("posting a lot", await Html(_fan, Article));
        _factory.Time.Advance(TimeSpan.FromMinutes(11));
        Assert.EndsWith("#comment-11", (await Comment(_fan, "later")).Location());
    }

    [DbFact]
    public async Task Community_threads_and_replies_follow_the_same_approval_rule()
    {
        var r = await _fan.SubmitFormAsync("/en/community", new()
        {
            ["Title"] = "Best konpa album of 2026?", ["Body"] = "Mine is…", ["SiteId"] = "1", ["TopicKey"] = "music",
        });
        Assert.Equal("/en/community/1/best-konpa-album-of-2026", r.Location());

        // Author sees the pending thread; others get a 404 and don't see it in the list.
        var own = await Html(_fan, "/en/community/1/best-konpa-album-of-2026");
        Assert.Contains("Waiting for approval", own);
        Assert.Contains("Best konpa album of 2026?", await Html(_fan, "/en/community"));
        Assert.Equal(HttpStatusCode.NotFound, (await _anon.GetAsync("/en/community/1/best-konpa-album-of-2026")).StatusCode);
        Assert.DoesNotContain("Best konpa", await Html(_anon, "/en/community"));
        Assert.Contains("Best konpa", await Html(_mod, "/en/moderation"));

        await SetStatus("thread", 1, "active");
        Assert.Contains("Best konpa album of 2026?", await Html(_anon, "/en/community"));
        Assert.Equal(HttpStatusCode.MovedPermanently, (await _anon.GetAsync("/en/community/1")).StatusCode);

        // Someone replies: the reply also waits for approval.
        const string page = "/en/community/1/best-konpa-album-of-2026";
        Assert.Equal(page + "#comment-1", (await Comment(_mod, "Tabou Combo, of course.", page, "thread/1")).Location());
        Assert.DoesNotContain("Tabou Combo", await Html(_anon, page));
        await SetStatus("comment", 1, "active");
        Assert.Contains("Tabou Combo", await Html(_anon, page));
        Assert.Contains("1 replies", await Html(_anon, "/en/community"));
        Assert.Equal(1, (await Feed(_anon, "thread/1")).GetProperty("comments").GetArrayLength());
    }

    [DbFact]
    public async Task Invalid_threads_show_an_error()
    {
        var r = await _fan.SubmitFormAsync("/en/community", new() { ["Title"] = "x", ["Body"] = "body" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("title of 3 to 140 characters", await r.Content.ReadAsStringAsync());
    }

    [DbFact]
    public async Task Pending_thread_feed_is_hidden_from_the_public()
    {
        await _fan.SubmitFormAsync("/en/community", new() { ["Title"] = "Pending one", ["Body"] = "b", ["TopicKey"] = "help" });
        Assert.Equal(HttpStatusCode.NotFound, (await _anon.GetAsync("/api/social/thread/1")).StatusCode);
    }
}

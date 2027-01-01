using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class AdminPortalTests : IAsyncLifetime
{
    private const string OwnerId = "00000000-0000-0000-0000-000000000001";
    private const string EditorId = "00000000-0000-0000-0000-000000000006";
    private readonly KreyolWebFactory _factory = new();

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<HttpClient> SignInAsync(string email, string password)
    {
        var client = _factory.Browser();
        var r = await client.AdminSignInAsync(_factory, new() { ["email"] = email, ["password"] = password });
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal("/admin", r.Location());
        return client;
    }

    private static async Task<string> TextAsync(HttpClient c, string url)
    {
        var r = await c.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadAsStringAsync();
    }

    [DbFact]
    public async Task Signed_out_visitors_are_sent_to_the_sign_in_page()
    {
        var r = await _factory.Browser().GetAsync("/admin/community");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        var location = new Uri(new Uri("http://localhost"), r.Location()).PathAndQuery;
        Assert.Equal("/admin/sign-in?returnUrl=%2Fadmin%2Fcommunity", location);
        var page = await TextAsync(_factory.Browser(), "/admin/sign-in");
        Assert.Contains("type=\"password\"", page);
        Assert.Contains("noindex", page);
    }

    [DbFact]
    public async Task Owner_signs_in_with_email_and_password_and_sees_every_section()
    {
        var client = _factory.Browser();
        var r = await client.AdminSignInAsync(_factory,
            new() { ["email"] = "Owner@Example.com ", ["password"] = "owner-pass-1", ["returnUrl"] = "/admin/log" });
        Assert.Equal("/admin/log", r.Location());
        var cookie = string.Join(";", r.Headers.GetValues("Set-Cookie")).ToLowerInvariant();
        Assert.Contains("km_admin=", cookie);
        Assert.Contains("path=/admin", cookie);
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=strict", cookie);

        var home = await TextAsync(client, "/admin");
        Assert.Contains("Good morning, Steeve", home);
        // The menu: everything an owner manages, with Settings last.
        foreach (var url in new[] { "/admin/todo", "/admin/articles", "/admin/events", "/admin/music", "/admin/artists", "/admin/community", "/admin/fans",
                     "/admin/quiz", "/admin/contests", "/admin/business", "/admin/qr-codes", "/admin/admins", "/admin/articles/new", "/admin/figures" })
            Assert.Contains($"href=\"{url}\"", home);
        var figures = await TextAsync(client, "/admin/figures");
        foreach (var s in new[] { "Articles to review", "Fan posts waiting", "Businesses to approve", "Latest live articles", "Latest actions" })
            Assert.Contains($"<h3>{s}</h3>", figures);
        foreach (var s in new[] { "Needs your attention", "Articles", "Events", "Music &amp; artists", "Fan posts", "Listings", "Fans", "Admin activity" })
            Assert.Contains($">{s}</h2>", figures);
        Assert.Contains("href=\"#dash-music\"", figures);
        Assert.Contains("Signed in", figures);
        Assert.Contains("signin", await TextAsync(client, "/admin/log"));
    }

    [DbFact]
    public async Task Return_urls_outside_the_admin_are_ignored()
    {
        var r = await _factory.Browser().AdminSignInAsync(_factory,
            new() { ["email"] = "owner@example.com", ["password"] = "owner-pass-1", ["returnUrl"] = "//evil.example.com/admin" });
        Assert.Equal("/admin", r.Location());
    }

    [DbFact]
    public async Task Wrong_passwords_are_refused_and_five_lock_the_email()
    {
        var client = _factory.Browser();
        for (var i = 0; i < 5; i++)
        {
            var bad = await client.SubmitFormAsync("/admin/sign-in", new() { ["email"] = "owner@example.com", ["password"] = "nope" });
            Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
            Assert.Contains("Wrong email or password.", await bad.Content.ReadAsStringAsync());
        }
        var locked = await client.SubmitFormAsync("/admin/sign-in", new() { ["email"] = "owner@example.com", ["password"] = "owner-pass-1" });
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
        Assert.Contains("Too many wrong passwords", await locked.Content.ReadAsStringAsync());

        _factory.Time.Advance(TimeSpan.FromMinutes(16));
        await SignInAsync("owner@example.com", "owner-pass-1");
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.admin_login_failure"));
    }

    [DbFact]
    public async Task Contributors_and_unavailable_sign_in_are_explained()
    {
        var r = await _factory.Browser().SubmitFormAsync("/admin/sign-in", new() { ["email"] = "joel@example.com", ["password"] = "joel-pass-1" });
        Assert.Contains("This account is not an admin.", await r.Content.ReadAsStringAsync());

        _factory.Passwords.Down = true;
        r = await _factory.Browser().SubmitFormAsync("/admin/sign-in", new() { ["email"] = "owner@example.com", ["password"] = "owner-pass-1" });
        Assert.Contains("Sign-in is unavailable", await r.Content.ReadAsStringAsync());
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.admin_login_failure"));
    }

    [DbFact]
    public async Task Admins_only_see_and_open_their_sections()
    {
        var editor = await SignInAsync("editor@example.com", "editor-pass-1");
        var home = await TextAsync(editor, "/admin");
        foreach (var url in new[] { "/admin/articles", "/admin/community", "/admin/fans", "/admin/quiz" }) Assert.Contains($"href=\"{url}\"", home);
        foreach (var url in new[] { "/admin/events", "/admin/music", "/admin/artists", "/admin/business", "/admin/contests", "/admin/qr-codes", "/admin/admins" })
            Assert.DoesNotContain($"href=\"{url}", home);
        var figures = await TextAsync(editor, "/admin/figures");
        Assert.Contains("<h3>Articles to review</h3>", figures);
        Assert.Contains("<h3>Fan posts waiting</h3>", figures);
        Assert.DoesNotContain("<h3>Businesses to approve</h3>", figures);
        Assert.DoesNotContain(">Admin activity</h2>", figures);
        Assert.DoesNotContain("href=\"#dash-business\"", figures);

        foreach (var url in new[] { "/admin/business", "/admin/admins", "/admin/log" })
        {
            var r = await editor.GetAsync(url);
            Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
            Assert.Equal("/admin", r.Location());
        }
        Assert.Contains("have access to Business.", await FlashAfterAsync(editor, "/admin/business"));

        // The database refuses too.
        Assert.Equal("not_allowed", await Fans.ScalarAsync(
            $"select fans.fn_public_admin_business_status_set('{EditorId}', 1, 'active', now())"));
    }

    private static async Task<string> FlashAfterAsync(HttpClient c, string url)
    {
        await c.GetAsync(url);
        return await TextAsync(c, "/admin");
    }

    [DbFact]
    public async Task Community_admins_publish_and_take_down_comments_and_it_is_logged()
    {
        await Fans.SignUpAsync(_factory, "fan@example.com", "Fan");
        var id = (long)(await Fans.ScalarAsync(
            "insert into fans.comment (target_type, target_id, member_id, body) select 'news', 1538, member_id, 'Bèl mizik!' from fans.member where email = 'fan@example.com' returning comment_id"))!;

        var editor = await SignInAsync("editor@example.com", "editor-pass-1");
        var page = await TextAsync(editor, "/admin/community");
        Assert.Contains("Bèl mizik!", page);
        var r = await editor.SubmitFormAsync("/admin/community",
            new() { ["kind"] = "comment", ["id"] = id.ToString(), ["status"] = "active" }, "/admin/community?handler=set&tab=inactive");
        Assert.Equal("/admin/community?status=inactive", r.Location());
        Assert.Equal("active", await Fans.ScalarAsync($"select status from fans.comment where comment_id = {id}"));
        Assert.Equal("editor@example.com", await Fans.ScalarAsync("select email from fans.admin_log where action = 'community.active'"));
        Assert.Contains("Published.", await TextAsync(editor, "/admin/community?status=active"));
    }

    [DbFact]
    public async Task Owners_choose_sections_but_cannot_drop_their_own_owner_access()
    {
        var owner = await SignInAsync("owner@example.com", "owner-pass-1");
        var page = await TextAsync(owner, "/admin/admins");
        Assert.Contains("Editor Admin", page);
        Assert.Contains("editor@example.com", page);

        var r = await owner.SubmitFormAsync("/admin/admins", new() { ["userId"] = EditorId, ["sections"] = "business" });
        Assert.Equal($"/admin/admins#admin-{EditorId}", r.Location());
        Assert.Equal("{business}", await Fans.ScalarAsync($"select sections::text from fans.admin_access where user_id = '{EditorId}'"));
        var editor = await SignInAsync("editor@example.com", "editor-pass-1");
        Assert.Equal(HttpStatusCode.OK, (await editor.GetAsync("/admin/business")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await editor.GetAsync("/admin/community")).StatusCode);

        await owner.SubmitFormAsync("/admin/admins", new() { ["userId"] = OwnerId });
        Assert.True((bool)(await Fans.ScalarAsync($"select is_owner from fans.admin_access where user_id = '{OwnerId}'"))!);
        Assert.Contains("remove your own owner access.", await TextAsync(owner, "/admin/admins"));
        Assert.Equal("not_allowed", await Fans.ScalarAsync(
            $"select fans.fn_public_admin_access_save('{EditorId}', '{EditorId}', '{{}}', true, now())"));
    }

    [DbFact]
    public async Task Losing_the_admin_role_ends_the_session()
    {
        var editor = await SignInAsync("editor@example.com", "editor-pass-1");
        await Fans.ExecAsync($"update public.tprofile set role = 'member' where id = '{EditorId}'");
        var r = await editor.GetAsync("/admin");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Contains("/admin/sign-in", r.Location());
    }

    [DbFact]
    public async Task Sign_out_ends_the_session()
    {
        var owner = await SignInAsync("owner@example.com", "owner-pass-1");
        var r = await owner.SubmitFormAsync("/admin", new(), "/admin/sign-out");
        Assert.Equal("/admin/sign-in", r.Location());
        Assert.Equal(HttpStatusCode.Redirect, (await owner.GetAsync("/admin")).StatusCode);
    }
}

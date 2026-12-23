using System.Net;
using KreyolMusic.Web.Infrastructure;
using Npgsql;

namespace KreyolMusic.Tests.Integration;

public sealed class FanLoginTests : IAsyncLifetime
{
    private const string Email = "fan@example.com";
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _client = null!;
    private string? _refreshAtSignUp;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _client = _factory.Browser();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private Task<HttpResponseMessage> RequestCode(string email = Email) =>
        _client.SubmitFormAsync("/en/sign-in", new() { ["Email"] = email });

    private Task<HttpResponseMessage> EnterCode(string code) =>
        _client.SubmitFormAsync("/en/sign-in/verify", new() { ["Code"] = code });

    private async Task SignUpAsync()
    {
        Assert.Equal("/en/sign-in/verify", (await RequestCode()).Location());
        Assert.Equal("/en/join", (await EnterCode(_factory.Email.LastCodeFor(Email))).Location());
        var join = await _client.SubmitFormAsync("/en/join", new()
        {
            ["DisplayName"] = "Ti Fan", ["PreferredLang"] = "fr", ["SiteId"] = "1", ["AcceptTerms"] = "true",
        });
        Assert.Equal("/fr/account", join.Location());
        _refreshAtSignUp = RefreshCookie(join);
    }

    private static string? RefreshCookie(HttpResponseMessage r) =>
        r.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.Where(c => c.StartsWith(FanCookies.Refresh + "=", StringComparison.Ordinal))
                    .Select(c => c[(FanCookies.Refresh.Length + 1)..].Split(';')[0])
                    .LastOrDefault(v => v.Length > 0)
            : null;

    [DbFact]
    public async Task When_the_email_service_refuses_the_page_says_so_instead_of_an_error()
    {
        _factory.Email.Refuse = true;
        var r = await RequestCode();
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("send your code right now", await r.Content.ReadAsStringAsync());
        Assert.Equal("code_send_failed",
            await Fans.ScalarAsync("select event from fans.audit_log order by log_id desc limit 1"));
    }

    [DbFact]
    public async Task New_fan_signs_up_with_a_code_and_lands_on_their_portal()
    {
        await SignUpAsync();
        var account = await _client.GetAsync("/fr/account");
        Assert.Equal(HttpStatusCode.OK, account.StatusCode);
        var html = await account.Content.ReadAsStringAsync();
        Assert.Contains("Bienvenue, Ti Fan", html);
        Assert.Contains(Email, html);
        Assert.Contains("Haiti", html);

        // The code is stored hashed, never in clear.
        await using var conn = new NpgsqlConnection(KreyolWebFactory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("select count(*) from fans.login_code where encode(code_hash,'escape') like '%' || @c || '%'", conn);
        cmd.Parameters.AddWithValue("c", _factory.Email.LastCodeFor(Email));
        Assert.Equal(0L, await cmd.ExecuteScalarAsync());
    }

    [DbFact]
    public async Task Returning_fan_goes_straight_to_the_account()
    {
        await SignUpAsync();
        await _client.SubmitFormAsync("/fr/account", new(), "/en/sign-out");
        var fresh = _factory.Browser();
        _client = fresh;
        await RequestCode();
        Assert.Equal("/en/account", (await EnterCode(_factory.Email.LastCodeFor(Email))).Location());
    }

    [DbFact]
    public async Task Wrong_codes_lock_the_code_after_five_tries()
    {
        await RequestCode();
        var good = _factory.Email.LastCodeFor(Email);
        var bad = good == "000000" ? "111111" : "000000";
        for (var i = 0; i < 4; i++)
            Assert.Contains("not correct", await (await EnterCode(bad)).Content.ReadAsStringAsync());
        Assert.Contains("Too many wrong tries", await (await EnterCode(bad)).Content.ReadAsStringAsync());
        // Even the right code no longer works.
        Assert.Contains("expired or was already used", await (await EnterCode(good)).Content.ReadAsStringAsync());
    }

    [DbFact]
    public async Task Codes_expire_after_ten_minutes()
    {
        await RequestCode();
        _factory.Time.Advance(TimeSpan.FromMinutes(11));
        Assert.Contains("expired", await (await EnterCode(_factory.Email.LastCodeFor(Email))).Content.ReadAsStringAsync());
    }

    [DbFact]
    public async Task A_new_code_replaces_the_previous_one()
    {
        await RequestCode();
        var first = _factory.Email.LastCodeFor(Email);
        await RequestCode();
        var second = _factory.Email.LastCodeFor(Email);
        if (first == second) return; // 1 in a million
        Assert.Contains("not correct", await (await EnterCode(first)).Content.ReadAsStringAsync());
    }

    [DbFact]
    public async Task An_email_can_request_three_codes_per_quarter_hour()
    {
        for (var i = 0; i < 3; i++) Assert.Equal("/en/sign-in/verify", (await RequestCode()).Location());
        Assert.Contains("Too many codes", await (await RequestCode()).Content.ReadAsStringAsync());
        _factory.Time.Advance(TimeSpan.FromMinutes(16));
        Assert.Equal("/en/sign-in/verify", (await RequestCode()).Location());
    }

    [DbFact]
    public async Task Portal_requires_sign_in()
    {
        var r = await _client.GetAsync("/fr/account");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal("/fr/sign-in?returnUrl=%2Ffr%2Faccount", r.Location());
    }

    [DbFact]
    public async Task Expired_access_token_is_renewed_from_the_refresh_token()
    {
        await SignUpAsync();
        _factory.Time.Advance(TimeSpan.FromMinutes(20)); // access token (15 min) has expired
        var r = await _client.GetAsync("/fr/account");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains(r.Headers.GetValues("Set-Cookie"), c => c.StartsWith(FanCookies.Refresh + "="));
    }

    [DbFact]
    public async Task Reusing_a_stolen_refresh_token_signs_everyone_out()
    {
        await SignUpAsync();
        var stolen = _refreshAtSignUp;
        Assert.False(string.IsNullOrEmpty(stolen));
        _factory.Time.Advance(TimeSpan.FromMinutes(20));
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/fr/account")).StatusCode); // legit rotation

        // The thief replays the old token a minute later.
        _factory.Time.Advance(TimeSpan.FromMinutes(1));
        var thief = _factory.Browser();
        var req = new HttpRequestMessage(HttpMethod.Get, "/fr/account");
        req.Headers.Add("Cookie", $"{FanCookies.Refresh}={stolen}");
        Assert.Equal(HttpStatusCode.Redirect, (await thief.SendAsync(req)).StatusCode);

        // And the real fan's session was revoked too, once their access token expires.
        _factory.Time.Advance(TimeSpan.FromMinutes(20));
        Assert.Equal(HttpStatusCode.Redirect, (await _client.GetAsync("/fr/account")).StatusCode);
    }

    [DbFact]
    public async Task Joining_after_the_access_token_expired_leaves_one_live_token()
    {
        await RequestCode();
        Assert.Equal("/en/join", (await EnterCode(_factory.Email.LastCodeFor(Email))).Location());
        _factory.Time.Advance(TimeSpan.FromMinutes(20)); // the join form submit refreshes first, then re-issues
        var join = await _client.SubmitFormAsync("/en/join", new()
        {
            ["DisplayName"] = "Ti Fan", ["PreferredLang"] = "fr", ["SiteId"] = "1", ["AcceptTerms"] = "true",
        });
        Assert.Equal("/fr/account", join.Location());
        await using var conn = new NpgsqlConnection(KreyolWebFactory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("select count(*) from fans.refresh_token where revoked_at is null", conn);
        Assert.Equal(1L, await cmd.ExecuteScalarAsync());
    }

    [DbFact]
    public async Task Sign_out_everywhere_revokes_all_sessions()
    {
        await SignUpAsync();
        var r = await _client.SubmitFormAsync("/fr/account", new(), "/fr/sign-out?everywhere=true");
        Assert.Equal("/fr", r.Location());
        await using var conn = new NpgsqlConnection(KreyolWebFactory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("select count(*) from fans.refresh_token where revoked_at is null", conn);
        Assert.Equal(0L, await cmd.ExecuteScalarAsync());
    }

    [DbFact]
    public async Task Sign_out_requires_a_form_post()
    {
        await SignUpAsync();
        var r = await _client.PostAsync("/fr/sign-out", new FormUrlEncodedContent([]));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode); // no antiforgery token
    }
}

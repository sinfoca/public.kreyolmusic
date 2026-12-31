using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class FollowTests : IAsyncLifetime
{
    private const string Woklo = "/en/artists/7/woklo";
    private readonly KreyolWebFactory _factory = new();

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static async Task<string> Html(HttpClient c, string url)
    {
        var r = await c.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadAsStringAsync();
    }

    private static Task<HttpResponseMessage> Follow(HttpClient c, bool follow) =>
        c.SubmitFormAsync(Woklo, new() { ["follow"] = follow ? "true" : "false" }, "/en/artists/7/follow");

    [DbFact]
    public async Task A_fan_follows_and_unfollows_an_artist()
    {
        var fan = await Fans.SignUpAsync(_factory, "fan@example.com", "Fan One");
        var html = await Html(fan, Woklo);
        Assert.Contains("action=\"/en/artists/7/follow\"", html);
        Assert.Contains("+ Follow", html);
        Assert.Contains("0 followers", html);

        var r = await Follow(fan, true);
        Assert.Equal(Woklo + "#follow", r.Location());
        html = await Html(fan, Woklo);
        Assert.Contains("✓ Following", html);
        Assert.Contains("1 follower", html);

        // Following twice changes nothing; a second fan adds to the count.
        await Follow(fan, true);
        var other = await Fans.SignUpAsync(_factory, "other@example.com", "Fan Two");
        await Follow(other, true);
        Assert.Contains("2 followers", await Html(_factory.Browser(), Woklo));

        // The account page lists the artist.
        html = await Html(fan, "/en/account");
        Assert.Contains("Artists you follow", html);
        Assert.Contains("href=\"/en/artists/7/woklo\"", html);

        await Follow(fan, false);
        Assert.Contains("1 follower", await Html(fan, Woklo));
        Assert.Contains("You don’t follow any artist yet.", await Html(fan, "/en/account"));
    }

    [DbFact]
    public async Task The_account_page_helps_a_new_member_start_and_leads_everywhere()
    {
        var fan = await Fans.SignUpAsync(_factory, "fan@example.com", "Fan One");
        var html = await Html(fan, "/en/account");
        Assert.Contains("Make this page yours", html);
        foreach (var url in new[] { "/en/account/playlists", "/en/account/events", "/en/account/stores", "/en/contests", "/en/join", "/en/account/emails" })
            Assert.Contains($"<a href=\"{url}\">", html);
        Assert.Contains("action=\"/1/en/follow\"", html);

        // Following from here comes back here.
        var r = await fan.SubmitFormAsync("/en/account", new() { ["follow"] = "true", ["back"] = "account" }, "/en/artists/7/follow");
        Assert.Equal("/en/account#artists", r.Location());
        r = await fan.SubmitFormAsync("/en/account", new() { ["follow"] = "true", ["back"] = "account" }, "/1/en/follow");
        Assert.Equal("/en/account#cultures", r.Location());
        html = await Html(fan, "/en/account");
        Assert.DoesNotContain("Make this page yours", html);
        Assert.DoesNotContain("action=\"/1/en/follow\"", html);
        Assert.DoesNotContain("action=\"/en/artists/7/follow\"", html);

        // The menu marks the page it is on.
        foreach (var url in new[] { "/en/account/playlists", "/en/account/events", "/en/account/stores", "/en/join", "/en/account/emails" })
            Assert.Contains($"<a href=\"{url}\" aria-current=\"page\">", await Html(fan, url));
    }

    [DbFact]
    public async Task A_signed_out_visitor_is_sent_to_sign_in_and_back_to_the_artist()
    {
        var anon = _factory.Browser();
        Assert.Contains("+ Follow", await Html(anon, Woklo));
        var r = await Follow(anon, true);
        Assert.Equal("/en/sign-in?returnUrl=%2Fen%2Fartists%2F7%2Ffollow", r.Location());
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.artist_follow"));

        // After signing in the browser comes back by GET and lands on the profile.
        var fan = await Fans.SignUpAsync(_factory, "fan@example.com", "Fan One");
        r = await fan.GetAsync("/en/artists/7/follow");
        Assert.Equal(Woklo + "#follow", r.Location());
    }

    [DbFact]
    public async Task Hidden_artists_cannot_be_followed()
    {
        var fan = await Fans.SignUpAsync(_factory, "fan@example.com", "Fan One");
        var r = await fan.SubmitFormAsync(Woklo, new() { ["follow"] = "true" }, "/en/artists/9/follow");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Equal(false, await Fans.ScalarAsync(
            "select fans.fn_public_follow_set((select member_id from fans.member limit 1), 9, true)"));
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.artist_follow"));
    }

    [DbFact]
    public async Task The_artist_page_shows_news_that_mention_the_artist()
    {
        var anon = _factory.Browser();
        Assert.DoesNotContain("class=\"artist-news\"", await Html(anon, Woklo));
        await Fans.ExecAsync("update public.tnews_localized set nl_short_description = 'Woklo returns to the stage.' where news_id = 1701");
        var html = await Html(anon, Woklo);
        Assert.Contains("class=\"artist-news\"", html);
        Assert.Contains("Community notice", html);
        Assert.Contains("/en/news?q=Woklo", html);
    }
}

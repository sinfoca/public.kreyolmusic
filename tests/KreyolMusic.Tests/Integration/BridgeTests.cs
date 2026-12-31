using System.Net;

namespace KreyolMusic.Tests.Integration;

/// <summary>The invitations to the radio app and the official accounts, and the page for the social profiles.</summary>
public sealed class BridgeTests : IAsyncLifetime
{
    private const string Apple = "https://apps.apple.com/ca/app/kreyol-music/id6754980291";
    private const string Google = "https://play.google.com/store/apps/details?id=com.kreyolmusic.radio";
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _client = _factory.Browser();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<string> Html(string url)
    {
        var r = await _client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadAsStringAsync();
    }

    [DbFact]
    public async Task App_link_opens_the_store_of_the_phone()
    {
        foreach (var (agent, expected) in new[] { ("Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X)", Apple),
                     ("Mozilla/5.0 (Linux; Android 15; Pixel 9)", Google), ("Mozilla/5.0 (Windows NT 10.0)", "/fr/radio") })
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/app");
            req.Headers.TryAddWithoutValidation("User-Agent", agent);
            req.Headers.TryAddWithoutValidation("Accept-Language", "fr");
            var r = await _client.SendAsync(req);
            Assert.Equal(HttpStatusCode.Found, r.StatusCode);
            Assert.Equal(expected, r.Location());
            Assert.Contains("no-store", r.Headers.CacheControl?.ToString());
        }
    }

    [DbTheory]
    [InlineData("/en")]
    [InlineData("/en/radio")]
    public async Task Home_and_radio_offer_both_stores_a_code_and_a_phone_button(string url)
    {
        var main = (await Html(url)).Split("<main")[1].Split("</main>")[0];
        Assert.Contains($"href=\"{Apple}\"", main);
        Assert.Contains($"href=\"{Google}\"", main);
        Assert.Contains("href=\"/app\"", main);
        Assert.Contains("Scan with your phone", main);
        Assert.Contains("<svg", main.Split("app-qr")[1]);
        Assert.DoesNotContain("style=", main); // the content security policy blocks inline styles
    }

    [DbFact]
    public async Task Home_invites_to_each_account_once()
    {
        var main = (await Html("/en")).Split("<main")[1].Split("</main>")[0];
        foreach (var url in new[] { "https://www.youtube.com/@KreyolMusic", "https://www.instagram.com/kreyolmusic", "https://www.facebook.com/kreyolmusicofficial" })
            Assert.Equal(2, main.Split($"href=\"{url}\"").Length);
    }

    [DbFact]
    public async Task Links_page_leads_to_the_radio_the_app_and_the_site()
    {
        var html = await Html("/ht/links");
        Assert.Contains("<meta name=\"robots\" content=\"noindex\" />", html);
        var main = html.Split("<main")[1].Split("</main>")[0];
        Assert.Contains("data-radio", main);
        Assert.Contains("href=\"/app\"", main);
        Assert.Contains("https://www.youtube.com/@KreyolMusic", main);
        Assert.Contains("href=\"/ht\"", main);
        Assert.Contains("Telechaje aplikasyon an gratis", main);
    }

    [DbFact]
    public async Task Links_without_a_language_go_to_the_visitors()
    {
        var r = await _client.GetAsync("/links");
        Assert.Equal(HttpStatusCode.Found, r.StatusCode);
        Assert.Equal("/en/links", r.Location());
    }

    [DbFact]
    public async Task Artist_page_invites_to_our_channel_unless_the_artist_has_one()
    {
        const string ours = "href=\"https://www.youtube.com/@KreyolMusic\"";
        async Task<bool> Invites(string url) => (await Html(url)).Split("<main")[1].Split("</main>")[0].Contains(ours);
        await Fans.ScalarAsync("update public.tartist set artist_youtube_url = 'https://www.youtube.com/@dugg' where artist_id = 5");
        Assert.False(await Invites("/en/artists/5/dug-g"));
        await Fans.ScalarAsync("update public.tartist set artist_youtube_url = null where artist_id = 5");
        Assert.True(await Invites("/en/artists/5/dug-g"));
    }
}

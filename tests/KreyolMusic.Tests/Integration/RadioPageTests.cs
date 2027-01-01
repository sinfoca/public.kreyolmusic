using System.Net;
using System.Text.Json;
using KreyolMusic.Core.Radio;

namespace KreyolMusic.Tests.Integration;

public sealed class RadioPageTests : IAsyncLifetime
{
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
    public async Task Radio_page_has_a_working_player_without_javascript()
    {
        var html = await Html("/en/radio");
        Assert.Contains("<title>Kreyol Music Radio | Kreyol Music</title>", html);
        Assert.Contains("<link rel=\"canonical\" href=\"http://localhost:5162/en/radio\" />", html);
        Assert.Contains("<link rel=\"alternate\" hreflang=\"fr\" href=\"http://localhost:5162/fr/radio\" />", html);
        Assert.Contains("<audio controls preload=\"none\" src=\"https://usa20.fastcast4u.com:2080/;\">", html);
        Assert.Contains("\"@type\":\"RadioStation\"", html);
        Assert.Contains("/js/radio.js", html);
        Assert.Contains("data-label-connecting=\"Connecting", html);
        Assert.Contains("href=\"/en/radio/player\"", html);
        Assert.Contains("https://apps.apple.com/ca/app/kreyol-music/id6754980291", html);
    }

    [DbFact]
    public async Task Lists_active_radio_shows_only()
    {
        var html = await Html("/en/radio");
        Assert.Contains("<h3><a href=\"/en/shows/1/kilti-lakay\">Kilti Lakay</a></h3>", html);
        Assert.Contains("Hosted by DUG G", html);
        Assert.Contains("<h3><a href=\"/en/shows/4/zouk-nights\">Zouk Nights</a></h3>", html);
        Assert.DoesNotContain("Pale Pale", html); // a podcast
        Assert.DoesNotContain("Old Show", html);  // inactive
    }

    [DbFact]
    public async Task Pages_are_translated()
    {
        var html = await Html("/fr/radio");
        Assert.Contains("Écouter en direct", html);
        Assert.Contains("Émissions de radio", html);
        Assert.Contains("Animée par DUG G", html);
    }

    [DbFact]
    public async Task Every_page_links_to_the_radio()
    {
        var html = await Html("/fr/news");
        Assert.Contains("class=\"nav-radio\" href=\"/fr/radio\"", html);
    }

    [DbFact]
    public async Task Pop_out_player_is_not_indexed_and_points_at_the_radio_page()
    {
        var html = await Html("/fr/radio/player");
        Assert.Contains("<meta name=\"robots\" content=\"noindex\" />", html);
        Assert.Contains("<link rel=\"canonical\" href=\"http://localhost:5162/fr/radio\" />", html);
        Assert.Contains("class=\"radio-popup\"", html);
        Assert.DoesNotContain("class=\"site-header\"", html);
    }

    [DbFact]
    public async Task The_stream_is_allowed_by_the_content_security_policy()
    {
        var r = await _client.GetAsync("/en/radio");
        var csp = string.Join(";", r.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("media-src 'self' blob: https:", csp);
        Assert.Contains("connect-src 'self' https://usa20.fastcast4u.com:2080;", csp);
    }

    [DbFact]
    public async Task Now_playing_is_cached_for_everyone()
    {
        var first = await _client.GetAsync("/api/radio/now-playing");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("public, max-age=15", first.Headers.CacheControl?.ToString());
        using var json = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.True(json.RootElement.GetProperty("onAir").GetBoolean());
        Assert.Equal("Djet-X - Te Extrano", json.RootElement.GetProperty("nowPlaying").GetString());
        Assert.Equal(3, json.RootElement.GetProperty("listeners").GetInt32());

        _factory.Radio.Status = new RadioStatus(false, null, 0);
        await _client.GetAsync("/api/radio/now-playing");
        Assert.Equal(1, _factory.Radio.Calls);
    }

    [DbFact]
    public async Task Langless_radio_link_redirects_to_the_visitor_language()
    {
        var r = await _client.GetAsync("/radio");
        Assert.Equal(HttpStatusCode.Found, r.StatusCode);
        Assert.Equal("/en/radio", r.Location());
    }
}

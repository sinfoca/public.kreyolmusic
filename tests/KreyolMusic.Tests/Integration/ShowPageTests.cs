using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class ShowPageTests : IAsyncLifetime
{
    private const string Kilti = "/en/shows/1/kilti-lakay";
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

    private async Task AssertRedirect(string from, string to, HttpStatusCode code)
    {
        var r = await _client.GetAsync(from);
        Assert.Equal(code, r.StatusCode);
        Assert.Equal(to, r.Location());
    }

    [DbFact]
    public async Task Lists_active_shows_of_every_type()
    {
        var html = await Html("/en/shows");
        Assert.Contains("<title>Shows &amp; broadcasts | Kreyol Music</title>", html);
        Assert.Contains($"href=\"{Kilti}\"", html);
        Assert.Contains("href=\"/en/shows/2/pale-pale\"", html); // podcast
        Assert.Contains("2 episodes", html);
        Assert.DoesNotContain("Old Show", html);
    }

    [DbFact]
    public async Task Culture_list_shows_only_that_culture()
    {
        var html = await Html("/5/en/shows");
        Assert.Contains("Zouk Nights", html);
        Assert.DoesNotContain("Kilti Lakay", html);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/999/en/shows")).StatusCode);
    }

    [DbFact]
    public async Task Show_page_has_episodes_events_and_host()
    {
        var html = await Html(Kilti);
        Assert.Contains("<title>Kilti Lakay | Kreyol Music</title>", html);
        Assert.Contains("\"@type\":\"RadioSeries\"", html);
        // Episodes: newest first, the draft hidden, YouTube embedded, audio playable.
        Assert.True(html.IndexOf("With Jimmy Moise", StringComparison.Ordinal) < html.IndexOf("Haitian Flag Day special", StringComparison.Ordinal));
        Assert.DoesNotContain("Unfinished episode", html);
        Assert.Contains("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ", html);
        Assert.Contains("<audio controls preload=\"none\" src=\"https://media.example.org/kilti-1.mp3\">", html);
        Assert.Contains("Season 1, episode 1", html);
        Assert.Contains("1:00:00", html);
        // Events linked to the show (object_category_id = 1): event 70 is next, 65 is past.
        Assert.Contains("id=\"show-next\"", html);
        Assert.Contains("href=\"/en/events/70/kilti-lakay-show\"", html);
        Assert.Contains("id=\"show-past\"", html);
        Assert.Contains("href=\"/en/events/65/", html);
        // Host with a public profile is linked.
        Assert.Contains("<a href=\"/en/artists/5/dug-g\">DUG G</a>", html);
        Assert.Contains("href=\"/1/en\"", html); // culture chip
    }

    [DbFact]
    public async Task Show_page_is_translated()
    {
        var html = await Html("/fr/shows/1/kilti-lakay");
        Assert.Contains("Émission Kilti Lakay", html);   // the event's French title
        Assert.Contains("Saison 1, épisode 1", html);
        Assert.Contains("<link rel=\"alternate\" hreflang=\"en\" href=\"http://localhost:5162/en/shows/1/kilti-lakay\" />", html);
    }

    [DbFact]
    public async Task Inactive_and_unknown_shows_are_404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/en/shows/3/old-show")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/en/shows/999")).StatusCode);
    }

    [DbFact]
    public async Task Old_and_wrong_links_redirect()
    {
        await AssertRedirect("/en/shows/1", Kilti, HttpStatusCode.MovedPermanently);
        await AssertRedirect("/en/shows/1/wrong", Kilti, HttpStatusCode.MovedPermanently);
        await AssertRedirect("/show/1", Kilti, HttpStatusCode.Found);
        await AssertRedirect("/show", "/en/shows", HttpStatusCode.Found);
        await AssertRedirect("/podcasters", "/en/shows", HttpStatusCode.Found);
    }

    [DbFact]
    public async Task Radio_page_links_to_its_shows()
    {
        var html = await Html("/en/radio");
        Assert.Contains($"<h3><a href=\"{Kilti}\">Kilti Lakay</a></h3>", html);
    }
}

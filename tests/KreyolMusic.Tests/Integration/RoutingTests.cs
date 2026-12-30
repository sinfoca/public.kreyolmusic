using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class RoutingTests : IAsyncLifetime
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

    [DbFact]
    public async Task Root_redirects_to_the_browser_language()
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/");
        req.Headers.AcceptLanguage.ParseAdd("fr-CA,fr;q=0.9,en;q=0.5");
        var r = await _client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal("/fr", r.Location());
    }

    // The deployment compares this with the commit it just deployed.
    [DbFact]
    public async Task Version_is_the_commit_that_was_built()
    {
        Assert.Matches("^[0-9a-f]{40}$", await _client.GetStringAsync("/version"));
    }

    [DbFact]
    public async Task Language_cookie_wins_over_the_browser()
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/");
        req.Headers.Add("Cookie", "lang_current=ht");
        req.Headers.AcceptLanguage.ParseAdd("fr");
        Assert.Equal("/ht", (await _client.SendAsync(req)).Location());
    }

    [DbTheory]
    [InlineData("/EN/News/1538/", "/en/news/1538")]
    [InlineData("/0/en", "/en")]
    [InlineData("/0/fr/news", "/fr/news")]
    [InlineData("/cultures/Louisianecreole", "/16/en")]
    [InlineData("/cultures/haiti", "/1/en")]
    public async Task Normalizes_to_one_address(string from, string to)
    {
        var r = await _client.GetAsync(from);
        Assert.Equal(HttpStatusCode.MovedPermanently, r.StatusCode);
        Assert.Equal(to, r.Location());
    }

    [DbTheory]
    [InlineData("/xx/news/1538/a")]
    [InlineData("/12/en")]        // retired culture
    [InlineData("/99/en")]        // unknown culture
    [InlineData("/en/news/1600/draft-article")] // not published
    [InlineData("/en/news/99999")]
    public async Task Unknown_or_unpublished_pages_are_real_404s(string url)
    {
        var r = await _client.GetAsync(url);
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Contains("noindex", await r.Content.ReadAsStringAsync());
    }

    [DbFact]
    public async Task Culture_home_lists_only_that_culture()
    {
        var r = await _client.GetAsync("/1/fr");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var html = await r.Content.ReadAsStringAsync();
        Assert.Contains("<html lang=\"fr\">", html);
        Assert.Contains("Makaya : Le pouvoir sacr", html);
        Assert.DoesNotContain("Gordon Henderson", html);
        Assert.Contains("rel=\"canonical\" href=\"http://localhost:5162/1/fr\"", html);
        Assert.Contains("hreflang=\"ht\" href=\"http://localhost:5162/1/ht\"", html);
    }

    [DbFact]
    public async Task Visiting_a_language_remembers_it()
    {
        var r = await _client.GetAsync("/fr");
        Assert.Contains(r.Headers.GetValues("Set-Cookie"), c => c.StartsWith("lang_current=fr"));
    }

    [DbFact]
    public async Task Security_headers_are_sent()
    {
        var r = await _client.GetAsync("/en");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("frame-ancestors 'none'", r.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", r.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", r.Headers.GetValues("X-Frame-Options").Single());
        Assert.False(r.Headers.Contains("X-Powered-By"));
    }
}

public sealed class DbTheoryAttribute : TheoryAttribute
{
    public DbTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(KreyolWebFactory.ConnectionString))
            Skip = "Set KREYOL_TEST_DB to a disposable Postgres database to run integration tests.";
    }
}

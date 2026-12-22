using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class ContributorPageTests : IAsyncLifetime
{
    private const string Steeve = "/en/contributors/00000000-0000-0000-0000-000000000001/steeve-m2";
    private const string Joel = "/en/contributors/00000000-0000-0000-0000-000000000002/joel-bertrand";
    private const string TiJo = "/en/contributors/00000000-0000-0000-0000-000000000003/dj-ti-jo";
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
    public async Task Lists_contributors_and_admins_but_not_members()
    {
        var html = await Html("/en/contributors");
        Assert.Contains("<title>Kreyol Music contributors | Kreyol Music</title>", html);
        Assert.Contains($"href=\"{Steeve}\"", html);
        Assert.Contains($"href=\"{Joel}\"", html);
        Assert.Contains($"href=\"{TiJo}\"", html);
        Assert.DoesNotContain("Fan Member", html);
        Assert.DoesNotContain("/00000000-0000-0000-0000-000000000005/", html); // blank name
        // Sorted by name, types shown, only published articles counted.
        Assert.True(html.IndexOf("DJ Ti Jo", StringComparison.Ordinal) < html.IndexOf("Joël Bertrand", StringComparison.Ordinal));
        Assert.True(html.IndexOf("Joël Bertrand", StringComparison.Ordinal) < html.IndexOf("Steeve M2", StringComparison.Ordinal));
        Assert.Contains("DJ · Podcaster", html);
        Assert.Contains("1 article", html);
        // Photos only from the site's storage; anything else gets initials.
        Assert.Contains("src=\"https://fuspgzahuygrmwdrwrts.supabase.co/storage/v1/object/public/avatars/joel.jpg\"", html);
        Assert.DoesNotContain("evil.example.com", html);
        Assert.Contains(">DT</span>", html);
    }

    [DbFact]
    public async Task Type_filter_narrows_the_list_and_shows_counts()
    {
        var html = await Html("/en/contributors?type=dj");
        Assert.Contains("<title>DJ · Contributors | Kreyol Music</title>", html);
        Assert.Contains("DJ Ti Jo", html);
        Assert.DoesNotContain($"href=\"{Joel}\"", html);
        Assert.Contains("href=\"/en/contributors?type=dj\" aria-current=\"page\"", html);
        Assert.Contains("href=\"/en/contributors?type=journalist\"", html);
        Assert.DoesNotContain("type=musician", html); // nobody has it
        Assert.Contains("rel=\"canonical\" href=\"http://localhost:5162/en/contributors?type=dj\"", html);

        await AssertRedirect("/en/contributors?type=DJ", "/en/contributors?type=dj", HttpStatusCode.MovedPermanently);
        await AssertRedirect("/en/contributors?type=nope", "/en/contributors", HttpStatusCode.MovedPermanently);
    }

    [DbFact]
    public async Task French_list_uses_french_labels()
    {
        var html = await Html("/fr/contributors?type=journalist");
        Assert.Contains("Les contributeurs de Kreyol Music", html);
        Assert.Contains("Rédaction", html);
        Assert.Contains("Joël Bertrand", html);
    }

    [DbFact]
    public async Task Profile_shows_bio_types_and_published_articles()
    {
        var html = await Html(Steeve);
        Assert.Contains("<title>Steeve M2 | Contributors | Kreyol Music</title>", html);
        Assert.Contains("\"@type\":\"ProfilePage\"", html);
        Assert.Contains("href=\"/en/news/1538/makaya-the-sacred-power-of-leaves\"", html);
        Assert.Contains("property=\"og:type\" content=\"profile\"", html);

        var joel = await Html(Joel);
        Assert.Contains("Journalist covering kompa.", joel);
        Assert.Contains("Based in Montr", joel);
        Assert.Contains("href=\"/en/contributors?type=journalist\"", joel);
        Assert.Contains("No contributions yet.", joel); // the pending article is not listed
        Assert.DoesNotContain("Draft article", joel);
    }

    [DbFact]
    public async Task Profile_addresses_are_canonical()
    {
        await AssertRedirect("/en/contributors/00000000-0000-0000-0000-000000000001", Steeve, HttpStatusCode.MovedPermanently);
        await AssertRedirect("/en/contributors/00000000-0000-0000-0000-000000000001/old-name", Steeve, HttpStatusCode.MovedPermanently);
        await AssertRedirect("/en/contributors/00000000-0000-0000-0000-000000000001/steeve-m2?page=0", Steeve, HttpStatusCode.MovedPermanently);
        // The live site's links have no language.
        await AssertRedirect("/contributors/00000000-0000-0000-0000-000000000001", Steeve, HttpStatusCode.Found);
        await AssertRedirect("/contributors", "/en/contributors", HttpStatusCode.Found);
        await AssertRedirect("/contributors?type=dj", "/en/contributors?type=dj", HttpStatusCode.Found);
        // Members, unknown ids and empty pages are not found.
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/en/contributors/00000000-0000-0000-0000-000000000004/fan-member")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/en/contributors/00000000-0000-0000-0000-000000000099/x")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(Steeve + "?page=2")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/en/contributors/not-a-guid")).StatusCode);
    }

    [DbFact]
    public async Task Contributors_are_in_the_footer_and_sitemap()
    {
        var home = await Html("/en");
        Assert.Contains("href=\"/en/contributors\"", home);
        var sitemap = await Html("/sitemaps/pages-1.xml");
        Assert.Contains("/en/contributors</loc>", sitemap);
        Assert.Contains("/en/contributors/00000000-0000-0000-0000-000000000001/steeve-m2</loc>", sitemap);
        Assert.DoesNotContain("dj-ti-jo", sitemap); // no articles yet
    }
}

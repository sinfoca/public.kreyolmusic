using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class CulturePageTests : IAsyncLifetime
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
    public async Task Lists_every_active_culture_with_description_languages_and_counts()
    {
        var html = await Html("/en/cultures");
        Assert.Contains("<title>Kreyol cultures | Kreyol Music</title>", html);
        foreach (var id in new[] { 1, 5, 16, 17 }) Assert.Contains($"id=\"culture-{id}\"", html);
        Assert.DoesNotContain("culture-12", html);
        Assert.DoesNotContain("Should not show", html);
        // Description in the page language, else English, else tsite.site_desc.
        Assert.Contains("first independent Black republic", html);
        Assert.Contains("Dominica fallback description.", html);
        // Languages from site_languages, named.
        Assert.Contains("<span class=\"lang-chip\">Haitian Creole</span>", html);
        Assert.Contains("<span class=\"lang-chip\">Kwéyòl</span>", html.Replace("&#xE9;", "é").Replace("&#xF2;", "ò"));
        // Hero images only from storage; others fall back to the flag.
        // Hero photos aren't shown (licensing): flags only, cultures grouped by region.
        Assert.DoesNotContain("haiti-hero.jpg", html);
        Assert.Contains("id=\"region-caribbean\"", html);
        Assert.Contains("id=\"region-americas\"", html);
        Assert.Contains("The Caribbean", html);
        Assert.True(html.IndexOf("id=\"region-caribbean\"") < html.IndexOf("id=\"culture-1\""));
        Assert.True(html.IndexOf("id=\"region-americas\"") < html.IndexOf("id=\"culture-16\""));
        Assert.DoesNotContain("evil.example.com", html);
        // Links into each culture's sections.
        Assert.Contains("href=\"/1/en/news\"", html);
        Assert.Contains("href=\"/5/en/artists\"", html);
        Assert.Contains("href=\"/1/en/events\"", html);
        Assert.Contains("href=\"#culture-16\"", html);
        // Haiti: 2 published articles, 2 public artists, 1 event still to come (the pending article is not counted).
        Assert.Contains("<a href=\"/1/en/news\"><strong>2</strong> articles</a>", html);
        Assert.Contains("<a href=\"/1/en/artists\"><strong>2</strong> artists</a>", html);
        Assert.Contains("<a href=\"/1/en/events\"><strong>1</strong> upcoming events</a>", html);
    }

    [DbFact]
    public async Task French_page_uses_french_text()
    {
        var html = await Html("/fr/cultures");
        Assert.Contains("chaque culture kreyol", html);
        Assert.Contains("première république noire", html.Replace("&#xE8;", "è"));
        Assert.Contains("Créole haïtien", html.Replace("&#xE9;", "é").Replace("&#xEF;", "ï"));
        Assert.Contains("lang=\"fr\"", html);
    }

    [DbFact]
    public async Task Menu_links_to_the_overview_and_old_address_redirects()
    {
        var home = await Html("/en");
        Assert.Contains("<li class=\"menu-all\"><a href=\"/en/cultures\">All cultures</a></li>", home);
        var r = await _client.GetAsync("/cultures");
        Assert.Equal(HttpStatusCode.Found, r.StatusCode);
        Assert.Equal("/en/cultures", r.Location());
        var sitemap = await Html("/sitemaps/pages-1.xml");
        Assert.Contains("/en/cultures</loc>", sitemap);
    }

    [DbFact]
    public async Task A_culture_home_is_a_dashboard_of_everything_for_that_culture()
    {
        var home = await Html("/1/en");
        foreach (var h in new[] { "Latest stories", "Upcoming and happening now", "Business directory", "Explore other cultures" })
            Assert.Contains($">{h}</h2>", home);
        Assert.Contains("class=\"culture-hero\"", home);
        Assert.DoesNotContain("haiti-hero.jpg", home);
        Assert.Contains("class=\"culture-figures\"", home);
        Assert.Contains("class=\"culture-lead\"", home);
        foreach (var link in new[] { "/1/en/news", "/1/en/events", "/1/en/artists", "/1/en/shows", "/1/en/businesses", "/en/cultures" })
            Assert.Contains($"href=\"{link}\"", home);
        // The culture menu now reaches every section of the culture.
        foreach (var item in new[] { "Articles", "Events", "Artists", "Shows", "Businesses" })
            Assert.Contains($">{item}</a>", home);
        // No business yet: an invitation to list one instead of an empty block.
        Assert.Contains("No businesses from Haiti are listed yet.", home);
        Assert.Contains("Découvrir d’autres cultures", await Html("/1/fr"));
    }

    [DbFact]
    public async Task Every_page_inside_a_culture_shows_the_culture_menu()
    {
        var home = await Html("/1/en");
        Assert.Contains("<div class=\"culture-bar\">", home);
        Assert.Contains("<nav class=\"culture-nav\" aria-label=\"Culture menu\">", home);
        Assert.Contains("<a href=\"/1/en\" aria-current=\"page\">Home</a>", home);
        Assert.Contains("<a href=\"/1/en/news\">Articles</a>", home);

        // On a culture's other pages the menu is there too, with Home not marked current.
        var news = await Html("/1/en/news");
        Assert.Contains("<a href=\"/1/en\">Home</a>", news);
        Assert.Contains("<a href=\"/1/en/news\" aria-current=\"page\">Articles</a>", news);
        // The culture's news page reads like /news: plain heading, no culture crumbs.
        Assert.Contains("<h1 class=\"page-title\">Articles</h1>", news);
        Assert.Contains("<title>Haiti · Articles | Kreyol Music</title>", news);

        var fr = await Html("/1/fr");
        Assert.Contains("<a href=\"/1/fr\" aria-current=\"page\">Accueil</a>", fr);

        // Pages outside a culture have no culture menu.
        Assert.DoesNotContain("culture-bar", await Html("/en/news"));
        Assert.DoesNotContain("culture-bar", await Html("/en"));
    }

    [DbFact]
    public async Task Home_has_a_story_slider_and_the_shortcut_cards()
    {
        var html = await Html("/en");
        Assert.Contains("class=\"hero-slider\"", html);
        Assert.Contains("aria-roledescription=\"slide\"", html);
        Assert.Contains("/js/slider.js", html);
        // The four cards: the merch store, the radio app, the marketplace, sign in or join.
        Assert.Contains("<a class=\"home-card card-store\" href=\"/en/store\">", html);
        Assert.Contains("https://apps.apple.com/ca/app/kreyol-music/id6754980291", html);
        Assert.Contains("https://play.google.com/store/apps/details?id=com.kreyolmusic.radio", html);
        Assert.Contains("<a class=\"home-card card-market\" href=\"/en/marketplace\">", html);
        Assert.Contains("<a class=\"home-card card-join\" href=\"/en/sign-in\">", html);
        Assert.Contains("Sign in or join free", html);
        // Official social accounts above the store card.
        Assert.Contains("href=\"https://www.youtube.com/@KreyolMusic\"", html);
        Assert.Contains("href=\"https://www.facebook.com/kreyolmusicofficial\"", html);
        Assert.Contains("href=\"https://www.instagram.com/kreyolmusic\"", html);
        Assert.True(html.IndexOf("card-social", StringComparison.Ordinal) < html.IndexOf("card-store", StringComparison.Ordinal));

        var fr = await Html("/fr");
        Assert.Contains("Visitez la boutique", fr);
    }
}

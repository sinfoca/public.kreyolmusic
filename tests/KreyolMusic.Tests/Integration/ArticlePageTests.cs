using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class ArticlePageTests : IAsyncLifetime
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

    [DbTheory]
    [InlineData("/en/news/1538", "/en/news/1538/makaya-the-sacred-power-of-leaves")]
    [InlineData("/en/news/1538/old-title", "/en/news/1538/makaya-the-sacred-power-of-leaves")]
    [InlineData("/fr/news/1538/makaya-the-sacred-power-of-leaves", "/fr/news/1538/makaya-le-pouvoir-sacre-des-feuilles")]
    [InlineData("/zh/news/1538/x", "/zh/news/1538/makaya-the-sacred-power-of-leaves")]
    [InlineData("/news/1538", "/en/news/1538/makaya-the-sacred-power-of-leaves")] // legacy link, one hop
    public async Task Any_slug_redirects_once_to_the_canonical_url(string from, string to)
    {
        var r = await _client.GetAsync(from);
        Assert.Equal(HttpStatusCode.MovedPermanently, r.StatusCode);
        Assert.Equal(to, r.Location());
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync(to)).StatusCode);
    }

    [DbFact]
    public async Task Canonical_page_has_full_social_preview()
    {
        var html = await (await _client.GetAsync("/fr/news/1538/makaya-le-pouvoir-sacre-des-feuilles")).Content.ReadAsStringAsync();
        Assert.Contains("<html lang=\"fr\">", html);
        Assert.Contains("<title>Makaya : Le pouvoir sacr", html);
        Assert.Contains("property=\"og:type\" content=\"article\"", html);
        Assert.Contains("property=\"og:url\" content=\"http://localhost:5162/fr/news/1538/makaya-le-pouvoir-sacre-des-feuilles\"", html);
        Assert.Contains("property=\"og:image\" content=\"https://fuspgzahuygrmwdrwrts.supabase.co/storage/v1/object/public/kreyolmusic/img/makaya.jpg\"", html);
        Assert.Contains("property=\"og:locale\" content=\"fr_FR\"", html);
        Assert.Contains("name=\"twitter:card\" content=\"summary_large_image\"", html);
        Assert.Contains("name=\"description\" content=\"Makaya c", html);
        Assert.Contains("\"@type\":\"NewsArticle\"", html);
        // hreflang only for the languages that exist
        Assert.Contains("hreflang=\"en\" href=\"http://localhost:5162/en/news/1538/makaya-the-sacred-power-of-leaves\"", html);
        Assert.Contains("hreflang=\"zh\" href=\"http://localhost:5162/zh/news/1538/makaya-the-sacred-power-of-leaves\"", html);
        Assert.Contains("hreflang=\"x-default\"", html);
        Assert.DoesNotContain("hreflang=\"es\" href=\"http://localhost:5162/es/news", html);
        // The author has a contributor profile, so the byline links to it.
        Assert.Contains("Par <a href=\"/fr/contributors/00000000-0000-0000-0000-000000000001/steeve-m2\" rel=\"author\">Steeve M2</a>", html);
        Assert.Contains("Culture créole", html);
        Assert.Contains("Musique et danse", html);
    }

    [DbFact]
    public async Task Missing_translation_shows_original_and_points_canonical_to_it()
    {
        var r = await _client.GetAsync("/es/news/1372/gordon-henderson-the-bandleader-who-helped-invent-cadence-lypso");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var html = await r.Content.ReadAsStringAsync();
        Assert.Contains("<html lang=\"es\">", html);
        Assert.Contains("class=\"notice\"", html);
        Assert.Contains("rel=\"canonical\" href=\"http://localhost:5162/en/news/1372/gordon-henderson-the-bandleader-who-helped-invent-cadence-lypso\"", html);
        Assert.Contains("<article class=\"article\" lang=\"en\">", html);
    }

    [DbFact]
    public async Task Article_html_is_sanitized()
    {
        var html = await (await _client.GetAsync("/en/news/1372/gordon-henderson-the-bandleader-who-helped-invent-cadence-lypso")).Content.ReadAsStringAsync();
        Assert.Contains("<h2>Career</h2>", html);
        Assert.DoesNotContain("alert(1)", html);
    }

    [DbFact]
    public async Task Short_description_html_is_formatted_and_sanitized()
    {
        await Fans.ExecAsync("update public.tnews_localized set nl_short_description = '<p>Leaves&nbsp;&amp;&nbsp;<em>renewal</em>.</p><script>alert(2)</script>' where news_id = 1538 and nl_lang = 'en'");
        var html = await (await _client.GetAsync("/en/news/1538/makaya-the-sacred-power-of-leaves")).Content.ReadAsStringAsync();
        Assert.Contains("<div class=\"lead\"><p>Leaves&nbsp;&amp; <em>renewal</em>.</p></div>", html);
        Assert.DoesNotContain("<script>alert(2)", html);
        Assert.Contains("name=\"description\" content=\"Leaves &amp; renewal", html); // no tags in previews
    }

    [DbFact]
    public async Task Short_description_without_text_is_left_out()
    {
        await Fans.ExecAsync("update public.tnews_localized set nl_short_description = '<p>&nbsp;</p>' where news_id = 1538 and nl_lang = 'en'");
        var html = await (await _client.GetAsync("/en/news/1538/makaya-the-sacred-power-of-leaves")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("class=\"lead\"", html);
    }
}

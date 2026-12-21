using System.Net;
using System.Xml.Linq;

namespace KreyolMusic.Tests.Integration;

public sealed class SitemapTests : IAsyncLifetime
{
    private const string Host = "http://localhost:5162";
    private static readonly XNamespace Sm = "http://www.sitemaps.org/schemas/sitemap/0.9";
    private static readonly XNamespace Xhtml = "http://www.w3.org/1999/xhtml";
    private static readonly XNamespace News = "http://www.google.com/schemas/sitemap-news/0.9";
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _client = _factory.Browser();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<XDocument> Xml(string url)
    {
        var r = await _client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("application/xml", r.Content.Headers.ContentType?.MediaType);
        return XDocument.Parse(await r.Content.ReadAsStringAsync());
    }

    private static List<string> Locs(XDocument doc) =>
        doc.Descendants(Sm + "loc").Select(x => x.Value).ToList();

    [DbFact]
    public async Task Robots_points_at_the_sitemap()
    {
        var robots = await _client.GetStringAsync("/robots.txt");
        Assert.Contains("Sitemap: https://kreyolmusic.com/sitemap.xml", robots.Replace(Host, "https://kreyolmusic.com"));
    }

    [DbFact]
    public async Task Index_lists_every_section_file()
    {
        var locs = Locs(await Xml("/sitemap.xml")).Select(l => l[Host.Length..]).ToList();
        Assert.Equal(["/sitemaps/pages-1.xml", "/sitemaps/articles-1.xml", "/sitemaps/events-1.xml",
            "/sitemaps/artists-1.xml", "/sitemaps/music-1.xml", "/news-sitemap.xml"], locs);
    }

    [DbFact]
    public async Task Every_listed_url_opens_without_a_redirect()
    {
        foreach (var file in new[] { "pages", "articles", "events", "artists", "music" })
        {
            var locs = Locs(await Xml($"/sitemaps/{file}-1.xml"));
            Assert.NotEmpty(locs);
            foreach (var loc in locs)
            {
                var r = await _client.GetAsync(loc[Host.Length..]);
                Assert.True(r.StatusCode == HttpStatusCode.OK, $"{loc} returned {(int)r.StatusCode}");
            }
        }
    }

    [DbFact]
    public async Task Articles_list_each_translation_with_its_alternates()
    {
        var doc = await Xml("/sitemaps/articles-1.xml");
        var locs = Locs(doc);
        Assert.Contains(Host + "/en/news/1538/makaya-the-sacred-power-of-leaves", locs);
        Assert.Contains(Host + "/fr/news/1538/makaya-le-pouvoir-sacre-des-feuilles", locs);
        Assert.Contains(Host + "/zh/news/1538/makaya-the-sacred-power-of-leaves", locs);
        Assert.DoesNotContain(locs, l => l.Contains("/1600/"));       // draft
        Assert.DoesNotContain(Host + "/fr/news/1372/gordon-henderson-the-bandleader-who-helped-invent-cadence-lypso", locs);

        var fr = doc.Descendants(Sm + "url").Single(u => u.Element(Sm + "loc")!.Value.Contains("/fr/news/1538/"));
        var links = fr.Elements(Xhtml + "link").ToDictionary(l => (string)l.Attribute("hreflang")!, l => (string)l.Attribute("href")!);
        Assert.Equal(Host + "/en/news/1538/makaya-the-sacred-power-of-leaves", links["en"]);
        Assert.Equal(links["en"], links["x-default"]);
        Assert.Equal(4, links.Count); // en, fr, zh, x-default
        Assert.Equal("2026-12-20", fr.Element(Sm + "lastmod")!.Value);
    }

    [DbFact]
    public async Task Events_artists_and_list_pages()
    {
        var events = Locs(await Xml("/sitemaps/events-1.xml"));
        Assert.Contains(events, l => l.StartsWith(Host + "/en/events/70/"));
        Assert.DoesNotContain(events, l => l.Contains("/events/3/") || l.Contains("/events/6/"));

        var artists = Locs(await Xml("/sitemaps/artists-1.xml"));
        Assert.Contains(Host + "/fr/artists/5/dug-g", artists);
        Assert.Equal(3 * 7, artists.Count); // three public artists in seven languages

        var pages = Locs(await Xml("/sitemaps/pages-1.xml"));
        Assert.Contains(Host + "/ht", pages);
        Assert.Contains(Host + "/1/en/news/category/3/subcategory/4", pages);
        Assert.Contains(Host + "/fr/artists/type/5", pages);
        Assert.Contains(Host + "/5/en/artists", pages);
        Assert.DoesNotContain(Host + "/en/news/category/3/subcategory/46", pages); // empty
        Assert.DoesNotContain(Host + "/en/artists/type/6", pages);                 // nobody
        Assert.DoesNotContain(Host + "/16/en/news", pages);                         // culture without stories
    }

    [DbFact]
    public async Task Unknown_parts_are_404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/sitemaps/articles-2.xml")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/sitemaps/secrets-1.xml")).StatusCode);
    }

    [DbFact]
    public async Task News_sitemap_has_the_last_two_days()
    {
        // The tests' clock is 2026-12-21 12:00 UTC: 1538 (Dec 20) is in, 1372 (Dec 18) is not.
        var doc = await Xml("/news-sitemap.xml");
        var urls = doc.Descendants(Sm + "url").ToList();
        Assert.Equal(3, urls.Count); // en, fr, zh
        Assert.DoesNotContain(urls, u => u.Element(Sm + "loc")!.Value.Contains("/1372/"));
        var zh = urls.Single(u => u.Element(Sm + "loc")!.Value.Contains("/zh/"));
        Assert.Equal("zh-cn", zh.Descendants(News + "language").Single().Value);
        Assert.Equal("Makaya：树叶的神圣力量", zh.Descendants(News + "title").Single().Value);
        Assert.Equal("2026-12-20T19:09:48Z", zh.Descendants(News + "publication_date").Single().Value);
    }
}

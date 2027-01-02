using System.Globalization;
using System.Text;
using System.Xml;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using Microsoft.Extensions.Caching.Memory;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Builds /sitemap.xml (an index), the section sitemaps it lists, and the Google News sitemap.
/// Every URL comes from <see cref="SiteUrls"/>, and each lists its other languages with xhtml:link
/// so search engines connect the translations. Results are cached for an hour.</summary>
public sealed class Sitemaps(
    ISitemapSource source,
    IContentRepository content,
    IArtistRepository artists,
    IMusicRepository music,
    IShowRepository shows,
    IContributorRepository contributors,
    KreyolMusic.Core.Fans.IContestStore contests,
    SiteRegistry sites,
    StorageOptions storage,
    IMemoryCache cache,
    TimeProvider time)
{
    /// <summary>Google allows 50,000 URLs per file; staying well under keeps files small.</summary>
    public const int UrlsPerFile = 10_000;

    /// <summary>Google News only reads articles from the last two days, at most 1,000.</summary>
    public static readonly TimeSpan NewsWindow = TimeSpan.FromDays(2);
    public const int NewsMax = 1000;

    public static readonly string[] Sections = ["pages", "articles", "events", "artists", "music"];

    private static readonly TimeSpan CacheFor = TimeSpan.FromHours(1);

    private sealed record Entry(string Path, IReadOnlyDictionary<string, string> Alternates, string? XDefault,
        DateTimeOffset? LastModified);

    public async Task<string> IndexAsync(CancellationToken ct)
    {
        var files = new List<string>();
        foreach (var section in Sections)
        {
            var count = (await EntriesAsync(section, ct)).Count;
            var parts = Math.Max(1, (count + UrlsPerFile - 1) / UrlsPerFile);
            for (var i = 1; i <= parts; i++) files.Add($"/sitemaps/{section}-{i}.xml");
        }
        files.Add("/news-sitemap.xml");

        return Write(w =>
        {
            w.WriteStartElement("sitemapindex", "http://www.sitemaps.org/schemas/sitemap/0.9");
            foreach (var f in files)
            {
                w.WriteStartElement("sitemap");
                w.WriteElementString("loc", Abs(f));
                w.WriteEndElement();
            }
            w.WriteEndElement();
        });
    }

    /// <summary>One part of a section, or null when it doesn't exist.</summary>
    public async Task<string?> SectionAsync(string section, int part, CancellationToken ct)
    {
        if (!Sections.Contains(section) || part < 1) return null;
        var all = await EntriesAsync(section, ct);
        var slice = all.Skip((part - 1) * UrlsPerFile).Take(UrlsPerFile).ToList();
        if (slice.Count == 0 && part > 1) return null;

        return Write(w =>
        {
            w.WriteStartElement("urlset", "http://www.sitemaps.org/schemas/sitemap/0.9");
            w.WriteAttributeString("xmlns", "xhtml", null, "http://www.w3.org/1999/xhtml");
            foreach (var e in slice)
            {
                w.WriteStartElement("url");
                w.WriteElementString("loc", Abs(e.Path));
                if (e.LastModified is { } at)
                    w.WriteElementString("lastmod", at.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                if (e.Alternates.Count > 1)
                {
                    foreach (var (lang, path) in e.Alternates) Link(w, lang, path);
                    if (e.XDefault is not null) Link(w, "x-default", e.XDefault);
                }
                w.WriteEndElement();
            }
            w.WriteEndElement();
        });
    }

    public async Task<string> NewsAsync(CancellationToken ct)
    {
        var articles = await CachedAsync("sitemap:articles-source", () => source.GetArticlesAsync(ct));
        var since = time.GetUtcNow() - NewsWindow;
        var recent = articles.Where(a => a.PublishedAt >= since)
            .SelectMany(a => a.SlugsByLang.Select(kv => (Item: a, Lang: kv.Key, Slug: kv.Value)))
            .Take(NewsMax)
            .ToList();

        return Write(w =>
        {
            w.WriteStartElement("urlset", "http://www.sitemaps.org/schemas/sitemap/0.9");
            w.WriteAttributeString("xmlns", "news", null, "http://www.google.com/schemas/sitemap-news/0.9");
            foreach (var (item, lang, slug) in recent)
            {
                w.WriteStartElement("url");
                w.WriteElementString("loc", Abs(SiteUrls.Article(lang, item.Id, slug)));
                w.WriteStartElement("news", "news", null);
                w.WriteStartElement("news", "publication", null);
                w.WriteElementString("news", "name", null, "Kreyol Music");
                w.WriteElementString("news", "language", null, NewsLanguage(lang));
                w.WriteEndElement();
                w.WriteElementString("news", "publication_date", null,
                    item.PublishedAt!.Value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
                w.WriteElementString("news", "title", null, item.TitlesByLang[lang]);
                w.WriteEndElement();
                w.WriteEndElement();
            }
            w.WriteEndElement();
        });
    }

    /// <summary>Google News wants zh-cn for Simplified Chinese; the others are plain ISO 639 codes.</summary>
    public static string NewsLanguage(string lang) => lang == "zh" ? "zh-cn" : lang;

    private Task<IReadOnlyList<Entry>> EntriesAsync(string section, CancellationToken ct) =>
        CachedAsync("sitemap:" + section, () => section switch
        {
            "pages" => PagesAsync(ct),
            "articles" => TranslatedAsync(source.GetArticlesAsync(ct), SiteUrls.Article),
            "events" => TranslatedAsync(source.GetEventsAsync(ct), SiteUrls.Event),
            "artists" => TranslatedAsync(source.GetArtistsAsync(ct), (l, id, slug) => SiteUrls.Artist(l, (int)id, slug)),
            "music" => MusicAsync(ct),
            _ => Task.FromResult<IReadOnlyList<Entry>>([]),
        });

    /// <summary>One entry per language the item is published in; each lists the others.
    /// x-default is the original language, as on the page itself.</summary>
    private static async Task<IReadOnlyList<Entry>> TranslatedAsync(Task<IReadOnlyList<SitemapItem>> items,
        Func<string, long, string, string> url)
    {
        var list = new List<Entry>();
        foreach (var item in await items)
        {
            var alternates = Languages.All.Where(item.SlugsByLang.ContainsKey)
                .ToDictionary(l => l, l => url(l, item.Id, item.SlugsByLang[l]));
            var xDefault = alternates.GetValueOrDefault(item.OriginalLang);
            foreach (var path in alternates.Values) list.Add(new Entry(path, alternates, xDefault, item.PublishedAt));
        }
        return list;
    }

    /// <summary>Labels with releases, and every public release, in every language.</summary>
    private async Task<IReadOnlyList<Entry>> MusicAsync(CancellationToken ct)
    {
        var pages = new List<(Func<string, string> Url, DateTimeOffset? At)>();
        foreach (var l in (await music.GetLabelsAsync(ct)).Where(l => l.ReleaseCount > 0))
            pages.Add((lang => SiteUrls.Label(lang, l.LabelId, l.Slug), null));
        foreach (var r in await music.GetReleasesAsync(limit: 100_000, ct: ct))
            pages.Add((lang => SiteUrls.Release(lang, r.ReleaseId, r.Slug),
                r.ReleaseDate is { } d ? new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : null));
        return Everywhere(pages);
    }

    private static List<Entry> Everywhere(IEnumerable<(Func<string, string> Url, DateTimeOffset? At)> pages)
    {
        var list = new List<Entry>();
        foreach (var (url, at) in pages)
        {
            var alternates = Languages.All.ToDictionary(l => l, url);
            foreach (var path in alternates.Values)
                list.Add(new Entry(path, alternates, alternates[Languages.Default], at));
        }
        return list;
    }

    /// <summary>Home, section lists, culture pages, and every category, subcategory and artist type that
    /// has content, in every language.</summary>
    private async Task<IReadOnlyList<Entry>> PagesAsync(CancellationToken ct)
    {
        var pages = new List<Func<string, string>>
        {
            SiteUrls.Home, l => SiteUrls.NewsList(l), SiteUrls.Music, SiteUrls.Playlists, l => SiteUrls.Events(l), l => SiteUrls.Artists(l),
            SiteUrls.Community, SiteUrls.Radio, SiteUrls.About, l => SiteUrls.Shows(l), l => SiteUrls.Contributors(l), SiteUrls.Cultures, SiteUrls.Contests, SiteUrls.Quiz,
            SiteUrls.TermsOfUse, SiteUrls.UserAgreements, SiteUrls.PrivacyPolicy, SiteUrls.CommunityGuidelines,
        };
        foreach (var c in await contests.ListAsync(time.GetUtcNow(), ct))
            pages.Add(l => SiteUrls.Contest(l, c.ContestId, c.Slug(l)));
        // Contributor profiles with published articles (empty profiles are thin pages).
        foreach (var c in (await contributors.GetContributorsAsync(ct)).Where(c => c.ArticleCount > 0))
            pages.Add(l => SiteUrls.Contributor(l, c.ProfileId, c.Slug));
        var allShows = await shows.GetShowsAsync(SiteUrls.GlobalSiteId, ct);
        foreach (var show in allShows)
            pages.Add(l => SiteUrls.Show(l, show.ShowId, show.Slug));
        foreach (var showSite in allShows.Select(x => x.SiteId).Where(x => x != SiteUrls.GlobalSiteId).Distinct())
            pages.Add(l => SiteUrls.Shows(l, showSite));
        var siteIds = new List<int> { SiteUrls.GlobalSiteId };
        foreach (var s in await sites.AllAsync(ct))
        {
            siteIds.Add(s.SiteId);
            var id = s.SiteId;
            pages.Add(l => SiteUrls.CultureHome(id, l));
            pages.Add(l => SiteUrls.Events(l, id));
        }
        foreach (var siteId in siteIds)
        {
            var categories = await content.GetCategoriesAsync(siteId, Languages.Default, ct);
            if (siteId != SiteUrls.GlobalSiteId && categories.Any(c => c.ArticleCount > 0))
                pages.Add(l => SiteUrls.NewsList(l, siteId));
            foreach (var c in categories.Where(c => c.ArticleCount > 0))
            {
                pages.Add(l => SiteUrls.NewsList(l, siteId, c.Id));
                foreach (var sub in c.Subcategories.Where(x => x.ArticleCount > 0))
                    pages.Add(l => SiteUrls.NewsList(l, siteId, c.Id, sub.Id));
            }
            var roles = await artists.GetRolesAsync(siteId, Languages.Default, ct);
            var hasArtists = (await artists.GetArtistsPageAsync(new ArtistListQuery(siteId, Languages.Default, PageSize: 1), ct)).Total > 0;
            if (siteId != SiteUrls.GlobalSiteId && hasArtists) pages.Add(l => SiteUrls.Artists(l, siteId));
            foreach (var role in roles.Where(r => r.ArtistCount > 0))
                pages.Add(l => SiteUrls.Artists(l, siteId, role.RoleId));
        }

        return Everywhere(pages.Select(p => (p, (DateTimeOffset?)null)));
    }

    private async Task<T> CachedAsync<T>(string key, Func<Task<T>> load) =>
        (await cache.GetOrCreateAsync(key, e =>
        {
            e.AbsoluteExpirationRelativeToNow = CacheFor;
            return load();
        }))!;

    private string Abs(string path) => SiteUrls.Absolute(storage.SiteBaseUrl, path);

    private void Link(XmlWriter w, string lang, string path)
    {
        w.WriteStartElement("xhtml", "link", "http://www.w3.org/1999/xhtml");
        w.WriteAttributeString("rel", "alternate");
        w.WriteAttributeString("hreflang", lang);
        w.WriteAttributeString("href", Abs(path));
        w.WriteEndElement();
    }

    private static string Write(Action<XmlWriter> body)
    {
        var sb = new StringBuilder();
        using (var w = XmlWriter.Create(sb, new XmlWriterSettings { Indent = false, OmitXmlDeclaration = true }))
        {
            body(w);
        }
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + sb;
    }
}

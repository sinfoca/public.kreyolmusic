using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using Microsoft.Extensions.Caching.Memory;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>One card under an article or event. TitleLang is the language of the title when it isn't the page's.</summary>
public sealed record MorePick(string Url, string? ImageUrl, string Label, string Title, string? TitleLang, string? By);

/// <summary>What to open after an article or an event. Every list is kept for ten minutes, so a page adds no query of its own.</summary>
public sealed class MoreLikeThis(IContentRepository content, IEventRepository events, NewsCategories taxonomy, SongCatalog songs,
    SiteRegistry sites, StorageOptions storage, IMemoryCache cache)
{
    /// <summary>The "Music &amp; Dance" subcategory of tarticlesubcategory.</summary>
    public const int MusicSubcategoryId = 4;
    private const int Count = 6;

    /// <summary>Articles on the same subject from the same culture, one about its music, and a song.</summary>
    public async Task<IReadOnlyList<MorePick>> ForArticleAsync(Article article, string lang, CancellationToken ct = default)
    {
        var names = await NamesAsync(ct);
        var subject = article.SubcategoryId ?? 0;
        var music = subject == MusicSubcategoryId ? [] : Neighbours(await ArticlesAsync(article.SiteId, MusicSubcategoryId, lang, ct), article.NewsId, 1);
        var picked = new List<(ArticleSummary Article, int Subject)>();
        if (subject != 0) await FillAsync(article.SiteId, subject);
        if (article.SiteId != SiteUrls.GlobalSiteId) await FillAsync(article.SiteId, 0);
        if (subject != 0) await FillAsync(SiteUrls.GlobalSiteId, subject);
        await FillAsync(SiteUrls.GlobalSiteId, 0);

        var titles = (await taxonomy.ForAsync(SiteUrls.GlobalSiteId, lang, ct)).SelectMany(c => c.Subcategories).ToDictionary(s => s.Id, s => s.Title);
        var read = UiText.Get(lang, "next.article");
        var picks = picked.Select(p => Card(p.Article, lang, titles.GetValueOrDefault(p.Subject, read), names)).ToList();
        picks.AddRange(music.Select(a => Card(a, lang, titles.GetValueOrDefault(MusicSubcategoryId, read), names)));
        if (await SongAsync(article.SiteId, article.NewsId, lang, ct) is { } song) picks.Add(song);
        return picks;

        async Task FillAsync(int siteId, int subcategoryId)
        {
            var missing = Count - 1 - music.Count - picked.Count;
            if (missing <= 0) return;
            var seen = picked.Select(p => p.Article).Concat(music).Select(a => a.NewsId).ToHashSet();
            picked.AddRange(Neighbours((await ArticlesAsync(siteId, subcategoryId, lang, ct)).Where(a => !seen.Contains(a.NewsId)).ToList(),
                article.NewsId, missing).Select(a => (a, subcategoryId)));
        }
    }

    /// <summary>The next events, those of the same culture first, then articles from that culture, and the radio.</summary>
    public async Task<IReadOnlyList<MorePick>> ForEventAsync(Event ev, string lang, DateOnly today, CancellationToken ct = default)
    {
        var names = await NamesAsync(ct);
        var all = (await cache.GetOrCreateAsync(("more-events", lang), async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
            return await events.GetEventsAsync(SiteUrls.GlobalSiteId, lang, ct: ct);
        }))!;
        var picks = EventCalendar.Group(all, today).Upcoming.Where(e => e.EventId != ev.EventId)
            .OrderByDescending(e => e.SiteId == ev.SiteId).ThenBy(e => e.StartsOn).Take(3)
            .Select(e => new MorePick(SiteUrls.Event(lang, e.EventId, e.Slug), MediaUrls.Resolve(storage, e.ImagePath),
                EventDates.Format(e.StartsOn, e.EndsOn, lang), e.Title, e.Lang, names.GetValueOrDefault(e.SiteId)))
            .ToList();
        // Another article for every event, so that not all of them lead to the newest ones.
        var articles = Neighbours(await ArticlesAsync(ev.SiteId, 0, lang, ct), ev.EventId, Count - 1 - picks.Count);
        picks.AddRange(articles.Select(a => Card(a, lang, UiText.Get(lang, "next.article"), names)));
        picks.Add(new MorePick(SiteUrls.Radio(lang), null, UiText.Get(lang, "radio.live"), UiText.Get(lang, "radio.title"), null, null));
        return picks;
    }

    /// <summary>The items after this one, going round to the start at the end. So every article is linked from some others,
    /// not only the newest ones. An item that isn't in the list starts at a place of its own.</summary>
    internal static IReadOnlyList<ArticleSummary> Neighbours(IReadOnlyList<ArticleSummary> list, long id, int count)
    {
        if (list.Count == 0 || count <= 0) return [];
        var at = -1;
        for (var i = 0; i < list.Count && at < 0; i++) if (list[i].NewsId == id) at = i;
        var start = at >= 0 ? at + 1 : (int)(id % list.Count);
        return Enumerable.Range(start, list.Count).Select(i => list[i % list.Count]).Where(a => a.NewsId != id).Take(count).ToList();
    }

    private async Task<IReadOnlyList<ArticleSummary>> ArticlesAsync(int siteId, int subcategoryId, string lang, CancellationToken ct) =>
        (await cache.GetOrCreateAsync(("more-articles", siteId, subcategoryId, lang), async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
            return (await content.GetNewsPageAsync(new NewsListQuery(siteId, lang, SubcategoryId: subcategoryId == 0 ? null : subcategoryId,
                PageSize: 100), ct)).Items;
        }))!;

    /// <summary>A song by an artist of the culture, else by anyone.</summary>
    private async Task<MorePick?> SongAsync(int siteId, long seed, string lang, CancellationToken ct)
    {
        var artists = (await songs.GetAsync(ct)).Artists;
        var own = artists.Where(a => a.Artist.SiteId == siteId).ToList();
        if (own.Count > 0) artists = own;
        if (artists.Count == 0) return null;
        var artist = artists[(int)(seed % artists.Count)];
        var song = artist.Songs[(int)(seed / artists.Count % artist.Songs.Count)];
        return new MorePick(SiteUrls.Release(lang, song.Release.ReleaseId, song.Release.Slug, song.Number),
            MediaUrls.Resolve(storage, song.Release.CoverPath), UiText.Get(lang, "next.song"), song.Title, "", song.Artists ?? artist.Artist.Name);
    }

    private MorePick Card(ArticleSummary a, string lang, string label, IReadOnlyDictionary<int, string> names) =>
        new(SiteUrls.Article(lang, a.NewsId, a.Slug), MediaUrls.Resolve(storage, a.HeroImagePath), label, a.Title, a.Lang,
            names.GetValueOrDefault(a.SiteId));

    private async Task<Dictionary<int, string>> NamesAsync(CancellationToken ct) =>
        (await sites.AllAsync(ct)).ToDictionary(s => s.SiteId, s => s.Name);
}

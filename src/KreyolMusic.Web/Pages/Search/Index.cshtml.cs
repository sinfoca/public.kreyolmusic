using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Search;

/// <summary>Site search, /{lang}/search?q=…: artists, music, events and stories in one page, each with a
/// link to its full list when there are more. Never indexed.</summary>
public sealed class IndexModel(
    IContentRepository content,
    IArtistRepository artists,
    IMusicRepository music,
    IEventRepository events,
    SiteRegistry sites,
    StoryCatalog stories,
    SongCatalog songs,
    NewsCategories taxonomy,
    TimeProvider time) : SitePageModel
{
    public const int MinLength = 2;
    public const int ArtistLimit = 8;
    public const int ReleaseLimit = 8;
    public const int EventLimit = 6;
    public const int NewsLimit = 9;

    public string? Query { get; private set; }
    public bool TooShort { get; private set; }
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public ArtistPage? Artists { get; private set; }
    public IReadOnlyList<ReleaseSummary> Releases { get; private set; } = [];
    public IReadOnlyList<EventSummary> Events { get; private set; } = [];
    public NewsPage? News { get; private set; }
    /// <summary>Nothing is written as the visitor typed it; these are the closest.</summary>
    public bool Guessed { get; private set; }
    /// <summary>Before a search: what there is to open without typing.</summary>
    public IReadOnlyList<StoryTopic> Topics { get; private set; } = [];
    public List<(EventSummary Event, DateOnly? Anniversary)> Coming { get; private set; } = [];

    public bool HasResults =>
        Artists?.Items.Count > 0 || Releases.Count > 0 || Events.Count > 0 || News?.Items.Count > 0;

    public string MoreArtistsUrl => SiteUrls.Artists(Lang) + "?q=" + Uri.EscapeDataString(Query ?? "");
    public string MoreNewsUrl => SiteUrls.NewsList(Lang) + "?q=" + Uri.EscapeDataString(Query ?? "");

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Query = Clean(Request.Query["q"].ToString());
        // Without a language the choice comes from the cookie or browser, so it can't be permanent.
        if (!Languages.IsSupported(RouteLang)) return Redirect(SiteUrls.Search(Lang, Query));
        // One address per search: extra spaces or an over-long q redirect to the tidy form.
        var raw = Request.Query["q"].ToString();
        if (Request.Query.ContainsKey("q") && raw != (Query ?? ""))
            return RedirectPermanent(SiteUrls.Search(Lang, Query));

        Meta = new PageMeta
        {
            Title = (Query is null ? T("search.title") : T("search.resultsFor", Query)) + " | Kreyol Music",
            Description = T("search.lead"),
            CanonicalPath = SiteUrls.Search(Lang),
            NoIndex = true,
        };

        if (Query is null)
        {
            Sites = await sites.AllAsync(ct);
            Topics = StoryTopic.From(await taxonomy.ForAsync(SiteUrls.GlobalSiteId, Lang, ct));
            Coming = await stories.ComingAsync(Lang, SiteUrls.GlobalSiteId, 3, ct);
            return Page();
        }
        if (Query.Length < MinLength)
        {
            TooShort = true;
            return Page();
        }

        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var sitesTask = sites.AllAsync(ct);
        var artistsTask = artists.GetArtistsPageAsync(
            new ArtistListQuery(SiteUrls.GlobalSiteId, Lang, PageSize: ArtistLimit, Search: Query), ct);
        var releasesTask = music.SearchReleasesAsync(Query, ReleaseLimit, ct);
        var eventsTask = events.SearchEventsAsync(Lang, Query, today, EventLimit, ct);
        var newsTask = content.GetNewsPageAsync(
            new NewsListQuery(SiteUrls.GlobalSiteId, Lang, PageSize: NewsLimit, Search: Query), ct);
        await Task.WhenAll(sitesTask, artistsTask, releasesTask, eventsTask, newsTask);

        Sites = sitesTask.Result;
        Artists = artistsTask.Result;
        Releases = releasesTask.Result;
        Events = eventsTask.Result;
        News = newsTask.Result;
        if (Events.Count == 0 || News.Items.Count == 0) await LookCloserAsync(ct);
        return Page();
    }

    /// <summary>The database looks for exactly these letters. Without accents, or with words from both the title and the culture,
    /// stories and events can still be found; and when there is nothing at all, so can another spelling.</summary>
    private async Task LookCloserAsync(CancellationToken ct)
    {
        var close = (await stories.GetAsync(Lang, ct)).Search(Query!, []);
        var nothing = !HasResults;
        if (nothing || !close.Guessed)
        {
            if (Events.Count == 0) Events = close.Events.Take(EventLimit).ToList();
            if (News!.Items.Count == 0) News = new NewsPage(close.Articles.Take(NewsLimit).ToList(), close.Articles.Count, 1, NewsLimit);
        }
        if (!nothing) return;
        var music = (await songs.GetAsync(ct)).Search(Query!, 0, songs: 0, ArtistLimit, ReleaseLimit);
        if (!music.Guessed && close.Guessed) (Events, News) = ([], null);
        if (!music.Guessed || close.Guessed)
        {
            Artists = new ArtistPage(music.Artists.Select(a => a.Artist).ToList(), music.Artists.Count, 1, ArtistLimit);
            Releases = music.Albums;
        }
        Guessed = close.Guessed && music.Guessed;
    }

    /// <summary>Trimmed, inner whitespace collapsed, at most the list pages' search length; null when empty.</summary>
    public static string? Clean(string? q)
    {
        var text = string.Join(' ', (q ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length == 0) return null;
        return text.Length > NewsListQuery.MaxSearchLength ? text[..NewsListQuery.MaxSearchLength].TrimEnd() : text;
    }
}

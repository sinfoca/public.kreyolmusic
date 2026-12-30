using KreyolMusic.Core.Content;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Playlists;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Core.Translation;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Web.Pages;

/// <summary>Global site (site_id 0) home: /{lang}. The featured stories and quick links, then a dashboard of
/// everything on Kreyol Music: figures, latest stories, the cultures, what's coming up, new music, fans' playlists,
/// artists, shows, businesses and the community, and ways to take part. A block with nothing in it is left out.</summary>
public sealed class HomeModel(IContentRepository content, ICultureRepository cultures, IEventRepository events,
    IMusicRepository music, IArtistRepository artists, IShowRepository shows, IStoreRepository stores, ISocialStore social,
    SiteRegistry sites, TimeProvider time, ITranslationStore translations,
    IPlaylistStore playlists, KreyolMusic.Core.Credits.ICreditStore credits) : SitePageModel
{
    /// <summary>Stories in the hero slider; the rest go in the list below.</summary>
    public const int SlideCount = 4;
    public const int EventCount = 5;
    public const int ReleaseCount = 8;
    public const int PlaylistCount = 4;
    public const int ArtistCount = 12;
    public const int ShowCount = 4;
    public const int BusinessCount = 4;
    public const int ThreadCount = 5;

    public IReadOnlyList<ArticleSummary> Latest { get; private set; } = [];
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public IReadOnlyList<CultureProfile> Cultures { get; private set; } = [];
    public IReadOnlyList<EventSummary> Upcoming { get; private set; } = [];
    public int UpcomingTotal { get; private set; }
    public IReadOnlyList<(EventSummary Event, DateOnly Anniversary)> Anniversaries { get; private set; } = [];
    public IReadOnlyList<ReleaseSummary> Releases { get; private set; } = [];
    public bool ReleasesFeatured { get; private set; }
    /// <summary>Fans' playlists a moderator approved, last changed first.</summary>
    public IReadOnlyList<Playlist> Playlists { get; private set; } = [];
    public ArtistPage? ArtistPage { get; private set; }
    public IReadOnlyList<ShowSummary> Shows { get; private set; } = [];
    public int ShowTotal { get; private set; }
    public StorePage? Businesses { get; private set; }
    /// <summary>Businesses that paid for the homepage banner.</summary>
    public IReadOnlyList<Store> Banners { get; private set; } = [];
    public IReadOnlyList<CommunityThread> Threads { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        Latest = await content.GetLatestArticlesAsync(SiteUrls.GlobalSiteId, Lang, 12, ct);
        Sites = await sites.AllAsync(ct);
        Cultures = await cultures.GetCulturesAsync(Lang, today, ct);

        var groups = EventCalendar.Group(await events.GetEventsAsync(SiteUrls.GlobalSiteId, Lang, ct: ct), today);
        UpcomingTotal = groups.Upcoming.Count;
        Upcoming = groups.Upcoming.Take(EventCount).ToList();
        Anniversaries = groups.Anniversaries.Take(EventCount).ToList();

        var featured = await music.GetReleasesAsync(featuredOn: today, limit: ReleaseCount, ct: ct);
        ReleasesFeatured = featured.Count > 0;
        Releases = ReleasesFeatured ? featured : await music.GetReleasesAsync(limit: ReleaseCount, ct: ct);

        Playlists = await playlists.ListedAsync(PlaylistCount, ct);
        ArtistPage = await artists.GetArtistsPageAsync(new ArtistListQuery(SiteUrls.GlobalSiteId, Lang, PageSize: ArtistCount), ct);
        var allShows = await shows.GetShowsAsync(SiteUrls.GlobalSiteId, ct);
        ShowTotal = allShows.Count;
        Shows = allShows.Take(ShowCount).ToList();
        Businesses = await stores.SearchAsync(new BusinessQuery(Limit: BusinessCount), now, ct);
        var banners = new List<Store>();
        foreach (var id in await credits.PromotedAsync(KreyolMusic.Core.Credits.CreditService.Home, now, ct))
            if (await stores.GetAsync(id, now, ct) is { IsListed: true } s) banners.Add(s);
        Banners = banners;
        Threads = await translations.InLanguageAsync(
            (await social.ListThreadsAsync(null, null, null, ThreadCount, 0, ct)).Where(t => t.IsActive).ToList(), Lang, ct);

        var meta = new PageMeta
        {
            Title = T("home.title"),
            Description = T("home.description"),
            CanonicalPath = SiteUrls.Home(Lang),
            JsonLd = JsonLd.Organization(),
        };
        AddLanguageAlternates(meta, SiteUrls.Home);
        Meta = meta;
    }
}

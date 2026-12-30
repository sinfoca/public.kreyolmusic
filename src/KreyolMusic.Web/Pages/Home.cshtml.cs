using KreyolMusic.Core.Content;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Playlists;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Core.Translation;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Web.Pages;

/// <summary>Global site (site_id 0) home: /{lang}. A hero of what today brings (<see cref="HeroMix"/>) and quick links, then a dashboard of
/// everything on Kreyol Music: figures, latest stories, the cultures, what's coming up, new music, fans' playlists,
/// artists, shows, businesses and the community, and ways to take part. A block with nothing in it is left out.</summary>
public sealed class HomeModel(IContentRepository content, ICultureRepository cultures, IEventRepository events,
    IMusicRepository music, IArtistRepository artists, IShowRepository shows, IStoreRepository stores, ISocialStore social,
    SiteRegistry sites, TimeProvider time, ITranslationStore translations,
    IPlaylistStore playlists, IHeroRepository hero, IContestStore contests) : SitePageModel
{
    /// <summary>Recent stories in the list below the hero.</summary>
    public const int StoryCount = 9;
    public const int EventCount = 5;
    public const int ReleaseCount = 8;
    public const int PlaylistCount = 4;
    public const int ArtistCount = 12;
    public const int ShowCount = 4;
    public const int BusinessCount = 4;
    public const int ThreadCount = 5;

    public IReadOnlyList<HeroSlide> Slides { get; private set; } = [];
    public DateOnly Today { get; private set; }
    /// <summary>Recent stories that the hero doesn't show.</summary>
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
    public IReadOnlyList<CommunityThread> Threads { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        // The day changes at midnight in Montréal, as for contests, not in the evening as in UTC.
        var today = Today = DateOnly.FromDateTime(ContestText.Local(now));
        // More than the page shows, so that quiet days can pick stories from different cultures.
        var recent = await content.GetLatestArticlesAsync(SiteUrls.GlobalSiteId, Lang, 60, ct);
        Sites = await sites.AllAsync(ct);
        Cultures = await cultures.GetCulturesAsync(Lang, today, ct);

        var groups = EventCalendar.Group(await events.GetEventsAsync(SiteUrls.GlobalSiteId, Lang, ct: ct), today);
        UpcomingTotal = groups.Upcoming.Count;
        Upcoming = groups.Upcoming.Take(EventCount).ToList();
        Anniversaries = groups.Anniversaries.Take(EventCount).ToList();

        var featured = await music.GetReleasesAsync(featuredOn: today, limit: ReleaseCount, ct: ct);
        ReleasesFeatured = featured.Count > 0;
        Releases = ReleasesFeatured ? featured : await music.GetReleasesAsync(limit: ReleaseCount, ct: ct);

        var days = await hero.GetTodayAsync(Lang, today, ct);
        var contest = (await contests.ListAsync(now, ct)).Where(c => c.Phase(now) == ContestPhase.Open).MinBy(c => c.ClosesAt);
        Slides = HeroMix.Compose(today, (int)(now.ToUnixTimeSeconds() / 3600), days.Events, days.Articles, groups.Upcoming,
            Releases, contest, recent);
        var inHero = Slides.Where(s => s.Article is not null).Select(s => s.Article!.NewsId).ToHashSet();
        Latest = recent.Where(a => !inHero.Contains(a.NewsId)).Take(StoryCount).ToList();

        Playlists = await playlists.ListedAsync(PlaylistCount, ct);
        ArtistPage = await artists.GetArtistsPageAsync(new ArtistListQuery(SiteUrls.GlobalSiteId, Lang, PageSize: ArtistCount), ct);
        var allShows = await shows.GetShowsAsync(SiteUrls.GlobalSiteId, ct);
        ShowTotal = allShows.Count;
        Shows = allShows.Take(ShowCount).ToList();
        Businesses = await stores.SearchAsync(new BusinessQuery(Limit: BusinessCount), now, ct);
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

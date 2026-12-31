using KreyolMusic.Core.Alerts;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Follow;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Playlists;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Core.Translation;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Web.Pages;

/// <summary>Global site (site_id 0) home: /{lang}. A hero of what today brings (<see cref="HeroMix"/>) with today's song,
/// the quiz and the question of the week, then: for you, this week, listen, services and explore. Most of it changes every day.</summary>
public sealed class HomeModel(IEventRepository events, IMusicRepository music,
    IStoreRepository stores, ISocialStore social, SiteRegistry sites, TimeProvider time, ITranslationStore translations,
    IPlaylistStore playlists, IHeroRepository hero, IContestStore contests, IFollowRepository follows, IAlertStore alerts,
    IEventGoingStore going, SongCatalog catalog, HomeStories homeStories, QuizDay quizDay,
    KreyolMusic.Core.Credits.ICreditStore credits, ITrustStore trust) : SitePageModel
{
    public const int StoryCount = 8;
    public const int EventCount = 4;
    public const int ReleaseCount = 6;
    public const int PlaylistCount = 4;
    public const int ArtistCount = 6;
    public const int BusinessCount = 3;
    public const int FeedCount = 4;
    /// <summary>An event that runs for longer than this goes after those of the week.</summary>
    private const int LongDays = 14;

    public IReadOnlyList<HeroSlide> Slides { get; private set; } = [];
    public DateOnly Today { get; private set; }
    public TrackHit? Song { get; private set; }
    public QuizToday? Quiz { get; private set; }
    public CommunityThread? Question { get; private set; }
    public Poll? QuestionPoll { get; private set; }

    /// <summary>The signed-in fan follows an artist or a culture.</summary>
    public bool Follows { get; private set; }
    /// <summary>What is new from who the fan follows or, when that is nothing, on the whole site.</summary>
    public IReadOnlyList<NewItem> Feed { get; private set; } = [];
    public bool FeedIsMine { get; private set; }

    /// <summary>Events of the next seven days or, when there are none, the first ones after.</summary>
    public IReadOnlyList<(EventSummary Event, GoingState Going)> Upcoming { get; private set; } = [];
    public bool IsThisWeek { get; private set; }
    public IReadOnlyList<(EventSummary Event, DateOnly Anniversary)> Anniversaries { get; private set; } = [];

    public IReadOnlyList<ReleaseSummary> Releases { get; private set; } = [];
    /// <summary>Six other artists every day, each with a song to play.</summary>
    public IReadOnlyList<(TrackHit Song, ArtistSummary? Artist)> Artists { get; private set; } = [];
    /// <summary>Fans' playlists a moderator approved, last changed first.</summary>
    public IReadOnlyList<Playlist> Playlists { get; private set; } = [];

    public IReadOnlyList<StoreCard> Businesses { get; private set; } = [];

    /// <summary>One per culture in turn, without those in the hero.</summary>
    public IReadOnlyList<ArticleSummary> Stories { get; private set; } = [];
    public IReadOnlyList<Site> Sites { get; private set; } = [];

    /// <summary>Businesses that paid for the homepage banner.</summary>
    public IReadOnlyList<Store> Banners { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        // The day changes at midnight in Montréal, as for contests, not in the evening as in UTC.
        var today = Today = DateOnly.FromDateTime(ContestText.Local(now));
        Sites = await sites.AllAsync(ct);

        var groups = EventCalendar.Group(await events.GetEventsAsync(SiteUrls.GlobalSiteId, Lang, ct: ct), today);
        Anniversaries = groups.Anniversaries.Take(EventCount).ToList();

        var featured = await music.GetReleasesAsync(featuredOn: today, limit: ReleaseCount, ct: ct);
        // Those featured now first, then the latest.
        Releases = featured.Count == ReleaseCount ? featured
            : featured.Concat(await music.GetReleasesAsync(limit: ReleaseCount, ct: ct)).DistinctBy(r => r.ReleaseId).Take(ReleaseCount).ToList();

        var stories = await homeStories.GetAsync(Lang, Sites, today, now, ct);
        var days = await hero.GetTodayAsync(Lang, today, ct);
        var contest = (await contests.ListAsync(now, ct)).Where(c => c.Phase(now) == ContestPhase.Open).MinBy(c => c.ClosesAt);
        Slides = HeroMix.Compose(today, (int)(now.ToUnixTimeSeconds() / 3600), days.Events, days.Articles, groups.Upcoming,
            featured.Count > 0 ? featured : Releases, contest, await hero.GetFillersAsync(Lang, 60, ct));
        var inHero = Slides.Where(s => s.Article is not null).Select(s => s.Article!.NewsId).ToHashSet();
        Stories = stories.Where(a => !inHero.Contains(a.NewsId)).Take(StoryCount).ToList();

        await FindSongsAsync(today, ct);
        Quiz = await quizDay.GetAsync(HttpContext, Lang, ct);
        await FindQuestionAsync(ct);
        await FindFeedAsync(now, ct);
        await FindWeekAsync(groups.Upcoming, today, ct);
        Playlists = await playlists.ListedAsync(PlaylistCount, ct);
        Businesses = (await stores.SearchAsync(new BusinessQuery(Limit: BusinessCount), now, ct)).Items;
        var banners = new List<Store>();
        foreach (var id in await credits.PromotedAsync(KreyolMusic.Core.Credits.CreditService.Home, now, ct))
            if (await stores.GetAsync(id, now, ct) is { IsListed: true } s) banners.Add(s);
        // Nothing is promoted here while the team looks into a problem with it.
        var cards = await trust.CardsAsync(Businesses.Select(b => b.StoreId).Concat(banners.Select(b => b.StoreId)).Distinct().ToArray(), now, ct);
        Banners = banners.Where(b => cards.GetValueOrDefault(b.StoreId) is not { HasNotice: true }).ToList();
        Businesses = Businesses.Where(b => cards.GetValueOrDefault(b.StoreId) is not { HasNotice: true }).ToList();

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

    private async Task FindSongsAsync(DateOnly today, CancellationToken ct)
    {
        var all = await catalog.GetAsync(ct);
        Song = all.Mix(today.DayNumber, 1).FirstOrDefault();
        Artists = all.MixArtists(today.DayNumber, ArtistCount + 1).Where(a => a.Song.TrackId != Song?.TrackId).Take(ArtistCount)
            .Select(a => (a.Song, (ArtistSummary?)a.Artist)).ToList();
    }

    private async Task FindQuestionAsync(CancellationToken ct)
    {
        if (await social.GetWeeklyQuestionAsync(ct) is not { } q) return;
        Question = (await translations.InLanguageAsync([q], Lang, ct))[0];
        QuestionPoll = (await social.GetPollsAsync([q.ThreadId], User.MemberId(), ct)).GetValueOrDefault(q.ThreadId);
    }

    private async Task FindFeedAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (User.MemberId() is not { } me) return;
        Follows = (await follows.MineAsync(me, ct)).Count > 0 || (await follows.MyCulturesAsync(me, ct)).Count > 0;
        if (Follows) Feed = (await alerts.ListNewAsync(me, Lang, now.AddDays(-30), now, FeedCount, false, ct)).InTurn().Take(FeedCount).ToList();
        FeedIsMine = Feed.Count > 0;
        if (!FeedIsMine) Feed = (await alerts.ListNewAsync(null, Lang, now.AddDays(-30), now, FeedCount, false, ct)).InTurn().Take(FeedCount).ToList();
    }

    private async Task FindWeekAsync(IReadOnlyList<EventSummary> upcoming, DateOnly today, CancellationToken ct)
    {
        var week = upcoming.Where(e => e.StartsOn < today.AddDays(7)).OrderBy(e => e.LastDay.DayNumber - e.StartsOn.DayNumber > LongDays)
            .Take(EventCount).ToList();
        IsThisWeek = week.Count > 0;
        var list = new List<(EventSummary, GoingState)>();
        foreach (var e in IsThisWeek ? week : upcoming.Take(EventCount))
            list.Add((e, await going.GetStateAsync(User.MemberId(), e.EventId, ct)));
        Upcoming = list;
    }
}

using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin: what is waiting in each section this admin manages, what was published lately,
/// and (for owners) the latest admin activity.</summary>
public sealed class IndexModel(CurrentAdmin current, ISocialStore social, IStoreRepository stores, IAdminStore admins, TimeProvider time,
    ICatalogAdminStore catalog, KreyolMusic.Core.Quiz.IQuizStore quiz, QuizDay quizDay, ILogger<IndexModel> log, ITrustStore trust)
    : AdminPageModel(current)
{
    public const int ListSize = 5;

    public IReadOnlyDictionary<string, long> ArticleCounts { get; private set; } = new Dictionary<string, long>();
    public IReadOnlyList<AdminArticle> PendingArticles { get; private set; } = [];
    public IReadOnlyList<AdminArticle> RecentArticles { get; private set; } = [];
    public IReadOnlyList<ModerationItem> WaitingComments { get; private set; } = [];
    /// <summary>Days from today on that have a quiz question.</summary>
    public int? QuizDays { get; private set; }
    public IReadOnlyList<StoreModerationItem> PendingBusinesses { get; private set; } = [];
    public TrustCounts Trust { get; private set; } = TrustCounts.None;
    public IReadOnlyList<AdminLogEntry> Activity { get; private set; } = [];
    public DateTimeOffset Now { get; private set; }
    public FanStats? Fans { get; private set; }
    public IReadOnlyList<DailyStat> Daily { get; private set; } = [];
    public IReadOnlyList<TopArticle> TopArticles { get; private set; } = [];
    public ArticleGaps? Gaps { get; private set; }
    public IReadOnlyList<UpcomingEvent> Upcoming { get; private set; } = [];
    public IReadOnlyDictionary<string, long> EventCounts { get; private set; } = new Dictionary<string, long>();
    public IReadOnlyList<AdminEvent> PendingEvents { get; private set; } = [];
    public bool CanManageEvents => Admin.Can(AdminSections.Events);
    public bool CanMusic => Admin.Can(AdminSections.Music);
    public bool CanArtists => Admin.Can(AdminSections.Artists);
    public CatalogHealth? Catalog { get; private set; }
    public EventHealth? Health { get; private set; }
    public IReadOnlyList<CultureUpcoming> Cultures { get; private set; } = [];
    /// <summary>Every live event in the next <see cref="UpcomingDays"/> days (Upcoming is the first few).</summary>
    public IReadOnlyList<UpcomingEvent> AllUpcoming { get; private set; } = [];
    public DateOnly Today { get; private set; }
    public const int CalendarDays = 14;

    public const int TrendDays = 30, UpcomingDays = 30;
    public bool CanFans => Admin.IsOwner || Admin.Can(AdminSections.Community);
    public bool CanEvents => Admin.Can(AdminSections.Events) || CanNews;

    public bool CanNews => Admin.Can(AdminSections.News);
    public bool CanCommunity => Admin.Can(AdminSections.Community);
    public bool CanBusiness => Admin.Can(AdminSections.Business);
    public long WaitingTotal => ArticleCounts.GetValueOrDefault(ArticleStates.Pending) + EventCounts.GetValueOrDefault(ArticleStates.Pending)
        + (CanMusic ? Catalog?.ReleasesPending ?? 0 : 0) + (CanArtists ? Catalog?.ArtistsPending ?? 0 : 0)
        + WaitingComments.Count + PendingBusinesses.Count + Trust.Total;

    /// <summary>Parts of the dashboard that could not be loaded. The rest still shows.</summary>
    public List<string> Problems { get; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Overview";
        Now = time.GetUtcNow();
        var today = Today = DateOnly.FromDateTime(Now.UtcDateTime);
        if (CanNews)
        {
            await LoadAsync("Article counts", async () => ArticleCounts = await admins.ArticleCountsAsync(ct));
            await LoadAsync("Articles to review", async () => PendingArticles =
                (await admins.ArticlesAsync(new AdminArticleQuery(State: ArticleStates.Pending, PageSize: ListSize), ct)).Items);
            await LoadAsync("Latest live articles", async () => RecentArticles =
                (await admins.ArticlesAsync(new AdminArticleQuery(State: ArticleStates.Live, PageSize: ListSize), ct)).Items);
            await LoadAsync("Most read", async () => TopArticles = await admins.TopArticlesAsync(today.AddDays(-6), ListSize, ct));
            await LoadAsync("Articles to complete", async () => Gaps = await admins.ArticleGapsAsync(Languages.All, ListSize, ct));
        }
        if (CanMusic || CanArtists)
            await LoadAsync("Catalog figures", async () => Catalog = await catalog.HealthAsync(today, ct));
        if (CanCommunity)
            await LoadAsync("Quiz", async () => QuizDays = (await quiz.CountsAsync(quizDay.Today, ct)).DaysReady);
        if (CanCommunity)
            await LoadAsync("Comments waiting", async () => WaitingComments = await social.ListForModerationAsync(ContentStatus.Inactive, 500, ct));
        if (CanBusiness)
        {
            await LoadAsync("Businesses to approve", async () => PendingBusinesses = await stores.ListForModerationAsync(StoreStatus.Pending, Now, 500, ct));
            await LoadAsync("Badges, reports and reviews", async () => Trust = await trust.CountsAsync(Admin.UserId, Now, ct));
        }
        if (Admin.IsOwner)
            await LoadAsync("Admin activity", async () => Activity = await admins.RecentLogAsync(8, ct));
        if (CanFans)
            await LoadAsync("Fan figures", async () => Fans = await admins.FanStatsAsync(Now, ct));
        if (CanFans || CanNews)
            await LoadAsync("Daily trend", async () => Daily = await admins.DailyStatsAsync(today.AddDays(1 - TrendDays), today, ct));
        if (CanManageEvents)
        {
            await LoadAsync("Event counts", async () => EventCounts = await admins.EventCountsAsync(ct));
            await LoadAsync("Events to review", async () => PendingEvents =
                (await admins.EventsAsync(new AdminEventQuery(State: ArticleStates.Pending, PageSize: ListSize, Today: today), ct)).Items);
            await LoadAsync("Event checks", async () => Health = await admins.EventHealthAsync(today, ct));
            await LoadAsync("Upcoming by culture", async () => Cultures = await admins.EventsByCultureAsync(today, UpcomingDays, ct));
        }
        if (CanEvents)
            await LoadAsync("Coming up", async () =>
            {
                AllUpcoming = await admins.UpcomingEventsAsync(today, UpcomingDays, ct);
                Upcoming = AllUpcoming.Take(ListSize + 3).ToList();
            });
    }

    private async Task LoadAsync(string part, Func<Task> load)
    {
        try { await load(); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Admin dashboard: could not load {Part}", part);
            Problems.Add(Admin.IsOwner ? $"{part}: {e.GetType().Name}: {e.Message}" : part);
        }
    }

    /// <summary>"5 min ago", "3 h ago", "2 days ago", then a date.</summary>
    public string Ago(DateTimeOffset? at)
    {
        if (at is not { } t) return "";
        var d = Now - t;
        if (d < TimeSpan.FromMinutes(1)) return "just now";
        if (d < TimeSpan.FromHours(1)) return $"{(int)d.TotalMinutes} min ago";
        if (d < TimeSpan.FromDays(1)) return $"{(int)d.TotalHours} h ago";
        if (d < TimeSpan.FromDays(7)) return (int)d.TotalDays == 1 ? "yesterday" : $"{(int)d.TotalDays} days ago";
        return t.ToString("d MMM yyyy");
    }

    /// <summary>"+3 vs last week", "−2 vs last week" or "same as last week".</summary>
    public static string Change(long now, long before) => (now - before) switch
    {
        0 => "same as last week",
        > 0 and var d => $"+{d} vs last week",
        var d => $"\u2212{-d} vs last week",
    };

    /// <summary>Whether the "Coming up" list loaded without trouble, so "nothing coming" is true.</summary>
    public bool UpcomingLoaded => !Problems.Any(p => p.StartsWith("Coming up"));

    /// <summary>The next <see cref="CalendarDays"/> days with the live events on each.</summary>
    public IReadOnlyList<(DateOnly Day, IReadOnlyList<UpcomingEvent> Events)> Calendar =>
        Enumerable.Range(0, CalendarDays).Select(i => Today.AddDays(i))
            .Select(d => (d, (IReadOnlyList<UpcomingEvent>)AllUpcoming.Where(e => e.OnDate == d).ToList())).ToList();

    public static string LangNames(IReadOnlyList<string> langs) => string.Join(", ", langs.Select(l => l.ToUpperInvariant()));

    public static string Short(string? text, int max = 110) =>
        text is null ? "" : text.Length <= max ? text : text[..max].TrimEnd() + "…";

    public static string ActionLabel(string action) => action switch
    {
        "signin" => "Signed in",
        "signin.failed" => "Failed sign-in",
        "article.create" => "Created an article",
        "article.publish" => "Published an article",
        "article.review" => "Sent an article to review",
        "article.offline" => "Took an article offline",
        "article.keep" => "Edited an article",
        "signin.locked" => "Sign-in blocked (too many tries)",
        "signin.not_admin" => "Sign-in refused (not an admin)",
        "community.active" => "Published a post",
        "community.inactive" => "Refused or took down a post",
        "fan.warn" => "Warned a fan",
        "fan.pause" => "Paused a fan",
        "fan.suspend" => "Suspended a fan",
        "fan.restore" => "Let a fan post again",
        "business.active" => "Approved a business",
        "business.badge.give" => "Gave the badge to a business",
        "business.badge.ask" => "Asked an owner for more about the badge",
        "business.badge.refuse" => "Refused a badge",
        "business.badge.resume" => "Showed a badge again",
        "business.badge.remove" => "Removed a badge",
        "business.report.ask" => "Asked an owner about a report",
        "business.report.notice" => "Put a notice on a listing",
        "business.report.unnotice" => "Removed a notice from a listing",
        "business.report.suspend" => "Suspended a business after a report",
        "business.report.close" => "Closed reports about a business",
        "business.review.show" => "Approved a review",
        "business.review.refuse" => "Refused a review",
        "business.review.keep" => "Kept a review an owner asked to check",
        "business.review.ask" => "Asked a reviewer for proof",
        "business.review.remove" => "Removed a review",
        "business.review.unreply" => "Removed an owner's reply",
        "admins.access" => "Changed admin access",
        "event.create" => "Created an event",
        "event.publish" => "Published an event",
        "event.review" => "Sent an event to review",
        "event.offline" => "Took an event offline",
        "event.keep" => "Edited an event",
        "event.offline_stale" => "Took past events offline",
        "artist.create" => "Created an artist",
        "artist.save" => "Edited an artist",
        "release.create" => "Created a release",
        "release.ac" => "Published a release",
        "release.pe" => "Saved a release as pending",
        "release.re" => "Removed a release",
        "track.create" => "Added a track",
        "track.ac" or "track.pe" => "Edited a track",
        "track.re" => "Removed a track",
        "credit.add" => "Credited an artist",
        "credit.remove" => "Removed an artist credit",
        "credit.featured" or "credit.main" => "Changed an artist credit",
        _ => action.Replace('.', ' ').Replace('_', ' '),
    };
}

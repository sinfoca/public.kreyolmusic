using System.Net;
using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>How many things wait for an answer, per page of the menu. Only what this admin may manage is counted.</summary>
public sealed record WaitingCounts(long Posts = 0, long Events = 0, long Articles = 0, long Releases = 0, long Artists = 0,
    long Listings = 0, TrustCounts? Trust = null, long Contests = 0, long Checks = 0)
{
    public long Business => Listings + (Trust?.Total ?? 0);
    public long Total => Posts + Checks + Events + Articles + Releases + Artists + Business + Contests;

    public long For(string kind) => kind switch
    {
        TodoKinds.Posts => Posts, TodoKinds.Checks => Checks, TodoKinds.Events => Events, TodoKinds.Articles => Articles, TodoKinds.Music => Releases,
        TodoKinds.Artists => Artists, TodoKinds.Listings => Business, TodoKinds.Contests => Contests, _ => Total,
    };
}

/// <summary>The tabs of the To do page, in the order things are answered.</summary>
public static class TodoKinds
{
    public const string Posts = "posts", Checks = "check", Events = "events", Articles = "articles", Music = "music", Artists = "artists",
        Listings = "listings", Contests = "contests";

    public static string Label(string kind) => kind switch
    {
        Posts => "Fan posts", Checks => "To check", Events => "Events", Articles => "Articles", Music => "Music", Artists => "Artists",
        Listings => "Listings", Contests => "Contests", _ => "All",
    };

    /// <summary>The kinds this admin may answer.</summary>
    public static IReadOnlyList<string> For(AdminUser a)
    {
        var all = new (string Kind, bool Can)[]
        {
            (Posts, a.Can(AdminSections.Community)), (Checks, a.Can(AdminSections.Community)), (Events, a.Can(AdminSections.Events)), (Articles, a.Can(AdminSections.News)),
            (Music, a.Can(AdminSections.Music)), (Artists, a.Can(AdminSections.Artists)), (Listings, a.Can(AdminSections.Business)),
            (Contests, a.IsOwner),
        };
        return all.Where(k => k.Can).Select(k => k.Kind).ToList();
    }

    /// <summary>The page with everything of this kind, for more than the To do page shows.</summary>
    public static string ListUrl(string kind) => kind switch
    {
        Posts => "/admin/community", Checks => "/admin/community?status=check", Events => "/admin/events?state=pending", Articles => "/admin/articles?state=pending",
        Music => "/admin/music?state=pending", Artists => "/admin/artists?state=pending", Listings => "/admin/business",
        _ => "/admin/contests",
    };
}

/// <summary>One thing that waits. Yes and No are the answers given right on the To do page; without them, OpenUrl leads to
/// the page where the answer is given (OpenText says what for).</summary>
public sealed record TodoItem(string Kind, string Key, string Title, string Meta, string? Text = null, DateTimeOffset? At = null,
    string? Yes = null, string? No = null, string? OpenUrl = null, string? OpenText = null)
{
    public DateOnly? On { get; init; }
    public long Id { get; init; }
    public ModerationItem? Post { get; init; }
}

/// <summary>Everything that waits for an admin: the numbers in the menu, and the items of the To do page. Loaded once per
/// request. A part that can't be loaded is left out and named in Problems; the rest still shows.</summary>
public sealed class AdminQueue(IAdminStore store, AdminService admins, ISocialStore social, IStoreRepository stores, ITrustStore trust,
    ICatalogAdminStore catalog, IContestStore contests, IFanConnectionStore connections, FanDesk desk, ArticleHtml html, TimeProvider time, ILogger<AdminQueue> log)
{
    /// <summary>The most items of one kind on the To do page.</summary>
    public const int MaxPerKind = 50;

    private WaitingCounts? _counts;
    private readonly List<string> _problems = [];
    public IReadOnlyList<string> Problems => _problems;
    public DateTimeOffset Now => time.GetUtcNow();
    public DateOnly Today => DateOnly.FromDateTime(ContestText.Local(Now));

    public async Task<WaitingCounts> CountsAsync(AdminUser a, CancellationToken ct = default)
    {
        if (_counts is not null) return _counts;
        var canCatalog = a.Can(AdminSections.Music) || a.Can(AdminSections.Artists);
        var posts = Part(a.Can(AdminSections.Community), "Fan posts", async () => (long)(await social.ListForModerationAsync(ContentStatus.Inactive, 500, ct)).Count, 0);
        var toCheck = Part(a.Can(AdminSections.Community), "To check", async () => (long)await connections.CountToCheckAsync(a.UserId, ct), 0);
        var events = Part(a.Can(AdminSections.Events), "Events", async () => (await store.EventCountsAsync(ct)).GetValueOrDefault(ArticleStates.Pending), 0);
        var articles = Part(a.Can(AdminSections.News), "Articles", async () => (await store.ArticleCountsAsync(ct)).GetValueOrDefault(ArticleStates.Pending), 0);
        var releases = Part(a.Can(AdminSections.Music), "Music", async () => (await catalog.ReleaseCountsAsync(ct)).GetValueOrDefault(ArticleStates.Pending), 0);
        var artists = Part(canCatalog && a.Can(AdminSections.Artists), "Artists", async () => (await catalog.ArtistCountsAsync(ct)).GetValueOrDefault(ArticleStates.Pending), 0);
        var listings = Part(a.Can(AdminSections.Business), "Listings", async () => (long)(await stores.ListForModerationAsync(StoreStatus.Pending, Now, 500, ct)).Count, 0);
        var checks = Part(a.Can(AdminSections.Business), "Badges, reports and reviews", () => trust.CountsAsync(a.UserId, Now, ct), TrustCounts.None);
        var winners = Part(a.IsOwner, "Contests", async () => (long)(await WinnersToCheckAsync(a, ct)).Count, 0);
        return _counts = new(await posts, await events, await articles, await releases, await artists, await listings, await checks, await winners, await toCheck);
    }

    /// <summary>What waits, one kind or all of them, in the order of the tabs.</summary>
    public async Task<IReadOnlyList<TodoItem>> ItemsAsync(AdminUser a, string? kind, CancellationToken ct = default)
    {
        var parts = TodoKinds.For(a).Where(k => kind is null || k == kind)
            .Select(k => Part(true, TodoKinds.Label(k), () => KindAsync(a, k, ct), [])).ToList();
        return (await Task.WhenAll(parts)).SelectMany(p => p).ToList();
    }

    private async Task<IReadOnlyList<TodoItem>> KindAsync(AdminUser a, string kind, CancellationToken ct) => kind switch
    {
        TodoKinds.Posts => (await social.ListForModerationAsync(ContentStatus.Inactive, 500, ct)).OrderBy(p => p.CreatedAt).Take(MaxPerKind).Select(Post).ToList(),
        TodoKinds.Checks => (await connections.ToCheckAsync(a.UserId, MaxPerKind, ct)).Select(Check).ToList(),
        TodoKinds.Events => (await store.EventsAsync(new AdminEventQuery(ArticleStates.Pending, PageSize: 500, Today: Today), ct)).Items
            .Select(Event).OrderBy(e => e.On is null || e.On < Today).ThenBy(e => e.On).Take(MaxPerKind).ToList(),
        TodoKinds.Articles => (await store.ArticlesAsync(new AdminArticleQuery(ArticleStates.Pending, PageSize: 500), ct)).Items
            .OrderBy(x => x.CreatedAt).Take(MaxPerKind).Select(Article).ToList(),
        TodoKinds.Music => (await catalog.ReleasesAsync(new AdminReleaseQuery(ArticleStates.Pending, Today: Today, PageSize: MaxPerKind), ct)).Items
            .Select(r => new TodoItem(kind, $"release-{r.ReleaseId}", r.Title, Dots("Release", r.LabelName, r.Date?.ToString("d MMM yyyy"), N(r.TrackCount, "track")),
                r.Artists, OpenUrl: $"/admin/music/{r.ReleaseId}", OpenText: "Open the release")).ToList(),
        TodoKinds.Artists => (await catalog.ArtistsAsync(new AdminArtistQuery(ArticleStates.Pending, PageSize: MaxPerKind), ct)).Items
            .Select(x => new TodoItem(kind, $"artist-{x.ArtistId}", x.Name, Dots("Artist", x.Role, x.SiteName, N(x.TrackCount, "track")),
                OpenUrl: $"/admin/artists/{x.ArtistId}", OpenText: "Open the artist")).ToList(),
        TodoKinds.Listings => await ListingsAsync(a, ct),
        TodoKinds.Contests => (await WinnersToCheckAsync(a, ct)).Select(w => new TodoItem(kind, $"contest-{w.Contest.ContestId}", w.Contest.TitleEn,
            Dots("Closed " + Ago(w.Contest.ClosesAt), $"{N(w.ToTell, "winner")} drawn from {N(w.Contest.EntriesDrawn ?? 0, "entry", "entries")}"),
            "Check the winners. They get their email only after you confirm.", w.Contest.DrawnAt,
            OpenUrl: $"/admin/contests/{w.Contest.ContestId}#winners", OpenText: "Check the winners")).ToList(),
        _ => [],
    };

    private TodoItem Post(ModerationItem p) => new(TodoKinds.Posts, $"{p.Kind}-{p.Id}",
        p.Title ?? (p.Kind == "thread" ? "New thread" : p.TargetType switch
        {
            TargetType.Thread => "Reply in a community thread", TargetType.News => "Comment on an article", TargetType.Event => "Comment on an event",
            TargetType.Playlist => "Comment on a playlist", _ => "Comment",
        }),
        Dots((p.Kind == "thread" ? "New thread by " : "By ") + p.AuthorName, Ago(p.CreatedAt)), p.Body, p.CreatedAt, "Approve", "Refuse")
    { Id = p.Id, Post = p };

    /// <summary>Already live: a trusted fan's reply to read, or something fans reported.</summary>
    private TodoItem Check(ModerationItem p)
    {
        var reported = p.Reports == 0 ? null : FanDesk.Reported(p);
        return p.Kind == "fan"
            ? new(TodoKinds.Checks, $"fan-{p.AuthorId:N}", "Report about " + p.AuthorName, Dots(reported, Ago(p.CreatedAt)), "Look at their posts and their page, then decide.",
                p.CreatedAt, "Nothing wrong", OpenUrl: $"/admin/fans/{p.AuthorId}", OpenText: "Open their account") { Post = p }
            : new(TodoKinds.Checks, $"live-{p.Kind}-{p.Id}", p.Title ?? "Comment by " + p.AuthorName,
                Dots(reported, (p.Kind == "thread" ? "Thread by " : "Live reply by ") + p.AuthorName, Ago(p.CreatedAt)), p.Body, p.CreatedAt,
                p.Reports > 0 ? "Keep it" : "Looks good", "Take down") { Id = p.Id, Post = p };
    }

    private TodoItem Event(AdminEvent e)
    {
        // A historical event comes back every year, so what counts is its next date.
        var on = e.Start;
        if (e is { Kind: EventKinds.Historical, Start: { } s })
        {
            on = new DateOnly(Today.Year, s.Month, Math.Min(s.Day, DateTime.DaysInMonth(Today.Year, s.Month)));
            if (on < Today) on = on.Value.AddYears(1);
        }
        return new(TodoKinds.Events, $"event-{e.EventId}", e.Title ?? "(no title)",
            Dots(EventKinds.Label(e.Kind), e.SiteName, Pages.Admin.EventsModel.Dates(e.Start, e.End), (e.End ?? on) < Today ? "already past" : null),
            At: e.CreatedAt, Yes: "Publish", No: "Take offline", OpenUrl: $"/admin/events/{e.EventId}", OpenText: "Open to edit") { Id = e.EventId, On = on };
    }

    private TodoItem Article(AdminArticle a) => new(TodoKinds.Articles, $"article-{a.NewsId}", a.Title ?? "(no title)",
        Dots(a.SiteName, a.AuthorName is null ? null : "by " + a.AuthorName, Ago(a.CreatedAt), $"{a.Langs.Count} of {Languages.All.Count} languages"),
        At: a.CreatedAt, Yes: "Publish", No: "Take offline", OpenUrl: $"/admin/articles/{a.NewsId}", OpenText: "Open to edit") { Id = a.NewsId };

    private async Task<IReadOnlyList<TodoItem>> ListingsAsync(AdminUser a, CancellationToken ct)
    {
        const string k = TodoKinds.Listings;
        var items = (await stores.ListForModerationAsync(StoreStatus.Pending, Now, 500, ct)).OrderBy(s => s.CreatedAt).Select(s => new TodoItem(k, $"store-{s.StoreId}", s.Name,
            Dots("New listing", BusinessText.Where("en", s.City, s.CountryCode), s.OwnerName ?? s.OwnerEmail, Ago(s.CreatedAt)), s.Tagline, s.CreatedAt, "Approve", "Suspend",
            SiteUrls.Store("en", s.StoreId, Slug.From(s.Name, "store")), "View the listing") { Id = s.StoreId }).ToList();
        var counts = await trust.CountsAsync(a.UserId, Now, ct);
        if (counts.Requests > 0)
            items.AddRange((await trust.RequestsAsync(a.UserId, ct)).Where(q => q.Status != "asked").Select(q => new TodoItem(k, $"badge-{q.RequestId}", "Badge for " + q.StoreName,
                Dots("Badge request", Ago(q.CreatedAt)), "The owner asks for the verified badge. Check the phone number, the place and the business papers.", q.CreatedAt,
                OpenUrl: $"/admin/business/badges#request-{q.RequestId}", OpenText: "Open the request")));
        if (counts.Paused > 0)
            items.AddRange((await trust.BadgesAsync(a.UserId, Now, ct)).Where(b => b.PausedAt is not null).Select(b => new TodoItem(k, $"paused-{b.StoreId}", "Badge hidden: " + b.StoreName,
                Dots("New " + string.Join(", ", b.PausedFields), Ago(b.PausedAt)), "The listing changed, so its badge is hidden until you check the change.", b.PausedAt,
                OpenUrl: "/admin/business/badges", OpenText: "Check the change")));
        if (counts.Reports > 0)
            items.AddRange((await trust.ReportsAsync(a.UserId, ct)).OrderBy(r => r.CreatedAt).Select(r => new TodoItem(k, $"report-{r.ReportId}", "Report: " + UiText.Get("en", "trust.reason." + r.Reason),
                Dots("Report about a listing", Ago(r.CreatedAt)), r.Details, r.CreatedAt, OpenUrl: $"/admin/business/reports#store-{r.StoreId}", OpenText: "Open the report")));
        foreach (var (tab, n) in new[] { ("waiting", counts.Reviews), ("disputes", counts.Disputes) })
            if (n > 0)
                items.AddRange((await trust.AdminReviewsAsync(a.UserId, tab, null, MaxPerKind, ct)).Select(r => new TodoItem(k, $"review-{r.ReviewId}", (tab == "waiting" ? "Review of " : "An owner disputes a review: ") + r.StoreName,
                    Dots($"{r.Stars} of 5 stars", r.Reviewer.Name, Ago(r.DisputedAt ?? r.CreatedAt)), r.Body, r.DisputedAt ?? r.CreatedAt, OpenUrl: "/admin/business/reviews", OpenText: "Open the review")));
        return items;
    }

    /// <summary>The latest contests whose winners were drawn but not all told.</summary>
    private async Task<IReadOnlyList<(Contest Contest, int ToTell)>> WinnersToCheckAsync(AdminUser a, CancellationToken ct)
    {
        var found = new List<(Contest, int)>();
        foreach (var c in (await contests.AdminListAsync(a.UserId, ct)).Where(c => c.DrawnAt is not null).OrderByDescending(c => c.DrawnAt).Take(5))
            if ((await contests.WinnersAsync(a.UserId, c.ContestId, ct)).Count(w => w.Status == "drawn" && w.Email is not null) is > 0 and var n)
                found.Add((c, n));
        return found;
    }

    /// <summary>The text of an article or event, to read before answering. Null when it's gone.</summary>
    public async Task<TodoItem?> WithTextAsync(TodoItem item, CancellationToken ct)
    {
        var (summary, body) = item.Kind switch
        {
            TodoKinds.Articles when await store.ArticleAsync(item.Id, null, ct) is { } d => (d.Summary, d.Body),
            TodoKinds.Events when await store.EventAsync(item.Id, null, ct) is { } d => (Pages.Admin.EventEditModel.PlainText(d.Summary), d.Body),
            _ => (item.Text, null),
        };
        Body = html.Clean(body);
        return item with { Text = summary };
    }

    /// <summary>The cleaned HTML of the item WithTextAsync read.</summary>
    public string? Body { get; private set; }

    /// <summary>Gives an answer from the To do page. Problem: why it wasn't saved. Articles and events keep everything else as it is.</summary>
    public async Task<(AdminOutcome Outcome, string? Problem)> AnswerAsync(AdminUser a, TodoItem item, bool yes, IPAddress? ip, CancellationToken ct)
    {
        var action = yes ? ArticleActions.Publish : ArticleActions.Offline;
        switch (item.Kind)
        {
            case TodoKinds.Posts:
                return (await admins.SetCommentStatusAsync(a, item.Post!.Kind, item.Id, yes ? ContentStatus.Active : ContentStatus.Inactive, ip, ct), null);
            case TodoKinds.Checks when yes:
                return (await desk.CheckAsync(a, item.Post!.Kind, item.Id, item.Post.AuthorId, ip, ct) ? AdminOutcome.Ok : AdminOutcome.NotFound, null);
            case TodoKinds.Checks when item.No is not null:
                return (await admins.SetCommentStatusAsync(a, item.Post!.Kind, item.Id, ContentStatus.Inactive, ip, ct), null);
            case TodoKinds.Listings:
                return (await admins.SetBusinessStatusAsync(a, item.Id, yes ? StoreStatus.Active : StoreStatus.Suspended, ip, ct), null);
            case TodoKinds.Articles:
                if (await store.ArticleAsync(item.Id, null, ct) is not { } d) return (AdminOutcome.NotFound, null);
                var (_, outcome, problem) = await admins.SaveArticleAsync(a, item.Id, new ArticleForm
                {
                    SiteId = d.SiteId, SubcategoryId = d.SubcategoryId, Lang = d.Lang ?? "en", Title = d.Title, Summary = d.Summary, Body = d.Body,
                    HeroDate = d.HeroDate, HeroEnd = d.HeroEnd, IsBreaking = d.IsBreaking, Action = action,
                }, ip, ct);
                return (outcome, problem);
            case TodoKinds.Events:
                if (await store.EventAsync(item.Id, null, ct) is not { } e) return (AdminOutcome.NotFound, null);
                var saved = await admins.SaveEventAsync(a, item.Id, new EventForm
                {
                    SiteId = e.SiteId, Kind = e.Kind, ShowId = e.ShowId, Place = e.Place, Start = e.Start, End = e.End, HeroDate = e.HeroDate, HeroEnd = e.HeroEnd,
                    Lang = e.Lang ?? "en", Title = e.Title, Summary = Pages.Admin.EventEditModel.PlainText(e.Summary), Body = e.Body, ActionText = e.ActionText,
                    ActionUrl = e.ActionUrl, XUrl = e.XUrl, InstagramUrl = e.InstagramUrl, FacebookUrl = e.FacebookUrl, TiktokUrl = e.TiktokUrl, Action = action,
                }, ip, ct);
                return (saved.Outcome, saved.Problem);
            default:
                return (AdminOutcome.Invalid, null);
        }
    }

    private async Task<T> Part<T>(bool can, string name, Func<Task<T>> load, T none)
    {
        if (!can) return none;
        try { return await load(); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Admin: could not load what waits under {Part}", name);
            lock (_problems) if (!_problems.Contains(name)) _problems.Add(name);
            return none;
        }
    }

    /// <summary>"just now", "3 hours ago", "yesterday", "5 days ago", then a date.</summary>
    public string Ago(DateTimeOffset? at)
    {
        if (at is not { } t) return "";
        var d = Now - t;
        if (d < TimeSpan.FromMinutes(1)) return "just now";
        if (d < TimeSpan.FromHours(1)) return N((int)d.TotalMinutes, "minute") + " ago";
        var days = Today.DayNumber - DateOnly.FromDateTime(ContestText.Local(t)).DayNumber;
        return days <= 0 ? N((int)d.TotalHours, "hour") + " ago" : days == 1 ? "yesterday" : days < 14 ? $"{days} days ago" : t.ToString("d MMM yyyy");
    }

    public static string N(long n, string one, string? many = null) => $"{n:N0} {(n == 1 ? one : many ?? one + "s")}";
    private static string Dots(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
}

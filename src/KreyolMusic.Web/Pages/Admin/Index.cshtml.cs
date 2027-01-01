using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Quiz;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin: what waits for an answer, this week's figures and what is coming up, for the sections this admin
/// manages. The detailed figures are on /admin/figures.</summary>
public sealed class IndexModel(CurrentAdmin current, AdminQueue queue, IAdminStore store, ICatalogAdminStore catalog, IQuizStore quiz, QuizDay quizDay,
    ILogger<IndexModel> log) : AdminPageModel(current)
{
    public sealed record Row(string Kind, long Count, string Label, string? Note);
    public sealed record Stat(string Label, long Value, string Note);
    public sealed record Gap(string Label, string Url, long Count);

    public WaitingCounts Counts { get; private set; } = new();
    public IReadOnlyList<Row> Rows { get; private set; } = [];
    /// <summary>Days from today on that have a quiz question, when there are too few.</summary>
    public int? QuizDaysLeft { get; private set; }
    public IReadOnlyList<Stat> Week { get; private set; } = [];
    public IReadOnlyList<UpcomingEvent>? Upcoming { get; private set; }
    public IReadOnlyList<TopArticle>? MostRead { get; private set; }
    public IReadOnlyList<Gap> Gaps { get; private set; } = [];
    private readonly List<string> _problems = [];
    public IReadOnlyList<string> Problems => [.. queue.Problems, .. _problems];

    public string Greeting { get; private set; } = "";

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Home";
        var hour = ContestText.Local(queue.Now).Hour;
        var name = Admin.DisplayName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? Admin.DisplayName;
        Greeting = $"Good {(hour < 12 ? "morning" : hour < 18 ? "afternoon" : "evening")}, {name}";
        bool news = Admin.Can(AdminSections.News), events = Admin.Can(AdminSections.Events), community = Admin.Can(AdminSections.Community);
        var today = queue.Today;

        Counts = await queue.CountsAsync(Admin, ct);
        var items = Counts.Total > 0 ? await queue.ItemsAsync(Admin, null, ct) : [];
        Rows = TodoKinds.For(Admin).Where(k => Counts.For(k) > 0)
            .Select(k => new Row(k, Counts.For(k), k == TodoKinds.Listings ? "Business listings" : TodoKinds.Label(k), Note(k, items.Where(i => i.Kind == k).ToList()))).ToList();

        var week = new List<Stat>();
        var gaps = new List<Gap>();
        if (community)
            await LoadAsync("Quiz", async () => QuizDaysLeft = (await quiz.CountsAsync(quizDay.Today, ct)).DaysReady is var d and < QuizModel.LowDays ? d : null);
        if (community || Admin.Can(AdminSections.Artists))
            await LoadAsync("Fan figures", async () =>
            {
                var f = await store.FanStatsAsync(queue.Now, ct);
                if (community) week.Add(new("New fans", f.MembersWeek, Change(f.MembersWeek, f.MembersPrevWeek)));
                if (Admin.Can(AdminSections.Artists)) week.Add(new("Artist follows", f.FollowsWeek, Change(f.FollowsWeek, f.FollowsPrevWeek)));
            });
        if (news)
        {
            await LoadAsync("Article views", async () =>
            {
                var utc = DateOnly.FromDateTime(queue.Now.UtcDateTime);
                var days = await store.DailyStatsAsync(utc.AddDays(-13), utc, ct);
                long Sum(int from, int to) => days.Where(d => d.Day > utc.AddDays(-to) && d.Day <= utc.AddDays(-from)).Sum(d => d.Views);
                week.Insert(Math.Min(1, week.Count), new("Article views", Sum(0, 7), Change(Sum(0, 7), Sum(7, 14))));
            });
            await LoadAsync("Articles to complete", async () =>
            {
                var g = await store.ArticleGapsAsync(Languages.All, 1, ct);
                gaps.Add(new("Articles without a picture", "/admin/figures#finish-articles", g.NoImageTotal));
                gaps.Add(new("Articles missing a language", "/admin/figures#finish-articles", g.UntranslatedTotal));
            });
        }
        if (Admin.Can(AdminSections.Music))
            await LoadAsync("Music to complete", async () =>
                gaps.Add(new("Songs without a listening link", "/admin/music?flag=no_links", (await catalog.HealthAsync(today, ct)).TracksNoLink)));
        if (events) await LoadAsync("Coming up", async () => Upcoming = (await store.UpcomingEventsAsync(today, 30, ct)).Take(4).ToList());
        else if (news) await LoadAsync("Most read", async () => MostRead = await store.TopArticlesAsync(today.AddDays(-6), 4, ct));
        Week = week;
        Gaps = gaps.Where(g => g.Count > 0).ToList();
    }

    /// <summary>One line under the number: the nearest event, otherwise how long the oldest one has waited.</summary>
    private string? Note(string kind, IReadOnlyList<TodoItem> items)
    {
        if (kind == TodoKinds.Contests) return "Check the winners before they get their email";
        if (kind == TodoKinds.Events && items.Where(i => i.On >= queue.Today).MinBy(i => i.On)?.On is { } on)
            return on == queue.Today ? "One is today" : $"The next one is {on:ddd d MMM}";
        return items.Where(i => i.At is not null).MinBy(i => i.At) is { } oldest ? "Oldest from " + queue.Ago(oldest.At) : null;
    }

    private async Task LoadAsync(string part, Func<Task> load)
    {
        try { await load(); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Admin home: could not load {Part}", part);
            _problems.Add(part);
        }
    }

    /// <summary>"5 more than last week", "4 fewer than last week" or, within 5%, "About the same".</summary>
    public static string Change(long now, long before)
    {
        var d = now - before;
        if (d == 0) return "Same as last week";
        if (before >= 20 && Math.Abs(d) * 20 <= before) return "About the same";
        return $"{Math.Abs(d):N0} {(d > 0 ? "more" : "fewer")} than last week";
    }
}

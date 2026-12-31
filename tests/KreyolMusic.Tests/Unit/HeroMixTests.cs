using KreyolMusic.Core.Content;

namespace KreyolMusic.Tests.Unit;

public sealed class HeroMixTests
{
    private static readonly DateOnly Today = new(2026, 12, 30);

    private static EventSummary E(long id, string start, string? end = null, string kind = EventKind.Show) =>
        new(id, 1, "en", $"e{id}", null, null, DateOnly.Parse(start), end is null ? null : DateOnly.Parse(end), kind, $"e{id}");
    private static ArticleSummary A(long id, int site = 1) => new(id, site, "en", $"a{id}", null, null, null, $"a{id}");
    private static HeroArticle H(long id, int section, int site = 1, bool breaking = false) => new(A(id, site), section, breaking);
    private static ReleaseSummary R(long id) => new(id, 1, $"r{id}", null, null);

    private static IReadOnlyList<HeroSlide> Mix(EventSummary[]? today = null, HeroArticle[]? articles = null, EventSummary[]? upcoming = null,
        ReleaseSummary[]? releases = null, ArticleSummary[]? fillers = null, int turn = 0, int day = 0) =>
        HeroMix.Compose(Today.AddDays(day), turn, today ?? [], articles ?? [], upcoming ?? [], releases ?? [], null, fillers ?? []);

    [Fact]
    public void Mixes_today_with_a_coming_show_and_an_album()
    {
        var s = Mix([E(1, "1914-12-30", kind: EventKind.Historical)], [H(10, 4)], [E(2, "2027-01-07"), E(3, "2027-01-14")], [R(5)], [A(20), A(21)]);
        Assert.Equal([HeroKind.OnThisDay, HeroKind.ComingUp, HeroKind.Pick, HeroKind.Album, HeroKind.Story], s.Select(x => x.Kind));
        Assert.Equal(2, s[1].Event!.EventId);
    }

    [Fact]
    public void A_quiet_day_is_filled_with_two_albums_and_stories()
    {
        var s = Mix(releases: [R(1), R(2), R(3)], fillers: [A(1), A(2), A(3), A(4), A(5)]);
        Assert.Equal([HeroKind.Story, HeroKind.Album, HeroKind.Story, HeroKind.Album, HeroKind.Story], s.Select(x => x.Kind));
        Assert.NotEqual(s[1].Release, s[3].Release);
        Assert.Empty(Mix());
        Assert.Equal(2, Mix(fillers: [A(1), A(2)]).Count);
    }

    [Fact]
    public void Quiet_days_in_a_row_show_other_stories()
    {
        var fillers = Enumerable.Range(1, 19).Select(i => A(i)).ToArray();
        var days = Enumerable.Range(0, 14).Select(d => Mix(releases: [R(1), R(2)], fillers: fillers, day: d)
            .Where(x => x.Article is not null).Select(x => x.Article!.NewsId).ToList()).ToList();
        Assert.All(days, d => { Assert.Equal(3, d.Count); Assert.Distinct(d); });
        for (var d = 1; d < days.Count; d++) Assert.Empty(days[d].Intersect(days[d - 1]));
        Assert.True(days.SelectMany(d => d).Distinct().Count() > 15);
    }

    [Fact]
    public void A_day_with_many_articles_varies_them_and_changes_every_hour()
    {
        // 20 recipes and one biography, as on many Thursdays.
        var many = Enumerable.Range(1, 20).Select(i => H(i, 6, i)).Append(H(99, 4, 1)).ToArray();
        var hours = Enumerable.Range(0, 24).Select(t => Mix(articles: many, turn: t).Select(x => x.Article!.NewsId).ToList()).ToList();
        Assert.All(hours, h => { Assert.Equal(HeroMix.Max, h.Count); Assert.Contains(99, h); Assert.Distinct(h); });
        Assert.True(hours.SelectMany(h => h).Distinct().Count() > 15);
        Assert.Equal(hours[3], Mix(articles: many, turn: 3).Select(x => x.Article!.NewsId));
    }

    [Fact]
    public void Breaking_articles_come_first_and_many_events_leave_room_for_an_article()
    {
        Assert.Equal(7, Mix(articles: [H(1, 4), H(2, 5), H(7, 6, breaking: true)])[0].Article!.NewsId);
        var s = Mix(Enumerable.Range(1, 9).Select(i => E(i, "1900-12-30", kind: EventKind.Historical)).ToArray(), [H(50, 4)]);
        Assert.Equal(HeroMix.Max, s.Count);
        Assert.Equal(50, s[^1].Article!.NewsId);
    }

    [Fact]
    public void A_show_that_comes_back_is_a_memory_and_comes_after_this_years()
    {
        var s = Mix([E(1, "2025-12-29", "2025-12-30"), E(2, "2026-12-30"), E(3, "2026-12-29"), E(4, "2026-12-31")]);
        Assert.Equal([(2L, HeroKind.Today), (3L, HeroKind.Today), (4L, HeroKind.ComingUp), (1L, HeroKind.OnThisDay)],
            s.Select(x => (x.Event!.EventId, x.Kind)));
    }

    [Fact]
    public void Only_hero_dates_make_an_event_todays()
    {
        var s = Mix(upcoming: [E(1, "2026-12-01", "2027-02-01"), E(2, "2026-12-29", "2026-12-31"), E(3, "2026-12-30"), E(4, "2027-06-01")]);
        Assert.Empty(s); // on today, or too far ahead, but not in its hero dates
        // The same show in both lists appears once, as today's.
        var show = E(2, "2026-12-29", "2026-12-31");
        Assert.Equal(HeroKind.Today, Assert.Single(Mix([show], upcoming: [show])).Kind);
    }
}

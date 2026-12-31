using KreyolMusic.Core.Fans;
using Npgsql;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Content;

/// <summary>An article whose hero dates fall on today's month and day.</summary>
public sealed record HeroArticle(ArticleSummary Article, int SubcategoryId, bool IsBreaking);

public enum HeroKind { OnThisDay, Today, ComingUp, Pick, Album, Contest, Story }

/// <summary>One slide of the home page hero. Exactly one of the four is set.</summary>
public sealed record HeroSlide(HeroKind Kind, EventSummary? Event = null, ArticleSummary? Article = null,
    ReleaseSummary? Release = null, Contest? Contest = null);

/// <summary>Chooses what the home page hero shows: today's events and articles, mixed with a coming show, an open contest
/// and a featured album. A second album and stories without a hero date fill it on quiet days. Pure, so it is unit-tested.</summary>
public static class HeroMix
{
    public const int Max = 6;
    public const int Min = 5;
    /// <summary>A coming event shows this many days ahead.</summary>
    public const int ComingDays = 30;

    /// <param name="turn">Goes up by one every hour: days with many articles show others each time.</param>
    /// <param name="fillers">Articles without a hero date. One dated for another day waits for its day.</param>
    public static IReadOnlyList<HeroSlide> Compose(DateOnly today, int turn, IReadOnlyList<EventSummary> todayEvents,
        IReadOnlyList<HeroArticle> todayArticles, IReadOnlyList<EventSummary> upcoming, IReadOnlyList<ReleaseSummary> releases,
        Contest? contest, IReadOnlyList<ArticleSummary> fillers)
    {
        var coming = upcoming.FirstOrDefault(e => e.StartsOn > today && e.StartsOn.DayNumber - today.DayNumber <= ComingDays
                                                  && todayEvents.All(n => n.EventId != e.EventId));

        var others = new List<HeroSlide>();
        if (coming is not null) others.Add(new HeroSlide(HeroKind.ComingUp, Event: coming));
        if (contest is not null) others.Add(new HeroSlide(HeroKind.Contest, Contest: contest));
        if (releases.Count > 0) others.Add(new HeroSlide(HeroKind.Album, Release: releases[today.DayNumber % releases.Count]));

        var room = Max - others.Count;
        // Events first, but always a place for an article when there is one. This year's before those that come back.
        var lead = todayEvents.Select(e => new HeroSlide(KindOf(e, today), Event: e)).OrderBy(s => s.Kind == HeroKind.OnThisDay)
            .Take(todayArticles.Count > 0 ? room - 1 : room).ToList();
        lead.AddRange(Pick(todayArticles, room - lead.Count, turn).Select(a => new HeroSlide(HeroKind.Pick, Article: a)));

        var missing = Min - lead.Count - others.Count;
        if (missing > 1 && releases.Count > 1)
        {
            others.Add(new HeroSlide(HeroKind.Album, Release: releases[(today.DayNumber + releases.Count / 2) % releases.Count]));
            missing--;
        }
        // The next ones every day, in a fixed mixed order, so each has its turn before one comes back.
        var mixed = fillers.OrderBy(a => Shuffle(a.NewsId, 0)).ToList();
        lead.AddRange(Enumerable.Range(0, Math.Clamp(missing, 0, mixed.Count))
            .Select(i => new HeroSlide(HeroKind.Story, Article: mixed[(int)(((long)today.DayNumber * (Min - 1) + i) % mixed.Count)])));

        // One of each in turn, so two of the same kind rarely follow each other.
        var slides = new List<HeroSlide>();
        for (var i = 0; i < Math.Max(lead.Count, others.Count); i++)
        {
            if (i < lead.Count) slides.Add(lead[i]);
            if (i < others.Count) slides.Add(others[i]);
        }
        return slides;
    }

    /// <summary>Hero dates come back every year, so a show of an earlier year is a memory, not today's. A greeting such as
    /// "Happy New Year" can be in the calendar some days before its hero date, hence the months.</summary>
    private static HeroKind KindOf(EventSummary e, DateOnly today) =>
        e.IsHistorical || e.LastDay.AddMonths(6) < today ? HeroKind.OnThisDay
        : e.StartsOn > today ? HeroKind.ComingUp : HeroKind.Today;

    /// <summary>Breaking articles first, then others in an order that changes every turn, from different sections and cultures.</summary>
    private static IEnumerable<ArticleSummary> Pick(IReadOnlyList<HeroArticle> articles, int count, int turn)
    {
        var mixed = articles.OrderByDescending(a => a.IsBreaking).ThenBy(a => Shuffle(a.Article.NewsId, turn)).ToList();
        var picked = Varied(mixed, count, a => a.SubcategoryId, a => a.Article.SiteId);
        return picked.Select(a => a.Article);
    }

    /// <summary>Takes items in order, passing over one that shares a trait with those already taken while there is another choice.</summary>
    private static List<T> Varied<T>(IReadOnlyList<T> items, int count, params Func<T, int>[] traits)
    {
        var left = items.ToList();
        var taken = new List<T>();
        while (taken.Count < count && left.Count > 0)
        {
            var next = left.MinBy(x => traits.Sum(t => taken.Count(y => t(y) == t(x))))!;
            taken.Add(next);
            left.Remove(next);
        }
        return taken;
    }

    private static uint Shuffle(long id, int turn)
    {
        var x = unchecked((uint)id * 2654435761u ^ (uint)turn * 2246822519u);
        x ^= x >> 15;
        x = unchecked(x * 3266489917u);
        return x ^ (x >> 13);
    }
}

/// <summary>Published events and articles whose hero dates fall on today's month and day.</summary>
public sealed record HeroToday(IReadOnlyList<EventSummary> Events, IReadOnlyList<HeroArticle> Articles);

public interface IHeroRepository
{
    Task<HeroToday> GetTodayAsync(string lang, DateOnly today, CancellationToken ct = default);

    /// <summary>Published articles without a hero date, newest first.</summary>
    Task<IReadOnlyList<ArticleSummary>> GetFillersAsync(string lang, int limit, CancellationToken ct = default);
}

/// <summary>Reads both in one query (fn_public_hero_list), which also holds the date rules.</summary>
public sealed class NpgsqlHeroRepository(NpgsqlDataSource db) : IHeroRepository
{
    public async Task<HeroToday> GetTodayAsync(string lang, DateOnly today, CancellationToken ct = default)
    {
        var events = new List<EventSummary>();
        var articles = new List<HeroArticle>();
        await using (var cmd = Call(db, "public.fn_public_hero_list", P("p_lang", lang), P("p_today", today)))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            string? Str(int i) => r.IsDBNull(i) ? null : r.GetString(i);
            while (await r.ReadAsync(ct))
            {
                var (id, site, textLang, title) = (r.GetInt64(1), r.GetInt16(2), r.GetString(5), r.GetString(6).Trim());
                if (r.GetString(0) == "event")
                    events.Add(new EventSummary(id, site, textLang, title, Str(7), NpgsqlEventRepository.ImageOf(Str(3), Str(4)),
                        DateOnly.FromDateTime(r.GetDateTime(9)), r.IsDBNull(10) ? null : DateOnly.FromDateTime(r.GetDateTime(10)),
                        r.GetString(11), EventSlugs.For(lang, title, Str(8))));
                else
                    articles.Add(new HeroArticle(new ArticleSummary(id, site, textLang, title, Str(7),
                        ArticleAssembler.HeroPath(Str(3), Str(4)), r.IsDBNull(12) ? null : r.GetFieldValue<DateTimeOffset>(12),
                        ArticleAssembler.SlugFor(lang, title, Str(8))), r.GetInt32(13), r.GetBoolean(14)));
            }
        }
        var places = await EventPlaces.ReadAsync(db, events.Select(e => e.EventId), ct);
        return new HeroToday(events.ConvertAll(e => e with { Place = places.GetValueOrDefault(e.EventId) }), articles);
    }

    public async Task<IReadOnlyList<ArticleSummary>> GetFillersAsync(string lang, int limit, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "public.fn_public_hero_filler", P("p_lang", lang), P("p_limit", limit));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        string? Str(int i) => r.IsDBNull(i) ? null : r.GetString(i);
        var list = new List<ArticleSummary>();
        while (await r.ReadAsync(ct))
        {
            var title = r.GetString(5).Trim();
            list.Add(new ArticleSummary(r.GetInt64(0), r.GetInt16(1), r.GetString(4), title, Str(6),
                ArticleAssembler.HeroPath(Str(2), Str(3)), r.IsDBNull(8) ? null : r.GetFieldValue<DateTimeOffset>(8),
                ArticleAssembler.SlugFor(lang, title, Str(7))));
        }
        return list;
    }
}

using KreyolMusic.Core.Routing;

namespace KreyolMusic.Core.Content;

public static class EventKind
{
    /// <summary>An anniversary of something that happened (e.g. Battle of Vertières, 1803). Recurs every year.</summary>
    public const string Historical = "historical";
    public const string Show = "show";
    public const string Event = "event";
    public const string Cultural = "cultural";
}

/// <summary>One published event in one language.</summary>
public sealed record Event
{
    public required long EventId { get; init; }
    public required int SiteId { get; init; }
    public required string Lang { get; init; }
    public required string Title { get; init; }
    public string? SummaryHtml { get; init; }
    public string? BodyHtml { get; init; }
    public required string OriginalLang { get; init; }
    public string? EnglishTitle { get; init; }
    public string? ImagePath { get; init; }
    public required DateOnly StartsOn { get; init; }
    public DateOnly? EndsOn { get; init; }
    public required string Kind { get; init; }
    public string? ActionUrl { get; init; }
    public string? ActionText { get; init; }
    public IReadOnlyDictionary<string, string> SocialLinks { get; init; } = new Dictionary<string, string>();
    public required IReadOnlyDictionary<string, string> TitlesByLang { get; init; }

    /// <summary>Null when nobody gave it.</summary>
    public EventPlace? Place { get; init; }

    public bool IsHistorical => Kind == EventKind.Historical;
    public DateOnly LastDay => EndsOn is { } e && e > StartsOn ? e : StartsOn;
    public bool HasLanguage(string lang) => TitlesByLang.ContainsKey(lang);

    public string SlugFor(string urlLang) =>
        EventSlugs.For(urlLang, TitlesByLang.TryGetValue(urlLang, out var t) ? t : Title, EnglishTitle);
}

public sealed record EventSummary(long EventId, int SiteId, string Lang, string Title, string? SummaryHtml,
    string? ImagePath, DateOnly StartsOn, DateOnly? EndsOn, string Kind, string Slug)
{
    public EventPlace? Place { get; init; }
    public bool IsHistorical => Kind == EventKind.Historical;
    public DateOnly LastDay => EndsOn is { } e && e > StartsOn ? e : StartsOn;
}

internal static class EventSlugs
{
    public static string For(string urlLang, string title, string? englishTitle)
    {
        if (Languages.UsesEnglishSlug(urlLang) && !string.IsNullOrWhiteSpace(englishTitle))
            return Slug.From(englishTitle, "event");
        var slug = Slug.From(title, "");
        return slug.Length > 0 ? slug : Slug.From(englishTitle, "event");
    }
}

/// <summary>Sorts events into what the events page shows. Pure, so it is unit-tested.</summary>
public static class EventCalendar
{
    public sealed record Groups(
        IReadOnlyList<EventSummary> Upcoming,
        IReadOnlyList<(EventSummary Event, DateOnly Anniversary)> Anniversaries,
        IReadOnlyList<EventSummary> Past,
        IReadOnlyList<EventSummary> History);

    /// <param name="anniversaryDays">How far ahead to look for "this season in history".</param>
    public static Groups Group(IEnumerable<EventSummary> events, DateOnly today, int anniversaryDays = 60, int pastLimit = 20)
    {
        var all = events.ToList();
        var dated = all.Where(e => !e.IsHistorical).ToList();
        var historical = all.Where(e => e.IsHistorical)
            .Select(e => (Event: e, Anniversary: NextAnniversary(e.StartsOn, today)))
            .OrderBy(x => x.Anniversary).ThenBy(x => x.Event.EventId)
            .ToList();

        var soon = historical.Where(x => x.Anniversary.DayNumber - today.DayNumber <= anniversaryDays).ToList();
        return new Groups(
            Upcoming: dated.Where(e => e.LastDay >= today).OrderBy(e => e.StartsOn).ThenBy(e => e.EventId).ToList(),
            Anniversaries: soon,
            Past: dated.Where(e => e.LastDay < today).OrderByDescending(e => e.StartsOn).ThenByDescending(e => e.EventId)
                .Take(pastLimit).ToList(),
            History: historical.Except(soon).Select(x => x.Event).ToList());
    }

    /// <summary>The next date (today or later) with the same month and day. 29 February falls on the 28th in other years.</summary>
    public static DateOnly NextAnniversary(DateOnly date, DateOnly today)
    {
        static DateOnly In(int year, DateOnly d) =>
            new(year, d.Month, Math.Min(d.Day, DateTime.DaysInMonth(year, d.Month)));
        var thisYear = In(today.Year, date);
        return thisYear >= today ? thisYear : In(today.Year + 1, date);
    }
}

/// <summary>Narrows events by kind and date. Pure, so it is unit-tested.</summary>
public static class EventFilter
{
    /// <param name="when">"week" (the next 7 days), "month" (the next 30), "past", or null for any time.
    /// History counts by its next anniversary, and is never "past".</param>
    /// <returns>What is coming first, soonest at the top, then what is over, latest first.</returns>
    public static List<(EventSummary Event, DateOnly? Anniversary)> Apply(IEnumerable<EventSummary> events, string? kind, string? when, DateOnly today)
    {
        var last = when switch { "week" => today.AddDays(7), "month" => today.AddDays(30), _ => DateOnly.MaxValue };
        return events.Where(e => kind is null || e.Kind == kind)
            .Select(e => (Event: e, Anniversary: e.IsHistorical ? EventCalendar.NextAnniversary(e.StartsOn, today) : (DateOnly?)null))
            .Select(x => (x.Event, x.Anniversary, From: x.Anniversary ?? x.Event.StartsOn, Over: x.Anniversary is null && x.Event.LastDay < today))
            .Where(x => when is null || (when == "past" ? x.Over : !x.Over && x.From <= last))
            .OrderBy(x => x.Over).ThenBy(x => x.Over ? -x.From.DayNumber : x.From.DayNumber).ThenBy(x => x.Event.EventId)
            .Select(x => (x.Event, x.Anniversary)).ToList();
    }
}

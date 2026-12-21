using KreyolMusic.Core.Content;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Tests.Unit;

public sealed class EventTests
{
    private static readonly DateOnly Today = new(2026, 12, 21);

    private static EventSummary E(long id, string start, string? end = null, string kind = EventKind.Show) =>
        new(id, 1, "en", $"e{id}", null, null, DateOnly.Parse(start), end is null ? null : DateOnly.Parse(end), kind, $"e{id}");

    [Theory]
    [InlineData("1803-11-18", "2027-11-18")]
    [InlineData("1953-12-22", "2026-12-22")]
    [InlineData("1953-12-21", "2026-12-21")]
    [InlineData("2024-02-29", "2027-02-28")]
    public void Next_anniversary(string date, string expected) =>
        Assert.Equal(DateOnly.Parse(expected), EventCalendar.NextAnniversary(DateOnly.Parse(date), Today));

    [Fact]
    public void Groups_events_for_the_events_page()
    {
        var g = EventCalendar.Group(
        [
            E(1, "2026-12-28"),                                     // upcoming
            E(2, "2026-12-20", "2027-01-06"),                       // happening now
            E(3, "2026-12-09", "2026-12-10"),                       // past
            E(4, "2026-12-15"),                                     // past, more recent
            E(5, "1953-12-22", kind: EventKind.Historical),         // anniversary tomorrow
            E(6, "1803-11-18", kind: EventKind.Historical),         // anniversary in 11 months
            E(7, "1900-01-15", kind: EventKind.Historical),         // anniversary in 25 days
        ], Today);

        Assert.Equal([2L, 1L], g.Upcoming.Select(e => e.EventId));
        Assert.Equal([5L, 7L], g.Anniversaries.Select(a => a.Event.EventId));
        Assert.Equal(new DateOnly(2027, 1, 15), g.Anniversaries[1].Anniversary);
        Assert.Equal([4L, 3L], g.Past.Select(e => e.EventId));
        Assert.Equal([6L], g.History.Select(e => e.EventId));
    }

    [Theory]
    [InlineData("2026-12-16", null, "16 Dec 2026")]
    [InlineData("2026-12-16", "2026-12-17", "16 – 17 Dec 2026")]
    [InlineData("2026-12-20", "2027-01-06", "20 Dec 2026 – 6 Jan 2027")]
    [InlineData("2026-11-30", "2026-12-02", "30 Nov – 2 Dec 2026")]
    [InlineData("2026-12-16", "2026-12-16", "16 Dec 2026")]
    public void Formats_date_ranges(string start, string? end, string expected) =>
        Assert.Equal(expected, EventDates.Format(DateOnly.Parse(start), end is null ? null : DateOnly.Parse(end), "en"));

    [Theory]
    [InlineData("https://example.org/a", "https://example.org/a")]
    [InlineData(" http://example.org ", "http://example.org/")]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("data:text/html,x", null)]
    [InlineData("example.org", null)]
    [InlineData(null, null)]
    public void Only_http_links_are_kept(string? input, string? expected) =>
        Assert.Equal(expected, NpgsqlEventRepository.SafeUrl(input));
}

namespace KreyolMusic.Core.Content;

/// <summary>Stories from every culture in turn, others each day. A culture's articles are often added dozens at a time, so the
/// newest of the whole site can all be about one place.</summary>
public static class StoryMix
{
    /// <summary>A culture with a story this recent goes before the others, and shows its recent stories first.</summary>
    public const int FreshDays = 7;

    /// <param name="cultures">Each culture's latest stories, newest first.</param>
    public static IReadOnlyList<ArticleSummary> Compose(DateOnly today, DateTimeOffset now,
        IReadOnlyList<IReadOnlyList<ArticleSummary>> cultures)
    {
        var since = now.AddDays(-FreshDays);
        var queues = Rotate(cultures.Where(c => c.Count > 0).ToList(), today.DayNumber)
            .Select(c => (Fresh: c.Where(a => a.PublishedAt >= since).ToList(), Older: c.Where(a => !(a.PublishedAt >= since)).ToList()))
            .OrderBy(c => c.Fresh.Count == 0)
            .Select(c => Rotate(c.Fresh, today.DayNumber).Concat(Rotate(c.Older, today.DayNumber)).ToList())
            .ToList();
        return queues.SelectMany(q => q.Select((story, round) => (story, round))).OrderBy(x => x.round).Select(x => x.story)
            .DistinctBy(a => a.NewsId).ToList();
    }

    private static IEnumerable<T> Rotate<T>(IReadOnlyList<T> items, int by) =>
        Enumerable.Range(0, items.Count).Select(i => items[(i + by) % items.Count]);
}

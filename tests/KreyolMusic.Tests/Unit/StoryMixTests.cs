using KreyolMusic.Core.Content;

namespace KreyolMusic.Tests.Unit;

public sealed class StoryMixTests
{
    private static readonly DateOnly Today = new(2026, 12, 30);
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    private static ArticleSummary[] Culture(int site, int count, int daysAgo) => Enumerable.Range(0, count)
        .Select(i => new ArticleSummary(site * 100 + i, site, "en", $"a{site}-{i}", null, null, Now.AddDays(-daysAgo), $"a{site}-{i}")).ToArray();

    [Fact]
    public void One_story_per_culture_before_a_second_one()
    {
        var s = StoryMix.Compose(Today, Now, [Culture(1, 14, 30), Culture(2, 14, 30), [], Culture(3, 2, 30)]);
        Assert.Equal(30, s.Count);
        Assert.Distinct(s.Select(a => a.NewsId));
        Assert.Equal(3, s.Take(3).Select(a => a.SiteId).Distinct().Count());
        Assert.Equal(3, s.Skip(3).Take(3).Select(a => a.SiteId).Distinct().Count());
        Assert.Empty(StoryMix.Compose(Today, Now, []));
    }

    [Fact]
    public void Another_day_brings_other_cultures_and_stories()
    {
        var all = Enumerable.Range(1, 19).Select(i => (IReadOnlyList<ArticleSummary>)Culture(i, 14, 30)).ToList();
        List<long> First(int day) => StoryMix.Compose(Today.AddDays(day), Now, all).Take(8).Select(a => a.NewsId).ToList();
        Assert.Equal(First(0), First(0));
        Assert.Empty(First(0).Intersect(First(1)));
        Assert.True(Enumerable.Range(0, 14).SelectMany(First).Distinct().Count() > 100);
    }

    [Fact]
    public void A_culture_with_a_recent_story_comes_first_with_that_story()
    {
        ArticleSummary[] mixed = [.. Culture(7, 1, 2), .. Culture(8, 13, 40).Select(a => a with { SiteId = 7 })];
        for (var day = 0; day < 5; day++)
            Assert.Equal(700, StoryMix.Compose(Today.AddDays(day), Now.AddDays(day), [Culture(1, 14, 30), Culture(2, 14, 30), mixed])[0].NewsId);
    }
}

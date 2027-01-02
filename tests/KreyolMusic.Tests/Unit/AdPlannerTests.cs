using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Tests.Unit;

public class AdPlannerTests
{
    private static readonly AdsOptions On = new() { Enabled = true, PublisherId = "pub-1", MiddleSlot = "11", EndSlot = "22" };
    private static string P(int length) => "<p>" + new string('a', length) + "</p>";
    private static string Repeat(string html, int times) => string.Concat(Enumerable.Repeat(html, times));

    [Theory]
    [InlineData(1, false, false)] // 500 characters
    [InlineData(3, false, true)]  // 1,500
    [InlineData(8, true, true)]   // 4,000
    public void Longer_articles_get_more_ads_and_short_ones_none(int paragraphs, bool middle, bool end)
    {
        var plan = AdPlanner.Plan(Repeat(P(500), paragraphs), On);
        Assert.Equal(middle, plan.BodyEnd is not null);
        Assert.Equal(end, plan.AtEnd);
    }

    [Fact]
    public void The_ad_goes_in_the_middle_and_no_text_is_lost()
    {
        var body = "Intro &amp; more" + Repeat(P(500), 8);
        var plan = AdPlanner.Plan(body, On);
        Assert.Equal(Repeat(P(500), 4), plan.BodyEnd);
        Assert.Equal(body, plan.BodyStart + plan.BodyEnd);
    }

    [Fact]
    public void The_ad_keeps_away_from_pictures()
    {
        var picture = "<p>Photo <img src=\"x.jpg\"></p>";
        var plan = AdPlanner.Plan(Repeat(P(500), 4) + picture + Repeat(P(500), 4), On);
        Assert.EndsWith(P(500), plan.BodyStart);
        Assert.StartsWith(P(500), plan.BodyEnd);
        Assert.Null(AdPlanner.Plan(Repeat(P(500) + picture, 8), On).BodyEnd); // nowhere else to go
    }

    [Fact]
    public void Text_in_a_single_block_gets_only_the_ad_after_it()
    {
        var plan = AdPlanner.Plan("<div>" + Repeat(P(500), 10) + "</div>", On);
        Assert.Null(plan.BodyEnd);
        Assert.True(plan.AtEnd);
    }

    [Fact]
    public void Nothing_shows_when_switched_off_or_without_ad_units()
    {
        var body = Repeat(P(500), 10);
        Assert.False(AdPlanner.Plan(body, new() { PublisherId = "pub-1", MiddleSlot = "11", EndSlot = "22" }).Any);
        Assert.False(AdPlanner.Plan(body, new() { Enabled = true, PublisherId = "pub-1" }).Any);
    }

    [Theory]
    [InlineData("en", "en", true)]
    [InlineData("fr", "en", true)]
    [InlineData("ht", "ht", false)]
    [InlineData("ht", "en", false)]
    [InlineData("en", "ht", false)]
    public void Pages_in_Haitian_Creole_never_carry_ads(string page, string text, bool allowed) =>
        Assert.Equal(allowed, AdPlanner.Allowed(page, text));
}

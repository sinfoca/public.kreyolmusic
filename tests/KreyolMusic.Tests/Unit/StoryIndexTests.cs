using KreyolMusic.Core.Content;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Tests;

public class StoryIndexTests
{
    private static readonly (string Title, string About, string Summary)[] Items =
    [
        ("Soup Joumou", "Haiti Creole Cuisine", "Independence soup with pumpkin"),
        ("Pumpkin Bread", "Dominica Creole Cuisine", "Sweet"),
        ("海地独立汤", "海地", "南瓜"),
    ];

    private static readonly StoryIndex<string> Index =
        new(Items.Select(i => i.Title), _ => 0, t => t, t => Items.First(i => i.Title == t).About, t => Items.First(i => i.Title == t).Summary);

    [Theory]
    [InlineData("jou", "Soup Joumou")]
    [InlineData("pumpkin", "Pumpkin Bread|Soup Joumou")] // the title counts more than the summary
    [InlineData("haiti soup", "Soup Joumou")]
    [InlineData("uisine", "")] // the middle of a word only counts in titles
    [InlineData("独立", "海地独立汤")]
    public void Finds_the_start_of_words_in_any_order(string query, string expected) =>
        Assert.Equal(expected, string.Join("|", Index.Find(query)));

    [Fact]
    public void Guesses_another_spelling() => Assert.Equal(["Soup Joumou"], Index.Guess("jumou"));

    [Theory]
    [InlineData("hat", true)]
    [InlineData("hati", true)]
    [InlineData("hot", false)]
    [InlineData("cat", false)]
    public void Culture_names_forgive_a_slip(string query, bool expected) => Assert.Equal(expected, StoryText.AlmostStarts(query, "Haiti"));

    [Fact]
    public void Events_narrow_by_date()
    {
        var today = new DateOnly(2026, 12, 21);
        EventSummary E(long id, DateOnly start, string kind = "show") => new(id, 1, "en", "T", null, null, start, null, kind, "t");
        EventSummary[] all = [E(1, today.AddDays(-3)), E(2, today.AddDays(20)), E(3, today.AddDays(7)), E(4, new(1953, 12, 22), "historical"), E(5, today.AddDays(40))];
        string Ids(string? kind, string? when) => string.Join(",", EventFilter.Apply(all, kind, when, today).Select(e => e.Event.EventId));
        Assert.Equal("4,3", Ids(null, "week"));
        Assert.Equal("4,3,2", Ids(null, "month"));
        Assert.Equal("1", Ids(null, "past"));
        Assert.Equal("3,2,5,1", Ids("show", null));
    }
}

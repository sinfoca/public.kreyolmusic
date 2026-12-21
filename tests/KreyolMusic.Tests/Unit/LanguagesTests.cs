using KreyolMusic.Core.Routing;

namespace KreyolMusic.Tests.Unit;

public class LanguagesTests
{
    [Theory]
    [InlineData("fr", null, "fr")]
    [InlineData("xx", "ht,fr;q=0.8", "ht")]
    [InlineData(null, "de-DE,de;q=0.9,fr-CA;q=0.8,en;q=0.5", "fr")]
    [InlineData(null, "en;q=0.2,ja;q=0.9", "ja")]
    [InlineData(null, "de", "en")]
    [InlineData(null, null, "en")]
    [InlineData(null, "fr;q=0", "en")]
    public void Negotiates_cookie_then_browser_then_english(string? cookie, string? accept, string expected) =>
        Assert.Equal(expected, Languages.Negotiate(cookie, accept));

    [Fact]
    public void Global_site_has_no_number_in_front()
    {
        Assert.Equal("/en/news", SiteUrls.NewsList("en"));
        Assert.Equal("/1/fr/news", SiteUrls.NewsList("fr", 1));
        Assert.Equal("/ht", SiteUrls.CultureHome(0, "ht"));
        Assert.Equal("/6/en", SiteUrls.CultureHome(6, "en"));
    }
}

using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;

namespace KreyolMusic.Tests.Unit;

public sealed class NewsListUnitTests
{
    [Theory]
    [InlineData(0, null, null, "/en/news")]
    [InlineData(1, null, null, "/1/en/news")]
    [InlineData(0, 3, null, "/en/news/category/3")]
    [InlineData(16, 3, 4, "/16/en/news/category/3/subcategory/4")]
    public void News_list_urls(int site, int? category, int? subcategory, string expected) =>
        Assert.Equal(expected, SiteUrls.NewsList("en", site, category, subcategory));

    [Theory]
    [InlineData("zh", "cn")]
    [InlineData("ja", "jp")]
    [InlineData("fr", "fr")]
    public void Category_tables_use_their_own_codes_for_chinese_and_japanese(string lang, string expected) =>
        Assert.Equal(expected, Languages.TaxonomyCode(lang));

    [Theory]
    [InlineData(null, "")]
    [InlineData("  ", "")]
    [InlineData("leaves", "%leaves%")]
    [InlineData(@"100%_\", @"%100\%\_\\%")]
    public void Search_text_cannot_inject_wildcards(string? input, string expected) =>
        Assert.Equal(expected, NewsTaxonomy.LikePattern(input));

    [Fact]
    public void Page_count()
    {
        Assert.Equal(1, new NewsPage([], 0, 1, 24).PageCount);
        Assert.Equal(2, new NewsPage([], 25, 1, 24).PageCount);
        Assert.False(new NewsPage([], 24, 1, 24).HasOlder);
    }
}

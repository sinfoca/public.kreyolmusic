using KreyolMusic.Core.Content;
using KreyolMusic.Web.Pages.News;
using Row = KreyolMusic.Core.Content.NpgsqlContentRepository.Row;

namespace KreyolMusic.Tests.Unit;

public class ArticleTests
{
    private static Row R(string lang, string title, bool original = false) =>
        new(1538, 1, "i", "kreyolmusic/img/x.jpg", DateTimeOffset.UnixEpoch, 4, 3, lang, title, null, null, original,
            null, null, null);

    [Fact]
    public void Picks_the_requested_language_and_keeps_every_title()
    {
        var a = ArticleAssembler.Assemble([R("fr", "Le titre"), R("en", "The title", original: true), R("zh", "标题")], "fr")!;
        Assert.Equal("fr", a.Lang);
        Assert.Equal("en", a.OriginalLang);
        Assert.Equal(3, a.TitlesByLang.Count);
        Assert.Equal("le-titre", a.SlugFor("fr"));
        Assert.Equal("the-title", a.SlugFor("zh")); // non-Latin languages use the English slug
    }

    [Fact]
    public void Falls_back_to_the_original_when_the_translation_is_missing()
    {
        var a = ArticleAssembler.Assemble([R("fr", "Le titre", original: true), R("en", "The title")], "es")!;
        Assert.Equal("fr", a.Lang);
        Assert.False(a.HasLanguage("es"));
        Assert.Equal("le-titre", a.SlugFor("es"));
    }

    [Fact]
    public void Only_image_media_becomes_a_hero()
    {
        Assert.Equal("kreyolmusic/img/a.jpg", ArticleAssembler.HeroPath("i", " kreyolmusic/img/a.jpg "));
        Assert.Null(ArticleAssembler.HeroPath("v", "https://youtu.be/x"));
        Assert.Null(ArticleAssembler.HeroPath("i", " "));
    }

    [Fact]
    public void Description_is_plain_text_under_160_characters()
    {
        var a = new Article
        {
            NewsId = 1, SiteId = 1, Lang = "en", Title = "t", OriginalLang = "en", TitlesByLang = new Dictionary<string, string>(),
            BodyHtml = "<h2>Career</h2><p>" + string.Join(' ', Enumerable.Repeat("Henderson&nbsp;moved to Guadeloupe.", 20)) + "</p>",
        };
        var d = ArticleModel.Describe(a)!;
        Assert.True(d.Length <= 160);
        Assert.DoesNotContain("<", d);
        Assert.DoesNotContain("&nbsp;", d);
        Assert.StartsWith("Career Henderson", d);
        Assert.EndsWith("…", d);
    }
}

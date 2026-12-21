using KreyolMusic.Core.Routing;

namespace KreyolMusic.Tests.Unit;

public class SlugTests
{
    [Theory]
    [InlineData("Bataille de Vertières", "bataille-de-vertieres")]
    [InlineData("Gordon Henderson: The Bandleader Who Helped Invent Cadence-Lypso",
        "gordon-henderson-the-bandleader-who-helped-invent-cadence-lypso")]
    [InlineData("Makaya : Le pouvoir sacré des feuilles", "makaya-le-pouvoir-sacre-des-feuilles")]
    [InlineData("Batay Vètyè – Dènye viktwa Ayiti pou endepandans (1803)", "batay-vetye-denye-viktwa-ayiti-pou-endepandans-1803")]
    [InlineData("  Pierre-Édouard Décimus & Kassav'  ", "pierre-edouard-decimus-kassav")]
    [InlineData("Curaçao Œuvre", "curacao-ouvre")]
    public void Builds_lowercase_ascii_hyphenated_slugs(string title, string expected) =>
        Assert.Equal(expected, Slug.From(title));

    [Fact]
    public void Non_latin_text_falls_back() => Assert.Equal("article", Slug.From("树叶的神圣力量", "article"));

    [Fact]
    public void Long_titles_are_cut_on_a_word_boundary()
    {
        var slug = Slug.From(string.Join(' ', Enumerable.Repeat("kompa", 40)));
        Assert.True(slug.Length <= Slug.MaxLength);
        Assert.False(slug.EndsWith('-'));
        Assert.EndsWith("kompa", slug);
    }
}

using KreyolMusic.Core.Social;

namespace KreyolMusic.Tests.Unit;

public sealed class SocialTextTests
{
    [Theory]
    [InlineData("  hello  ", "hello")]
    [InlineData("a\r\nb", "a\nb")]
    [InlineData("a\n\n\n\n\nb", "a\n\nb")]
    [InlineData("a\u0000b\u202Ec", "abc")]
    [InlineData("tab\there", "tab here")]
    public void Cleans_text(string input, string expected) => Assert.Equal(expected, SocialService.CleanText(input, 100));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n  ")]
    public void Empty_is_rejected(string? input) => Assert.Null(SocialService.CleanText(input, 100));

    [Fact]
    public void Too_long_is_rejected() => Assert.Null(SocialService.CleanText(new string('a', 101), 100));

    [Fact]
    public void Single_line_collapses_newlines() =>
        Assert.Equal("one two", SocialService.CleanText("one\n\n  two", 100, singleLine: true));
}

using KreyolMusic.Core.Content;

namespace KreyolMusic.Tests.Unit;

public sealed class SongSearchTests
{
    private static int? Score(string query, string text) => SongSearch.Score(SongSearch.Normalize(query), SongSearch.Normalize(text));

    [Fact]
    public void Accents_capitals_and_signs_are_dropped() =>
        Assert.Equal("ke m kontan l hopital", SongSearch.Normalize("  Kè m'  KONTAN – L’Hôpital!"));

    [Theory]
    [InlineData("misty", "MISTY JEAN")]
    [InlineData("jean misty", "MISTY JEAN")]
    [InlineData("mis", "MISTY JEAN")]
    [InlineData("mistyjean", "MISTY JEAN")]
    [InlineData("coupe cloue", "Coupé Cloué")]
    public void Finds_what_is_written_right(string query, string text) => Assert.True(Score(query, text) < SongSearch.Guess);

    [Theory]
    [InlineData("miti jan", "MISTY JEAN")]
    [InlineData("koupe kloue", "COUPE CLOUE")]
    [InlineData("koupe kl", "COUPE CLOUE")]
    [InlineData("magnom", "MAGNUM BAND")]
    [InlineData("nesesite", "TOTO NECESSITE")]
    [InlineData("flamn", "FLANM")]
    public void Guesses_at_other_spellings(string query, string text) => Assert.True(Score(query, text) >= SongSearch.Guess);

    [Theory]
    [InlineData("zzzz", "MISTY JEAN")]
    [InlineData("misty band", "MISTY JEAN")]
    [InlineData("lawon", "FLANM")]
    [InlineData("jo", "JA")]
    [InlineData("", "JA")]
    [InlineData("jo", "")]
    public void Leaves_out_the_rest(string query, string text) => Assert.Null(Score(query, text));
}

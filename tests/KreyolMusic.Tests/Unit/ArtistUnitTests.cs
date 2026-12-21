using KreyolMusic.Core.Content;

namespace KreyolMusic.Tests.Unit;

public sealed class ArtistUnitTests
{
    [Theory]
    [InlineData("Spotify", "https://www.lasiasf.ca", null)]
    [InlineData("YouTube", "https://youtube.com", null)]
    [InlineData("YouTube", "https://www.youtube.com/@dugg", "https://www.youtube.com/@dugg")]
    [InlineData("X", "https://twitter.com/dugg", "https://twitter.com/dugg")]
    [InlineData("Instagram", "javascript:alert(1)", null)]
    [InlineData("Instagram", "https://evilinstagram.com/x", null)]
    [InlineData("Website", "https://www.lasiasf.ca", "https://www.lasiasf.ca/")]
    [InlineData("Website", "ftp://example.com/x", null)]
    public void Links_must_point_at_a_page_on_their_platform(string platform, string url, string? expected) =>
        Assert.Equal(expected, Artists.CheckLink(platform, url));

    [Theory]
    [InlineData("DUG G", "DG")]
    [InlineData("WOKLO", "WO")]
    [InlineData("Serge Morisseau (SÈGO)", "SM")]
    [InlineData("THE KLINIK - KREYOL MIX USA", "TK")]
    public void Initials(string name, string expected) => Assert.Equal(expected, Artists.Initials(name));

    [Fact]
    public void Songs_on_several_releases_are_listed_once()
    {
        var songs = Artists.GroupSongs([
            new ArtistTrack(1, "POU 2022", 100, "POU 2022", new DateOnly(2022, 1, 1)),
            new ArtistTrack(2, "pou  2022 ", 127, "25th Year", new DateOnly(2024, 5, 1)),
            new ArtistTrack(3, "2 LAWON", 100, "POU 2022", new DateOnly(2022, 1, 1)),
        ]);
        Assert.Equal(2, songs.Count);
        Assert.Equal("pou  2022", songs[0].Title);
        Assert.Equal([127L, 100L], songs[0].Releases.Select(r => r.ReleaseId));
    }

    [Fact]
    public void Bio_spaces_are_normalized()
    {
        Assert.Equal("<p>Born in Port-de-Paix.</p>", Artists.NormalizeBio("<p>Born&nbsp;in&nbsp;Port-de-Paix.</p>"));
        Assert.Equal("<p>A &amp; B</p><p>C</p>", Artists.NormalizeBio("A & B\n\nC"));
        Assert.Null(Artists.NormalizeBio("  "));
    }
}

public sealed class MusicUnitTests
{
    [Theory]
    [InlineData("https://youtu.be/nwZRQkga9vE?si=gzw3", "nwZRQkga9vE")]
    [InlineData("https://www.youtube.com/watch?v=89ArHGMqHS0&t=3", "89ArHGMqHS0")]
    [InlineData("https://youtube.com/embed/89ArHGMqHS0", "89ArHGMqHS0")]
    [InlineData("https://youtube.com/playlist?list=OLAK5uy", null)]
    [InlineData("https://example.com/watch?v=89ArHGMqHS0", null)]
    [InlineData("https://youtu.be/<script>", null)]
    [InlineData("", null)]
    public void YouTube_ids(string url, string? expected) =>
        Assert.Equal(expected, KreyolMusic.Core.Content.Music.YouTubeId(url));

    [Theory]
    [InlineData(235, "3:55")]
    [InlineData(3727, "1:02:07")]
    [InlineData(0, null)]
    public void Durations(int seconds, string? expected) =>
        Assert.Equal(expected, KreyolMusic.Core.Content.Music.Duration(seconds));

    [Fact]
    public void Dates_before_1900_are_unknown()
    {
        Assert.Null(KreyolMusic.Core.Content.Music.CleanDate(new DateOnly(7, 2, 17)));
        Assert.Equal(new DateOnly(1995, 1, 4), KreyolMusic.Core.Content.Music.CleanDate(new DateOnly(1995, 1, 4)));
    }

    [Fact]
    public void Paragraphs_keep_line_breaks()
    {
        var p = KreyolMusic.Core.Content.Music.Paragraphs("A\nB\n\n  C  \n");
        Assert.Equal(2, p.Count);
        Assert.Equal(["A", "B"], p[0]);
        Assert.Equal(["C"], p[1]);
    }
}

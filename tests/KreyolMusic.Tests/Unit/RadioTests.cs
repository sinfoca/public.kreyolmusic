using KreyolMusic.Core.Radio;

namespace KreyolMusic.Tests.Unit;

public class RadioTests
{
    [Fact]
    public void Parses_the_shoutcast_status_line()
    {
        var s = RadioStatus.Parse("<html><meta http-equiv=\"Pragma\" content=\"no-cache\"></head><body>3,1,77,10000,2,128,Djet-X - Te Extrano</body></html>");
        Assert.True(s.OnAir);
        Assert.Equal(3, s.Listeners);
        Assert.Equal("Djet-X - Te Extrano", s.NowPlaying);
    }

    [Fact]
    public void Keeps_commas_and_decodes_entities_in_titles() =>
        Assert.Equal("Kassav' - Zouk, la sé sèl médikaman nou ni & co",
            RadioStatus.Parse("<body>0,1,5,100,0,128,Kassav&#39; - Zouk, la sé sèl médikaman nou ni &amp; co</body>").NowPlaying);

    [Fact]
    public void Off_air_has_no_title()
    {
        var s = RadioStatus.Parse("<body>0,0,0,100,0,128,</body>");
        Assert.False(s.OnAir);
        Assert.Null(s.NowPlaying);
        Assert.Equal(0, s.Listeners);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<body>not a status</body>")]
    [InlineData("ICY 200 OK")]
    public void Anything_else_is_unknown(string? body) => Assert.Equal(RadioStatus.Unknown, RadioStatus.Parse(body));

    [Fact]
    public void Stream_origin_is_used_for_the_content_security_policy() =>
        Assert.Equal("https://usa20.fastcast4u.com:2080", new RadioOptions().StreamOrigin);
}

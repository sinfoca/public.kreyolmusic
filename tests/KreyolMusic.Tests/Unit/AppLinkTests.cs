using KreyolMusic.Core.Radio;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Tests.Unit;

public sealed class AppLinkTests
{
    private static readonly RadioOptions Radio = new() { AppleAppUrl = "https://apple.test", GooglePlayUrl = "https://google.test" };

    [Theory]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15", "https://apple.test")]
    [InlineData("Mozilla/5.0 (iPad; CPU OS 16_0 like Mac OS X) AppleWebKit/605.1.15", "https://apple.test")]
    [InlineData("Mozilla/5.0 (Linux; Android 15; Pixel 9) AppleWebKit/537.36", "https://google.test")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36", null)]
    [InlineData("Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15", null)]
    [InlineData(null, null)]
    public void Each_phone_gets_its_store(string? userAgent, string? expected) =>
        Assert.Equal(expected, AppLink.StoreFor(userAgent, Radio));

    [Fact]
    public void Qr_code_is_an_svg_that_css_can_size()
    {
        var svg = QrCode.Svg("https://example.com/app");
        Assert.StartsWith("<svg", svg);
        Assert.Contains("viewBox", svg);
        Assert.DoesNotContain("style=", svg);
    }
}

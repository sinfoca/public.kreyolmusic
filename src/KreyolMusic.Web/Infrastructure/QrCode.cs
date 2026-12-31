using QRCoder;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Draws QR codes. The SVG has a viewBox and no fixed size, so the page's CSS sizes it.</summary>
public static class QrCode
{
    public static string Svg(string url)
    {
        using var data = QRCodeGenerator.GenerateQrCode(url, QRCodeGenerator.ECCLevel.M);
        return new SvgQRCode(data).GetGraphic(4, "#101a59", "#ffffff", drawQuietZones: true,
            SvgQRCode.SizingMode.ViewBoxAttribute);
    }
}

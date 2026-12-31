using System.Collections;
using System.Globalization;
using System.Text;
using QRCoder;
using SkiaSharp;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>QR codes to print, as SVG or PNG, with or without the logo in the middle. They use the highest error
/// correction (30% can be missing); the logo's white box hides about 6%. The codes on the site's own pages are QrCode's.</summary>
public static class QrPrint
{
    /// <summary>Large enough for 17 cm at 300 dots per inch.</summary>
    private const int MinPixels = 2000;
    private const float LogoWidth = .28f;   // of the code without its white margin
    private const int QuietZone = 4;
    private static readonly byte[] Logo = Load();
    private static readonly SKSizeI LogoSize = SKBitmap.DecodeBounds(Logo).Size;
    private static readonly SKColor Dark = SKColor.Parse("#101a59");

    public static string Svg(string url, bool logo)
    {
        var rows = Matrix(url);
        var n = rows.Count;
        var path = new StringBuilder();
        for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                if (!rows[y][x]) continue;
                var start = x;
                while (x + 1 < n && rows[y][x + 1]) x++;
                path.Append(CultureInfo.InvariantCulture, $"M{start} {y}h{x - start + 1}v1H{start}z");
            }
        var svg = new StringBuilder().Append(CultureInfo.InvariantCulture,
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {n} {n}\"><path fill=\"#fff\" d=\"M0 0h{n}v{n}H0z\"/><path fill=\"#101a59\" shape-rendering=\"crispEdges\" d=\"{path}\"/>");
        if (logo)
        {
            var (box, image) = LogoPlace(n);
            svg.Append(CultureInfo.InvariantCulture,
                $"<rect x=\"{box.Left:0.###}\" y=\"{box.Top:0.###}\" width=\"{box.Width:0.###}\" height=\"{box.Height:0.###}\" rx=\"1\" fill=\"#fff\"/>");
            svg.Append(CultureInfo.InvariantCulture,
                $"<image x=\"{image.Left:0.###}\" y=\"{image.Top:0.###}\" width=\"{image.Width:0.###}\" height=\"{image.Height:0.###}\" href=\"data:image/png;base64,{Convert.ToBase64String(Logo)}\"/>");
        }
        return svg.Append("</svg>").ToString();
    }

    public static byte[] Png(string url, bool logo)
    {
        var rows = Matrix(url);
        var n = rows.Count;
        var scale = (MinPixels + n - 1) / n;   // whole pixels, so every square stays sharp
        using var bitmap = new SKBitmap(n * scale, n * scale);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Color = Dark };
        canvas.Clear(SKColors.White);
        for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
                if (rows[y][x]) canvas.DrawRect(SKRect.Create(x * scale, y * scale, scale, scale), paint);
        if (logo)
        {
            var (box, image) = LogoPlace(n);
            canvas.Scale(scale);
            paint.Color = SKColors.White;
            paint.IsAntialias = true;
            canvas.DrawRoundRect(box, 1, 1, paint);
            using var picture = SKImage.FromEncodedData(Logo);
            canvas.DrawImage(picture, image, new SKSamplingOptions(SKCubicResampler.Mitchell));
        }
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    private static List<BitArray> Matrix(string url)
    {
        using var data = QRCodeGenerator.GenerateQrCode(url, QRCodeGenerator.ECCLevel.H);
        return data.ModuleMatrix;   // with the white margin of four squares that phones need
    }

    private static (SKRect Box, SKRect Image) LogoPlace(int n)
    {
        var width = (n - 2 * QuietZone) * LogoWidth;
        var height = width * LogoSize.Height / LogoSize.Width;
        var image = SKRect.Create((n - width) / 2, (n - height) / 2, width, height);
        var box = image;
        box.Inflate(.6f, .6f);
        return (box, image);
    }

    private static byte[] Load()
    {
        using var stream = typeof(QrPrint).Assembly.GetManifestResourceStream("KreyolMusic.Web.Resources.qr-logo.png")
            ?? throw new InvalidOperationException("The logo for QR codes is missing from the site.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}

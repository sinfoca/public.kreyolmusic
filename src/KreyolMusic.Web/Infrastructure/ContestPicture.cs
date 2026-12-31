using KreyolMusic.Core.Fans;
using SkiaSharp;
using static KreyolMusic.Web.Infrastructure.ThreadPicture;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>The picture to post for a contest: its photo, title, prizes (with the business that offers each and its logo) and
/// the short rules. Square for Instagram, wide for the others and for link previews.</summary>
public static class ContestPicture
{
    public static readonly string[] Shapes = ["square", "wide"];
    private const float Margin = 64;

    public static (int Width, int Height) Size(string shape) => shape == "square" ? (1080, 1080) : (1200, 630);

    public static async Task<byte[]> CreateAsync(IContestStore contests, Contest c, string lang, string shape, CancellationToken ct)
    {
        var logos = new Dictionary<Guid, byte[]>();
        foreach (var logo in c.Prizes.Select(p => p.PartnerLogo).OfType<Guid>().Distinct())
            if (await contests.ImageAsync(logo, ct) is { } l) logos[logo] = l.Bytes;
        var photo = c.ImageId is { } i ? (await contests.ImageAsync(i, ct))?.Bytes : null;
        return ToPng(c, lang, shape, photo, logos);
    }

    public static byte[] ToPng(Contest c, string lang, string shape, byte[]? photo, IReadOnlyDictionary<Guid, byte[]> logos)
    {
        var fr = ContestLang.For(lang) == "fr";
        lang = fr ? "fr" : "en";
        var (width, height) = Size(shape);
        var square = shape == "square";
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { IsAntialias = true };
        DrawBackground(canvas, paint, width, height);

        // The photo: across the top of the square, down the right side of the wide one.
        var inner = width - 2 * Margin;
        var top = 14f;
        using (var image = photo is null ? null : SKBitmap.Decode(photo))
        {
            if (image is not null)
            {
                var box = square ? new SKRect(0, 14, width, 454) : new SKRect(width - 440, 14, width, height);
                DrawCover(canvas, image, box);
                if (square) top = box.Bottom; else inner = width - 440 - Margin - 36;
            }
        }

        var small = square ? 28f : 23f;
        var foot = new[]
        {
            (fr ? "Jusqu’au " : "Closes ") + ContestText.Day(c.ClosesAt, lang) + " · " + (fr ? "adultes, " : "adults, ") + string.Join(", ", c.Countries.Select(x => Core.Market.Countries.Name(x, lang))),
            fr ? "Aucun achat requis. Question de maths. Chances selon les participations." : "No purchase. Math question. Odds depend on entries.",
        };
        var y = height - 40f;
        Draw(canvas, paint, "KREYOL MUSIC", Margin, y, square ? 32 : 28, inner, Accent);
        y -= square ? 50 : 42;
        foreach (var line in foot.Reverse())
        {
            Draw(canvas, paint, line, Margin, y, small, inner, AccentSoft);
            y -= small * 1.4f;
        }
        var bottom = y - 4;

        // Prizes, upwards from the short rules: at most three lines, then how many more.
        var row = square ? 56f : 46f;
        var shown = c.Prizes.Count <= 3 ? c.Prizes.ToList() : c.Prizes.Take(2).ToList();
        var lines = shown.Select(p => (Text: $"{p.Quantity} × {p.Name(lang)} ({ContestText.Money(p.ValueUsd, lang)})"
                + (p.PartnerName is null ? "" : (fr ? " · offert par " : " · offered by ") + p.PartnerName), p.PartnerLogo)).ToList();
        if (c.Prizes.Count > shown.Count) lines.Add((fr ? $"et {c.Prizes.Count - shown.Count} autres prix" : $"and {c.Prizes.Count - shown.Count} more prizes", null));
        var prizesTop = bottom - lines.Count * row;
        for (var i = 0; i < lines.Count; i++)
        {
            var x = Margin;
            var baseline = prizesTop + i * row + row * .7f;
            if (lines[i].PartnerLogo is { } id && logos.TryGetValue(id, out var bytes) && SKBitmap.Decode(bytes) is { } logo)
            {
                using (logo)
                {
                    var side = row - 8;
                    var box = SKRect.Create(x, prizesTop + i * row + 2, side, side);
                    paint.Color = SKColors.White;
                    canvas.DrawRoundRect(box, 8, 8, paint);
                    box.Inflate(-4, -4);
                    var fit = box.AspectFit(new SKSize(logo.Width, logo.Height));
                    using var picture = SKImage.FromBitmap(logo);
                    canvas.DrawImage(picture, fit, new SKSamplingOptions(SKCubicResampler.Mitchell));
                    x += side + 14;
                }
            }
            Draw(canvas, paint, lines[i].Text, x, baseline, square ? 32 : 26, inner - (x - Margin), SKColors.White);
        }

        // What is left is for the kicker and the title, as big as it fits.
        Draw(canvas, paint, fr ? "Concours · participation gratuite" : "Contest · free to enter", Margin, top + (square ? 62 : 74), square ? 32 : 28, inner, AccentSoft);
        var titleTop = top + (square ? 82 : 92);
        if (Drawable(c.Title(lang)) is { } title)
        {
            for (var size = square ? 100f : 82f; ; size -= 4)
            {
                using var font = new SKFont(title.Font, size);
                var wrapped = Wrap(title.Text, font, inner);
                if (size > 32 && wrapped.Count * size * 1.06f > prizesTop - 18 - titleTop) continue;
                var line = titleTop + size * .9f;
                foreach (var text in wrapped)
                {
                    canvas.DrawText(text, Margin, line, SKTextAlign.Left, font, Paint(paint, SKColors.White));
                    line += size * 1.06f;
                }
                break;
            }
        }
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    private static void Draw(SKCanvas canvas, SKPaint paint, string text, float x, float y, float size, float width, SKColor color)
    {
        if (Drawable(text) is not { } t) return;
        using var font = new SKFont(t.Font, size);
        // Smaller first, so the short rules are never cut.
        while (font.Size > size * .6f && font.MeasureText(t.Text) > width) font.Size -= 1;
        canvas.DrawText(Fit(t.Text, font, width), x, y, SKTextAlign.Left, font, Paint(paint, color));
    }

    private static void DrawCover(SKCanvas canvas, SKBitmap image, SKRect box)
    {
        var scale = Math.Max(box.Width / image.Width, box.Height / image.Height);
        var (w, h) = (box.Width / scale, box.Height / scale);
        using var picture = SKImage.FromBitmap(image);
        canvas.DrawImage(picture, SKRect.Create((image.Width - w) / 2, (image.Height - h) / 2, w, h), box, new SKSamplingOptions(SKCubicResampler.Mitchell));
    }

    /// <summary>An uploaded picture, made at most this big and written again, which also drops what the camera
    /// noted in it (such as the place). Null when it isn't a picture. Logos stay PNG so they can be see-through.</summary>
    public static (byte[] Bytes, string Type)? Clean(byte[] upload, int maxWidth, int maxHeight, bool png)
    {
        using var data = SKData.CreateCopy(upload);
        using var codec = SKCodec.Create(data);
        // A small file can claim to be enormous; opening it would use up the memory.
        if (codec is null || (long)codec.Info.Width * codec.Info.Height > 40_000_000) return null;
        using var image = SKBitmap.Decode(codec);
        if (image is null) return null;
        var scale = Math.Min(1f, Math.Min((float)maxWidth / image.Width, (float)maxHeight / image.Height));
        using var small = image.Resize(new SKSizeI(Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale))),
            new SKSamplingOptions(SKCubicResampler.Mitchell));
        using var bytes = small?.Encode(png ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg, 88);
        return bytes is null ? null : (bytes.ToArray(), png ? "image/png" : "image/jpeg");
    }
}

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using KreyolMusic.Core.Social;
using SkiaSharp;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>The picture WhatsApp, Facebook and others show when a community thread is shared: its title (the question),
/// its topic and, for a poll, the answers. Drawn with the site's own fonts, which cover the Latin, Greek and Cyrillic
/// alphabets; a title in another script gets no picture, and the page then uses the site's usual one.</summary>
public sealed class ThreadPicture
{
    public const int Width = 1200;
    public const int Height = 630;
    private const float Margin = 72;
    private const float Inner = Width - 2 * Margin;

    private static readonly SKColor Background = SKColor.Parse("#071039");
    private static readonly SKColor Glow = SKColor.Parse("#1b2a80");
    internal static readonly SKColor Accent = SKColor.Parse("#e28c24");
    internal static readonly SKColor AccentSoft = SKColor.Parse("#f4d9b3");

    // The site's heading font first; Noto Sans has the letters it lacks.
    private static readonly SKTypeface[] Fonts = [Load("FamiljenGrotesk-Bold.ttf"), Load("NotoSans-Bold.ttf")];

    private readonly (string Text, SKTypeface Font) _title;
    private readonly (string Text, SKTypeface Font) _label;
    private readonly List<(string Text, SKTypeface Font)> _answers;

    /// <summary>Changes when anything on the picture does, so apps that kept the old one fetch the new one.</summary>
    public string Version { get; }

    private ThreadPicture((string, SKTypeface) title, (string, SKTypeface) label, List<(string, SKTypeface)> answers)
    {
        (_title, _label, _answers) = (title, label, answers);
        var all = string.Join('\n', answers.Select(a => a.Item1).Prepend(label.Item1).Prepend(title.Item1));
        Version = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(all)))[..10];
    }

    /// <summary>The thread's picture, or null when its title can't be drawn.</summary>
    public static ThreadPicture? For(CommunityThread thread, Poll? poll, Topic? topic)
    {
        if (Drawable(thread.Title) is not { } title) return null;
        var community = UiText.Get(thread.Lang, "community.title");
        var label = Drawable(topic is { IsActive: true } ? $"{community} · {topic.Name(thread.Lang)}" : community)
            ?? Drawable(UiText.Get("en", "community.title"))!.Value;
        var answers = (poll?.Options ?? []).Select(o => Drawable(o.Label)).ToList();
        return new ThreadPicture(title, label, answers.All(a => a is not null) ? answers.Select(a => a!.Value).ToList() : []);
    }

    public byte[] ToPng()
    {
        using var bitmap = new SKBitmap(Width, Height);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { IsAntialias = true };
        DrawBackground(canvas, paint, Width, Height);

        using (var small = new SKFont(_label.Font, 32))
            canvas.DrawText(Fit(_label.Text, small, Inner), Margin, 104, SKTextAlign.Left, small, Paint(paint, AccentSoft));

        var bottom = Height - 130f;
        if (_answers.Count > 0) bottom = DrawAnswers(canvas, paint, bottom) - 34;

        // The biggest size at which the whole title fits above the answers.
        for (var size = 96f; ; size -= 4)
        {
            using var font = new SKFont(_title.Font, size);
            var lines = Wrap(_title.Text, font, Inner);
            var lineHeight = size * 1.08f;
            if (lines.Count * lineHeight > bottom - 140 && size > 36) continue;
            var y = 140 + size * .9f;
            foreach (var line in lines)
            {
                canvas.DrawText(line, Margin, y, SKTextAlign.Left, font, Paint(paint, SKColors.White));
                y += lineHeight;
            }
            break;
        }

        using (var brand = new SKFont(Fonts[0], 36))
        {
            canvas.DrawText("KREYOL ", Margin, Height - 52, SKTextAlign.Left, brand, Paint(paint, SKColors.White));
            canvas.DrawText("MUSIC", Margin + brand.MeasureText("KREYOL "), Height - 52, SKTextAlign.Left, brand, Paint(paint, Accent));
        }
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    /// <summary>The site's dark blue with a glow, and an orange line at the top.</summary>
    internal static void DrawBackground(SKCanvas canvas, SKPaint paint, int width, int height)
    {
        using var glow = SKShader.CreateRadialGradient(new SKPoint(width * .85f, 40), 900, [Glow, Background], SKShaderTileMode.Clamp);
        paint.Shader = glow;
        canvas.DrawRect(0, 0, width, height, paint);
        paint.Shader = null;
        paint.Color = Accent;
        canvas.DrawRect(0, 0, width, 14, paint);
    }

    /// <summary>The answers as pills, on at most two rows ending at <paramref name="bottom"/>; "…" stands for those that
    /// don't fit. Returns where the rows start.</summary>
    private float DrawAnswers(SKCanvas canvas, SKPaint paint, float bottom)
    {
        const float height = 60, gap = 14, padding = 28;
        var pills = new List<(string Text, SKTypeface Font, float X, int Row, float Width)>();
        float x = 0;
        var row = 0;
        foreach (var (text, typeface) in _answers)
        {
            using var font = new SKFont(typeface, 32);
            var label = Fit(text, font, Inner - 2 * padding);
            var width = font.MeasureText(label) + 2 * padding;
            // Room for the "…" pill is kept on the last row while more answers follow.
            var reserve = row == 1 && pills.Count < _answers.Count - 1 ? 100 : 0;
            if (x > 0 && x + width + reserve > Inner)
            {
                if (row == 1)
                {
                    pills.Add(("…", Fonts[0], x, row, 86));
                    break;
                }
                (x, row) = (0, 1);
            }
            pills.Add((label, typeface, x, row, width));
            x += width + gap;
        }
        var top = bottom - (row + 1) * height - row * gap;
        foreach (var p in pills)
        {
            var y = top + p.Row * (height + gap);
            canvas.DrawRoundRect(Margin + p.X, y, p.Width, height, height / 2, height / 2, Paint(paint, AccentSoft));
            using var font = new SKFont(p.Font, 32);
            canvas.DrawText(p.Text, Margin + p.X + padding, y + 41, SKTextAlign.Left, font, Paint(paint, Background));
        }
        return top;
    }

    internal static SKPaint Paint(SKPaint paint, SKColor color)
    {
        paint.Color = color;
        return paint;
    }

    internal static List<string> Wrap(string text, SKFont font, float width)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var longer = line.Length == 0 ? word : line + " " + word;
            if (font.MeasureText(longer) <= width)
            {
                line = longer;
                continue;
            }
            if (line.Length > 0) lines.Add(line);
            line = Fit(word, font, width);
        }
        lines.Add(line);
        return lines;
    }

    internal static string Fit(string text, SKFont font, float width)
    {
        if (font.MeasureText(text) <= width) return text;
        while (text.Length > 1 && font.MeasureText(text + "…") > width) text = text[..^1];
        return text.TrimEnd() + "…";
    }

    /// <summary>The text without emoji, and the first font that has all its letters. Null when there is none.</summary>
    internal static (string Text, SKTypeface Font)? Drawable(string text)
    {
        var kept = new StringBuilder();
        foreach (var rune in text.Normalize(NormalizationForm.FormC).EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            var isPicture = category is UnicodeCategory.OtherSymbol or UnicodeCategory.ModifierSymbol or UnicodeCategory.Format
                || rune.Value is >= 0xFE00 and <= 0xFE0F;
            if (!isPicture || rune.Value < 0x2000 && Fonts.Any(f => HasLetter(f, rune))) kept.Append(rune.ToString());
        }
        var clean = string.Join(' ', kept.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length == 0) return null;
        var font = Fonts.FirstOrDefault(f => clean.EnumerateRunes().All(r => HasLetter(f, r)));
        return font is null ? null : (clean, font);
    }

    private static bool HasLetter(SKTypeface typeface, Rune letter)
    {
        using var font = new SKFont(typeface);
        return font.ContainsGlyph(letter.Value);
    }

    private static SKTypeface Load(string file)
    {
        using var stream = typeof(ThreadPicture).Assembly.GetManifestResourceStream("KreyolMusic.Web.Resources.Fonts." + file)
            ?? throw new InvalidOperationException($"Font {file} is missing from the site.");
        using var data = SKData.Create(stream);
        return SKTypeface.FromData(data) ?? throw new InvalidOperationException($"Font {file} can't be read.");
    }
}

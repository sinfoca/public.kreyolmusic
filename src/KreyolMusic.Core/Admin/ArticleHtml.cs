using Ganss.Xss;

namespace KreyolMusic.Core.Admin;

/// <summary>Cleans an article body from the editor: keeps paragraphs, headings, lists, bold, italic, quotes and
/// links; drops everything else (scripts, styles, attributes other than href).</summary>
public sealed partial class ArticleHtml
{
    private readonly HtmlSanitizer _s;

    public ArticleHtml()
    {
        _s = new HtmlSanitizer();
        _s.AllowedTags.Clear();
        foreach (var t in new[] { "p", "br", "h2", "h3", "h4", "strong", "b", "em", "i", "u", "ul", "ol", "li", "blockquote", "a" })
            _s.AllowedTags.Add(t);
        _s.AllowedAttributes.Clear();
        _s.AllowedAttributes.Add("href");
        _s.AllowedSchemes.Clear();
        _s.AllowedSchemes.Add("https");
        _s.AllowedSchemes.Add("http");
        _s.AllowedSchemes.Add("mailto");
        _s.AllowedCssProperties.Clear();
        _s.KeepChildNodes = true;
    }

    public const int MaxLength = 200_000;

    /// <summary>The cleaned HTML, or null when nothing readable is left. Plain text becomes paragraphs.</summary>
    public string? Clean(string? input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > MaxLength) return null;
        var text = input.Trim();
        if (!text.Contains('<'))
            text = string.Join("", text.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
                .Select(p => "<p>" + System.Net.WebUtility.HtmlEncode(p.Trim()).Replace("\n", "<br>") + "</p>"));
        text = Hidden().Replace(text, "");
        var clean = _s.Sanitize(text).Trim();
        var visible = System.Text.RegularExpressions.Regex.Replace(clean, "<[^>]+>", "").Trim();
        return visible.Length == 0 ? null : clean;
    }

    /// <summary>Elements whose content is never text: dropped with what they hold.</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"<(script|style|noscript|template|iframe|object|svg|math)\b[^>]*>.*?</\1\s*>|<(script|style)\b[^>]*/?>",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline)]
    private static partial System.Text.RegularExpressions.Regex Hidden();
}

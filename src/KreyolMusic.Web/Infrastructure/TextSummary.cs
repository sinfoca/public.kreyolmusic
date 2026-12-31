using System.Net;
using System.Text.RegularExpressions;
using Ganss.Xss;

namespace KreyolMusic.Web.Infrastructure;

public static partial class TextSummary
{
    /// <summary>Plain-text description for meta tags: the summary, else the start of the body,
    /// with tags and entities removed, at most 160 characters.</summary>
    public static string? Describe(string? summary, string? bodyHtml)
    {
        var text = StripTags(summary);
        if (string.IsNullOrWhiteSpace(text)) text = StripTags(bodyHtml);
        return string.IsNullOrWhiteSpace(text) ? null : Truncate(text, 160);
    }

    /// <summary>Plain text cut at a word boundary to at most <paramref name="max"/> characters, with "…".</summary>
    public static string Truncate(string text, int max)
    {
        text = Whitespace().Replace(text, " ").Trim();
        if (text.Length <= max) return text;
        var cut = text.LastIndexOf(' ', max - 3);
        return text[..(cut > max * 5 / 8 ? cut : max - 3)].TrimEnd(',', ';', ':', ' ', '.') + "…";
    }

    public static string StripTags(string? html) =>
        html is null ? "" : WebUtility.HtmlDecode(Tags().Replace(html, " ")).Replace('\u00A0', ' ');

    /// <summary>A short description's sanitized HTML, ready to show, or null when it has no text. The old editor joined
    /// words with &amp;nbsp;, which keeps lines from wrapping between them: those become spaces.</summary>
    public static string? SafeHtml(HtmlSanitizer sanitizer, string? html) =>
        string.IsNullOrWhiteSpace(StripTags(html)) ? null : JoinedWords().Replace(sanitizer.Sanitize(html!), " ");

    // Not before punctuation, where French keeps its non-breaking space.
    [GeneratedRegex(@"(?:&nbsp;|\u00A0)(?=[\p{L}\p{N}(<])")] private static partial Regex JoinedWords();
    [GeneratedRegex("<[^>]+>")] private static partial Regex Tags();
    [GeneratedRegex(@"\s+")] private static partial Regex Whitespace();
}

using System.Net;
using System.Text.RegularExpressions;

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

    [GeneratedRegex("<[^>]+>")] private static partial Regex Tags();
    [GeneratedRegex(@"\s+")] private static partial Regex Whitespace();
}

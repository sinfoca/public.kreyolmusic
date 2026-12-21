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
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = Whitespace().Replace(text, " ").Trim();
        if (text.Length <= 160) return text;
        var cut = text.LastIndexOf(' ', 157);
        return text[..(cut > 100 ? cut : 157)].TrimEnd(',', ';', ':', ' ') + "…";
    }

    public static string StripTags(string? html) =>
        html is null ? "" : WebUtility.HtmlDecode(Tags().Replace(html, " ")).Replace('\u00A0', ' ');

    [GeneratedRegex("<[^>]+>")] private static partial Regex Tags();
    [GeneratedRegex(@"\s+")] private static partial Regex Whitespace();
}

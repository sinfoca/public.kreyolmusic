using System.Globalization;
using System.Text;

namespace KreyolMusic.Core.Routing;

/// <summary>Builds URL slugs: lowercase ASCII, words joined by hyphens, accents removed,
/// at most <see cref="MaxLength"/> characters and cut on a word boundary.</summary>
public static class Slug
{
    public const int MaxLength = 80;

    public static string From(string? text, string fallback = "item")
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;

        var normalized = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        var lastWasHyphen = true; // suppresses a leading hyphen
        foreach (var ch in normalized)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (category == UnicodeCategory.NonSpacingMark) continue;

            var c = char.ToLowerInvariant(ch);
            c = c switch { 'ø' => 'o', 'æ' => 'a', 'œ' => 'o', 'ß' => 's', 'đ' => 'd', 'ł' => 'l', _ => c };

            if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                sb.Append(c);
                lastWasHyphen = false;
            }
            else if (!lastWasHyphen)
            {
                sb.Append('-');
                lastWasHyphen = true;
            }
        }

        var slug = sb.ToString().Trim('-');
        if (slug.Length > MaxLength)
        {
            var cut = slug.LastIndexOf('-', MaxLength);
            slug = (cut > MaxLength / 2 ? slug[..cut] : slug[..MaxLength]).Trim('-');
        }
        return slug.Length == 0 ? fallback : slug;
    }
}

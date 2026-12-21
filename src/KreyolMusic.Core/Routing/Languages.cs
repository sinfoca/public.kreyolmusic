namespace KreyolMusic.Core.Routing;

/// <summary>The interface languages the public site is published in. The code is always the first
/// (or, on culture pages, second) URL segment.</summary>
public static class Languages
{
    public const string Default = "en";

    /// <summary>Order matters: it is the order of the language switcher and of hreflang tags.</summary>
    public static readonly IReadOnlyList<string> All = ["en", "ht", "fr", "es", "pt", "zh", "ja"];

    private static readonly HashSet<string> Set = new(All, StringComparer.Ordinal);

    /// <summary>Slugs for these languages are built from the English title (non-Latin scripts).</summary>
    private static readonly HashSet<string> NonLatin = new(["zh", "ja"], StringComparer.Ordinal);

    public static bool IsSupported(string? code) => code is not null && Set.Contains(code);

    public static bool UsesEnglishSlug(string code) => NonLatin.Contains(code);

    /// <summary>The category and subcategory translation tables use "cn" and "jp" for Chinese and
    /// Japanese, while articles use "zh" and "ja".</summary>
    public static string TaxonomyCode(string code) => code switch
    {
        "zh" => "cn",
        "ja" => "jp",
        _ => code,
    };

    /// <summary>Open Graph locale for each language.</summary>
    public static string OgLocale(string code) => code switch
    {
        "en" => "en_US",
        "ht" => "ht_HT",
        "fr" => "fr_FR",
        "es" => "es_ES",
        "pt" => "pt_PT",
        "zh" => "zh_CN",
        "ja" => "ja_JP",
        _ => "en_US",
    };

    public static string NativeName(string code) => code switch
    {
        "en" => "English",
        "ht" => "Kreyòl",
        "fr" => "Français",
        "es" => "Español",
        "pt" => "Português",
        "zh" => "中文",
        "ja" => "日本語",
        _ => code,
    };

    /// <summary>Picks the best supported language from a cookie value and an Accept-Language header.</summary>
    public static string Negotiate(string? cookieValue, string? acceptLanguage)
    {
        if (IsSupported(cookieValue)) return cookieValue!;
        if (!string.IsNullOrWhiteSpace(acceptLanguage))
        {
            var candidates = acceptLanguage.Split(',')
                .Select(part =>
                {
                    var pieces = part.Trim().Split(';');
                    var tag = pieces[0].Trim().ToLowerInvariant();
                    var q = 1.0;
                    foreach (var p in pieces.Skip(1))
                    {
                        var kv = p.Trim();
                        if (kv.StartsWith("q=", StringComparison.Ordinal) &&
                            double.TryParse(kv[2..], System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                            q = parsed;
                    }
                    return (Primary: tag.Split('-')[0], Q: q);
                })
                .Where(c => c.Q > 0)
                .OrderByDescending(c => c.Q);
            foreach (var c in candidates)
                if (IsSupported(c.Primary)) return c.Primary;
        }
        return Default;
    }
}

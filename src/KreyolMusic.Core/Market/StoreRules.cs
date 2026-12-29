namespace KreyolMusic.Core.Market;

/// <summary>Checks on what a store owner sends, matching the database constraints in
/// database/fans/004_market.sql.</summary>
public static class StoreRules
{
    public const int MaxStoresPerMember = 25;
    public const int MaxLogoBytes = 512 * 1024;
    public const int MaxPhotos = 10;
    public const int MaxPhotoBytes = 1024 * 1024;

    public static string? CleanName(string? s) => Trim(s) is { Length: >= 2 and <= 80 } t ? t : null;
    public static string? CleanTagline(string? s) => Trim(s) is { } t ? t[..Math.Min(t.Length, 160)] : null;
    public static string? CleanDescription(string? s) => Trim(s) is { } t ? t[..Math.Min(t.Length, 2000)] : null;

    /// <summary>The shop link must be a full https address to another site; anything else is refused.</summary>
    public static string? CleanShopUrl(string? s)
    {
        var t = Trim(s);
        if (t is null || t.Length > 500 || t.Any(char.IsWhiteSpace)) return null;
        if (!t.Contains("://", StringComparison.Ordinal)) t = "https://" + t;
        return Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
               && u.Host.Contains('.') && string.IsNullOrEmpty(u.UserInfo)
            ? u.AbsoluteUri : null;
    }

    public static string? CleanCity(string? s) => Trim(s) is { } t ? t[..Math.Min(t.Length, 80)] : null;
    public static string? CleanHours(string? s) => Trim(s) is { } t ? t[..Math.Min(t.Length, 120)] : null;
    public static string? CleanAddress(string? s) => Trim(s) is { } t ? t[..Math.Min(t.Length, 200)] : null;

    /// <summary>A phone or WhatsApp number as digits with an optional leading +, 6 to 15 digits; null otherwise.
    /// Spaces, dots, dashes and brackets are dropped.</summary>
    public static string? CleanPhone(string? s)
    {
        var t = Trim(s);
        if (t is null) return null;
        var plus = t.StartsWith('+');
        if (t.Any(c => !char.IsAsciiDigit(c) && c is not (' ' or '.' or '-' or '(' or ')' or '+'))) return null;
        var digits = new string(t.Where(char.IsAsciiDigit).ToArray());
        return digits.Length is >= 6 and <= 15 ? (plus ? "+" : "") + digits : null;
    }

    public static string? CleanEmail(string? s)
    {
        var t = Trim(s);
        if (t is null || t.Length > 254 || t.Any(char.IsWhiteSpace)) return null;
        var at = t.IndexOf('@');
        return at > 0 && at == t.LastIndexOf('@') && t.IndexOf('.', at) > at + 1 && !t.EndsWith('.') ? t : null;
    }

    /// <summary>An app's page on the App Store (https://apps.apple.com/…); null for anything else.</summary>
    public static string? CleanAppStore(string? s) => OnHost(s, "apps.apple.com", "apps.apple.com", "itunes.apple.com");

    /// <summary>An app's page on Google Play (https://play.google.com/…); null for anything else.</summary>
    public static string? CleanGooglePlay(string? s) => OnHost(s, "play.google.com", "play.google.com");

    /// <summary>An Instagram page from its link, "@name" or "name"; null for anything else.</summary>
    public static string? CleanInstagram(string? s) => Handle(s) is { } h ? "https://www.instagram.com/" + h
        : OnHost(s, "www.instagram.com", "www.instagram.com", "instagram.com", "m.instagram.com");

    /// <summary>A Facebook page from its link, "@name" or "name"; null for anything else.</summary>
    public static string? CleanFacebook(string? s) => Handle(s) is { } h ? "https://www.facebook.com/" + h
        : OnHost(s, "www.facebook.com", "www.facebook.com", "facebook.com", "m.facebook.com", "web.facebook.com", "fb.com", "www.fb.com");

    /// <summary>"@name" or "name" (letters, digits, dots, underscores and dashes) without the @; null for a link.</summary>
    private static string? Handle(string? s)
    {
        var t = Trim(s)?.TrimStart('@');
        return t is { Length: >= 2 and <= 50 } && t.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')
               && !t.Contains(".com", StringComparison.OrdinalIgnoreCase) ? t : null;
    }

    /// <summary>A link to a page of one of these sites, moved to its main host; null for another site or its front page.</summary>
    private static string? OnHost(string? s, string main, params string[] hosts) =>
        CleanShopUrl(s) is { } url && new Uri(url) is var u && u.IsDefaultPort && hosts.Contains(u.Host) && u.AbsolutePath.Length > 1
            ? "https://" + main + u.PathAndQuery : null;

    /// <summary>A country the directory knows (see <see cref="Countries"/>), upper-cased; null otherwise.</summary>
    public static string? CleanCountry(string? s) =>
        Trim(s)?.ToUpperInvariant() is { } c && Countries.IsKnown(c) ? c : null;

    /// <summary>A YouTube or Vimeo link in one standard form (https://www.youtube.com/watch?v={id} or
    /// https://vimeo.com/{id}); null for anything else.</summary>
    public static string? CleanVideo(string? s)
    {
        var t = Trim(s);
        if (t is null) return null;
        if (!t.Contains("://", StringComparison.Ordinal)) t = "https://" + t;
        if (Content.Music.YouTubeId(t) is { } yt) return "https://www.youtube.com/watch?v=" + yt;
        if (Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps)
        {
            var parts = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var id = u.Host.ToLowerInvariant() switch
            {
                "vimeo.com" or "www.vimeo.com" => parts.FirstOrDefault(),
                "player.vimeo.com" when parts is ["video", _, ..] => parts[1],
                _ => null,
            };
            if (id is { Length: >= 1 and <= 12 } && id.All(char.IsAsciiDigit)) return "https://vimeo.com/" + id;
        }
        return null;
    }

    /// <summary>The address to embed a cleaned video link in a page, or null.</summary>
    public static string? VideoEmbed(string? videoUrl) =>
        videoUrl switch
        {
            null => null,
            _ when videoUrl.StartsWith("https://www.youtube.com/watch?v=") => "https://www.youtube-nocookie.com/embed/" + videoUrl[32..],
            _ when videoUrl.StartsWith("https://vimeo.com/") => "https://player.vimeo.com/video/" + videoUrl[18..] + "?dnt=1",
            _ => null,
        };

    /// <summary>The image type from the file's first bytes (PNG, JPEG or WebP); null for anything else.</summary>
    public static string? SniffImage(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 8 && b[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return "image/png";
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        if (b.Length >= 12 && b[..4].SequenceEqual("RIFF"u8) && b[8..12].SequenceEqual("WEBP"u8)) return "image/webp";
        return null;
    }

    private static string? Trim(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

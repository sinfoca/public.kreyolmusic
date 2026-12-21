using System.Text.RegularExpressions;
using KreyolMusic.Core.Routing;

namespace KreyolMusic.Core.Content;

/// <summary>An artist card in the directory.</summary>
public sealed record ArtistSummary(int ArtistId, int SiteId, string Name, string? ImagePath, string? RoleTitle)
{
    public string Slug => Artists.SlugFor(Name);
}

/// <summary>An artist role (Singer, Band, Producer…) with the number of public artists that have it.</summary>
public sealed record ArtistRole(int RoleId, string Key, string Title, int ArtistCount);

public sealed record ArtistListQuery(int SiteId, string Lang, int? RoleId = null, int Page = 1,
    int PageSize = ArtistListQuery.DefaultPageSize, string? Search = null)
{
    public const int DefaultPageSize = 24;
}

public sealed record ArtistPage(IReadOnlyList<ArtistSummary> Items, int Total, int Page, int PageSize)
{
    public int PageCount => Total == 0 ? 1 : (Total + PageSize - 1) / PageSize;
    public bool HasNewer => Page > 1;
    public bool HasOlder => Page < PageCount;
}

/// <summary>One song on a profile, listed once even when it appears on several releases.</summary>
public sealed record ArtistSong(string Title, IReadOnlyList<ArtistRelease> Releases);

public sealed record ArtistRelease(long ReleaseId, string Title, DateOnly? ReleaseDate, int TrackNumber)
{
    public string Slug => Music.SlugFor(Title, "release");
}

/// <summary>A track row as stored: one per release the song appears on.</summary>
public sealed record ArtistTrack(int TrackId, string Title, long ReleaseId, string ReleaseTitle, DateOnly? ReleaseDate,
    int TrackNumber = 1);

/// <summary>A public artist profile in one language.</summary>
public sealed record Artist
{
    public required int ArtistId { get; init; }
    public required int SiteId { get; init; }
    public required string Name { get; init; }
    public string? ImagePath { get; init; }
    public string? Position { get; init; }
    public IReadOnlyList<string> Roles { get; init; } = [];

    /// <summary>"MusicGroup" for bands and groups, otherwise "Person".</summary>
    public bool IsGroup { get; init; }

    /// <summary>Biography HTML in <see cref="BioLang"/> (not yet sanitized), or null.</summary>
    public string? BioHtml { get; init; }
    public string? BioLang { get; init; }

    /// <summary>Platform name → checked URL.</summary>
    public IReadOnlyDictionary<string, string> Links { get; init; } = new Dictionary<string, string>();
    public IReadOnlyList<ArtistSong> Songs { get; init; } = [];

    public string Slug => Artists.SlugFor(Name);
}

public static partial class Artists
{
    public static string SlugFor(string name) => Slug.From(name, "artist");

    /// <summary>Two letters for the photo placeholder: "Dug G" → "DG", "Woklo" → "WO".</summary>
    public static string Initials(string name)
    {
        var words = name.Split([' ', '-', '_', '.', '(', ')'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => char.IsLetterOrDigit(w[0])).ToList();
        if (words.Count == 0) return "?";
        if (words.Count == 1) return words[0].Length > 1 ? words[0][..2].ToUpperInvariant() : words[0].ToUpperInvariant();
        return string.Concat(char.ToUpperInvariant(words[0][0]), char.ToUpperInvariant(words[1][0]));
    }

    /// <summary>Groups compilation repeats: each song once, newest release first, with the others listed.</summary>
    public static IReadOnlyList<ArtistSong> GroupSongs(IEnumerable<ArtistTrack> tracks) =>
        tracks
            .GroupBy(t => SongKey(t.Title))
            .Select(g =>
            {
                var ordered = g.OrderByDescending(t => t.ReleaseDate ?? DateOnly.MinValue).ThenBy(t => t.ReleaseId).ToList();
                var releases = ordered.DistinctBy(t => t.ReleaseId)
                    .Select(t => new ArtistRelease(t.ReleaseId, t.ReleaseTitle, t.ReleaseDate, t.TrackNumber)).ToList();
                return (Newest: ordered[0], Song: new ArtistSong(ordered[0].Title.Trim(), releases));
            })
            .OrderByDescending(x => x.Newest.ReleaseDate ?? DateOnly.MinValue)
            .ThenBy(x => x.Song.Title, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Song)
            .ToList();

    private static string SongKey(string title) => Spaces().Replace(title.Trim(), " ").ToUpperInvariant();

    /// <summary>Biographies are stored with &amp;nbsp; between every word, which stops normal word
    /// wrapping ("bo / rn"). Turn them back into ordinary spaces.</summary>
    public static string? NormalizeBio(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;
        var s = html.Replace("&nbsp;", " ", StringComparison.OrdinalIgnoreCase)
            .Replace("&#160;", " ").Replace("&#xa0;", " ", StringComparison.OrdinalIgnoreCase).Replace('\u00A0', ' ');
        if (!s.Contains('<'))
        {
            // Plain text: a paragraph per blank-line-separated block.
            var paragraphs = BlankLines().Split(s.Trim())
                .Select(p => Spaces().Replace(p, " ").Trim()).Where(p => p.Length > 0)
                .Select(p => "<p>" + System.Net.WebUtility.HtmlEncode(p) + "</p>");
            return string.Concat(paragraphs);
        }
        return Spaces().Replace(s, " ").Trim();
    }

    private static readonly Dictionary<string, string[]> PlatformHosts = new()
    {
        ["Spotify"] = ["spotify.com"],
        ["YouTube"] = ["youtube.com", "youtu.be"],
        ["Apple Podcasts"] = ["apple.com"],
        ["Instagram"] = ["instagram.com"],
        ["Facebook"] = ["facebook.com", "fb.com"],
        ["TikTok"] = ["tiktok.com"],
        ["X"] = ["x.com", "twitter.com"],
        ["LinkedIn"] = ["linkedin.com"],
    };

    /// <summary>Keeps a platform link only when it really points at that platform and at a page on it
    /// (not the bare home page), so placeholder data never shows as a profile link.</summary>
    public static string? CheckLink(string platform, string? url)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) ||
            (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp)) return null;
        if (!PlatformHosts.TryGetValue(platform, out var hosts)) return u.AbsoluteUri; // website: any host
        var host = u.Host.ToLowerInvariant();
        if (!hosts.Any(h => host == h || host.EndsWith("." + h, StringComparison.Ordinal))) return null;
        var hasPage = u.AbsolutePath.Trim('/').Length > 0 || u.Query.Length > 1;
        return hasPage ? u.AbsoluteUri : null;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\r?\n\s*\r?\n")]
    private static partial Regex BlankLines();
}

public interface IArtistRepository
{
    /// <summary>Roles that public artists have, with counts for one culture (0 = every culture).</summary>
    Task<IReadOnlyList<ArtistRole>> GetRolesAsync(int siteId, string lang, CancellationToken ct = default);

    Task<ArtistPage> GetArtistsPageAsync(ArtistListQuery query, CancellationToken ct = default);

    /// <summary>A public artist, or null when unknown, inactive, not collaborating or staff.</summary>
    Task<Artist?> GetArtistAsync(int artistId, string lang, CancellationToken ct = default);
}

using KreyolMusic.Core.Content;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Web.Pages.Music;

/// <summary>The search box on the Music and label pages, and what it found (songs first, then albums).</summary>
public sealed class MusicSearch
{
    public const int TrackLimit = 50;
    public const int ReleaseLimit = 24;
    public const int ArtistLimit = 6;
    public const int MaxLength = 100;

    public required string Lang { get; init; }
    public required string Action { get; init; }
    public required string Placeholder { get; init; }
    public required Func<string, object[], string> Text { get; init; }
    public int LabelId { get; init; }
    public string? Query { get; init; }
    public IReadOnlyList<TrackHit> Tracks { get; init; } = [];
    public IReadOnlyList<ReleaseSummary> Releases { get; init; } = [];
    public IReadOnlyList<SongCatalog.SongArtist> Artists { get; init; } = [];
    /// <summary>Nothing is written as the visitor typed it; these are the closest.</summary>
    public bool Guessed { get; init; }
    public bool Active => !string.IsNullOrEmpty(Query);

    public string T(string key, params object[] args) => Text(key, args);

    /// <summary>The trimmed search text, or null when there is none (one character finds too much).</summary>
    public static string? Clean(string? q)
    {
        var s = q?.Trim();
        if (string.IsNullOrEmpty(s) || s.Length < 2) return null;
        return s.Length > MaxLength ? s[..MaxLength] : s;
    }

    public static async Task<MusicSearch> RunAsync(IMusicRepository music, SongCatalog catalog, SitePageModel page, string action, string placeholder,
        string? q, int labelId, CancellationToken ct)
    {
        var query = Clean(q);
        IReadOnlyList<TrackHit> tracks = [];
        IReadOnlyList<ReleaseSummary> releases = [];
        IReadOnlyList<SongCatalog.SongArtist> artists = [];
        var guessed = false;
        if (query is not null)
        {
            tracks = await music.SearchTracksAsync(query, labelId, TrackLimit, ct);
            var found = await music.SearchReleasesAsync(query, 500, ct);
            releases = found.Where(r => labelId == 0 || r.LabelId == labelId).Take(ReleaseLimit).ToList();
            var close = (await catalog.GetAsync(ct)).Search(query, labelId, TrackLimit, ArtistLimit, ReleaseLimit);
            // Nothing with exactly these letters: another spelling, or a title and an artist together.
            if (tracks.Count == 0 && releases.Count == 0) (tracks, releases, artists, guessed) = (close.Songs, close.Albums, close.Artists, close.Guessed);
            else if (!close.Guessed) artists = close.Artists;
        }
        return new MusicSearch
        {
            Lang = page.Lang, Action = action, Placeholder = placeholder, Text = (k, a) => a.Length == 0 ? page.T(k) : page.T(k, a), Query = query,
            LabelId = labelId, Tracks = tracks, Releases = releases, Artists = artists, Guessed = guessed,
        };
    }
}

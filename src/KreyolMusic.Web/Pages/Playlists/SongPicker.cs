using KreyolMusic.Core.Content;
using KreyolMusic.Core.Playlists;
using KreyolMusic.Web.Infrastructure;
using KreyolMusic.Web.Pages.Music;

namespace KreyolMusic.Web.Pages.Playlists;

/// <summary>What the edit page's "Add songs" part shows: a mix of songs and artists to start from, one artist's songs,
/// every artist, or what a search found.</summary>
public sealed class SongPicker
{
    public const int IdeaCount = 8;
    public const int ArtistCount = 12;
    public const int SearchLimit = 30;

    public required SitePageModel Page { get; init; }
    public required long PlaylistId { get; init; }
    public required HashSet<int> Chosen { get; init; }

    public string? Query { get; private set; }
    public SongCatalog.SongArtist? Artist { get; private set; }
    public bool AllArtists { get; private set; }
    public int Mix { get; private set; }

    public IReadOnlyList<TrackHit> Songs { get; private set; } = [];
    public IReadOnlyList<SongCatalog.SongArtist> Artists { get; private set; } = [];
    public int ArtistTotal { get; private set; }
    /// <summary>Nothing is written as the fan typed it; these are the closest.</summary>
    public bool Guessed { get; private set; }

    /// <summary>The query string that shows this again, "" for the first mix.</summary>
    public string Here => Query is not null ? "?q=" + Uri.EscapeDataString(Query)
        : Artist is not null ? "?artist=" + Artist.Artist.ArtistId
        : AllArtists ? "?artists=all"
        : Mix > 0 ? "?mix=" + Mix : "";

    public static async Task<SongPicker> LoadAsync(SongCatalog catalog, SitePageModel page, long playlistId,
        IEnumerable<PlaylistTrack> tracks, DateTimeOffset now, CancellationToken ct)
    {
        var all = await catalog.GetAsync(ct);
        var asked = page.Request.Query;
        var p = new SongPicker
        {
            Page = page, PlaylistId = playlistId, Chosen = tracks.Select(t => t.TrackId).ToHashSet(),
            Query = MusicSearch.Clean(asked["q"]), ArtistTotal = all.Artists.Count,
        };
        if (p.Query is not null) (p.Songs, p.Artists, p.Guessed) = all.Find(p.Query, SearchLimit, 6);
        else if (int.TryParse(asked["artist"], out var id) && all.Artists.FirstOrDefault(a => a.Artist.ArtistId == id) is { } artist)
            (p.Artist, p.Songs) = (artist, artist.Songs);
        else if (asked["artists"] == "all") (p.AllArtists, p.Artists) = (true, all.Artists);
        else
        {
            p.Mix = int.TryParse(asked["mix"], out var mix) ? Math.Clamp(mix, 0, 999) : 0;
            // Another mix every day and for every playlist, but the same one after adding a song from it.
            p.Songs = all.Mix(unchecked((int)(now.ToUnixTimeSeconds() / 86400 * 1000003 + playlistId * 1009 + p.Mix)), IdeaCount);
            p.Artists = all.TopArtists(ArtistCount);
        }
        return p;
    }
}

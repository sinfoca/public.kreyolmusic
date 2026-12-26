using KreyolMusic.Core.Content;
using Microsoft.Extensions.Caching.Memory;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Every public release (cover, label, date) and every label, cached for ten minutes, so pages
/// such as an artist's discography can show covers and labels without a query per album.</summary>
public sealed class ReleaseCatalog(IMusicRepository music, IMemoryCache cache)
{
    public sealed record Snapshot(IReadOnlyDictionary<long, ReleaseSummary> Releases, IReadOnlyDictionary<int, Label> Labels);

    public async Task<Snapshot> GetAsync(CancellationToken ct = default) =>
        (await cache.GetOrCreateAsync("release-catalog", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
            var releases = await music.GetReleasesAsync(limit: 100_000, ct: ct);
            var labels = await music.GetLabelsAsync(ct);
            return new Snapshot(releases.ToDictionary(r => r.ReleaseId), labels.ToDictionary(l => l.LabelId));
        }))!;

    /// <summary>One release with its tracks and credited artists, cached for ten minutes.</summary>
    public async Task<Release?> GetReleaseAsync(long releaseId, CancellationToken ct = default) =>
        await cache.GetOrCreateAsync($"release:{releaseId}", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
            return await music.GetReleaseAsync(releaseId, ct);
        });
}

/// <summary>An artist who shares at least one track with the profile's artist.</summary>
public sealed record Collaborator(int ArtistId, string Name, int SharedTracks)
{
    public string Slug => Artists.SlugFor(Name);
}

/// <summary>One album on an artist's page: its cover and label, and the artist's songs on it in track order.</summary>
public sealed record DiscographyAlbum(long ReleaseId, string Title, string Slug, DateOnly? ReleaseDate, string? CoverPath,
    Label? Label, IReadOnlyList<DiscographyTrack> Tracks);

public sealed record DiscographyTrack(int TrackNumber, string Title);

public static class Discography
{
    /// <summary>Albums whose tracks are read to find collaborators (newest first).</summary>
    public const int CollaboratorAlbums = 30;

    /// <summary>Other public artists credited on the same tracks, most shared tracks first.</summary>
    public static IReadOnlyList<Collaborator> Collaborators(int artistId, IReadOnlyList<DiscographyAlbum> albums,
        IReadOnlyDictionary<long, Release> releases, int max = 12) =>
        albums
            .Where(a => releases.ContainsKey(a.ReleaseId))
            .SelectMany(a =>
            {
                var numbers = a.Tracks.Select(t => t.TrackNumber).ToHashSet();
                return releases[a.ReleaseId].Tracks.Where(t => numbers.Contains(t.Number))
                    .SelectMany(t => t.Artists.Where(x => x.ArtistId != artistId).Select(x => (Track: (a.ReleaseId, t.Number), Artist: x)));
            })
            .GroupBy(x => x.Artist.ArtistId)
            .Select(g => new Collaborator(g.Key, g.First().Artist.Name.Trim(), g.Select(x => x.Track).Distinct().Count()))
            .OrderByDescending(c => c.SharedTracks)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .ToList();

    /// <summary>The artist's songs regrouped by album, newest album first.</summary>
    public static IReadOnlyList<DiscographyAlbum> Build(IEnumerable<ArtistSong> songs, ReleaseCatalog.Snapshot catalog) =>
        songs
            .SelectMany(s => s.Releases.Select(r => (Song: s, Release: r)))
            .GroupBy(x => x.Release.ReleaseId)
            .Select(g =>
            {
                var first = g.First().Release;
                catalog.Releases.TryGetValue(first.ReleaseId, out var summary);
                Label? label = null;
                if (summary is not null) catalog.Labels.TryGetValue(summary.LabelId, out label);
                var tracks = g.Select(x => new DiscographyTrack(x.Release.TrackNumber, x.Song.Title))
                    .DistinctBy(t => t.TrackNumber).OrderBy(t => t.TrackNumber).ToList();
                return new DiscographyAlbum(first.ReleaseId, first.Title, first.Slug, first.ReleaseDate, summary?.CoverPath, label, tracks);
            })
            .OrderByDescending(a => a.ReleaseDate ?? DateOnly.MinValue)
            .ThenBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
}

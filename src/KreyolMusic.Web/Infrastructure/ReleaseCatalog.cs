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
}

/// <summary>One album on an artist's page: its cover and label, and the artist's songs on it in track order.</summary>
public sealed record DiscographyAlbum(long ReleaseId, string Title, string Slug, DateOnly? ReleaseDate, string? CoverPath,
    Label? Label, IReadOnlyList<DiscographyTrack> Tracks);

public sealed record DiscographyTrack(int TrackNumber, string Title);

public static class Discography
{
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

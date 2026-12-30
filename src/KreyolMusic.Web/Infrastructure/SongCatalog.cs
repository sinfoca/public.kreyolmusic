using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using Microsoft.Extensions.Caching.Memory;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Every song that can go in a playlist and the artists who sing them, cached for ten minutes: the ideas, the
/// artist list and the search on the playlist edit page need no query of their own.</summary>
public sealed class SongCatalog(IMusicRepository music, IArtistRepository artists, IMemoryCache cache)
{
    /// <summary>An artist with their songs, each title once.</summary>
    public sealed record SongArtist(ArtistSummary Artist, IReadOnlyList<TrackHit> Songs);

    private sealed record Entry(TrackHit Song, string Title, string All);

    public sealed class Snapshot
    {
        private readonly IReadOnlyList<Entry> _songs;
        private readonly IReadOnlyList<(SongArtist Artist, string Name)> _names;

        /// <summary>By name.</summary>
        public IReadOnlyList<SongArtist> Artists { get; }

        internal Snapshot(IEnumerable<TrackHit> songs, IEnumerable<ArtistSummary> artists)
        {
            _songs = songs.Where(s => s.Playable)
                .Select(s => new Entry(s, SongSearch.Normalize(s.Title), SongSearch.Normalize(s.Title + " " + s.Artists))).ToList();
            // A song lists its artists' names with ", " between them. A name may hold a comma itself, so look for whole names.
            Artists = artists
                .Select(a => new SongArtist(a, _songs.Where(s => $", {s.Song.Artists}, ".Contains($", {a.Name}, ", StringComparison.Ordinal))
                    .DistinctBy(s => s.Title).Select(s => s.Song).ToList()))
                .Where(a => a.Songs.Count > 0)
                .OrderBy(a => a.Artist.Name, StringComparer.OrdinalIgnoreCase).ToList();
            _names = Artists.Select(a => (a, SongSearch.Normalize(a.Artist.Name))).ToList();
        }

        /// <summary>Artists with the most songs first, those with a photo before the others.</summary>
        public IReadOnlyList<SongArtist> TopArtists(int count) =>
            Artists.OrderBy(a => a.Artist.ImagePath is null).ThenByDescending(a => a.Songs.Count).Take(count).ToList();

        /// <summary>A mix with one song per artist. The same seed gives the same mix.</summary>
        public IReadOnlyList<TrackHit> Mix(int seed, int count)
        {
            var random = new Random(seed);
            var order = Artists.ToArray();
            random.Shuffle(order);
            var mix = order.Select(a => a.Songs[random.Next(a.Songs.Count)]).DistinctBy(s => s.TrackId).Take(count).ToList();
            // Few artists: fill up with other songs.
            return mix.Count == count ? mix
                : mix.Concat(_songs.Select(s => s.Song)).DistinctBy(s => s.TrackId).Take(count).ToList();
        }

        /// <summary>Closest matches first. Guesses at another spelling are only given when nothing matches as typed.</summary>
        public (IReadOnlyList<TrackHit> Songs, IReadOnlyList<SongArtist> Artists, bool Guessed) Find(string query, int songs, int artists)
        {
            var q = SongSearch.Normalize(query);
            var foundSongs = _songs
                // A match in the title alone comes before one that needs the artist's name.
                .Select(s => (s.Song, Score: Best(SongSearch.Score(q, s.Title), SongSearch.Score(q, s.All) + 10)))
                .Where(s => s.Score is not null).OrderBy(s => s.Score).ToList();
            var foundArtists = _names.Select(a => (a.Artist, Score: SongSearch.Score(q, a.Name)))
                .Where(a => a.Score is not null).OrderBy(a => a.Score).ToList();
            var guessed = !foundSongs.Any(s => s.Score < SongSearch.Guess) && !foundArtists.Any(a => a.Score < SongSearch.Guess);
            return (foundSongs.Where(s => guessed || s.Score < SongSearch.Guess).Take(songs).Select(s => s.Song).ToList(),
                foundArtists.Where(a => guessed || a.Score < SongSearch.Guess).Take(artists).Select(a => a.Artist).ToList(), guessed);
        }

        private static int? Best(int? a, int? b) => a is null ? b : b is null ? a : Math.Min(a.Value, b.Value);
    }

    public async Task<Snapshot> GetAsync(CancellationToken ct = default) =>
        (await cache.GetOrCreateAsync("song-catalog", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
            var people = new List<ArtistSummary>();
            for (var page = 1; ; page++)
            {
                var next = await artists.GetArtistsPageAsync(new ArtistListQuery(SiteUrls.GlobalSiteId, "en", Page: page, PageSize: 100), ct);
                people.AddRange(next.Items);
                if (!next.HasOlder || next.Items.Count == 0) break;
            }
            return new Snapshot(await music.GetAllTracksAsync(ct), people.DistinctBy(a => a.ArtistId));
        }))!;
}

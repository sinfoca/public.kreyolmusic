using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using Microsoft.Extensions.Caching.Memory;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Every song that can go in a playlist and the artists who sing them, cached for ten minutes: the ideas, the
/// artist list and the search on the playlist edit page, and the suggestions under the music search boxes, need no
/// query of their own.</summary>
public sealed class SongCatalog(IMusicRepository music, IArtistRepository artists, IMemoryCache cache)
{
    /// <summary>An artist with their songs, each title once.</summary>
    public sealed record SongArtist(ArtistSummary Artist, IReadOnlyList<TrackHit> Songs);

    /// <summary>What a search found. Guessed: nothing is written as typed, these are the closest.</summary>
    public sealed record Found(IReadOnlyList<TrackHit> Songs, IReadOnlyList<SongArtist> Artists,
        IReadOnlyList<ReleaseSummary> Albums, bool Guessed)
    {
        public bool Empty => Songs.Count + Artists.Count + Albums.Count == 0;
    }

    private sealed record Entry(TrackHit Song, string Title, string All);

    public sealed class Snapshot
    {
        private readonly IReadOnlyList<Entry> _songs;
        private readonly IReadOnlyList<(SongArtist Artist, string Name)> _names;
        private readonly IReadOnlyList<(SongArtist Artist, string Name)> _everyone;
        private readonly IReadOnlyList<(ReleaseSummary Album, string Title)> _albums;

        /// <summary>Those with songs, by name.</summary>
        public IReadOnlyList<SongArtist> Artists { get; }

        /// <summary>How many artists the directory lists, with or without songs.</summary>
        public int DirectoryCount => _everyone.Count;

        internal Snapshot(IEnumerable<TrackHit> songs, IEnumerable<ArtistSummary> artists, IEnumerable<ReleaseSummary> albums)
        {
            _songs = songs.Where(s => s.Playable)
                .Select(s => new Entry(s, SongSearch.Normalize(s.Title), SongSearch.Normalize(s.Title + " " + s.Artists))).ToList();
            // A song lists its artists' names with ", " between them. A name may hold a comma itself, so look for whole names.
            var everyone = artists
                .Select(a => new SongArtist(a, _songs.Where(s => $", {s.Song.Artists}, ".Contains($", {a.Name}, ", StringComparison.Ordinal))
                    .DistinctBy(s => s.Title).Select(s => s.Song).ToList()))
                .OrderBy(a => a.Artist.Name, StringComparer.OrdinalIgnoreCase).ToList();
            Artists = everyone.Where(a => a.Songs.Count > 0).ToList();
            _everyone = everyone.Select(a => (a, SongSearch.Normalize(a.Artist.Name))).ToList();
            _names = _everyone.Where(a => a.Artist.Songs.Count > 0).ToList();
            _albums = albums.Select(a => (a, SongSearch.Normalize(a.Title))).ToList();
        }

        /// <summary>Artists with the most songs first, those with a photo before the others.</summary>
        public IReadOnlyList<SongArtist> TopArtists(int count) =>
            Artists.OrderBy(a => a.Artist.ImagePath is null).ThenByDescending(a => a.Songs.Count).Take(count).ToList();

        /// <summary>A mix with one song per artist. The same seed gives the same mix.</summary>
        public IReadOnlyList<TrackHit> Mix(int seed, int count)
        {
            var mix = MixArtists(seed, count).Select(a => a.Song).ToList();
            // Few artists: fill up with other songs.
            return mix.Count == count ? mix
                : mix.Concat(_songs.Select(s => s.Song)).DistinctBy(s => s.TrackId).Take(count).ToList();
        }

        /// <summary>Artists in another order for every seed, each with one of their songs.</summary>
        public IReadOnlyList<(TrackHit Song, ArtistSummary Artist)> MixArtists(int seed, int count)
        {
            var random = new Random(seed);
            var order = Artists.ToArray();
            random.Shuffle(order);
            return order.Select(a => (Song: a.Songs[random.Next(a.Songs.Count)], a.Artist)).DistinctBy(a => a.Song.TrackId).Take(count).ToList();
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

        /// <summary>Songs, artists and albums for the music search boxes, closest first; every artist of the directory counts,
        /// even without songs. With a label only its songs and albums. Guesses as in <see cref="Find"/>.</summary>
        public Found Search(string query, int labelId, int songs, int artists, int albums)
        {
            var q = SongSearch.Normalize(query);
            var foundSongs = _songs.Where(s => labelId == 0 || s.Song.Release.LabelId == labelId)
                .Select(s => (Item: s, Score: Best(SongSearch.Score(q, s.Title), SongSearch.Score(q, s.All) + 10)))
                .Where(s => s.Score is not null).OrderBy(s => s.Score)
                // The same song is often on a compilation too.
                .DistinctBy(s => s.Item.All).ToList();
            var foundArtists = (labelId == 0 ? _everyone : []).Select(a => (a.Artist, Score: SongSearch.Score(q, a.Name)))
                .Where(a => a.Score is not null).OrderBy(a => a.Score).ThenByDescending(a => a.Artist.Songs.Count).ToList();
            var foundAlbums = _albums.Where(a => labelId == 0 || a.Album.LabelId == labelId)
                .Select(a => (a.Album, Score: SongSearch.Score(q, a.Title)))
                .Where(a => a.Score is not null).OrderBy(a => a.Score).ToList();
            var limit = foundSongs.Any(s => s.Score < SongSearch.Guess) || foundArtists.Any(a => a.Score < SongSearch.Guess)
                || foundAlbums.Any(a => a.Score < SongSearch.Guess) ? SongSearch.Guess : int.MaxValue;
            return new Found(foundSongs.Where(s => s.Score < limit).Take(songs).Select(s => s.Item.Song).ToList(),
                foundArtists.Where(a => a.Score < limit).Take(artists).Select(a => a.Artist).ToList(),
                foundAlbums.Where(a => a.Score < limit).Take(albums).Select(a => a.Album).ToList(), limit != SongSearch.Guess);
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
            return new Snapshot(await music.GetAllTracksAsync(ct), people.DistinctBy(a => a.ArtistId),
                await music.GetReleasesAsync(limit: 100_000, ct: ct));
        }))!;
}

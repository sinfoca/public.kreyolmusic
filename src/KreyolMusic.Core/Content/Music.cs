using System.Text.RegularExpressions;
using KreyolMusic.Core.Routing;
using Npgsql;
using NpgsqlTypes;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Content;

public sealed record Label(int LabelId, string Name, string? Description, string? LogoPath, int ReleaseCount)
{
    public string Slug => Music.SlugFor(Name, "label");
}

public sealed record ReleaseSummary(long ReleaseId, int LabelId, string Title, string? CoverPath, DateOnly? ReleaseDate)
{
    public string Slug => Music.SlugFor(Title, "release");
}

/// <summary>A public artist credited on a track, linked to their profile.</summary>
public sealed record TrackArtist(int ArtistId, string Name, bool IsFeatured)
{
    public string Slug => Artists.SlugFor(Name);
}

/// <summary>A track on a release. Number is its position (1-based), which ?track= uses.</summary>
public sealed record Track(int TrackId, int Number, string Title, int? DurationSeconds, string? YouTubeId,
    string? ListenUrl, IReadOnlyList<TrackArtist> Artists);

public sealed record Release
{
    public required long ReleaseId { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }
    public string? CoverPath { get; init; }
    public DateOnly? ReleaseDate { get; init; }
    public required Label Label { get; init; }

    /// <summary>A YouTube playlist or album link, when it is one.</summary>
    public string? ListenUrl { get; init; }
    public IReadOnlyList<Track> Tracks { get; init; } = [];
    public string Slug => Music.SlugFor(Title, "release");
}

public static partial class Music
{
    public static string SlugFor(string title, string fallback) => Slug.From(title, fallback);

    /// <summary>Some release dates were typed as year 7 or 20; treat anything before 1900 as unknown.</summary>
    public static DateOnly? CleanDate(DateOnly? d) => d is { Year: >= 1900 } ? d : null;

    /// <summary>The video id from youtu.be/{id}, youtube.com/watch?v={id}, /embed/{id} or /shorts/{id}.</summary>
    public static string? YouTubeId(string? url)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp)
            return null;
        var host = u.Host.ToLowerInvariant();
        string? id = null;
        if (host == "youtu.be") id = u.AbsolutePath.Trim('/').Split('/')[0];
        else if (host is "youtube.com" or "www.youtube.com" or "m.youtube.com" or "music.youtube.com")
        {
            var path = u.AbsolutePath;
            if (path == "/watch") id = QueryValue(u.Query, "v");
            else if (path.StartsWith("/embed/") || path.StartsWith("/shorts/") || path.StartsWith("/live/"))
                id = path.Split('/', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1);
        }
        return id is not null && VideoId().IsMatch(id) ? id : null;
    }

    /// <summary>Keeps YouTube links only (the only platform the catalogue uses), as a clean https URL.</summary>
    public static string? ListenUrl(string? url)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp)
            return null;
        var host = u.Host.ToLowerInvariant();
        if (host != "youtu.be" && host != "youtube.com" && !host.EndsWith(".youtube.com")) return null;
        if (u.AbsolutePath.Trim('/').Length == 0) return null;
        return new UriBuilder(u) { Scheme = "https", Port = -1 }.Uri.AbsoluteUri;
    }

    /// <summary>"3:55", or "1:02:07" for long tracks.</summary>
    public static string? Duration(int? seconds)
    {
        if (seconds is not > 0) return null;
        var t = TimeSpan.FromSeconds(seconds.Value);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    /// <summary>ISO 8601 duration for JSON-LD ("PT3M55S").</summary>
    public static string? IsoDuration(int? seconds) =>
        seconds is > 0 ? System.Xml.XmlConvert.ToString(TimeSpan.FromSeconds(seconds.Value)) : null;

    /// <summary>Label and release descriptions are plain text: blank lines become paragraphs, single lines breaks.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Paragraphs(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        return BlankLines().Split(text.Replace("\r\n", "\n").Trim())
            .Select(p => (IReadOnlyList<string>)p.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList())
            .Where(p => p.Count > 0)
            .ToList();
    }

    private static string? QueryValue(string query, string key) =>
        query.TrimStart('?').Split('&').Select(p => p.Split('=', 2))
            .FirstOrDefault(p => p.Length == 2 && p[0] == key)?[1];

    [GeneratedRegex("^[A-Za-z0-9_-]{11}$")]
    private static partial Regex VideoId();

    [GeneratedRegex(@"\n\s*\n")]
    private static partial Regex BlankLines();
}

public interface IMusicRepository
{
    /// <summary>Active labels in display order, with their public release counts.</summary>
    Task<IReadOnlyList<Label>> GetLabelsAsync(CancellationToken ct = default);

    /// <summary>Public releases, newest first. labelId 0 = every label. featuredOn = only releases whose
    /// featuring window includes that day.</summary>
    Task<IReadOnlyList<ReleaseSummary>> GetReleasesAsync(int labelId = 0, DateOnly? featuredOn = null, int limit = 500,
        CancellationToken ct = default);

    Task<Release?> GetReleaseAsync(long releaseId, CancellationToken ct = default);

    /// <summary>Public releases whose title, a track title or a credited artist contains the search text.</summary>
    Task<IReadOnlyList<ReleaseSummary>> SearchReleasesAsync(string search, int limit, CancellationToken ct = default);

    /// <summary>Active tracks of public releases whose title or a credited public artist contains the search text,
    /// title matches first. labelId 0 = every label.</summary>
    Task<IReadOnlyList<TrackHit>> SearchTracksAsync(string search, int labelId, int limit, CancellationToken ct = default);

    /// <summary>Every active track of a public release, newest release first.</summary>
    Task<IReadOnlyList<TrackHit>> GetAllTracksAsync(CancellationToken ct = default);
}

/// <summary>A track found by the music search, with its album. Number is its place on the album page.</summary>
public sealed record TrackHit(int TrackId, string Title, int Number, int? DurationSeconds, bool Playable, string? Artists,
    ReleaseSummary Release)
{
    public string? YouTubeId { get; init; }
}

/// <summary>A release is public when it and its label are active ('ac'); tracks likewise.</summary>
public sealed class NpgsqlMusicRepository(NpgsqlDataSource db) : IMusicRepository
{
    public async Task<IReadOnlyList<Label>> GetLabelsAsync(CancellationToken ct = default)
    {
        await using var cmd = Call(db, "public.fn_public_label_list");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<Label>();
        while (await r.ReadAsync(ct))
            list.Add(new Label(r.GetInt32(0), r.GetString(1), Str(r, 2)?.Trim(), Str(r, 3), (int)r.GetInt64(4)));
        return list;
    }

    public async Task<IReadOnlyList<ReleaseSummary>> GetReleasesAsync(int labelId = 0, DateOnly? featuredOn = null,
        int limit = 500, CancellationToken ct = default)
    {
        // A null day means "not only featured releases".
        await using var cmd = Call(db, "public.fn_public_release_list", P("p_label_id", labelId),
            P("p_featured_on", NpgsqlDbType.Date, featuredOn), P("p_limit", limit));
        return await ReadSummariesAsync(cmd, ct);
    }

    public async Task<IReadOnlyList<ReleaseSummary>> SearchReleasesAsync(string search, int limit, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "public.fn_public_release_search",
            P("p_pattern", NewsTaxonomy.LikePattern(search)), P("p_limit", limit));
        return await ReadSummariesAsync(cmd, ct);
    }

    public Task<IReadOnlyList<TrackHit>> SearchTracksAsync(string search, int labelId, int limit, CancellationToken ct = default) =>
        FindTracksAsync(NewsTaxonomy.LikePattern(search), labelId, limit, ct);

    public Task<IReadOnlyList<TrackHit>> GetAllTracksAsync(CancellationToken ct = default) => FindTracksAsync("%", 0, 100_000, ct);

    private async Task<IReadOnlyList<TrackHit>> FindTracksAsync(string pattern, int labelId, int limit, CancellationToken ct)
    {
        await using var cmd = Call(db, "public.fn_public_track_search",
            P("p_pattern", pattern), P("p_label_id", labelId), P("p_limit", limit));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<TrackHit>();
        while (await r.ReadAsync(ct))
            list.Add(ReadTrackHit(r));
        return list;
    }

    /// <summary>A row with the columns of fn_public_track_search.</summary>
    internal static TrackHit ReadTrackHit(NpgsqlDataReader r) =>
        new(r.GetInt32(0), r.GetString(1), r.GetInt32(2), r.IsDBNull(3) ? null : r.GetInt32(3),
            Music.YouTubeId(Str(r, 4)) is not null, Str(r, 5),
            new ReleaseSummary(r.GetInt64(6), r.GetInt32(10), r.GetString(7), Str(r, 8),
                Music.CleanDate(r.IsDBNull(9) ? null : r.GetFieldValue<DateOnly>(9))))
        { YouTubeId = Music.YouTubeId(Str(r, 4)) };

    private static async Task<IReadOnlyList<ReleaseSummary>> ReadSummariesAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ReleaseSummary>();
        while (await r.ReadAsync(ct))
            list.Add(new ReleaseSummary(r.GetInt64(0), r.GetInt32(1), r.GetString(2), Str(r, 3),
                Music.CleanDate(r.IsDBNull(4) ? null : r.GetFieldValue<DateOnly>(4))));
        return list;
    }

    public async Task<Release?> GetReleaseAsync(long releaseId, CancellationToken ct = default)
    {
        Release release;
        int labelId;
        await using (var cmd = Call(db, "public.fn_public_release_item", P("p_release_id", releaseId)))
        {
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            labelId = r.GetInt32(6);
            release = new Release
            {
                ReleaseId = r.GetInt64(0),
                Title = r.GetString(1),
                Description = Str(r, 2)?.Trim(),
                CoverPath = Str(r, 3),
                ReleaseDate = Music.CleanDate(r.IsDBNull(4) ? null : r.GetFieldValue<DateOnly>(4)),
                ListenUrl = Music.ListenUrl(Str(r, 5)),
                Label = null!,
            };
        }
        var label = (await GetLabelsAsync(ct)).First(l => l.LabelId == labelId);

        // Tracks in order, numbered; credited artists only when their profile is public.
        await using var tc = Call(db, "public.fn_public_release_track_list", P("p_release_id", releaseId));
        await using var tr = await tc.ExecuteReaderAsync(ct);
        var tracks = new List<Track>();
        while (await tr.ReadAsync(ct))
        {
            var id = tr.GetInt32(0);
            if (tracks.Count == 0 || tracks[^1].TrackId != id)
            {
                var url = Str(tr, 3);
                tracks.Add(new Track(id, tracks.Count + 1, tr.GetString(1), tr.IsDBNull(2) ? null : tr.GetInt32(2),
                    Music.YouTubeId(url), Music.ListenUrl(url), new List<TrackArtist>()));
            }
            if (!tr.IsDBNull(4) && tracks[^1].Artists is List<TrackArtist> credits && credits.All(c => c.ArtistId != tr.GetInt32(4)))
                credits.Add(new TrackArtist(tr.GetInt32(4), tr.GetString(5), tr.GetBoolean(6)));
        }
        return release with { Label = label, Tracks = tracks };
    }

    private static string? Str(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}

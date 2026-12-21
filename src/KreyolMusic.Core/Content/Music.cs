using System.Text.RegularExpressions;
using KreyolMusic.Core.Routing;
using Npgsql;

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
}

/// <summary>A release is public when it and its label are active ('ac'); tracks likewise.</summary>
public sealed class NpgsqlMusicRepository(NpgsqlDataSource db) : IMusicRepository
{
    internal const string PublicRelease =
        "rel.release_status = 'ac' and exists (select 1 from public.tlabel lb where lb.label_id = rel.label_id and lb.label_status = 'ac')";

    public async Task<IReadOnlyList<Label>> GetLabelsAsync(CancellationToken ct = default)
    {
        const string sql = $"""
            select l.label_id, btrim(l.label_name), l.label_desc, l.label_logo_url,
                   (select count(*) from public.trelease rel where rel.label_id = l.label_id and {PublicRelease})
            from public.tlabel l
            where l.label_status = 'ac'
            order by l.label_order nulls last, l.label_id
            """;
        await using var cmd = db.CreateCommand(sql);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<Label>();
        while (await r.ReadAsync(ct))
            list.Add(new Label(r.GetInt32(0), r.GetString(1), Str(r, 2)?.Trim(), Str(r, 3), (int)r.GetInt64(4)));
        return list;
    }

    public async Task<IReadOnlyList<ReleaseSummary>> GetReleasesAsync(int labelId = 0, DateOnly? featuredOn = null,
        int limit = 500, CancellationToken ct = default)
    {
        const string sql = $"""
            select rel.release_id, rel.label_id::int, btrim(rel.release_title), rel.release_cover_url, rel.release_date
            from public.trelease rel
            where {PublicRelease}
              and (@label = 0 or rel.label_id = @label)
              and (not @featured or (rel.release_featuring_start_date <= @day and rel.release_featuring_end_date >= @day))
            order by case when @featured then rel.release_featuring_start_date end desc nulls last,
                     case when rel.release_date >= date '1900-01-01' then rel.release_date end desc nulls last,
                     rel.release_id desc
            limit @limit
            """;
        await using var cmd = db.CreateCommand(sql);
        cmd.Parameters.AddWithValue("label", labelId);
        cmd.Parameters.AddWithValue("featured", featuredOn is not null);
        cmd.Parameters.AddWithValue("day", featuredOn ?? DateOnly.MinValue);
        cmd.Parameters.AddWithValue("limit", limit);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ReleaseSummary>();
        while (await r.ReadAsync(ct))
            list.Add(new ReleaseSummary(r.GetInt64(0), r.GetInt32(1), r.GetString(2), Str(r, 3),
                Music.CleanDate(r.IsDBNull(4) ? null : r.GetFieldValue<DateOnly>(4))));
        return list;
    }

    public async Task<Release?> GetReleaseAsync(long releaseId, CancellationToken ct = default)
    {
        const string sql = $"""
            select rel.release_id, btrim(rel.release_title), rel.release_desc, rel.release_cover_url, rel.release_date,
                   rel.release_primary_url, rel.label_id::int
            from public.trelease rel
            where rel.release_id = @id and {PublicRelease}
            """;
        Release release;
        int labelId;
        await using (var cmd = db.CreateCommand(sql))
        {
            cmd.Parameters.AddWithValue("id", releaseId);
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
        var tracksSql = $"""
            select t.track_id, btrim(t.track_title), t.track_duration_seconds, t.track_external_platform_url1,
                   a.artist_id::int, btrim(a.artist_name), coalesce(ta.is_featured, false)
            from public.ttrack t
            left join public.ttrackartist ta on ta.track_id = t.track_id
            left join public.tartist a on a.artist_id = ta.artist_id and {NpgsqlArtistRepository.PublicArtist}
            where t.release_id = @id and t.track_status = 'ac' and btrim(coalesce(t.track_title, '')) <> ''
            order by t.track_id, coalesce(ta.is_featured, false), ta.ta_id
            """;
        await using var tc = db.CreateCommand(tracksSql);
        tc.Parameters.AddWithValue("id", releaseId);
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

using KreyolMusic.Core.Routing;
using Npgsql;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Content;

/// <summary>A radio show or podcast (tshow) in a list.</summary>
public sealed record ShowSummary(int ShowId, int SiteId, string? Type, string Title, string? Description,
    string? CoverPath, string? Language, int EpisodeCount)
{
    public string Slug => Shows.SlugFor(Title);
}

/// <summary>The host's artist profile. ProfileIsPublic says whether /artists/{id} exists for it.</summary>
public sealed record ShowHost(int ArtistId, string Name, string? ImagePath, string? Position, bool ProfileIsPublic)
{
    public string Slug => Artists.SlugFor(Name);
}

public sealed record Episode(int EpisodeId, string Title, string? Description, int? Number, int? Season,
    string? AudioUrl, string? YouTubeId, string? VideoUrl, string? CoverPath, DateTime? PublishedAt, int? DurationSeconds);

public sealed record Show(ShowSummary Summary, string? ExternalUrl, ShowHost? Host, IReadOnlyList<Episode> Episodes);

public interface IShowRepository
{
    /// <summary>Active shows of a culture (siteId &gt; 0) or of every culture (0).</summary>
    Task<IReadOnlyList<ShowSummary>> GetShowsAsync(int siteId, CancellationToken ct = default);

    Task<Show?> GetShowAsync(int showId, CancellationToken ct = default);
}

public static class Shows
{
    public static string SlugFor(string title) => Slug.From(title, "show");

    /// <summary>"Radio Show" → "radio-show", for CSS and filtering; null when unknown.</summary>
    public static string? TypeKey(string? type) => string.IsNullOrWhiteSpace(type) ? null : Slug.From(type, "");

    /// <summary>Only http(s) audio and video links are used.</summary>
    internal static string? SafeUrl(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)
            ? u.AbsoluteUri : null;
}

public sealed class NpgsqlShowRepository(NpgsqlDataSource db) : IShowRepository
{
    public async Task<IReadOnlyList<ShowSummary>> GetShowsAsync(int siteId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "public.fn_public_show_list", P("p_site_id", siteId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ShowSummary>();
        while (await r.ReadAsync(ct))
            list.Add(new ShowSummary(r.GetInt32(0), r.GetInt32(1), Str(r, 2), r.GetString(3), Str(r, 4), Str(r, 5), Str(r, 6),
                (int)r.GetInt64(7)));
        return list;
    }

    public async Task<Show?> GetShowAsync(int showId, CancellationToken ct = default)
    {
        ShowSummary summary;
        string? url;
        ShowHost? host = null;
        await using (var cmd = Call(db, "public.fn_public_show_item", P("p_show_id", showId)))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) return null;
            summary = new ShowSummary(r.GetInt32(0), r.GetInt32(1), Str(r, 2), r.GetString(3), Str(r, 4), Str(r, 5), Str(r, 6), 0);
            url = Shows.SafeUrl(Str(r, 7));
            if (!r.IsDBNull(8))
                host = new ShowHost(r.GetInt32(8), r.GetString(9), Str(r, 10), Str(r, 11), r.GetBoolean(12));
        }

        var episodes = new List<Episode>();
        await using (var cmd = Call(db, "public.fn_public_show_episode_list", P("p_show_id", showId)))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                var video = Shows.SafeUrl(Str(r, 6));
                episodes.Add(new Episode(r.GetInt32(0), r.GetString(1), Str(r, 2),
                    r.IsDBNull(3) ? null : r.GetInt32(3), r.IsDBNull(4) ? null : r.GetInt32(4),
                    Shows.SafeUrl(Str(r, 5)), Music.YouTubeId(video), video, Str(r, 7),
                    r.IsDBNull(8) ? null : r.GetDateTime(8), r.IsDBNull(9) ? null : r.GetInt32(9)));
            }
        }
        return new Show(summary with { EpisodeCount = episodes.Count }, url, host, episodes);
    }

    private static string? Str(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}

using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using Npgsql;
using NpgsqlTypes;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Playlists;

public static class PlaylistRules
{
    public const int MaxTitle = 80;
    public const int MaxDescription = 300;
    public const int MaxTracks = 100;
    public const int MaxPlaylists = 50;

    /// <summary>Anyone with the link can open and play it.</summary>
    public const string Shared = "link";
    /// <summary>Only its owner can open it.</summary>
    public const string Private = "private";

    /// <summary>Not looked at yet: works by link, but is not on the public list or in search engines.</summary>
    public const string New = "new";
    /// <summary>Approved for the public Playlists page.</summary>
    public const string Listed = "listed";
    /// <summary>Taken down by a moderator.</summary>
    public const string Hidden = "hidden";

    public static bool IsReview(string? value) => value is New or Listed or Hidden;
}

/// <summary>A fan's playlist. Covers holds up to four album covers, for its picture.</summary>
public sealed record Playlist(long PlaylistId, string Title, string? Description, string Visibility, string Review,
    string OwnerName, DateTimeOffset UpdatedAt, int TrackCount, IReadOnlyList<string> Covers)
{
    /// <summary>Whether the visitor who asked owns it.</summary>
    public bool IsMine { get; init; }
    /// <summary>Whether the song that was asked about is already in it (MineAsync only).</summary>
    public bool HasTrack { get; init; }
    /// <summary>For moderators only.</summary>
    public string? OwnerEmail { get; init; }

    public string Slug => Routing.Slug.From(Title, "playlist");
    public bool IsShared => Visibility == PlaylistRules.Shared && Review != PlaylistRules.Hidden;
}

/// <summary>A song in a playlist. YouTubeId is null when its link can't be played on the page.</summary>
public sealed record PlaylistTrack(int TrackId, string Title, int? DurationSeconds, string? YouTubeId, string? Artists,
    ReleaseSummary Release);

public enum PlaylistOutcome { Ok, Already, Full, TooMany, Invalid, NotAllowed, NotFound }

public interface IPlaylistStore
{
    /// <summary>A member's own playlists, last changed first.</summary>
    Task<IReadOnlyList<Playlist>> MineAsync(Guid memberId, int? trackId = null, CancellationToken ct = default);

    /// <summary>Null when it doesn't exist or this viewer may not open it.</summary>
    Task<Playlist?> GetAsync(long playlistId, Guid? viewer, CancellationToken ct = default);
    Task<IReadOnlyList<PlaylistTrack>> TracksAsync(long playlistId, CancellationToken ct = default);

    /// <summary>A song that can be added to a playlist, or null.</summary>
    Task<PlaylistTrack?> GetTrackAsync(int trackId, CancellationToken ct = default);

    /// <summary>The approved playlists, last changed first.</summary>
    Task<IReadOnlyList<Playlist>> ListedAsync(int limit, CancellationToken ct = default);

    Task<(long? PlaylistId, PlaylistOutcome Outcome)> SaveAsync(Guid memberId, long? playlistId, string? title,
        string? description, bool shared, DateTimeOffset now, CancellationToken ct = default);
    /// <summary>Makes the member a new playlist from the songs they picked on one they can open.</summary>
    Task<(long? PlaylistId, PlaylistOutcome Outcome)> CopyAsync(Guid memberId, long sourceId, string? title, int[] trackIds,
        DateTimeOffset now, CancellationToken ct = default);
    Task<bool> DeleteAsync(Guid memberId, long playlistId, CancellationToken ct = default);
    Task<PlaylistOutcome> AddTrackAsync(Guid memberId, long playlistId, int trackId, DateTimeOffset now, CancellationToken ct = default);
    Task<bool> RemoveTrackAsync(Guid memberId, long playlistId, int trackId, DateTimeOffset now, CancellationToken ct = default);
    Task<bool> MoveTrackAsync(Guid memberId, long playlistId, int trackId, bool up, DateTimeOffset now, CancellationToken ct = default);

    Task<IReadOnlyList<Playlist>> ForModerationAsync(string review, int limit, CancellationToken ct = default);
    /// <summary>False when the member is not a moderator or the playlist doesn't exist.</summary>
    Task<bool> SetReviewAsync(Guid moderatorId, long playlistId, string review, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>The member's playlists as JSON, for their data download.</summary>
    Task<string> ExportAsync(Guid memberId, CancellationToken ct = default);
}

/// <summary>IPlaylistStore over fans.fn_public_playlist_* (database/fans/023_playlists.sql).</summary>
public sealed class NpgsqlPlaylistStore(NpgsqlDataSource db) : IPlaylistStore
{
    public async Task<IReadOnlyList<Playlist>> MineAsync(Guid memberId, int? trackId = null, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_playlist_mine", P("p_member_id", memberId),
            P("p_track_id", NpgsqlDbType.Integer, trackId));
        return await ReadAsync(cmd, (r, p) => p with { IsMine = true, HasTrack = r.GetBoolean(9) }, ct);
    }

    public async Task<Playlist?> GetAsync(long playlistId, Guid? viewer, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_playlist_item", P("p_playlist_id", playlistId),
            P("p_viewer", NpgsqlDbType.Uuid, viewer));
        return (await ReadAsync(cmd, (r, p) => p with { IsMine = r.GetBoolean(9) }, ct)).FirstOrDefault();
    }

    public async Task<IReadOnlyList<Playlist>> ListedAsync(int limit, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_playlist_list", P("p_limit", limit));
        return await ReadAsync(cmd, (_, p) => p, ct);
    }

    public async Task<IReadOnlyList<Playlist>> ForModerationAsync(string review, int limit, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_playlist_moderation_list", P("p_review", review), P("p_limit", limit));
        return await ReadAsync(cmd, (r, p) => p with { OwnerEmail = r.GetString(9) }, ct);
    }

    public async Task<IReadOnlyList<PlaylistTrack>> TracksAsync(long playlistId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_playlist_track_list", P("p_playlist_id", playlistId));
        return await ReadTracksAsync(cmd, ct);
    }

    public async Task<PlaylistTrack?> GetTrackAsync(int trackId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_playlist_track_item", P("p_track_id", trackId));
        // The database only knows that the song has a link; it must also be one the page can play.
        return (await ReadTracksAsync(cmd, ct)).FirstOrDefault(t => t.YouTubeId is not null);
    }

    public async Task<(long? PlaylistId, PlaylistOutcome Outcome)> SaveAsync(Guid memberId, long? playlistId, string? title,
        string? description, bool shared, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_playlist_save", P("p_member_id", memberId),
            P("p_playlist_id", NpgsqlDbType.Bigint, playlistId), P("p_title", NpgsqlDbType.Text, title),
            // Browsers send line breaks as two characters, which would count twice against the limit.
            P("p_description", NpgsqlDbType.Text, description?.ReplaceLineEndings("\n")),
            P("p_visibility", shared ? PlaylistRules.Shared : PlaylistRules.Private), P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return (null, PlaylistOutcome.Invalid);
        return (r.IsDBNull(0) ? null : r.GetInt64(0), Outcome(r.GetString(1)));
    }

    public async Task<(long? PlaylistId, PlaylistOutcome Outcome)> CopyAsync(Guid memberId, long sourceId, string? title,
        int[] trackIds, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_playlist_copy", P("p_member_id", memberId), P("p_source_id", sourceId),
            P("p_title", NpgsqlDbType.Text, title), P("p_track_ids", trackIds), P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return (null, PlaylistOutcome.Invalid);
        return (r.IsDBNull(0) ? null : r.GetInt64(0), Outcome(r.GetString(1)));
    }

    public async Task<bool> DeleteAsync(Guid memberId, long playlistId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_playlist_delete", P("p_member_id", memberId), P("p_playlist_id", playlistId));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<PlaylistOutcome> AddTrackAsync(Guid memberId, long playlistId, int trackId, DateTimeOffset now,
        CancellationToken ct = default)
    {
        if (await GetTrackAsync(trackId, ct) is null) return PlaylistOutcome.NotFound;
        await using var cmd = Call(db, "fans.fn_public_playlist_track_add", P("p_member_id", memberId),
            P("p_playlist_id", playlistId), P("p_track_id", trackId), P("p_now", now));
        return Outcome(await cmd.ExecuteScalarAsync(ct) as string);
    }

    public async Task<bool> RemoveTrackAsync(Guid memberId, long playlistId, int trackId, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_playlist_track_remove", P("p_member_id", memberId),
            P("p_playlist_id", playlistId), P("p_track_id", trackId), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<bool> MoveTrackAsync(Guid memberId, long playlistId, int trackId, bool up, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_playlist_track_move", P("p_member_id", memberId),
            P("p_playlist_id", playlistId), P("p_track_id", trackId), P("p_up", up), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<bool> SetReviewAsync(Guid moderatorId, long playlistId, string review, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_playlist_review_set", P("p_moderator_id", moderatorId),
            P("p_playlist_id", playlistId), P("p_review", review), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<string> ExportAsync(Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_playlist_export", P("p_member_id", memberId));
        return await cmd.ExecuteScalarAsync(ct) as string ?? "[]";
    }

    private static PlaylistOutcome Outcome(string? value) => value switch
    {
        "ok" => PlaylistOutcome.Ok,
        "already" => PlaylistOutcome.Already,
        "full" => PlaylistOutcome.Full,
        "too_many" => PlaylistOutcome.TooMany,
        "not_allowed" => PlaylistOutcome.NotAllowed,
        "not_found" => PlaylistOutcome.NotFound,
        _ => PlaylistOutcome.Invalid,
    };

    private static async Task<List<Playlist>> ReadAsync(NpgsqlCommand cmd, Func<NpgsqlDataReader, Playlist, Playlist> extra,
        CancellationToken ct)
    {
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<Playlist>();
        while (await r.ReadAsync(ct))
            list.Add(extra(r, new Playlist(r.GetInt64(0), r.GetString(1), Str(r, 2), r.GetString(3), r.GetString(4),
                Str(r, 5) ?? "—", r.GetFieldValue<DateTimeOffset>(6), r.GetInt32(7), r.GetFieldValue<string[]>(8))));
        return list;
    }

    private static async Task<List<PlaylistTrack>> ReadTracksAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<PlaylistTrack>();
        while (await r.ReadAsync(ct))
            list.Add(new PlaylistTrack(r.GetInt32(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetInt32(2),
                Music.YouTubeId(Str(r, 3)), Str(r, 4),
                new ReleaseSummary(r.GetInt64(5), r.IsDBNull(8) ? 0 : r.GetInt32(8), r.GetString(6), Str(r, 7), null)));
        return list;
    }

    private static string? Str(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}

using Npgsql;
using NpgsqlTypes;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Social;

public static class NotificationKind
{
    /// <summary>Someone replied to the fan's thread.</summary>
    public const string Reply = "reply";
    /// <summary>Someone replied in a thread the fan replied to.</summary>
    public const string Also = "also";
    public const string Playlist = "playlist";
    public const string Reaction = "reaction";
    public const string Follow = "follow";
    /// <summary>A fan they follow started a thread.</summary>
    public const string Thread = "thread";
    /// <summary>Their replies now go live at once.</summary>
    public const string Trusted = "trusted";

    /// <summary>The ones worth an email of their own.</summary>
    public static bool IsReply(string kind) => kind is Reply or Also or Playlist;
}

/// <summary>A line under the bell. ActorId is null only for Trusted. Others: how many more fans reacted. Title: the thread or
/// playlist. Quote: what was written.</summary>
public sealed record Notification(long Id, string Kind, Guid? ActorId, string ActorName, int Others, string? TargetType, long? TargetId,
    string? Title, string? Quote, long? CommentId, DateTimeOffset At, bool Seen, bool CanFollowBack);

/// <summary>What a fan lets others see. By default the page is open and shows their name, photo and live posts only.</summary>
public sealed record FanPageSettings(bool IsOpen = true, bool CanFollow = true, bool ShowCulture = false, bool ShowGenres = false,
    bool ShowArtists = false, bool ShowPlaylists = false);

/// <summary>A fan's page as one viewer finds it. MayFollow: the Follow button works for them.</summary>
public sealed record FanPage(Guid MemberId, string Name, int? SiteId, DateTimeOffset JoinedAt, IReadOnlyList<string> Genres, int Followers,
    int Follows, FanPageSettings Settings, bool IsFollowing, bool IsBlocked, bool MayFollow);

/// <summary>A live thread of a fan, or their reply in one (CommentId).</summary>
public sealed record FanPost(long ThreadId, long? CommentId, string Title, string Body, DateTimeOffset At);

public sealed record BlockedFan(Guid MemberId, string Name);

/// <summary>What a report is about: whose it is, and the text.</summary>
public sealed record ReportSubject(Guid FanId, string Name, string? Text);

public static class ReportReason
{
    public static readonly IReadOnlyList<string> All = ["insult", "spam", "scam", "private", "other"];
}

public static class TrustMode
{
    public const string Auto = "auto", Always = "always", Never = "never";
}

/// <summary>Whether a fan's replies wait for approval. Mode: what an admin chose. Earned: what "auto" gives today.</summary>
public sealed record FanTrust(string Mode, bool Earned, DateTimeOffset? Since, int Approved, int Followers)
{
    public bool IsLive => Mode == TrustMode.Never || Mode == TrustMode.Auto && Earned;
}

/// <summary>What fans do with each other: notifications, pages, following, blocking and reporting, and what the team checks
/// afterwards.</summary>
public interface IFanConnectionStore
{
    Task<int> CountUnseenAsync(Guid memberId, CancellationToken ct = default);
    /// <summary>Latest first. With since: only what came after it and wasn't seen yet.</summary>
    Task<IReadOnlyList<Notification>> NotificationsAsync(Guid memberId, int limit, DateTimeOffset? since = null, CancellationToken ct = default);
    /// <summary>Marks one line, those about one thread or playlist, or all of them as seen.</summary>
    Task MarkSeenAsync(Guid memberId, DateTimeOffset now, long? id = null, string? targetType = null, long? targetId = null, CancellationToken ct = default);

    /// <summary>Null for a fan who isn't active, or whose page is closed (its owner still gets it).</summary>
    Task<FanPage?> GetPageAsync(Guid memberId, Guid? viewer, CancellationToken ct = default);
    Task SavePageAsync(Guid memberId, FanPageSettings settings, DateTimeOffset now, CancellationToken ct = default);
    Task<IReadOnlyList<FanPost>> PostsAsync(Guid memberId, int limit, CancellationToken ct = default);
    /// <summary>Which of these fans have an open page, so their names can link to it.</summary>
    Task<IReadOnlySet<Guid>> OpenPagesAsync(IEnumerable<Guid> memberIds, CancellationToken ct = default);

    /// <summary>False when that fan can't be followed.</summary>
    Task<bool> FollowAsync(Guid memberId, Guid fanId, bool follow, DateTimeOffset now, CancellationToken ct = default);
    Task<bool> BlockAsync(Guid memberId, Guid fanId, bool block, DateTimeOffset now, CancellationToken ct = default);
    Task<IReadOnlyList<BlockedFan>> BlockedAsync(Guid memberId, CancellationToken ct = default);

    /// <summary>kind: "comment", "thread" (itemId) or "fan" (fanId). Null when there is nothing live to report, or it is the fan's own.</summary>
    Task<ReportSubject?> ReportSubjectAsync(Guid memberId, string kind, long itemId, Guid? fanId, CancellationToken ct = default);
    Task<bool> ReportAsync(Guid memberId, string kind, long itemId, Guid? fanId, string reason, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>JSON for the fan's data download.</summary>
    Task<string> ExportAsync(Guid memberId, CancellationToken ct = default);

    /// <summary>For the team: live replies nobody read yet and everything reported, the most reported first. Empty for anyone else.</summary>
    Task<IReadOnlyList<ModerationItem>> ToCheckAsync(Guid actorId, int limit, CancellationToken ct = default);
    Task<int> CountToCheckAsync(Guid actorId, CancellationToken ct = default);
    /// <summary>It was read and stays: ok, not_allowed or not_found.</summary>
    Task<string> CheckedAsync(Guid actorId, string kind, long itemId, Guid? fanId, DateTimeOffset now, CancellationToken ct = default);

    Task<FanTrust?> GetTrustAsync(Guid actorId, Guid memberId, DateTimeOffset now, CancellationToken ct = default);
    /// <summary>ok, not_allowed, invalid or not_found.</summary>
    Task<string> SetTrustAsync(Guid actorId, Guid memberId, string? mode, DateTimeOffset now, CancellationToken ct = default);
}

/// <summary>IFanConnectionStore over database/fans/041_fan_connections.sql.</summary>
public sealed class NpgsqlFanConnectionStore(NpgsqlDataSource db) : IFanConnectionStore
{
    public async Task<int> CountUnseenAsync(Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_notification_count", P("p_member_id", memberId));
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<IReadOnlyList<Notification>> NotificationsAsync(Guid memberId, int limit, DateTimeOffset? since = null, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_notification_list", P("p_member_id", memberId),
            P("p_since", NpgsqlDbType.TimestampTz, since), P("p_limit", limit));
        return await ListAsync(cmd, r => new Notification(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetGuid(2), r.GetString(3),
            r.GetInt32(4), Text(r, 5), Long(r, 6), Text(r, 7), Text(r, 8), Long(r, 9), r.GetFieldValue<DateTimeOffset>(10), r.GetBoolean(11),
            r.GetBoolean(12)), ct);
    }

    public async Task MarkSeenAsync(Guid memberId, DateTimeOffset now, long? id = null, string? targetType = null, long? targetId = null,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_notification_seen", P("p_member_id", memberId), P("p_id", NpgsqlDbType.Bigint, id),
            P("p_target_type", NpgsqlDbType.Text, targetType), P("p_target_id", NpgsqlDbType.Bigint, targetId), P("p_now", now));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<FanPage?> GetPageAsync(Guid memberId, Guid? viewer, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_page_get", P("p_member_id", memberId), P("p_viewer", NpgsqlDbType.Uuid, viewer));
        return (await ListAsync(cmd, r => new FanPage(r.GetGuid(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetInt32(2),
            r.GetFieldValue<DateTimeOffset>(3), r.GetFieldValue<string[]>(4), r.GetInt32(5), r.GetInt32(6),
            new FanPageSettings(r.GetBoolean(7), r.GetBoolean(8), r.GetBoolean(9), r.GetBoolean(10), r.GetBoolean(11), r.GetBoolean(12)),
            r.GetBoolean(13), r.GetBoolean(14), r.GetBoolean(15)), ct)).FirstOrDefault();
    }

    public async Task SavePageAsync(Guid memberId, FanPageSettings s, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_page_save", P("p_member_id", memberId), P("p_is_open", s.IsOpen),
            P("p_can_follow", s.CanFollow), P("p_show_culture", s.ShowCulture), P("p_show_genres", s.ShowGenres),
            P("p_show_artists", s.ShowArtists), P("p_show_playlists", s.ShowPlaylists), P("p_now", now));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<FanPost>> PostsAsync(Guid memberId, int limit, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_page_post_list", P("p_member_id", memberId), P("p_limit", limit));
        return await ListAsync(cmd, r => new FanPost(r.GetInt64(0), Long(r, 1), r.GetString(2), r.GetString(3), r.GetFieldValue<DateTimeOffset>(4)), ct);
    }

    public async Task<IReadOnlySet<Guid>> OpenPagesAsync(IEnumerable<Guid> memberIds, CancellationToken ct = default)
    {
        var ids = memberIds.Distinct().ToArray();
        if (ids.Length == 0) return new HashSet<Guid>();
        await using var cmd = Call(db, "fans.fn_public_fan_page_open_list", P("p_member_ids", ids));
        return (await ListAsync(cmd, r => r.GetGuid(0), ct)).ToHashSet();
    }

    public async Task<bool> FollowAsync(Guid memberId, Guid fanId, bool follow, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_follow_set", P("p_member_id", memberId), P("p_fan_id", fanId),
            P("p_follow", follow), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<bool> BlockAsync(Guid memberId, Guid fanId, bool block, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_block_set", P("p_member_id", memberId), P("p_fan_id", fanId),
            P("p_block", block), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<IReadOnlyList<BlockedFan>> BlockedAsync(Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_block_list", P("p_member_id", memberId));
        return await ListAsync(cmd, r => new BlockedFan(r.GetGuid(0), r.GetString(1)), ct);
    }

    public async Task<ReportSubject?> ReportSubjectAsync(Guid memberId, string kind, long itemId, Guid? fanId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_report_about", P("p_member_id", memberId), P("p_kind", kind), P("p_item_id", itemId),
            P("p_fan_id", NpgsqlDbType.Uuid, fanId));
        return (await ListAsync(cmd, r => new ReportSubject(r.GetGuid(0), r.GetString(1), Text(r, 2)), ct)).FirstOrDefault();
    }

    public async Task<bool> ReportAsync(Guid memberId, string kind, long itemId, Guid? fanId, string reason, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_report_add", P("p_member_id", memberId), P("p_kind", kind), P("p_item_id", itemId),
            P("p_fan_id", NpgsqlDbType.Uuid, fanId), P("p_reason", reason), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<string> ExportAsync(Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_connection_export", P("p_member_id", memberId));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<IReadOnlyList<ModerationItem>> ToCheckAsync(Guid actorId, int limit, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_social_check_list", P("p_actor_id", actorId), P("p_limit", limit));
        return await ListAsync(cmd, r => NpgsqlSocialStore.ReadItem(r) with { Reports = r.GetInt32(11), Reasons = r.IsDBNull(12) ? [] : r.GetFieldValue<string[]>(12) }, ct);
    }

    public async Task<int> CountToCheckAsync(Guid actorId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_social_check_count", P("p_actor_id", actorId));
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<string> CheckedAsync(Guid actorId, string kind, long itemId, Guid? fanId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_social_check_done", P("p_actor_id", actorId), P("p_kind", kind), P("p_item_id", itemId),
            P("p_fan_id", NpgsqlDbType.Uuid, fanId), P("p_now", now));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<FanTrust?> GetTrustAsync(Guid actorId, Guid memberId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_fan_trust_get", P("p_actor_id", actorId), P("p_member_id", memberId), P("p_now", now));
        return (await ListAsync(cmd, r => new FanTrust(r.GetString(0), r.GetBoolean(1), r.IsDBNull(2) ? null : r.GetFieldValue<DateTimeOffset>(2),
            r.GetInt32(3), r.GetInt32(4)), ct)).FirstOrDefault();
    }

    public async Task<string> SetTrustAsync(Guid actorId, Guid memberId, string? mode, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_fan_trust_set", P("p_actor_id", actorId), P("p_member_id", memberId),
            P("p_mode", NpgsqlDbType.Text, mode), P("p_now", now));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    private static async Task<List<T>> ListAsync<T>(NpgsqlCommand cmd, Func<NpgsqlDataReader, T> read, CancellationToken ct)
    {
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<T>();
        while (await r.ReadAsync(ct)) list.Add(read(r));
        return list;
    }

    private static string? Text(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static long? Long(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt64(i);
}

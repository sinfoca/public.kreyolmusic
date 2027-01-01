using KreyolMusic.Core.Data;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Social;
using Npgsql;
using NpgsqlTypes;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Admin;

/// <summary>What an admin can do about a fan at /admin/fans.</summary>
public static class FanAction
{
    public const string Warn = "warn", Pause = "pause", Suspend = "suspend", Restore = "restore";
    public const int MinReason = 3, MaxReason = 1000;
    public static readonly IReadOnlyList<int> PauseDays = [7, 30];
}

/// <summary>A fan as the Fans pages show them. Posts counts their comments and threads, whatever their status.</summary>
public sealed record FanAccount(Guid MemberId, string? DisplayName, string Email, string Lang, string Role, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset? LastLoginAt, DateTimeOffset? PausedUntil, int Posts, int Refused, int Warnings)
{
    public string Name => DisplayName ?? "No name yet";
    public bool CanModerate => MemberRole.CanModerate(Role);
    public bool IsSuspended => Status == MemberStatus.Suspended;
    public bool IsLimited => IsSuspended || PausedUntil is not null;
}

public sealed record FanActionEntry(string Action, string? Reason, DateTimeOffset? Until, string By, DateTimeOffset At);

/// <summary>Every list is empty when the admin doesn't have the Community section.</summary>
public interface IFanAccountStore
{
    /// <summary>show: "limited" (paused or suspended), "warned" (anyone ever warned, paused or suspended), or everyone.</summary>
    Task<IReadOnlyList<FanAccount>> ListAsync(Guid actorId, string? query, string? show, DateTimeOffset now, int limit, int offset,
        CancellationToken ct = default);
    Task<FanAccount?> GetAsync(Guid actorId, Guid memberId, DateTimeOffset now, CancellationToken ct = default);
    Task<IReadOnlyList<FanActionEntry>> ActionsAsync(Guid actorId, Guid memberId, CancellationToken ct = default);
    Task<IReadOnlyList<ModerationItem>> PostsAsync(Guid actorId, Guid memberId, int limit, CancellationToken ct = default);
    /// <summary>ok, unchanged, moderator, not_allowed, not_found or invalid.</summary>
    Task<string> ActAsync(AdminUser actor, Guid memberId, string action, string? reason, DateTimeOffset? until, bool takeDown,
        DateTimeOffset now, CancellationToken ct = default);
    /// <summary>What was done about the fan, as JSON, for their data download.</summary>
    Task<string> ExportAsync(Guid memberId, CancellationToken ct = default);
}

/// <summary>IFanAccountStore over database/fans/039_fan_moderation.sql.</summary>
public sealed class NpgsqlFanAccountStore(NpgsqlDataSource db) : IFanAccountStore
{
    public Task<IReadOnlyList<FanAccount>> ListAsync(Guid actorId, string? query, string? show, DateTimeOffset now, int limit,
        int offset, CancellationToken ct = default) => FansAsync(actorId, null, query, show, now, limit, offset, ct);

    public async Task<FanAccount?> GetAsync(Guid actorId, Guid memberId, DateTimeOffset now, CancellationToken ct = default) =>
        (await FansAsync(actorId, memberId, null, null, now, 1, 0, ct)).FirstOrDefault();

    private async Task<IReadOnlyList<FanAccount>> FansAsync(Guid actorId, Guid? memberId, string? query, string? show,
        DateTimeOffset now, int limit, int offset, CancellationToken ct)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_fan_list", P("p_actor_id", actorId),
            P("p_member_id", NpgsqlDbType.Uuid, memberId), P("p_query", NpgsqlDbType.Text, query), P("p_show", NpgsqlDbType.Text, show),
            P("p_now", now), P("p_limit", limit), P("p_offset", offset));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<FanAccount>();
        while (await r.ReadAsync(ct))
            list.Add(new FanAccount(r.GetGuid(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
                r.GetString(5), r.GetFieldValue<DateTimeOffset>(6), Time(r, 7), Time(r, 8), r.GetInt32(9), r.GetInt32(10), r.GetInt32(11)));
        return list;
    }

    public async Task<IReadOnlyList<FanActionEntry>> ActionsAsync(Guid actorId, Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_fan_action_list", P("p_actor_id", actorId), P("p_member_id", memberId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<FanActionEntry>();
        while (await r.ReadAsync(ct))
            list.Add(new FanActionEntry(r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), Time(r, 2), r.GetString(3),
                r.GetFieldValue<DateTimeOffset>(4)));
        return list;
    }

    public async Task<IReadOnlyList<ModerationItem>> PostsAsync(Guid actorId, Guid memberId, int limit, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_fan_post_list", P("p_actor_id", actorId), P("p_member_id", memberId),
            P("p_limit", limit));
        return await NpgsqlSocialStore.ReadItemsAsync(cmd, ct);
    }

    public async Task<string> ActAsync(AdminUser actor, Guid memberId, string action, string? reason, DateTimeOffset? until,
        bool takeDown, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_fan_act", P("p_actor_id", actor.UserId), P("p_actor_name", actor.DisplayName),
            P("p_member_id", memberId), P("p_action", action), P("p_reason", NpgsqlDbType.Text, reason),
            P("p_until", NpgsqlDbType.TimestampTz, until), P("p_take_down", takeDown), P("p_now", now));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<string> ExportAsync(Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_action_export", P("p_member_id", memberId));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    private static DateTimeOffset? Time(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateTimeOffset>(i);
}

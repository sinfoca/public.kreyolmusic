using System.Net;
using KreyolMusic.Core.Fans;
using Npgsql;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Admin;

/// <summary>A fan account as the Moderators page shows it. Role is one of MemberRole, Status one of MemberStatus.</summary>
public sealed record ModeratorAccount(Guid MemberId, string? DisplayName, string Email, string Role, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset? LastLoginAt)
{
    public bool CanModerate => MemberRole.CanModerate(Role);
}

public enum ModeratorOutcome { Ok, Unchanged, NotAllowed, NotFound }

public interface IModeratorStore
{
    /// <summary>Everyone who can moderate the site. Empty when the caller isn't an owner.</summary>
    Task<IReadOnlyList<ModeratorAccount>> ListAsync(Guid actorId, CancellationToken ct = default);
    /// <summary>Active fans whose name or email contains the text (2 letters at least). Empty when the caller isn't an owner.</summary>
    Task<IReadOnlyList<ModeratorAccount>> SearchAsync(Guid actorId, string query, int limit, CancellationToken ct = default);
    Task<(ModeratorOutcome Outcome, string? DisplayName)> SetAsync(Guid actorId, Guid memberId, bool moderator,
        DateTimeOffset now, CancellationToken ct = default);
}

/// <summary>Owners make fans moderators, or take that back. Each change is written to the admin log.</summary>
public sealed class ModeratorService(IModeratorStore moderators, IAdminStore admins, TimeProvider time)
{
    public async Task<(ModeratorOutcome Outcome, string? DisplayName)> SetAsync(AdminUser owner, Guid memberId, bool moderator,
        IPAddress? ip, CancellationToken ct = default)
    {
        if (!owner.IsOwner) return (ModeratorOutcome.NotAllowed, null);
        var now = time.GetUtcNow();
        var (outcome, name) = await moderators.SetAsync(owner.UserId, memberId, moderator, now, ct);
        if (outcome == ModeratorOutcome.Ok)
            await admins.LogAsync(owner.UserId, owner.Email, moderator ? "moderator.add" : "moderator.remove",
                $"{name} (member:{memberId})", ip, now, ct);
        return (outcome, name);
    }
}

/// <summary>IModeratorStore over fans.fn_public_admin_moderator_* (database/fans/028_admin_moderators.sql).</summary>
public sealed class NpgsqlModeratorStore(NpgsqlDataSource db) : IModeratorStore
{
    public async Task<IReadOnlyList<ModeratorAccount>> ListAsync(Guid actorId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_moderator_list", P("p_actor_id", actorId));
        return await ReadAsync(cmd, ct);
    }

    public async Task<IReadOnlyList<ModeratorAccount>> SearchAsync(Guid actorId, string query, int limit, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_moderator_search", P("p_actor_id", actorId), P("p_query", query),
            P("p_limit", limit));
        return await ReadAsync(cmd, ct);
    }

    public async Task<(ModeratorOutcome Outcome, string? DisplayName)> SetAsync(Guid actorId, Guid memberId, bool moderator,
        DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_moderator_set", P("p_actor_id", actorId), P("p_member_id", memberId),
            P("p_moderator", moderator), P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return (ModeratorOutcome.NotFound, null);
        var outcome = r.GetString(0) switch
        {
            "ok" => ModeratorOutcome.Ok,
            "unchanged" => ModeratorOutcome.Unchanged,
            "not_allowed" => ModeratorOutcome.NotAllowed,
            _ => ModeratorOutcome.NotFound,
        };
        return (outcome, r.IsDBNull(1) ? null : r.GetString(1));
    }

    private static async Task<IReadOnlyList<ModeratorAccount>> ReadAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ModeratorAccount>();
        while (await r.ReadAsync(ct))
            list.Add(new ModeratorAccount(r.GetGuid(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetString(2), r.GetString(3),
                r.GetString(4), r.GetFieldValue<DateTimeOffset>(5), r.IsDBNull(6) ? null : r.GetFieldValue<DateTimeOffset>(6)));
        return list;
    }
}

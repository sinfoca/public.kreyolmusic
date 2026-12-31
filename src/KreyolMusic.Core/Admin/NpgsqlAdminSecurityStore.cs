using Npgsql;
using NpgsqlTypes;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Admin;

public sealed class NpgsqlAdminSecurityStore(NpgsqlDataSource db) : IAdminSecurityStore
{
    public async Task<AdminSecurity?> GetAsync(Guid userId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_security_item", P("p_user_id", userId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)
            ? new(r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? null : r.GetFieldValue<DateTimeOffset>(1), r.GetInt32(2), r.GetGuid(3))
            : null;
    }

    public async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> EnrolledAsync(CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_security_list");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new Dictionary<Guid, DateTimeOffset>();
        while (await r.ReadAsync(ct)) list[r.GetGuid(0)] = r.GetFieldValue<DateTimeOffset>(1);
        return list;
    }

    public async Task<Guid?> SetTotpAsync(Guid userId, string secret, long step, IReadOnlyList<byte[]> recovery, bool replace,
        DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_totp_set", P("p_user_id", userId), P("p_secret", secret), P("p_step", step),
            P("p_recovery", NpgsqlDbType.Array | NpgsqlDbType.Bytea, recovery.ToArray()), P("p_replace", replace), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) as Guid?;
    }

    public async Task<bool> UseTotpStepAsync(Guid userId, long step, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_totp_use", P("p_user_id", userId), P("p_step", step));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<bool> UseRecoveryCodeAsync(Guid userId, byte[] hash, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_recovery_use", P("p_user_id", userId), P("p_hash", hash));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<AdminOutcome> ResetTotpAsync(Guid actorId, Guid userId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_totp_reset", P("p_actor_id", actorId), P("p_user_id", userId));
        return await cmd.ExecuteScalarAsync(ct) switch
        {
            "ok" => AdminOutcome.Ok,
            "not_found" => AdminOutcome.NotFound,
            _ => AdminOutcome.NotAllowed,
        };
    }

    public async Task<bool> CreateResetAsync(string email, byte[] tokenHash, DateTimeOffset now, DateTimeOffset expires,
        DateTimeOffset since, int max, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_reset_create", P("p_email", email), P("p_hash", tokenHash), P("p_now", now),
            P("p_expires", expires), P("p_since", since), P("p_max", max));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<AdminLink?> LinkAsync(byte[] tokenHash, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_link_item", P("p_hash", tokenHash), P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetBoolean(3)) : null;
    }

    public async Task<AuthAccount?> ResetPasswordAsync(byte[] tokenHash, string passwordHash, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_password_reset", P("p_hash", tokenHash), P("p_password_hash", passwordHash), P("p_now", now));
        return await AccountAsync(cmd, ct);
    }

    public async Task<string?> CreateInviteAsync(Guid actorId, string email, string displayName, IReadOnlyList<string> sections, bool isOwner,
        byte[] tokenHash, DateTimeOffset now, DateTimeOffset expires, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_invite_create", P("p_actor_id", actorId), P("p_email", email),
            P("p_display_name", displayName), P("p_sections", NpgsqlDbType.Array | NpgsqlDbType.Text, sections.ToArray()),
            P("p_is_owner", isOwner), P("p_hash", tokenHash), P("p_now", now), P("p_expires", expires));
        return await cmd.ExecuteScalarAsync(ct) as string;
    }

    public async Task<IReadOnlyList<AdminInvite>> InvitesAsync(CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_invite_list");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<AdminInvite>();
        while (await r.ReadAsync(ct))
            list.Add(new(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetFieldValue<string[]>(3), r.GetBoolean(4),
                r.GetFieldValue<DateTimeOffset>(5), r.GetFieldValue<DateTimeOffset>(6)));
        return list;
    }

    public async Task<string?> CancelInviteAsync(Guid actorId, long linkId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_invite_cancel", P("p_actor_id", actorId), P("p_link_id", linkId));
        return await cmd.ExecuteScalarAsync(ct) as string;
    }

    public async Task<AuthAccount?> AcceptInviteAsync(byte[] tokenHash, string? displayName, string? passwordHash, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_invite_accept", P("p_hash", tokenHash), P("p_display_name", NpgsqlDbType.Text, displayName),
            P("p_password_hash", NpgsqlDbType.Text, passwordHash), P("p_now", now));
        return await AccountAsync(cmd, ct);
    }

    private static async Task<AuthAccount?> AccountAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new(r.GetGuid(0), r.GetString(1)) : null;
    }
}

using System.Net;
using Npgsql;
using NpgsqlTypes;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Admin;

/// <summary>IAdminStore over the fans.fn_public_admin_* functions (database/fans/012_admin.sql).</summary>
public sealed class NpgsqlAdminStore(NpgsqlDataSource db) : IAdminStore
{
    public async Task<AdminUser?> GetAsync(Guid userId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_item", P("p_user_id", userId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    public async Task<IReadOnlyList<AdminUser>> ListAsync(CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_list");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<AdminUser>();
        while (await r.ReadAsync(ct)) list.Add(Read(r));
        return list;
    }

    public async Task<AdminOutcome> SaveAccessAsync(Guid actorId, Guid userId, IReadOnlyList<string> sections, bool isOwner,
        DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_access_save", P("p_actor_id", actorId), P("p_user_id", userId),
            P("p_sections", NpgsqlDbType.Array | NpgsqlDbType.Text, sections.ToArray()), P("p_is_owner", isOwner), P("p_now", now));
        return Outcome(await cmd.ExecuteScalarAsync(ct) as string);
    }

    public async Task LogAsync(Guid? userId, string? email, string action, string? detail, IPAddress? ip, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_log_insert", P("p_user_id", NpgsqlDbType.Uuid, userId),
            P("p_email", NpgsqlDbType.Text, email), P("p_action", action), P("p_detail", NpgsqlDbType.Text, detail),
            P("p_ip", NpgsqlDbType.Inet, ip), P("p_now", now));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<AdminLogEntry>> RecentLogAsync(int limit, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_log_list", P("p_limit", limit));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<AdminLogEntry>();
        while (await r.ReadAsync(ct))
            list.Add(new AdminLogEntry(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetGuid(1), r.IsDBNull(2) ? null : r.GetString(2),
                r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetFieldValue<DateTimeOffset>(5)));
        return list;
    }

    public async Task<int> CountFailuresAsync(string email, DateTimeOffset since, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_failures_count", P("p_email", email), P("p_since", since));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }

    public async Task RecordFailureAsync(string email, IPAddress? ip, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_failure_insert", P("p_email", email),
            P("p_ip", NpgsqlDbType.Inet, ip), P("p_now", now));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task ClearFailuresAsync(string email, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_failures_clear", P("p_email", email));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<AdminOutcome> SetSocialStatusAsync(Guid actorId, string kind, long id, string status, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_social_status_set", P("p_actor_id", actorId), P("p_kind", kind),
            P("p_item_id", id), P("p_status", status), P("p_now", now));
        return Outcome(await cmd.ExecuteScalarAsync(ct) as string);
    }

    public async Task<AdminOutcome> SetBusinessStatusAsync(Guid actorId, long storeId, string status, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_business_status_set", P("p_actor_id", actorId),
            P("p_store_id", storeId), P("p_status", status), P("p_now", now));
        return Outcome(await cmd.ExecuteScalarAsync(ct) as string);
    }

    private static AdminUser Read(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetFieldValue<string[]>(3), r.GetBoolean(4));

    private static AdminOutcome Outcome(string? s) => s switch
    {
        "ok" => AdminOutcome.Ok,
        "not_allowed" => AdminOutcome.NotAllowed,
        "not_found" => AdminOutcome.NotFound,
        "last_owner" => AdminOutcome.LastOwner,
        _ => AdminOutcome.Invalid,
    };
}

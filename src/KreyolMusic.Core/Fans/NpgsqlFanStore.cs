using System.Net;
using Npgsql;
using NpgsqlTypes;

namespace KreyolMusic.Core.Fans;

/// <summary>IFanStore over the "fans" schema (database/fans/001_fans_schema.sql).</summary>
public sealed class NpgsqlFanStore(NpgsqlDataSource db) : IFanStore
{
    public async Task<int> CountCodesForEmailSinceAsync(string email, DateTimeOffset since, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(
            "select count(*) from fans.login_code where email = @e and created_at >= @since");
        cmd.Parameters.AddWithValue("e", email);
        cmd.Parameters.AddWithValue("since", since);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }

    public async Task<int> CountCodesForIpSinceAsync(IPAddress ip, DateTimeOffset since, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(
            "select count(*) from fans.login_code where ip = @ip and created_at >= @since");
        cmd.Parameters.AddWithValue("ip", NpgsqlDbType.Inet, ip);
        cmd.Parameters.AddWithValue("since", since);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }

    public async Task InsertLoginCodeAsync(LoginCode code, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            insert into fans.login_code (email, code_hash, created_at, expires_at, ip, user_agent)
            values (@e, @h, @c, @x, @ip, @ua)
            """);
        cmd.Parameters.AddWithValue("e", code.Email);
        cmd.Parameters.AddWithValue("h", code.CodeHash);
        cmd.Parameters.AddWithValue("c", code.CreatedAt);
        cmd.Parameters.AddWithValue("x", code.ExpiresAt);
        cmd.Parameters.AddWithValue("ip", NpgsqlDbType.Inet, (object?)code.Ip ?? DBNull.Value);
        cmd.Parameters.AddWithValue("ua", (object?)Truncate(code.UserAgent) ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<LoginCode?> GetActiveCodeAsync(string email, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            select code_id, email, code_hash, created_at, expires_at, attempts
            from fans.login_code
            where email = @e and consumed_at is null and expires_at > @now
            order by created_at desc
            limit 1
            """);
        cmd.Parameters.AddWithValue("e", email);
        cmd.Parameters.AddWithValue("now", now);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new LoginCode
        {
            CodeId = r.GetInt64(0),
            Email = r.GetString(1),
            CodeHash = r.GetFieldValue<byte[]>(2),
            CreatedAt = r.GetFieldValue<DateTimeOffset>(3),
            ExpiresAt = r.GetFieldValue<DateTimeOffset>(4),
            Attempts = r.GetInt16(5),
        };
    }

    public async Task<int> AddAttemptAsync(long codeId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(
            "update fans.login_code set attempts = attempts + 1 where code_id = @id returning attempts");
        cmd.Parameters.AddWithValue("id", codeId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }

    public async Task<bool> ConsumeCodeAsync(long codeId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(
            "update fans.login_code set consumed_at = @now where code_id = @id and consumed_at is null");
        cmd.Parameters.AddWithValue("id", codeId);
        cmd.Parameters.AddWithValue("now", now);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task ConsumeAllCodesAsync(string email, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(
            "update fans.login_code set consumed_at = @now where email = @e and consumed_at is null");
        cmd.Parameters.AddWithValue("e", email);
        cmd.Parameters.AddWithValue("now", now);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private const string MemberColumns =
        "member_id, email, display_name, lang, site_id, status, created_at, last_login_at, terms_accepted_at, role";

    public Task<Member?> GetMemberByEmailAsync(string email, CancellationToken ct = default) =>
        ReadMemberAsync($"select {MemberColumns} from fans.member where email = @v", email, ct);

    public Task<Member?> GetMemberByIdAsync(Guid memberId, CancellationToken ct = default) =>
        ReadMemberAsync($"select {MemberColumns} from fans.member where member_id = @v", memberId, ct);

    public async Task<Member> CreateMemberAsync(string email, string lang, DateTimeOffset now, CancellationToken ct = default)
    {
        // "on conflict do update" makes a double submit return the existing row instead of failing.
        await using var cmd = db.CreateCommand($"""
            insert into fans.member (email, lang, status, created_at, updated_at, verified_at)
            values (@e, @l, '{MemberStatus.Pending}', @now, @now, @now)
            on conflict (email) do update set updated_at = excluded.updated_at
            returning {MemberColumns}
            """);
        cmd.Parameters.AddWithValue("e", email);
        cmd.Parameters.AddWithValue("l", lang);
        cmd.Parameters.AddWithValue("now", now);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return ReadMember(r);
    }

    public async Task RecordLoginAsync(Guid memberId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(
            "update fans.member set last_login_at = @now, updated_at = @now where member_id = @id");
        cmd.Parameters.AddWithValue("id", memberId);
        cmd.Parameters.AddWithValue("now", now);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task CompleteProfileAsync(Guid memberId, string displayName, string lang, int? siteId,
        DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            update fans.member
            set display_name = @n, lang = @l, site_id = @s,
                status = case when status = '{MemberStatus.Pending}' then '{MemberStatus.Active}' else status end,
                terms_accepted_at = coalesce(terms_accepted_at, @now),
                updated_at = @now
            where member_id = @id
            """);
        cmd.Parameters.AddWithValue("id", memberId);
        cmd.Parameters.AddWithValue("n", displayName);
        cmd.Parameters.AddWithValue("l", lang);
        cmd.Parameters.AddWithValue("s", NpgsqlDbType.Integer, (object?)siteId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("now", now);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task InsertRefreshTokenAsync(RefreshTokenRecord t, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            insert into fans.refresh_token (member_id, token_hash, family_id, created_at, expires_at, ip, user_agent)
            values (@m, @h, @f, @c, @x, @ip, @ua)
            """);
        cmd.Parameters.AddWithValue("m", t.MemberId);
        cmd.Parameters.AddWithValue("h", t.TokenHash);
        cmd.Parameters.AddWithValue("f", t.FamilyId);
        cmd.Parameters.AddWithValue("c", t.CreatedAt);
        cmd.Parameters.AddWithValue("x", t.ExpiresAt);
        cmd.Parameters.AddWithValue("ip", NpgsqlDbType.Inet, (object?)t.Ip ?? DBNull.Value);
        cmd.Parameters.AddWithValue("ua", (object?)Truncate(t.UserAgent) ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<RefreshTokenRecord?> GetRefreshTokenAsync(byte[] tokenHash, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            select token_id, member_id, token_hash, family_id, created_at, expires_at, revoked_at
            from fans.refresh_token where token_hash = @h
            """);
        cmd.Parameters.AddWithValue("h", tokenHash);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new RefreshTokenRecord
        {
            TokenId = r.GetInt64(0),
            MemberId = r.GetGuid(1),
            TokenHash = r.GetFieldValue<byte[]>(2),
            FamilyId = r.GetGuid(3),
            CreatedAt = r.GetFieldValue<DateTimeOffset>(4),
            ExpiresAt = r.GetFieldValue<DateTimeOffset>(5),
            RevokedAt = r.IsDBNull(6) ? null : r.GetFieldValue<DateTimeOffset>(6),
        };
    }

    public async Task<bool> RevokeRefreshTokenAsync(long tokenId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(
            "update fans.refresh_token set revoked_at = @now where token_id = @id and revoked_at is null");
        cmd.Parameters.AddWithValue("id", tokenId);
        cmd.Parameters.AddWithValue("now", now);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task RevokeFamilyAsync(Guid familyId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(
            "update fans.refresh_token set revoked_at = @now where family_id = @f and revoked_at is null");
        cmd.Parameters.AddWithValue("f", familyId);
        cmd.Parameters.AddWithValue("now", now);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task RevokeAllForMemberAsync(Guid memberId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(
            "update fans.refresh_token set revoked_at = @now where member_id = @m and revoked_at is null");
        cmd.Parameters.AddWithValue("m", memberId);
        cmd.Parameters.AddWithValue("now", now);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task AuditAsync(AuditEntry e, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            insert into fans.audit_log (member_id, email, event, ip, user_agent, detail, created_at)
            values (@m, @e, @ev, @ip, @ua, @d, @now)
            """);
        cmd.Parameters.AddWithValue("m", NpgsqlDbType.Uuid, (object?)e.MemberId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("e", (object?)e.Email ?? DBNull.Value);
        cmd.Parameters.AddWithValue("ev", e.Event);
        cmd.Parameters.AddWithValue("ip", NpgsqlDbType.Inet, (object?)e.Ip ?? DBNull.Value);
        cmd.Parameters.AddWithValue("ua", (object?)Truncate(e.UserAgent) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("d", (object?)e.Detail ?? DBNull.Value);
        cmd.Parameters.AddWithValue("now", now);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<Member?> ReadMemberAsync(string sql, object value, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand(sql);
        cmd.Parameters.AddWithValue("v", value);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? ReadMember(r) : null;
    }

    private static Member ReadMember(NpgsqlDataReader r) => new()
    {
        MemberId = r.GetGuid(0),
        Email = r.GetString(1),
        DisplayName = r.IsDBNull(2) ? null : r.GetString(2),
        Lang = r.GetString(3),
        SiteId = r.IsDBNull(4) ? null : r.GetInt32(4),
        Status = r.GetString(5),
        CreatedAt = r.GetFieldValue<DateTimeOffset>(6),
        LastLoginAt = r.IsDBNull(7) ? null : r.GetFieldValue<DateTimeOffset>(7),
        TermsAcceptedAt = r.IsDBNull(8) ? null : r.GetFieldValue<DateTimeOffset>(8),
        Role = r.GetString(9),
    };

    private static string? Truncate(string? s) => s is { Length: > 400 } ? s[..400] : s;
}

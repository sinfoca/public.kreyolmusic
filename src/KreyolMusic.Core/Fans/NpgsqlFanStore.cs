using System.Net;
using KreyolMusic.Core.Data;
using Npgsql;
using NpgsqlTypes;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Fans;

/// <summary>IFanStore over the fans.fn_public_fan_* functions (database/fans/003_functions.sql).</summary>
public sealed class NpgsqlFanStore(NpgsqlDataSource db) : IFanStore
{
    public async Task<int> CountCodesForEmailSinceAsync(string email, DateTimeOffset since, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_code_count_email", P("p_email", email), P("p_since", since));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }

    public async Task<int> CountCodesForIpSinceAsync(IPAddress ip, DateTimeOffset since, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_code_count_ip", P("p_ip", NpgsqlDbType.Inet, ip), P("p_since", since));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }

    public async Task InsertLoginCodeAsync(LoginCode code, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_code_insert",
            P("p_email", code.Email), P("p_code_hash", code.CodeHash), P("p_created_at", code.CreatedAt),
            P("p_expires_at", code.ExpiresAt), P("p_ip", NpgsqlDbType.Inet, code.Ip),
            P("p_user_agent", NpgsqlDbType.Text, code.UserAgent));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<LoginCode?> GetActiveCodeAsync(string email, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_code_active_item", P("p_email", email), P("p_now", now));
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
        await using var cmd = Call(db, "fans.fn_public_fan_code_attempt_add", P("p_code_id", codeId));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }

    public async Task<bool> ConsumeCodeAsync(long codeId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_code_consume", P("p_code_id", codeId), P("p_now", now));
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task ConsumeAllCodesAsync(string email, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_code_consume_all", P("p_email", email), P("p_now", now));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public Task<Member?> GetMemberByEmailAsync(string email, CancellationToken ct = default) =>
        ReadMemberAsync(null, email, ct);

    public Task<Member?> GetMemberByIdAsync(Guid memberId, CancellationToken ct = default) =>
        ReadMemberAsync(memberId, null, ct);

    public async Task<Member> CreateMemberAsync(string email, string lang, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_member_create", P("p_email", email), P("p_lang", lang), P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return ReadMember(r);
    }

    public async Task RecordLoginAsync(Guid memberId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_member_login_record", P("p_member_id", memberId), P("p_now", now));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<MemberLocation> GetLocationAsync(Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_member_location", P("p_member_id", memberId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return MemberLocation.None;
        string? S(int i) => r.IsDBNull(i) ? null : r.GetString(i);
        return new MemberLocation(S(0), S(1), S(2), S(3));
    }

    public async Task SaveLocationAsync(Guid memberId, MemberLocation l, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_member_location_save", P("p_member_id", memberId),
            P("p_country_code", NpgsqlDbType.Text, l.CountryCode), P("p_region", NpgsqlDbType.Text, l.Region),
            P("p_city", NpgsqlDbType.Text, l.City), P("p_time_zone", NpgsqlDbType.Text, l.TimeZone), P("p_now", now));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<string?> ExportAsync(Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_member_export", P("p_member_id", memberId));
        return await cmd.ExecuteScalarAsync(ct) as string;
    }

    public async Task<bool> DeleteMemberAsync(Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_member_delete", P("p_member_id", memberId));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<MemberAvatar?> GetAvatarAsync(Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_member_avatar", P("p_member_id", memberId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new MemberAvatar(r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? null : (byte[])r[1],
            r.IsDBNull(2) ? null : r.GetString(2), r.GetFieldValue<DateTimeOffset>(3));
    }

    public async Task SavePhotoAsync(Guid memberId, byte[]? image, string? imageType, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_member_photo_save", P("p_member_id", memberId),
            P("p_image", NpgsqlDbType.Bytea, image), P("p_image_type", NpgsqlDbType.Text, imageType), P("p_now", now));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<string>> GetGenresAsync(Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_member_genres", P("p_member_id", memberId));
        return await cmd.ExecuteScalarAsync(ct) as string[] ?? [];
    }

    public async Task SaveGenresAsync(Guid memberId, IReadOnlyList<string> genres, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_member_genres_save", P("p_member_id", memberId),
            P("p_genres", NpgsqlDbType.Array | NpgsqlDbType.Text, genres.ToArray()), P("p_now", now));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<MemberCompany> GetCompanyAsync(Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_member_company", P("p_member_id", memberId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return MemberCompany.Personal;
        string? S(int i) => r.IsDBNull(i) ? null : r.GetString(i);
        return new MemberCompany(r.GetString(0) == AccountType.Business, S(1), S(2), S(3), S(4));
    }

    public async Task SaveCompanyAsync(Guid memberId, MemberCompany c, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_member_company_save", P("p_member_id", memberId),
            P("p_account_type", c.IsBusiness ? AccountType.Business : AccountType.Personal),
            P("p_company_name", NpgsqlDbType.Text, c.CompanyName), P("p_tax_number", NpgsqlDbType.Text, c.TaxNumber),
            P("p_billing_address", NpgsqlDbType.Text, c.BillingAddress), P("p_billing_email", NpgsqlDbType.Text, c.BillingEmail),
            P("p_now", now));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task CompleteProfileAsync(Guid memberId, string displayName, string lang, int? siteId,
        DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_member_profile_save",
            P("p_member_id", memberId), P("p_display_name", displayName), P("p_lang", lang),
            P("p_site_id", NpgsqlDbType.Integer, siteId), P("p_now", now));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task InsertRefreshTokenAsync(RefreshTokenRecord t, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_token_insert",
            P("p_member_id", t.MemberId), P("p_token_hash", t.TokenHash), P("p_family_id", t.FamilyId),
            P("p_created_at", t.CreatedAt), P("p_expires_at", t.ExpiresAt), P("p_ip", NpgsqlDbType.Inet, t.Ip),
            P("p_user_agent", NpgsqlDbType.Text, t.UserAgent));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<RefreshTokenRecord?> GetRefreshTokenAsync(byte[] tokenHash, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_token_item", P("p_token_hash", tokenHash));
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
        await using var cmd = Call(db, "fans.fn_public_fan_token_revoke", P("p_token_id", tokenId), P("p_now", now));
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public Task RevokeFamilyAsync(Guid familyId, DateTimeOffset now, CancellationToken ct = default) =>
        RevokeAllAsync(familyId, null, now, ct);

    public Task RevokeAllForMemberAsync(Guid memberId, DateTimeOffset now, CancellationToken ct = default) =>
        RevokeAllAsync(null, memberId, now, ct);

    private async Task RevokeAllAsync(Guid? familyId, Guid? memberId, DateTimeOffset now, CancellationToken ct)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_token_revoke_all",
            P("p_family_id", NpgsqlDbType.Uuid, familyId), P("p_member_id", NpgsqlDbType.Uuid, memberId), P("p_now", now));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task AuditAsync(AuditEntry e, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_audit_insert",
            P("p_member_id", NpgsqlDbType.Uuid, e.MemberId), P("p_email", NpgsqlDbType.Text, e.Email),
            P("p_event", e.Event), P("p_ip", NpgsqlDbType.Inet, e.Ip), P("p_user_agent", NpgsqlDbType.Text, e.UserAgent),
            P("p_detail", NpgsqlDbType.Text, e.Detail), P("p_now", now));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<Member?> ReadMemberAsync(Guid? memberId, string? email, CancellationToken ct)
    {
        await using var cmd = Call(db, "fans.fn_public_fan_member_item",
            P("p_member_id", NpgsqlDbType.Uuid, memberId), P("p_email", NpgsqlDbType.Text, email));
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
}

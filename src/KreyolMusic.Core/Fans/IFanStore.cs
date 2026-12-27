using System.Net;

namespace KreyolMusic.Core.Fans;

/// <summary>Storage for the fans schema. Every method is a single statement so the
/// implementation stays simple and race-free.</summary>
public interface IFanStore
{
    Task<int> CountCodesForEmailSinceAsync(string email, DateTimeOffset since, CancellationToken ct = default);
    Task<int> CountCodesForIpSinceAsync(IPAddress ip, DateTimeOffset since, CancellationToken ct = default);
    Task InsertLoginCodeAsync(LoginCode code, CancellationToken ct = default);

    /// <summary>Newest code for the email that is not consumed and not expired.</summary>
    Task<LoginCode?> GetActiveCodeAsync(string email, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Adds one failed attempt and returns the new count.</summary>
    Task<int> AddAttemptAsync(long codeId, CancellationToken ct = default);

    /// <summary>Marks the code used. False if it was already used (a concurrent request won).</summary>
    Task<bool> ConsumeCodeAsync(long codeId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Marks every unused code for the email as used, so an older code can't be used later.</summary>
    Task ConsumeAllCodesAsync(string email, DateTimeOffset now, CancellationToken ct = default);

    Task<Member?> GetMemberByEmailAsync(string email, CancellationToken ct = default);
    Task<Member?> GetMemberByIdAsync(Guid memberId, CancellationToken ct = default);
    Task<Member> CreateMemberAsync(string email, string lang, DateTimeOffset now, CancellationToken ct = default);
    Task RecordLoginAsync(Guid memberId, DateTimeOffset now, CancellationToken ct = default);
    Task CompleteProfileAsync(Guid memberId, string displayName, string lang, int? siteId, DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>Where the fan lives and their time zone (all null when not given).</summary>
    Task<MemberLocation> GetLocationAsync(Guid memberId, CancellationToken ct = default);
    Task SaveLocationAsync(Guid memberId, MemberLocation location, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Everything kept about the fan, as JSON (secrets and image bytes left out), or null.</summary>
    Task<string?> ExportAsync(Guid memberId, CancellationToken ct = default);

    /// <summary>Deletes the fan and everything that belongs to them. False when there was no such fan.</summary>
    Task<bool> DeleteMemberAsync(Guid memberId, CancellationToken ct = default);

    /// <summary>What the fan's avatar shows (photo, or name for an initial); null when there is no active fan.</summary>
    Task<MemberAvatar?> GetAvatarAsync(Guid memberId, CancellationToken ct = default);

    /// <summary>Sets the fan's photo, or removes it when image is null.</summary>
    Task SavePhotoAsync(Guid memberId, byte[]? image, string? imageType, DateTimeOffset now, CancellationToken ct = default);

    Task<IReadOnlyList<string>> GetGenresAsync(Guid memberId, CancellationToken ct = default);
    Task SaveGenresAsync(Guid memberId, IReadOnlyList<string> genres, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Personal or business, with the company's details for a business account.</summary>
    Task<MemberCompany> GetCompanyAsync(Guid memberId, CancellationToken ct = default);
    Task SaveCompanyAsync(Guid memberId, MemberCompany company, DateTimeOffset now, CancellationToken ct = default);

    Task InsertRefreshTokenAsync(RefreshTokenRecord token, CancellationToken ct = default);
    Task<RefreshTokenRecord?> GetRefreshTokenAsync(byte[] tokenHash, CancellationToken ct = default);

    /// <summary>Revokes one token. False if it was already revoked.</summary>
    Task<bool> RevokeRefreshTokenAsync(long tokenId, DateTimeOffset now, CancellationToken ct = default);
    Task RevokeFamilyAsync(Guid familyId, DateTimeOffset now, CancellationToken ct = default);
    Task RevokeAllForMemberAsync(Guid memberId, DateTimeOffset now, CancellationToken ct = default);

    Task AuditAsync(AuditEntry entry, DateTimeOffset now, CancellationToken ct = default);
}

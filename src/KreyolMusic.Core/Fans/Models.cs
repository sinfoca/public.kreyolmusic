using System.Net;

namespace KreyolMusic.Core.Fans;

public static class MemberStatus
{
    /// <summary>Email verified, profile not completed yet.</summary>
    public const string Pending = "pending";
    public const string Active = "active";
    public const string Suspended = "suspended";
}

public static class MemberRole
{
    public const string Fan = "fan";
    public const string Moderator = "moderator";
    public const string Admin = "admin";

    public static bool CanModerate(string? role) => role is Moderator or Admin;
}

public sealed record Member
{
    public required Guid MemberId { get; init; }
    public required string Email { get; init; }
    public string? DisplayName { get; init; }
    public required string Lang { get; init; }
    public int? SiteId { get; init; }
    public required string Status { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? LastLoginAt { get; init; }
    public DateTimeOffset? TermsAcceptedAt { get; init; }
    public string Role { get; init; } = MemberRole.Fan;
    public bool CanModerate => MemberRole.CanModerate(Role);
}

public sealed record LoginCode
{
    public long CodeId { get; init; }
    public required string Email { get; init; }
    public required byte[] CodeHash { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public required DateTimeOffset ExpiresAt { get; init; }
    public int Attempts { get; init; }
    public DateTimeOffset? ConsumedAt { get; init; }
    public IPAddress? Ip { get; init; }
    public string? UserAgent { get; init; }
}

public sealed record RefreshTokenRecord
{
    public long TokenId { get; init; }
    public required Guid MemberId { get; init; }
    public required byte[] TokenHash { get; init; }

    /// <summary>All tokens issued from one sign-in share a family; reusing a revoked token revokes the family.</summary>
    public required Guid FamilyId { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public required DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset? RevokedAt { get; init; }
    public IPAddress? Ip { get; init; }
    public string? UserAgent { get; init; }
}

public sealed record AuditEntry(string Event, Guid? MemberId, string? Email, IPAddress? Ip, string? UserAgent,
    string? Detail = null);

/// <summary>The two cookies a signed-in fan carries.</summary>
public sealed record FanTokens(string AccessToken, DateTimeOffset AccessExpiresAt, string RefreshToken,
    DateTimeOffset RefreshExpiresAt);

/// <summary>Where a fan lives and their time zone (IANA name); any part may be missing.</summary>
public sealed record MemberLocation(string? CountryCode, string? Region, string? City, string? TimeZone)
{
    public static readonly MemberLocation None = new(null, null, null, null);
}

/// <summary>What a fan's avatar shows: their photo, or (no photo) the first letter of their name.</summary>
public sealed record MemberAvatar(string? DisplayName, byte[]? Image, string? ImageType, DateTimeOffset UpdatedAt);

public static class AccountType
{
    public const string Personal = "personal";
    public const string Business = "business";
}

/// <summary>A personal account, or a business account with its company's details.</summary>
public sealed record MemberCompany(bool IsBusiness, string? CompanyName, string? TaxNumber, string? BillingAddress,
    string? BillingEmail)
{
    public static readonly MemberCompany Personal = new(false, null, null, null, null);
}

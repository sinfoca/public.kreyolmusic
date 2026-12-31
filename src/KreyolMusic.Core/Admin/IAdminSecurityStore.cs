namespace KreyolMusic.Core.Admin;

/// <summary>Two-factor set-ups, password reset links and invitations (database/fans/037_admin_security.sql).</summary>
public interface IAdminSecurityStore
{
    /// <summary>Null when they are not an admin or never set anything up.</summary>
    Task<AdminSecurity?> GetAsync(Guid userId, CancellationToken ct = default);
    /// <summary>When each admin who has two-factor set it up.</summary>
    Task<IReadOnlyDictionary<Guid, DateTimeOffset>> EnrolledAsync(CancellationToken ct = default);
    /// <summary>The new session stamp; null when not an admin, or when one is set up already and replace is false.</summary>
    Task<Guid?> SetTotpAsync(Guid userId, string secret, long step, IReadOnlyList<byte[]> recovery, bool replace, DateTimeOffset now, CancellationToken ct = default);
    /// <summary>False when that 30-second step was used before.</summary>
    Task<bool> UseTotpStepAsync(Guid userId, long step, CancellationToken ct = default);
    Task<bool> UseRecoveryCodeAsync(Guid userId, byte[] hash, CancellationToken ct = default);
    Task<AdminOutcome> ResetTotpAsync(Guid actorId, Guid userId, CancellationToken ct = default);

    /// <summary>False when the email is not an admin's, or it asked too often.</summary>
    Task<bool> CreateResetAsync(string email, byte[] tokenHash, DateTimeOffset now, DateTimeOffset expires, DateTimeOffset since, int max, CancellationToken ct = default);
    /// <summary>Null when the link is unknown, used, expired or withdrawn.</summary>
    Task<AdminLink?> LinkAsync(byte[] tokenHash, DateTimeOffset now, CancellationToken ct = default);
    Task<AuthAccount?> ResetPasswordAsync(byte[] tokenHash, string passwordHash, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>"ok", "not_allowed" or "already_admin".</summary>
    Task<string?> CreateInviteAsync(Guid actorId, string email, string displayName, IReadOnlyList<string> sections, bool isOwner,
        byte[] tokenHash, DateTimeOffset now, DateTimeOffset expires, CancellationToken ct = default);
    Task<IReadOnlyList<AdminInvite>> InvitesAsync(CancellationToken ct = default);
    /// <summary>The email it went to; null when there is no such invitation or the actor is not an owner.</summary>
    Task<string?> CancelInviteAsync(Guid actorId, long linkId, CancellationToken ct = default);
    Task<AuthAccount?> AcceptInviteAsync(byte[] tokenHash, string? displayName, string? passwordHash, DateTimeOffset now, CancellationToken ct = default);
}

using System.Net;
using System.Security.Cryptography;
using System.Text;
using KreyolMusic.Core.Email;
using KreyolMusic.Core.Fans;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;

namespace KreyolMusic.Core.Admin;

/// <summary>Two-factor sign-in, "forgot password" and invitations for admins. An emailed link never signs anyone in:
/// after it, they still sign in with their password and their authenticator app.</summary>
public sealed class AdminSecurityService(IAdminStore admins, IAdminSecurityStore store, IEmailSender email, IDataProtectionProvider protection,
    TimeProvider time, ILogger<AdminSecurityService> log)
{
    public const int MinPasswordLength = 12;
    public const int RecoveryCodes = 10;
    public const int MaxResetsPerEmail = 3;
    public static readonly TimeSpan ResetLifetime = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan InviteLifetime = TimeSpan.FromDays(7);

    private readonly IDataProtector _secrets = protection.CreateProtector("admin.totp");

    // ---- Two-factor ----------------------------------------------------------------------------

    /// <summary>Checks a code from the authenticator app, or a recovery code, and uses it up.
    /// Five wrong ones lock the account's second step for 15 minutes.</summary>
    public async Task<(AdminCode Result, bool Recovery)> CheckCodeAsync(AdminUser admin, string? input, IPAddress? ip, CancellationToken ct = default)
    {
        if (await store.GetAsync(admin.UserId, ct) is not { TotpSecret: { } stored }) return (AdminCode.Wrong, false);
        var now = time.GetUtcNow();
        var since = now - AdminService.LockoutWindow;
        var key = FailureKey(admin);
        if (await admins.CountFailuresAsync(key, since, ct) >= AdminService.MaxFailures) return (AdminCode.Locked, false);
        // Counted before it is checked, so guesses sent at the same moment can't slip past the limit.
        await admins.RecordFailureAsync(key, ip, now, ct);
        if (await admins.CountFailuresAsync(key, since, ct) > AdminService.MaxFailures) return (AdminCode.Locked, false);

        var ok = false;
        var recovery = false;
        if (FanCrypto.NormalizeCode(input) is { } code && !input!.Any(char.IsAsciiLetter))
        {
            ok = Unprotect(stored) is { } secret && Totp.Match(secret, code, now) is { } step
                && await store.UseTotpStepAsync(admin.UserId, step, ct);
        }
        else if (NormalizeRecovery(input) is { } typed)
        {
            ok = recovery = await store.UseRecoveryCodeAsync(admin.UserId, HashRecovery(typed), ct);
        }
        if (!ok)
        {
            await admins.LogAsync(admin.UserId, admin.Email, "signin.wrong_code", null, ip, now, ct);
            return (AdminCode.Wrong, false);
        }
        await admins.ClearFailuresAsync(key, ct);
        return (AdminCode.Ok, recovery);
    }

    public Task LogSignInAsync(AdminUser admin, bool recovery, IPAddress? ip, CancellationToken ct = default) =>
        admins.LogAsync(admin.UserId, admin.Email, "signin", recovery ? "recovery code" : null, ip, time.GetUtcNow(), ct);

    /// <summary>Saves a new authenticator app once a code shows that it works. Returns the recovery codes, shown once, and
    /// the new session stamp. Null when the code is wrong, or when one is set up already and replace is false.</summary>
    public async Task<(IReadOnlyList<string> RecoveryCodes, Guid Stamp)?> EnrollAsync(AdminUser admin, string secret, string? input, bool replace,
        IPAddress? ip, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        if (FanCrypto.NormalizeCode(input) is not { } code || Totp.Match(secret, code, now) is not { } step) return null;
        var codes = Enumerable.Range(0, RecoveryCodes).Select(_ => Totp.ToBase32(RandomNumberGenerator.GetBytes(10))).ToList();
        if (await store.SetTotpAsync(admin.UserId, _secrets.Protect(secret), step, codes.Select(HashRecovery).ToList(), replace, now, ct) is not { } stamp)
            return null;
        await admins.LogAsync(admin.UserId, admin.Email, "twofactor.setup", null, ip, now, ct);
        await NotifyAsync(AdminEmails.TwoFactorSet(admin.Email));
        return (codes.Select(c => string.Join('-', c.Chunk(4).Select(p => new string(p)))).ToList(), stamp);
    }

    public async Task<AdminOutcome> ResetTwoFactorAsync(AdminUser owner, Guid userId, IPAddress? ip, CancellationToken ct = default)
    {
        if (!owner.IsOwner || await admins.GetAsync(userId, ct) is not { } target) return AdminOutcome.NotAllowed;
        var outcome = await store.ResetTotpAsync(owner.UserId, userId, ct);
        if (outcome != AdminOutcome.Ok) return outcome;
        await admins.LogAsync(owner.UserId, owner.Email, "twofactor.reset", target.Email, ip, time.GetUtcNow(), ct);
        await NotifyAsync(AdminEmails.TwoFactorCleared(target.Email));
        return outcome;
    }

    private static string FailureKey(AdminUser admin) => "code:" + admin.UserId;

    private string? Unprotect(string stored)
    {
        try { return _secrets.Unprotect(stored); }
        catch (CryptographicException e)
        {
            log.LogError(e, "An admin's authenticator secret can't be read: were the site's keys (DataProtection:KeysPath) replaced? Recovery codes still work.");
            return null;
        }
    }

    private static string? NormalizeRecovery(string? input)
    {
        var text = new string((input ?? "").Where(char.IsAsciiLetterOrDigit).ToArray()).ToUpperInvariant();
        return text.Length == 16 ? text : null;
    }

    /// <summary>Recovery codes hold 80 random bits, so a plain SHA-256 is enough to store them.</summary>
    private static byte[] HashRecovery(string code) => SHA256.HashData(Encoding.ASCII.GetBytes(code));

    // ---- Forgot password -------------------------------------------------------------------------

    /// <summary>Emails a reset link when the address is an admin's. Says nothing either way: the page must not tell who is one.</summary>
    public async Task RequestResetAsync(string? address, string siteUrl, IPAddress? ip, CancellationToken ct = default)
    {
        if (FanCrypto.NormalizeEmail(address) is not { } to) return;
        var now = time.GetUtcNow();
        var token = FanCrypto.NewRefreshToken();
        if (!await store.CreateResetAsync(to, FanCrypto.HashRefreshToken(token), now, now + ResetLifetime, now - AdminService.LockoutWindow,
                MaxResetsPerEmail, ct)) return;
        await admins.LogAsync(null, to, "password.reset_asked", null, ip, now, ct);
        await email.SendAsync(AdminEmails.Reset(to, $"{siteUrl}/admin/reset-password?token={token}"), ct);
    }

    public async Task<AdminLink?> LinkAsync(string? token, string kind, CancellationToken ct = default) =>
        string.IsNullOrEmpty(token) || token.Length > 100 ? null
        : await store.LinkAsync(FanCrypto.HashRefreshToken(token), time.GetUtcNow(), ct) is { } link && link.Kind == kind ? link : null;

    /// <summary>What is wrong with a new password. Null when fine.</summary>
    public static string? PasswordProblem(string? password, string? again, string address) =>
        string.IsNullOrEmpty(password) || password.Length < MinPasswordLength ? $"Use at least {MinPasswordLength} characters." :
        Encoding.UTF8.GetByteCount(password) > 72 ? "The password is too long (72 characters at most)." :
        password != again ? "The two passwords are not the same." :
        password.Distinct().Count() < 5 || password.Contains(address.Split('@')[0], StringComparison.OrdinalIgnoreCase)
            ? "That password is too easy to guess. Don't repeat a few characters or use your email." : null;

    /// <summary>False when the link is no longer valid. Every session of theirs ends.</summary>
    public async Task<bool> ResetPasswordAsync(string token, string password, IPAddress? ip, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        if (await store.ResetPasswordAsync(FanCrypto.HashRefreshToken(token), Hash(password), now, ct) is not { } account) return false;
        await admins.ClearFailuresAsync(account.Email, ct);
        await admins.LogAsync(account.UserId, account.Email, "password.reset", null, ip, now, ct);
        await NotifyAsync(AdminEmails.PasswordChanged(account.Email));
        return true;
    }

    /// <summary>As Supabase Auth stores passwords: bcrypt, "$2a$10$…".</summary>
    private static string Hash(string password) => BCrypt.Net.BCrypt.HashPassword(password, BCrypt.Net.BCrypt.GenerateSalt(10, 'a'));

    // ---- Invitations -------------------------------------------------------------------------------

    /// <summary>Emails an invitation, replacing an earlier one to the same address. Null problem when sent.</summary>
    public async Task<string?> InviteAsync(AdminUser owner, string? address, string? name, IEnumerable<string>? sections, bool isOwner,
        string siteUrl, IPAddress? ip, CancellationToken ct = default)
    {
        if (!owner.IsOwner) return "Only owners can add admins.";
        if (FanCrypto.NormalizeEmail(address) is not { } to) return "Check the email address.";
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return "Add their name.";
        if (name.Length > ProfileAdminService.MaxNameLength) return $"The name is too long ({ProfileAdminService.MaxNameLength} characters at most).";
        var clean = AdminSections.All.Where((sections ?? []).Contains).ToList();
        if (clean.Count == 0 && !isOwner) return "Choose at least one section, or Owner.";

        var now = time.GetUtcNow();
        var token = FanCrypto.NewRefreshToken();
        var hash = FanCrypto.HashRefreshToken(token);
        switch (await store.CreateInviteAsync(owner.UserId, to, name, clean, isOwner, hash, now, now + InviteLifetime, ct))
        {
            case "ok": break;
            case "already_admin": return $"{to} is already an admin.";
            default: return "Not sent.";
        }
        await admins.LogAsync(owner.UserId, owner.Email, "admins.invite", $"{to}: {(isOwner ? "owner" : string.Join(",", clean))}", ip, now, ct);
        try { await email.SendAsync(AdminEmails.Invite(to, name, owner.DisplayName, $"{siteUrl}/admin/invitation?token={token}"), ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            log.LogError(e, "An admin invitation could not be sent");
            return $"The email to {to} could not be sent. The invitation is listed below: send it again in a few minutes.";
        }
        return null;
    }

    public async Task<string?> CancelInviteAsync(AdminUser owner, long linkId, IPAddress? ip, CancellationToken ct = default)
    {
        var to = await store.CancelInviteAsync(owner.UserId, linkId, ct);
        if (to is not null) await admins.LogAsync(owner.UserId, owner.Email, "admins.invite_cancel", to, ip, time.GetUtcNow(), ct);
        return to;
    }

    /// <summary>False when the link is no longer valid. Password is null for someone who already has an account.</summary>
    public async Task<bool> AcceptInviteAsync(string token, string? name, string? password, IPAddress? ip, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        if (await store.AcceptInviteAsync(FanCrypto.HashRefreshToken(token), name, password is null ? null : Hash(password), now, ct) is not { } account)
            return false;
        await admins.LogAsync(account.UserId, account.Email, "admins.invite_accepted", null, ip, now, ct);
        return true;
    }

    /// <summary>A notice about a change that is already made: failing to send it must not undo or hide the change.</summary>
    private async Task NotifyAsync(EmailMessage message)
    {
        try { await email.SendAsync(message, CancellationToken.None); }
        catch (Exception e) { log.LogError(e, "A security notice to an admin could not be sent"); }
    }
}

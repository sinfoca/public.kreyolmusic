using System.Net;
using KreyolMusic.Core.Email;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KreyolMusic.Core.Fans;

public enum RequestCodeOutcome { Sent, InvalidEmail, TooManyRequests, Suspended, SendFailed }

public enum VerifyCodeOutcome { SignedIn, Invalid, NoActiveCode, TooManyAttempts, Suspended }

public sealed record VerifyCodeResult(VerifyCodeOutcome Outcome, Member? Member = null, FanTokens? Tokens = null,
    bool IsNewMember = false);

public sealed record RefreshResult(Member Member, FanTokens Tokens);

/// <summary>Passwordless sign-in: the fan asks for a 6-digit code by email, then proves they
/// received it. Signing in creates the member on first use. No Supabase Auth involved.</summary>
public sealed class FanAuthService(
    IFanStore store,
    IEmailSender email,
    FanTokenService tokens,
    IOptions<FanOptions> options,
    TimeProvider time,
    ILogger<FanAuthService> logger)
{
    private readonly FanOptions _o = options.Value;
    private byte[] Pepper => _pepper ??= LoadPepper(_o.CodePepper);
    private byte[]? _pepper;

    public async Task<RequestCodeOutcome> RequestCodeAsync(string? rawEmail, string lang, IPAddress? ip,
        string? userAgent, CancellationToken ct = default)
    {
        var address = FanCrypto.NormalizeEmail(rawEmail);
        if (address is null) return RequestCodeOutcome.InvalidEmail;

        var now = time.GetUtcNow();
        var since = now - _o.CodeRequestWindow;
        if (await store.CountCodesForEmailSinceAsync(address, since, ct) >= _o.MaxCodesPerEmail ||
            (ip is not null && await store.CountCodesForIpSinceAsync(ip, since, ct) >= _o.MaxCodesPerIp))
        {
            await store.AuditAsync(new AuditEntry("code_rate_limited", null, address, ip, userAgent), now, ct);
            return RequestCodeOutcome.TooManyRequests;
        }

        var member = await store.GetMemberByEmailAsync(address, ct);
        if (member?.Status == MemberStatus.Suspended)
        {
            await store.AuditAsync(new AuditEntry("code_refused_suspended", member.MemberId, address, ip, userAgent), now, ct);
            return RequestCodeOutcome.Suspended;
        }

        // A new code replaces any earlier one.
        await store.ConsumeAllCodesAsync(address, now, ct);
        var code = FanCrypto.NewCode();
        await store.InsertLoginCodeAsync(new LoginCode
        {
            Email = address,
            CodeHash = FanCrypto.HashCode(Pepper, address, code),
            CreatedAt = now,
            ExpiresAt = now + _o.CodeLifetime,
            Ip = ip,
            UserAgent = userAgent,
        }, ct);

        try
        {
            await email.SendAsync(LoginCodeEmail.Build(address, code, lang, _o.CodeLifetime), ct);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            // The email service refused or is down: tell the person instead of showing an error page.
            logger.LogError(ex, "Sign-in code email could not be sent");
            await store.AuditAsync(new AuditEntry("code_send_failed", member?.MemberId, address, ip, userAgent), now, ct);
            return RequestCodeOutcome.SendFailed;
        }
        await store.AuditAsync(new AuditEntry("code_sent", member?.MemberId, address, ip, userAgent), now, ct);
        logger.LogInformation("Sign-in code sent to member {MemberId}", member?.MemberId);
        return RequestCodeOutcome.Sent;
    }

    public async Task<VerifyCodeResult> VerifyCodeAsync(string? rawEmail, string? rawCode, string lang,
        IPAddress? ip, string? userAgent, CancellationToken ct = default)
    {
        var address = FanCrypto.NormalizeEmail(rawEmail);
        var code = FanCrypto.NormalizeCode(rawCode);
        if (address is null) return new(VerifyCodeOutcome.NoActiveCode);

        var now = time.GetUtcNow();
        var active = await store.GetActiveCodeAsync(address, now, ct);
        if (active is null) return new(VerifyCodeOutcome.NoActiveCode);
        if (active.Attempts >= _o.MaxCodeAttempts) return new(VerifyCodeOutcome.TooManyAttempts);

        if (code is null || !FanCrypto.CodeMatches(Pepper, address, code, active.CodeHash))
        {
            var attempts = await store.AddAttemptAsync(active.CodeId, ct);
            await store.AuditAsync(new AuditEntry("code_failed", null, address, ip, userAgent, $"attempt {attempts}"), now, ct);
            if (attempts >= _o.MaxCodeAttempts)
            {
                await store.ConsumeCodeAsync(active.CodeId, now, ct);
                return new(VerifyCodeOutcome.TooManyAttempts);
            }
            return new(VerifyCodeOutcome.Invalid);
        }

        // Only one request can consume a code; a parallel second submit gets "no active code".
        if (!await store.ConsumeCodeAsync(active.CodeId, now, ct)) return new(VerifyCodeOutcome.NoActiveCode);

        var member = await store.GetMemberByEmailAsync(address, ct);
        var isNew = member is null;
        member ??= await store.CreateMemberAsync(address, lang, now, ct);
        if (member.Status == MemberStatus.Suspended) return new(VerifyCodeOutcome.Suspended);

        await store.RecordLoginAsync(member.MemberId, now, ct);
        var issued = await IssueAsync(member, Guid.NewGuid(), ip, userAgent, ct);
        await store.AuditAsync(new AuditEntry(isNew ? "member_created" : "signed_in", member.MemberId, address, ip, userAgent), now, ct);
        return new(VerifyCodeOutcome.SignedIn, member, issued, isNew || member.Status == MemberStatus.Pending);
    }

    /// <summary>Swaps a refresh token for a new pair. Presenting a token that was already used
    /// means it was copied: the whole sign-in (token family) is revoked.</summary>
    public async Task<RefreshResult?> RefreshAsync(string? refreshToken, IPAddress? ip, string? userAgent,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) return null;
        var now = time.GetUtcNow();
        var record = await store.GetRefreshTokenAsync(FanCrypto.HashRefreshToken(refreshToken), ct);
        if (record is null) return null;

        if (record.RevokedAt is not null)
        {
            // Allow a short grace period for two tabs refreshing at the same moment.
            if (now - record.RevokedAt.Value > TimeSpan.FromSeconds(20))
            {
                await store.RevokeFamilyAsync(record.FamilyId, now, ct);
                await store.AuditAsync(new AuditEntry("refresh_reuse_detected", record.MemberId, null, ip, userAgent), now, ct);
            }
            return null;
        }
        if (record.ExpiresAt <= now) return null;
        if (!await store.RevokeRefreshTokenAsync(record.TokenId, now, ct)) return null;

        var member = await store.GetMemberByIdAsync(record.MemberId, ct);
        if (member is null || member.Status == MemberStatus.Suspended) return null;

        return new RefreshResult(member, await IssueAsync(member, record.FamilyId, ip, userAgent, ct));
    }

    public async Task SignOutAsync(string? refreshToken, bool everywhere, Guid? memberId, IPAddress? ip,
        string? userAgent, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        if (everywhere && memberId is not null)
        {
            await store.RevokeAllForMemberAsync(memberId.Value, now, ct);
        }
        else if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            var record = await store.GetRefreshTokenAsync(FanCrypto.HashRefreshToken(refreshToken), ct);
            if (record is not null) await store.RevokeFamilyAsync(record.FamilyId, now, ct);
        }
        await store.AuditAsync(new AuditEntry(everywhere ? "signed_out_everywhere" : "signed_out", memberId, null, ip, userAgent), now, ct);
    }

    /// <summary>Re-issues tokens after a profile change so the claims are current.</summary>
    public async Task<FanTokens> ReissueAsync(Member member, string? currentRefreshToken, IPAddress? ip,
        string? userAgent, CancellationToken ct = default)
    {
        var family = Guid.NewGuid();
        if (!string.IsNullOrWhiteSpace(currentRefreshToken))
        {
            var record = await store.GetRefreshTokenAsync(FanCrypto.HashRefreshToken(currentRefreshToken), ct);
            if (record is not null && record.MemberId == member.MemberId)
            {
                family = record.FamilyId;
                await store.RevokeRefreshTokenAsync(record.TokenId, time.GetUtcNow(), ct);
            }
        }
        return await IssueAsync(member, family, ip, userAgent, ct);
    }

    private async Task<FanTokens> IssueAsync(Member member, Guid familyId, IPAddress? ip, string? userAgent,
        CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var (access, accessExpires) = tokens.CreateAccessToken(member);
        var refresh = FanCrypto.NewRefreshToken();
        var refreshExpires = now + _o.RefreshTokenLifetime;
        await store.InsertRefreshTokenAsync(new RefreshTokenRecord
        {
            MemberId = member.MemberId,
            TokenHash = FanCrypto.HashRefreshToken(refresh),
            FamilyId = familyId,
            CreatedAt = now,
            ExpiresAt = refreshExpires,
            Ip = ip,
            UserAgent = userAgent,
        }, ct);
        return new FanTokens(access, accessExpires, refresh, refreshExpires);
    }

    private static byte[] LoadPepper(string base64)
    {
        var bytes = string.IsNullOrWhiteSpace(base64) ? [] : Convert.FromBase64String(base64);
        if (bytes.Length < 32)
            throw new InvalidOperationException("Fans:CodePepper must be a base64 value of at least 32 bytes.");
        return bytes;
    }
}

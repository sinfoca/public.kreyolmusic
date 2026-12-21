using System.Security.Claims;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace KreyolMusic.Core.Fans;

/// <summary>Issues and validates the short-lived access token (a signed JWT).</summary>
public sealed class FanTokenService
{
    public const string ClaimLang = "lang";
    public const string ClaimStatus = "status";

    /// <summary>For display only (e.g. the Moderation link). Permission checks read the role from the database.</summary>
    public const string ClaimRole = "role";

    private readonly FanOptions _options;
    private readonly TimeProvider _time;
    private readonly SymmetricSecurityKey _key;
    private readonly JsonWebTokenHandler _handler = new() { SetDefaultTimesOnTokenCreation = false };

    public FanTokenService(IOptions<FanOptions> options, TimeProvider time)
    {
        _options = options.Value;
        _time = time;
        var keyBytes = string.IsNullOrWhiteSpace(_options.SigningKey) ? [] : Convert.FromBase64String(_options.SigningKey);
        if (keyBytes.Length < 32)
            throw new InvalidOperationException("Fans:SigningKey must be a base64 value of at least 32 bytes.");
        _key = new SymmetricSecurityKey(keyBytes);
    }

    public (string Token, DateTimeOffset ExpiresAt) CreateAccessToken(Member member)
    {
        var now = _time.GetUtcNow();
        var expires = now.Add(_options.AccessTokenLifetime);
        var claims = new Dictionary<string, object>
        {
            [JwtRegisteredClaimNames.Sub] = member.MemberId.ToString(),
            [JwtRegisteredClaimNames.Email] = member.Email,
            [ClaimLang] = member.Lang,
            [ClaimStatus] = member.Status,
            [ClaimRole] = member.Role,
        };
        if (!string.IsNullOrWhiteSpace(member.DisplayName)) claims[JwtRegisteredClaimNames.Name] = member.DisplayName;

        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            Claims = claims,
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.HmacSha256),
        });
        return (token, expires);
    }

    /// <summary>The fan's identity, or null if the token is missing, forged or expired.</summary>
    public async Task<ClaimsPrincipal?> ValidateAccessTokenAsync(string? token, string authenticationType)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        var result = await _handler.ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = _options.Issuer,
            ValidAudience = _options.Audience,
            IssuerSigningKey = _key,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ClockSkew = TimeSpan.FromSeconds(30),
            LifetimeValidator = (notBefore, expires, _, p) =>
            {
                var now = _time.GetUtcNow().UtcDateTime;
                return expires is not null && expires.Value > now - p.ClockSkew &&
                       (notBefore is null || notBefore.Value <= now + p.ClockSkew);
            },
            NameClaimType = JwtRegisteredClaimNames.Name,
        });
        return result.IsValid ? new ClaimsPrincipal(new ClaimsIdentity(result.ClaimsIdentity.Claims, authenticationType,
            JwtRegisteredClaimNames.Name, ClaimRole)) : null;
    }
}

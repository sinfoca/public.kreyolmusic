using System.Text.Json;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>What a visitor wrote or picked before signing in: a comment's text, a poll answer or the songs for a playlist.</summary>
public sealed record PendingPost(string Action, string Value, string? ReturnUrl);

/// <summary>Keeps a visitor's comment, vote or new playlist while they sign in, so it can be saved as soon as they are back.
/// It travels in an encrypted cookie that lasts an hour and is only sent to the one
/// address that needs it, so nothing is stored for people who never finish signing in.</summary>
public sealed class PendingPosts(IDataProtectionProvider protection)
{
    private const string Cookie = "km_pending";
    /// <summary>Longer than any valid comment (2,000 characters, line breaks sent as two).</summary>
    private const int MaxLength = 4000;
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    private readonly ITimeLimitedDataProtector _protector =
        protection.CreateProtector("KreyolMusic.PendingPost").ToTimeLimitedDataProtector();
    // A long comment doesn't fit in one 4 KB cookie.
    private readonly ChunkingCookieManager _cookies = new();

    /// <param name="path">The only address that gets the cookie back.</param>
    public void Keep(HttpContext ctx, string path, PendingPost post)
    {
        if (post.Value.Length > MaxLength) return;
        _cookies.AppendResponseCookie(ctx, Cookie, _protector.Protect(JsonSerializer.Serialize(post), Lifetime), Options(ctx, path, Lifetime));
    }

    public PendingPost? Read(HttpContext ctx)
    {
        try
        {
            return _cookies.GetRequestCookie(ctx, Cookie) is { Length: > 0 } value
                ? JsonSerializer.Deserialize<PendingPost>(_protector.Unprotect(value)) : null;
        }
        catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or FormatException or JsonException)
        {
            return null; // expired or altered
        }
    }

    public void Forget(HttpContext ctx, string path) => _cookies.DeleteCookie(ctx, Cookie, Options(ctx, path, null));

    private static CookieOptions Options(HttpContext ctx, string path, TimeSpan? age) => new()
    {
        HttpOnly = true, Secure = ctx.Request.IsHttps, SameSite = SameSiteMode.Lax, Path = path, MaxAge = age, IsEssential = true,
    };
}

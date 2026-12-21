using System.Security.Claims;
using System.Text.Encodings.Web;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Signs fans in from two HttpOnly cookies: a 15-minute access token (JWT) and a
/// 30-day refresh token. When the access token has expired the refresh token is swapped for a
/// new pair transparently, so a fan stays signed in while they keep visiting.</summary>
public sealed class FanAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    FanTokenService tokens,
    FanAuthService auth,
    FanCookies cookies)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Fans";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var principal = await tokens.ValidateAccessTokenAsync(Request.Cookies[FanCookies.Access], SchemeName);
        if (principal is null)
        {
            var refresh = Request.Cookies[FanCookies.Refresh];
            if (string.IsNullOrEmpty(refresh)) return AuthenticateResult.NoResult();

            var refreshed = await auth.RefreshAsync(refresh, Context.ClientIp(), Context.UserAgent(), Context.RequestAborted);
            if (refreshed is null)
            {
                cookies.Clear(Context);
                return AuthenticateResult.NoResult();
            }
            cookies.Write(Context, refreshed.Tokens);
            principal = await tokens.ValidateAccessTokenAsync(refreshed.Tokens.AccessToken, SchemeName);
            if (principal is null) return AuthenticateResult.NoResult();
        }
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        var lang = Context.CurrentLang();
        var returnUrl = Request.Path + Request.QueryString;
        Response.Redirect($"{SiteUrls.SignIn(lang)}?returnUrl={Uri.EscapeDataString(returnUrl)}");
        return Task.CompletedTask;
    }
}

public sealed class FanCookies(IWebHostEnvironment env)
{
    public const string Access = "km_at";
    public const string Refresh = "km_rt";

    private const string IssuedRefreshKey = "km_rt_issued";

    public void Write(HttpContext ctx, FanTokens t)
    {
        // Remember what this response hands out, so a second re-issue in the same request revokes
        // this token instead of the one the browser sent (which a refresh has already replaced).
        ctx.Items[IssuedRefreshKey] = t.RefreshToken;
        ctx.Response.Cookies.Append(Access, t.AccessToken, Options(ctx, t.AccessExpiresAt));
        ctx.Response.Cookies.Append(Refresh, t.RefreshToken, Options(ctx, t.RefreshExpiresAt));
    }

    /// <summary>The refresh token the browser holds after this request: the one issued earlier in
    /// this request, if any, otherwise the one it sent.</summary>
    public string? CurrentRefreshToken(HttpContext ctx) =>
        ctx.Items[IssuedRefreshKey] as string ?? ctx.Request.Cookies[Refresh];

    public void Clear(HttpContext ctx)
    {
        ctx.Response.Cookies.Delete(Access, Options(ctx, null));
        ctx.Response.Cookies.Delete(Refresh, Options(ctx, null));
    }

    private CookieOptions Options(HttpContext ctx, DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        // Behind nginx, UseForwardedHeaders makes IsHttps true. Plain http is only allowed in Development.
        Secure = ctx.Request.IsHttps || !env.IsDevelopment(),
        SameSite = SameSiteMode.Lax,
        Path = "/",
        Expires = expires,
        IsEssential = true,
    };
}

public static class FanClaims
{
    public static Guid? MemberId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var id) ? id : null;

    public static string? Status(this ClaimsPrincipal user) => user.FindFirst(FanTokenService.ClaimStatus)?.Value;
}

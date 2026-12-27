namespace KreyolMusic.Web.Infrastructure;

/// <summary>Security headers on every response (the live Next.js site sends none).</summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next, StorageOptions storage)
{
    private readonly string _csp = string.Join("; ",
        "default-src 'self'",
        // Map tiles for the business directory come from OpenStreetMap.
        $"img-src 'self' data: {new Uri(storage.PublicBaseUrl).GetLeftPart(UriPartial.Authority)} https://tile.openstreetmap.org",
        "style-src 'self'",
        "script-src 'self'",
        "font-src 'self'",
        "connect-src 'self'",
        // The radio stream and show episodes are hosted elsewhere (Fastcast4u, podcast hosts).
        "media-src 'self' https:",
        "frame-src https://www.youtube-nocookie.com https://www.youtube.com https://player.vimeo.com",
        "object-src 'none'",
        "base-uri 'self'",
        "form-action 'self'",
        "frame-ancestors 'none'");

    public Task InvokeAsync(HttpContext ctx)
    {
        ctx.Response.OnStarting(() =>
        {
            var h = ctx.Response.Headers;
            h.ContentSecurityPolicy = _csp;
            h.XContentTypeOptions = "nosniff";
            h.XFrameOptions = "DENY";
            h["Referrer-Policy"] = "strict-origin-when-cross-origin";
            h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
            h["Cross-Origin-Opener-Policy"] = "same-origin";
            h.Remove("X-Powered-By");
            return Task.CompletedTask;
        });
        return next(ctx);
    }
}

using KreyolMusic.Core.Radio;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Security headers on every response (the live Next.js site sends none).</summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next, StorageOptions storage, RadioOptions radio)
{
    /// <summary>Set in HttpContext.Items by the store page: Ecwid's product browser and checkout load scripts,
    /// styles, images, fonts and payment frames from Ecwid and its payment providers, and set inline styles.</summary>
    public const string EcwidPage = "csp.ecwid";

    /// <summary>Set in HttpContext.Items by a playlist that is playing: YouTube's player script tells it when a song ends.</summary>
    public const string YouTubePlayerPage = "csp.youtube";

    /// <summary>Set in HttpContext.Items by a page whose address holds a secret, such as an emailed link: the browser never
    /// tells another page where it came from.</summary>
    public const string SecretAddressPage = "referrer.none";

    /// <summary>Set in HttpContext.Items by a page with ads, to a random code made for that one response. Google's ads load
    /// scripts from addresses that change, so it supports only a policy that trusts scripts by this code, not by address.
    /// https://support.google.com/adsense/answer/16283098</summary>
    public const string AdPage = "csp.ads";

    private readonly string _adCsp = string.Join("; ",
        "default-src 'self'",
        "img-src 'self' data: https:",
        "style-src 'self' 'unsafe-inline' https:",
        "script-src 'nonce-{0}' 'strict-dynamic' 'unsafe-eval'",
        "font-src 'self' data: https:",
        "connect-src 'self' https:",
        "media-src 'self' blob: https:",
        "frame-src https:",
        "object-src 'none'",
        "base-uri 'self'",
        "form-action 'self' https://checkout.stripe.com",
        "frame-ancestors 'none'");

    private readonly string _ecwidCsp = string.Join("; ",
        "default-src 'self'",
        "img-src 'self' data: blob: https:",
        "style-src 'self' 'unsafe-inline' https:",
        "script-src 'self' 'unsafe-inline' 'unsafe-eval' https://*.ecwid.com https://*.cloudfront.net https://*.lightspeed.app https://*.paypal.com https://*.paypalobjects.com https://js.stripe.com https://*.google.com https://*.gstatic.com",
        "font-src 'self' data: https:",
        "connect-src 'self' https: wss:",
        "media-src 'self' https:",
        "frame-src https:",
        "object-src 'none'",
        "base-uri 'self'",
        "form-action 'self' https:",
        "frame-ancestors 'none'");

    private readonly string _csp = string.Join("; ",
        "default-src 'self'",
        // Map tiles for the business directory come from OpenStreetMap.
        $"img-src 'self' data: {new Uri(storage.PublicBaseUrl).GetLeftPart(UriPartial.Authority)} https://tile.openstreetmap.org",
        "style-src 'self'",
        "script-src 'self'",
        "font-src 'self'",
        // radio.js fetches the radio stream itself in browsers that can't play it directly, and plays it from a blob: address.
        $"connect-src 'self' {new Uri(radio.StreamUrl).GetLeftPart(UriPartial.Authority)}",
        // The radio stream and show episodes are hosted elsewhere (Fastcast4u, podcast hosts).
        "media-src 'self' blob: https:",
        "frame-src https://www.youtube-nocookie.com https://www.youtube.com https://player.vimeo.com",
        "object-src 'none'",
        "base-uri 'self'",
        "form-action 'self' https://checkout.stripe.com",
        "frame-ancestors 'none'");

    public Task InvokeAsync(HttpContext ctx)
    {
        ctx.Response.OnStarting(() =>
        {
            var h = ctx.Response.Headers;
            var ecwid = ctx.Items.ContainsKey(EcwidPage);
            h.ContentSecurityPolicy = ecwid ? _ecwidCsp
                : ctx.Items[AdPage] is string nonce ? _adCsp.Replace("{0}", nonce)
                : ctx.Items.ContainsKey(YouTubePlayerPage) ? _csp.Replace("script-src 'self'", "script-src 'self' https://www.youtube.com") : _csp;
            h.XContentTypeOptions = "nosniff";
            h.XFrameOptions = "DENY";
            h["Referrer-Policy"] = ctx.Items.ContainsKey(SecretAddressPage) ? "no-referrer" : "strict-origin-when-cross-origin";
            h["Permissions-Policy"] = ecwid ? "camera=(), microphone=(), geolocation=(), payment=(self)" : "camera=(), microphone=(), geolocation=(), payment=()";
            // PayPal and other checkouts open popups that must be able to report back.
            h["Cross-Origin-Opener-Policy"] = ecwid ? "same-origin-allow-popups" : "same-origin";
            h.Remove("X-Powered-By");
            return Task.CompletedTask;
        });
        return next(ctx);
    }
}

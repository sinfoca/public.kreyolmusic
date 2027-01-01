using System.Text.RegularExpressions;
using KreyolMusic.Core.Routing;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Runs before routing so every page has exactly one address:
/// lower-case paths, no trailing slash, "/" → "/{lang}", "/0/{lang}/…" → "/{lang}/…",
/// and the old site's links: "/cultures/{key}" → "/{siteId}/en", "/news" → "/{lang}/news" and the like.
/// Also remembers the language of the URL in the lang_current cookie.</summary>
public sealed partial class UrlNormalizationMiddleware(RequestDelegate next, SiteRegistry sites)
{
    private static readonly string[] SkipPrefixes = ["/css/", "/js/", "/img/", "/favicon", "/robots.txt", "/health", "/sitemap", "/news-sitemap"];

    /// <summary>Pages the old kreyolmusic.com had without a language in their address, and that no page here answers itself.</summary>
    private static readonly Dictionary<string, Func<string, string>> OldPages = new()
    {
        ["/news"] = l => SiteUrls.NewsList(l),
        ["/events"] = l => SiteUrls.Events(l),
        ["/store"] = SiteUrls.Shop,
        ["/newsletter"] = SiteUrls.AccountEmails,
        ["/admin/login"] = _ => "/admin/sign-in",
        ["/admin/register"] = SiteUrls.SignIn,
    };

    public async Task InvokeAsync(HttpContext ctx)
    {
        var request = ctx.Request;
        var path = request.Path.Value ?? "/";

        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method) ||
            SkipPrefixes.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
        {
            await next(ctx);
            return;
        }

        if (path == "/")
        {
            RedirectInLanguage(ctx, SiteUrls.Home);
            return;
        }

        var normalized = path.Length > 1 ? path.TrimEnd('/') : path;
        // Slugs and keys are ASCII; lower-casing is safe and gives one URL per page.
        normalized = normalized.ToLowerInvariant();

        var global = GlobalSitePrefix().Match(normalized);
        if (global.Success) normalized = "/" + global.Groups["rest"].Value;

        if (OldPages.TryGetValue(normalized, out var page))
        {
            RedirectInLanguage(ctx, page);
            return;
        }

        var legacyCulture = LegacyCulture().Match(path.TrimEnd('/'));
        if (legacyCulture.Success)
        {
            var site = await sites.FindByKeyAsync(legacyCulture.Groups["key"].Value, ctx.RequestAborted);
            if (site is not null)
            {
                ctx.Response.Redirect(legacyCulture.Groups["page"].Value.ToLowerInvariant() switch
                {
                    "news" => SiteUrls.NewsList(Languages.Default, site.SiteId),
                    "dates" => SiteUrls.Events(Languages.Default, site.SiteId),
                    _ => SiteUrls.CultureHome(site.SiteId, Languages.Default),
                }, permanent: true);
                return;
            }
        }

        if (!string.Equals(normalized, path, StringComparison.Ordinal))
        {
            ctx.Response.Redirect(normalized + request.QueryString, permanent: true);
            return;
        }

        RememberLanguage(ctx, path);
        await next(ctx);
    }

    /// <summary>The language comes from the cookie or the browser, so the redirect can't be permanent.</summary>
    private static void RedirectInLanguage(HttpContext ctx, Func<string, string> page)
    {
        var lang = Languages.Negotiate(ctx.Request.Cookies[HttpContextExtensions.LangCookie], ctx.Request.Headers.AcceptLanguage);
        ctx.Response.Headers.Vary = "Cookie, Accept-Language";
        ctx.Response.Redirect(page(lang) + ctx.Request.QueryString, permanent: false);
    }

    private static void RememberLanguage(HttpContext ctx, string path)
    {
        var m = LangInPath().Match(path);
        if (!m.Success) return;
        var lang = m.Groups["lang"].Value;
        if (!Languages.IsSupported(lang) || ctx.Request.Cookies[HttpContextExtensions.LangCookie] == lang) return;
        ctx.Response.Cookies.Append(HttpContextExtensions.LangCookie, lang, new CookieOptions
        {
            Path = "/",
            MaxAge = TimeSpan.FromDays(365),
            SameSite = SameSiteMode.Lax,
            Secure = ctx.Request.IsHttps,
            IsEssential = true, // a preference the visitor chose, not tracking
        });
    }

    [GeneratedRegex("^/0/(?<rest>[a-z]{2}(?:/.*)?)$")]
    private static partial Regex GlobalSitePrefix();

    [GeneratedRegex("^/cultures/(?<key>[A-Za-z0-9-]+)(?:/(?<page>news|dates))?$", RegexOptions.IgnoreCase)]
    private static partial Regex LegacyCulture();

    [GeneratedRegex("^/(?:[0-9]+/)?(?<lang>[a-z]{2})(?:/|$)")]
    private static partial Regex LangInPath();
}

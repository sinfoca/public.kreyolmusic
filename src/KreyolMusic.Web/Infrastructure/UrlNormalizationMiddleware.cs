using System.Text.RegularExpressions;
using KreyolMusic.Core.Routing;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Runs before routing so every page has exactly one address:
/// lower-case paths, no trailing slash, "/" → "/{lang}", "/0/{lang}/…" → "/{lang}/…",
/// and legacy culture links "/cultures/{key}" → "/{siteId}/en".
/// Also remembers the language of the URL in the lang_current cookie.</summary>
public sealed partial class UrlNormalizationMiddleware(RequestDelegate next, SiteRegistry sites)
{
    private static readonly string[] SkipPrefixes = ["/css/", "/js/", "/img/", "/favicon", "/robots.txt", "/health", "/sitemap", "/news-sitemap"];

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
            var lang = Languages.Negotiate(request.Cookies[HttpContextExtensions.LangCookie], request.Headers.AcceptLanguage);
            ctx.Response.Headers.Vary = "Cookie, Accept-Language";
            ctx.Response.Redirect(SiteUrls.Home(lang) + request.QueryString, permanent: false);
            return;
        }

        var normalized = path.Length > 1 ? path.TrimEnd('/') : path;
        // Slugs and keys are ASCII; lower-casing is safe and gives one URL per page.
        normalized = normalized.ToLowerInvariant();

        var global = GlobalSitePrefix().Match(normalized);
        if (global.Success) normalized = "/" + global.Groups["rest"].Value;

        var legacyCulture = LegacyCulture().Match(path.TrimEnd('/'));
        if (legacyCulture.Success)
        {
            var site = await sites.FindByKeyAsync(legacyCulture.Groups["key"].Value, ctx.RequestAborted);
            if (site is not null)
            {
                ctx.Response.Redirect(SiteUrls.CultureHome(site.SiteId, Languages.Default), permanent: true);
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

    [GeneratedRegex("^/cultures/(?<key>[A-Za-z0-9-]+)$")]
    private static partial Regex LegacyCulture();

    [GeneratedRegex("^/(?:[0-9]+/)?(?<lang>[a-z]{2})(?:/|$)")]
    private static partial Regex LangInPath();
}

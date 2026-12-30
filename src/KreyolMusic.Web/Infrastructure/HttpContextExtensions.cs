using System.Net;
using KreyolMusic.Core.Routing;

namespace KreyolMusic.Web.Infrastructure;

public static class HttpContextExtensions
{
    public const string LangCookie = "lang_current";

    public static IPAddress? ClientIp(this HttpContext ctx) => ctx.Connection.RemoteIpAddress;

    public static string? UserAgent(this HttpContext ctx) => ctx.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null;

    /// <summary>"https://host" of the address the visitor is on. For share links and their previews, which must open this
    /// site even while kreyolmusic.com still points somewhere else. AllowedHosts limits which hosts get here.</summary>
    public static string Origin(this HttpContext ctx) => $"{ctx.Request.Scheme}://{ctx.Request.Host}";

    /// <summary>Language of the current URL, else the cookie, else the browser.</summary>
    public static string CurrentLang(this HttpContext ctx) =>
        ctx.GetRouteValue("lang") is string l && Languages.IsSupported(l)
            ? l
            : Languages.Negotiate(ctx.Request.Cookies[LangCookie], ctx.Request.Headers.AcceptLanguage);
}

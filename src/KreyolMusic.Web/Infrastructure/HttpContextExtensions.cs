using System.Net;
using KreyolMusic.Core.Routing;

namespace KreyolMusic.Web.Infrastructure;

public static class HttpContextExtensions
{
    public const string LangCookie = "lang_current";

    public static IPAddress? ClientIp(this HttpContext ctx) => ctx.Connection.RemoteIpAddress;

    public static string? UserAgent(this HttpContext ctx) => ctx.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null;

    /// <summary>Language of the current URL, else the cookie, else the browser.</summary>
    public static string CurrentLang(this HttpContext ctx) =>
        ctx.GetRouteValue("lang") is string l && Languages.IsSupported(l)
            ? l
            : Languages.Negotiate(ctx.Request.Cookies[LangCookie], ctx.Request.Headers.AcceptLanguage);
}

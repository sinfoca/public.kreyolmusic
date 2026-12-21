using KreyolMusic.Core.Routing;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Route constraint "lang": matches only the supported language codes, so
/// /en/news/1 matches and /xx/news/1 is a 404.</summary>
public sealed class LangRouteConstraint : IRouteConstraint
{
    public const string Name = "lang";

    public bool Match(HttpContext? httpContext, IRouter? route, string routeKey, RouteValueDictionary values,
        RouteDirection routeDirection) =>
        values.TryGetValue(routeKey, out var v) && Languages.IsSupported(v as string);
}

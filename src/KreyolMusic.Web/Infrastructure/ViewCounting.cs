using System.Text.RegularExpressions;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Which page requests count as a view: GETs from browsers, not crawlers, link previews or prefetches.</summary>
public static partial class ViewCounting
{
    [GeneratedRegex(@"bot|crawl|spider|slurp|preview|facebookexternalhit|embedly|whatsapp|telegram|discord|curl|wget|python|java/|headless|lighthouse",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Robots();

    public static bool Counts(HttpRequest request)
    {
        if (!HttpMethods.IsGet(request.Method)) return false;
        var agent = request.Headers.UserAgent.ToString();
        if (agent.Length == 0 || Robots().IsMatch(agent)) return false;
        var purpose = request.Headers["Sec-Purpose"].ToString() + request.Headers["Purpose"].ToString();
        return !purpose.Contains("prefetch", StringComparison.OrdinalIgnoreCase);
    }
}

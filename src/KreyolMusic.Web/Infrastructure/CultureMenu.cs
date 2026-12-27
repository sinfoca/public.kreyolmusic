using KreyolMusic.Core.Routing;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>
/// The menu shown inside a culture (every page under /{siteId}/{lang}/...).
/// Add an entry here to give every culture a new menu item.
/// </summary>
public static class CultureMenu
{
    /// <param name="LabelKey">UiText key for the label.</param>
    /// <param name="Section">The path segment after the language ("" for the culture's home), used to mark the current item.</param>
    public sealed record Item(string LabelKey, string Section, Func<int, string, string> Url);

    public static readonly IReadOnlyList<Item> Items =
    [
        new("culture.menu.home", "", SiteUrls.CultureHome),
        new("nav.news", "news", (siteId, lang) => SiteUrls.NewsList(lang, siteId)),
        new("nav.events", "events", (siteId, lang) => SiteUrls.Events(lang, siteId)),
        new("nav.artists", "artists", (siteId, lang) => SiteUrls.Artists(lang, siteId)),
        new("nav.shows", "shows", (siteId, lang) => SiteUrls.Shows(lang, siteId)),
        new("nav.marketplace", "businesses", (siteId, lang) => SiteUrls.Marketplace(lang, siteId)),
    ];

    /// <summary>The culture a request path belongs to: its first segment when that is a site id of 1 or more.</summary>
    public static int? SiteIdFromPath(string? path)
    {
        var first = (path ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return int.TryParse(first, System.Globalization.NumberStyles.None, null, out var id) && id > SiteUrls.GlobalSiteId ? id : null;
    }
}

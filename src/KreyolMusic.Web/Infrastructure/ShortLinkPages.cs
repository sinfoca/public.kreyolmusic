using System.Text.RegularExpressions;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Links;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Playlists;
using KreyolMusic.Core.Routing;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Where a QR code's short link (/go/{code}) leads, in the visitor's language.</summary>
public sealed partial class ShortLinkPages(IEventRepository events, IContestStore contests, IPlaylistStore playlists, IStoreRepository stores,
    EmailLinks links, StorageOptions storage, TimeProvider time)
{
    /// <summary>The address inside the codes. Like links in emails, it is the Azure address until Email:SiteUrl is set;
    /// codes made before then keep working for as long as this app answers on that address too.</summary>
    public string Url(string code) => links.BaseUrl + SiteUrls.ShortLink(code);

    /// <summary>Still on the Azure address, so it is too early to print.</summary>
    public bool IsTemporary => new Uri(links.BaseUrl).Host.EndsWith(".azurewebsites.net", StringComparison.OrdinalIgnoreCase);

    /// <summary>The page to open. When the event, contest, playlist or business isn't public (any more), the page that
    /// lists them: someone holding a poster should never land on "not found".</summary>
    public async Task<string> PathAsync(LinkTarget target, string lang, CancellationToken ct)
    {
        var id = target.TargetId ?? 0;
        return target.Kind switch
        {
            LinkKind.Event => await events.GetEventAsync(id, lang, ct) is { } e ? SiteUrls.Event(lang, id, e.SlugFor(lang)) : SiteUrls.Events(lang),
            LinkKind.Contest => await contests.GetAsync(id, ct) is { } c ? SiteUrls.Contest(lang, id, c.Slug(lang)) : SiteUrls.Contests(lang),
            LinkKind.Playlist => await playlists.GetAsync(id, null, ct) is { } p ? SiteUrls.Playlist(lang, id, p.Slug) : SiteUrls.Playlists(lang),
            LinkKind.Business => await stores.GetAsync(id, time.GetUtcNow(), ct) is { IsListed: true } s
                ? SiteUrls.Store(lang, id, Slug.From(s.Name, "store")) : SiteUrls.Marketplace(lang),
            LinkKind.App => AppLink.Path,
            _ => LangInPath().Replace(target.Path ?? "/", m => Languages.IsSupported(m.Groups[2].Value) ? $"/{m.Groups[1].Value}{lang}" : m.Value, 1),
        };
    }

    /// <summary>The path of a pasted address, or null when it isn't a public page of this site. Never another site: a
    /// printed code must not be able to send people elsewhere.</summary>
    public string? SitePath(string? address, string currentHost)
    {
        address = address?.Trim() ?? "";
        if (address.StartsWith('/')) address = "https://" + currentHost + address;
        else if (!address.Contains("://")) address = "https://" + address;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") || uri.UserInfo.Length > 0) return null;
        var site = new Uri(storage.SiteBaseUrl).Host;
        string[] hosts = [new Uri("https://" + currentHost).Host, new Uri(links.BaseUrl).Host, site, "www." + site];
        if (!hosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase)) return null;
        var path = uri.PathAndQuery;
        return path.Length > 500 || !Page().IsMatch(uri.AbsolutePath) || Private().IsMatch(uri.AbsolutePath) ? null : path;
    }

    [GeneratedRegex(@"^/((?:\d+/)?)([a-z]{2})(?=[/?]|$)")]
    private static partial Regex LangInPath();

    /// <summary>Pages start with their language, after a culture's number if any: /en/radio, /3/ht/news.</summary>
    [GeneratedRegex(@"^/(\d+/)?(en|ht|fr|es|pt|zh|ja)(/[^/\\]+)*/?$")]
    private static partial Regex Page();

    [GeneratedRegex(@"^/(\d+/)?[a-z]{2}/(account|sign-in|sign-out|moderation|email)(/|$)")]
    private static partial Regex Private();
}

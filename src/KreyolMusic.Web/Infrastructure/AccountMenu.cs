using KreyolMusic.Core.Routing;
using Microsoft.AspNetCore.Html;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>The menu beside every page of a member's account. Add an entry here to give members a new page.</summary>
public static class AccountMenu
{
    public const string Overview = "overview";
    public const string Playlists = "playlists";
    public const string Events = "events";
    public const string Businesses = "businesses";
    /// <summary>Left out of the menu while credits are switched off.</summary>
    public const string Credits = "credits";
    public const string Contests = "contests";
    public const string Profile = "profile";
    public const string Emails = "emails";
    /// <summary>What the fan's own page shows to others.</summary>
    public const string Page = "page";

    /// <param name="Icon">An SVG path on a 24 by 24 grid.</param>
    public sealed record Item(string Id, string LabelKey, Func<string, string> Url, string Icon)
    {
        public IHtmlContent Svg => new HtmlString("<svg aria-hidden=\"true\" width=\"22\" height=\"22\" viewBox=\"0 0 24 24\" fill=\"none\" "
            + "stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"" + Icon + "\"/></svg>");
    }

    public static readonly IReadOnlyList<Item> Items =
    [
        new(Overview, "account.overview", SiteUrls.Account, "M4 11l8-7 8 7v9h-5v-6H9v6H4z"),
        new(Playlists, "playlists.mine", SiteUrls.MyPlaylists, "M9 18V6l11-2v12M9 18a3 3 0 1 1-6 0 3 3 0 0 1 6 0zM20 16a3 3 0 1 1-6 0 3 3 0 0 1 6 0z"),
        new(Events, "myEvents.title", SiteUrls.MyEvents, "M4 6h16v14H4zM4 10h16M8 3v4M16 3v4"),
        new(Businesses, "market.mine", SiteUrls.MyStores, "M4 10v10h16V10M3 10l2-6h14l2 6zM10 20v-6h4v6"),
        new(Credits, "credits.title", SiteUrls.Credits, "M4 6c0-4 16-4 16 0s-16 4-16 0v6c0 4 16 4 16 0V6M4 12v6c0 4 16 4 16 0v-6"),
        new(Contests, "contests.title", SiteUrls.Contests, "M8 4h8v6a4 4 0 0 1-8 0zM8 6H4v1a4 4 0 0 0 4 4M16 6h4v1a4 4 0 0 1-4 4M12 14v4M8 20h8"),
        new(Profile, "account.edit", SiteUrls.Join, "M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM4 20c1-4 4-5 8-5s7 1 8 5"),
        new(Page, "fans.set.title", SiteUrls.AccountPage, "M4 4h16v16H4zM12 12a2.5 2.5 0 1 0 0-5 2.5 2.5 0 0 0 0 5zM7.5 17c.6-2.2 2.2-3 4.5-3s3.9.8 4.5 3"),
        new(Emails, "emails.manage", SiteUrls.AccountEmails, "M3 6h18v12H3zM3 7l9 7 9-7"),
    ];
}

/// <summary>What the menu needs. Counts: how many the member has, by item; only the overview shows them.</summary>
public sealed record AccountNav(string Lang, string Current, IReadOnlyDictionary<string, int>? Counts = null);

using KreyolMusic.Core.Admin;

namespace KreyolMusic.Web.Infrastructure;

public sealed record AdminNavLink(string Label, string Href, long Count = 0)
{
    public bool IsOn(string path) => path == Href || path.StartsWith(Href + "/", StringComparison.Ordinal);
}

public sealed record AdminNavGroup(string Label, IReadOnlyList<AdminNavLink> Links);

/// <summary>The admin's menus. Each lists only what this admin may open.</summary>
public static class AdminNav
{
    public static IReadOnlyList<AdminNavGroup> Groups(AdminUser a, WaitingCounts w)
    {
        IReadOnlyList<AdminNavLink> Only(params (bool Can, AdminNavLink Link)[] links) => links.Where(l => l.Can).Select(l => l.Link).ToList();
        var community = a.Can(AdminSections.Community);
        AdminNavGroup[] groups =
        [
            new("Content", Only((a.Can(AdminSections.News), new("Articles", "/admin/articles", w.Articles)), (a.Can(AdminSections.Events), new("Events", "/admin/events", w.Events)),
                (a.Can(AdminSections.Music), new("Music", "/admin/music", w.Releases)), (a.Can(AdminSections.Artists), new("Artists", "/admin/artists", w.Artists)))),
            new("Fans", Only((community, new("Fan posts", "/admin/community", w.Posts + w.Checks)), (community, new("Fan accounts", "/admin/fans")), (community, new("Quiz", "/admin/quiz")),
                (a.IsOwner, new("Contests", "/admin/contests", w.Contests)))),
            new("Business", Only((a.Can(AdminSections.Business), new("Listings", "/admin/business", w.Business)), (a.IsOwner, new("QR codes", "/admin/qr-codes")))),
        ];
        return groups.Where(g => g.Links.Count > 0).ToList();
    }

    /// <summary>The Create menu.</summary>
    public static IReadOnlyList<AdminNavLink> Create(AdminUser a) => new (bool Can, AdminNavLink Link)[]
    {
        (a.Can(AdminSections.News), new("Article", "/admin/articles/new")), (a.Can(AdminSections.Events), new("Event", "/admin/events/new")),
        (a.Can(AdminSections.Music), new("Release", "/admin/music/new")), (a.Can(AdminSections.Artists), new("Artist", "/admin/artists/new")),
        (a.Can(AdminSections.Community), new("Quiz question", "/admin/quiz/new")), (a.IsOwner, new("Contest", "/admin/contests/new")),
        (a.IsOwner, new("QR code", "/admin/qr-codes/new")),
    }.Where(l => l.Can).Select(l => l.Link).ToList();

    /// <summary>The tabs of Settings, owners only.</summary>
    public static readonly IReadOnlyList<AdminNavLink> Settings = [new("Team", "/admin/admins"), new("Moderators", "/admin/moderators"),
        new("Emails to fans", "/admin/emails"), new("Credits", "/admin/credits"), new("Translations", "/admin/translations"), new("Activity log", "/admin/log")];

    /// <summary>What the search box finds for this admin: "an article, event or fan". Empty when they have nothing to search.</summary>
    public static string SearchHint(AdminUser a)
    {
        var words = new (string Section, string Word)[] { (AdminSections.News, "article"), (AdminSections.Events, "event"), (AdminSections.Music, "release"),
            (AdminSections.Artists, "artist"), (AdminSections.Community, "fan") }.Where(x => a.Can(x.Section)).Select(x => x.Word).ToList();
        if (words.Count == 0) return "";
        var list = words.Count == 1 ? words[0] : string.Join(", ", words[..^1]) + " or " + words[^1];
        return $"Find {(list[0] is 'a' or 'e' ? "an" : "a")} {list}";
    }
}

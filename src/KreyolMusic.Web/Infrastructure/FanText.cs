using System.Net;
using System.Text.RegularExpressions;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using Microsoft.AspNetCore.Html;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Texts about fans: names that link to their page, and the lines under the bell.</summary>
public static partial class FanText
{
    /// <summary>The fan's name, linked when their page is open.</summary>
    public static IHtmlContent Name(string lang, Guid id, string name, IReadOnlySet<Guid> open) =>
        new HtmlString(open.Contains(id) ? $"<a class=\"fan-name\" href=\"{SiteUrls.Fan(lang, id, name)}\">{Encode(name)}</a>" : Encode(name));

    /// <summary>A text whose {0}, {1}… are themselves HTML. Everything else is encoded.</summary>
    public static IHtmlContent Format(string lang, string key, params object[] args)
    {
        var html = Hole().Replace(Encode(UiText.Get(lang, key)), m => args[m.Groups[1].Value[0] - '0'] switch
        {
            HtmlString h => h.Value ?? "",
            var other => Encode(other.ToString()),
        });
        return new HtmlString(html);
    }

    /// <summary>"Ti Jo and 2 others reacted to your thread", with the names and titles in bold.</summary>
    public static IHtmlContent Line(string lang, Notification n)
    {
        var who = Bold(n.ActorName);
        var title = Bold(n.Title ?? "");
        return n.Kind switch
        {
            NotificationKind.Trusted => new HtmlString($"{Bold(UiText.Get(lang, "notify.trusted"))} {Encode(UiText.Get(lang, "notify.trustedThanks"))}"),
            NotificationKind.Follow => Format(lang, "notify.follow", who),
            NotificationKind.Reaction => Format(lang, ReactionKey(n), People(lang, n, who)),
            _ => Format(lang, "notify." + n.Kind, who, title),
        };
    }

    /// <summary>The same as plain text, for emails.</summary>
    public static string Plain(string lang, Notification n) => WebUtility.HtmlDecode(Tag().Replace(Line(lang, n).ToString()!, ""));

    /// <summary>What to show under the line: what was written, or which thread people reacted to.</summary>
    public static string? Quote(Notification n) => n.Kind == NotificationKind.Reaction ? n.Title
        : n.Quote is { } q ? $"“{Short(q, 120)}”" : null;

    public static string Short(string text, int max)
    {
        var one = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return one.Length <= max ? one : one[..(max - 1)].TrimEnd() + "…";
    }

    public static string Ago(string lang, DateTimeOffset at, DateTimeOffset now)
    {
        var d = now - at;
        if (d < TimeSpan.FromMinutes(1)) return UiText.Get(lang, "notify.now");
        if (d < TimeSpan.FromHours(1)) return UiText.Format(lang, "notify.minutes", (int)d.TotalMinutes);
        if (d < TimeSpan.FromHours(24)) return UiText.Format(lang, "notify.hours", (int)d.TotalHours);
        return at.ToString("d MMM yyyy", System.Globalization.CultureInfo.GetCultureInfo(lang));
    }

    /// <summary>The page a line is about.</summary>
    public static string Target(string lang, Notification n) => (n.Kind, n.TargetType, n.TargetId) switch
    {
        (NotificationKind.Follow, _, _) => SiteUrls.Fan(lang, n.ActorId!.Value),
        (_, TargetType.Thread, { } id) => SiteUrls.Thread(lang, id, Slug.From(n.Title, "thread")) + Anchor(n),
        (_, TargetType.Playlist, { } id) => SiteUrls.Playlist(lang, id, Slug.From(n.Title, "playlist")) + Anchor(n),
        _ => SiteUrls.Community(lang),
    };

    private static string Anchor(Notification n) => n.CommentId is { } id ? $"#comment-{id}" : "";

    // Some languages say it differently for several people.
    private static string ReactionKey(Notification n) =>
        $"notify.reacted.{n.TargetType}" + (n.Others > 0 ? ".many" : "");

    private static IHtmlContent People(string lang, Notification n, HtmlString who) => n.Others switch
    {
        0 => who,
        1 => Format(lang, "notify.andOne", who),
        _ => Format(lang, "notify.andMany", who, n.Others),
    };

    private static HtmlString Bold(string s) => new($"<strong>{Encode(s)}</strong>");
    private static string Encode(string? s) => WebUtility.HtmlEncode(s ?? "");

    [GeneratedRegex(@"\{(\d)\}")] private static partial Regex Hole();
    [GeneratedRegex("<[^>]+>")] private static partial Regex Tag();
}

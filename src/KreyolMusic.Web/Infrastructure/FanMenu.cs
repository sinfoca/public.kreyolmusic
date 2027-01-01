namespace KreyolMusic.Web.Infrastructure;

/// <summary>The "more" menu on a fan's page and beside what fans wrote (Pages/Shared/_FanMenu.cshtml): report it, or block the
/// fan. Kind and Id: what to report. Back: the page to return to.</summary>
public sealed record FanMenu(string Lang, Guid FanId, string FanName, string Kind, string Id, string Back, bool IsReply = false)
{
    /// <summary>Stands for the name in the menu that social.js copies.</summary>
    public const string NameHole = "%name%";
}

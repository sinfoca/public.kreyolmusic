using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Moderation;

/// <summary>/{lang}/moderation: lists waiting, to-check, active or refused comments, replies and threads, with
/// buttons to publish or refuse each one. Only members whose role is moderator or admin can open it.</summary>
[Authorize]
public sealed class IndexModel(ISocialStore store, SocialService social, CurrentFan current, IFanConnectionStore connections) : SitePageModel
{
    [BindProperty(SupportsGet = true, Name = "status")] public string Status { get; set; } = ContentStatus.Inactive;

    public IReadOnlyList<ModerationItem> Items { get; private set; } = [];
    public int ToCheck { get; private set; }
    /// <summary>The answers of each listed thread's poll: they are approved together with the thread.</summary>
    public IReadOnlyDictionary<long, Poll> Polls { get; private set; } = new Dictionary<long, Poll>();

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null || !me.CanModerate) return Forbid();
        Status = ContentStatus.List(Status);
        ToCheck = await connections.CountToCheckAsync(me.MemberId, ct);
        Items = Status == ContentStatus.Check ? await connections.ToCheckAsync(me.MemberId, 200, ct) : await store.ListForModerationAsync(Status, 200, ct);
        Polls = await store.GetPollsAsync(Items.Where(i => i.Kind == "thread").Select(i => i.Id).ToList(), null, ct);
        Meta = new PageMeta { Title = T("moderation.title") + " | Kreyol Music", CanonicalPath = SiteUrls.Moderation(Lang), NoIndex = true };
        return Page();
    }

    public async Task<IActionResult> OnPostSetAsync(string kind, long id, string status, string? tab, CancellationToken ct)
    {
        var outcome = await social.SetStatusAsync(User.MemberId()!.Value, kind, id, status,
            HttpContext.ClientIp(), HttpContext.UserAgent(), ct);
        return outcome switch
        {
            SocialOutcome.NotAllowed => Forbid(),
            SocialOutcome.NotFound => NotFound(),
            SocialOutcome.Invalid => BadRequest(),
            _ => Redirect($"{SiteUrls.Moderation(Lang)}?status={ContentStatus.List(tab)}"),
        };
    }

    public async Task<IActionResult> OnPostCheckAsync(string kind, long id, Guid fan, CancellationToken ct) =>
        await social.CheckedAsync(User.MemberId()!.Value, kind, id, fan, HttpContext.ClientIp(), HttpContext.UserAgent(), ct) == SocialOutcome.Ok
            ? Redirect($"{SiteUrls.Moderation(Lang)}?status={ContentStatus.Check}") : Forbid();

    public string LinkFor(ModerationItem i) => i.TargetType switch
    {
        "fan" => SiteUrls.Fan(Lang, i.AuthorId),
        TargetType.Thread => $"{SiteUrls.Community(Lang)}/{i.TargetId}" + (i.Kind == "comment" ? $"#comment-{i.Id}" : ""),
        TargetType.News => $"/{Lang}/news/{i.TargetId}#comment-{i.Id}",
        TargetType.Event => $"/{Lang}/events/{i.TargetId}#comment-{i.Id}",
        TargetType.Playlist => $"{SiteUrls.Playlists(Lang)}/{i.TargetId}#comment-{i.Id}",
        _ => "#",
    };
}

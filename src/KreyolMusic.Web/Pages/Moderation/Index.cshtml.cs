using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Moderation;

/// <summary>/{lang}/moderation: lists inactive (or active) comments, replies and threads, with a
/// button to switch each one. Only members whose role is moderator or admin can open it.</summary>
[Authorize]
public sealed class IndexModel(ISocialStore store, SocialService social, CurrentFan current) : SitePageModel
{
    [BindProperty(SupportsGet = true, Name = "status")] public string Status { get; set; } = ContentStatus.Inactive;

    public IReadOnlyList<ModerationItem> Items { get; private set; } = [];
    /// <summary>The answers of each listed thread's poll: they are approved together with the thread.</summary>
    public IReadOnlyDictionary<long, Poll> Polls { get; private set; } = new Dictionary<long, Poll>();

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null || !me.CanModerate) return Forbid();
        if (!ContentStatus.IsValid(Status)) Status = ContentStatus.Inactive;
        Items = await store.ListForModerationAsync(Status, 200, ct);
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
            _ => Redirect($"{SiteUrls.Moderation(Lang)}?status={(tab == ContentStatus.Active ? ContentStatus.Active : ContentStatus.Inactive)}"),
        };
    }

    public string LinkFor(ModerationItem i) => i.TargetType switch
    {
        TargetType.Thread => $"{SiteUrls.Community(Lang)}/{i.TargetId}" + (i.Kind == "comment" ? $"#comment-{i.Id}" : ""),
        TargetType.News => $"/{Lang}/news/{i.TargetId}#comment-{i.Id}",
        TargetType.Event => $"/{Lang}/events/{i.TargetId}#comment-{i.Id}",
        TargetType.Playlist => $"{SiteUrls.Playlists(Lang)}/{i.TargetId}#comment-{i.Id}",
        _ => "#",
    };
}

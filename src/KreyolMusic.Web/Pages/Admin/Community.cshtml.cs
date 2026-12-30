using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/community: fans' comments and threads, waiting (inactive) or live, with a button to switch each.</summary>
public sealed class CommunityModel(CurrentAdmin current, ISocialStore social, AdminService admins) : AdminPageModel(current)
{
    protected override string? RequiredSection => AdminSections.Community;

    [BindProperty(SupportsGet = true, Name = "status")] public string Status { get; set; } = ContentStatus.Inactive;
    public IReadOnlyList<ModerationItem> Items { get; private set; } = [];
    public IReadOnlyDictionary<long, Poll> Polls { get; private set; } = new Dictionary<long, Poll>();

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Community";
        if (!ContentStatus.IsValid(Status)) Status = ContentStatus.Inactive;
        Items = await social.ListForModerationAsync(Status, 200, ct);
        Polls = await social.GetPollsAsync(Items.Where(i => i.Kind == "thread").Select(i => i.Id).ToList(), null, ct);
    }

    public async Task<IActionResult> OnPostSetAsync(string kind, long id, string status, string? tab, CancellationToken ct)
    {
        var outcome = await admins.SetCommentStatusAsync(Admin, kind, id, status, HttpContext.ClientIp(), ct);
        if (outcome == AdminOutcome.NotFound) return NotFound();
        if (outcome != AdminOutcome.Ok) return BadRequest();
        SetFlash(status == ContentStatus.Active ? "Published." : "Taken down.");
        return Redirect($"/admin/community?status={(tab == ContentStatus.Active ? ContentStatus.Active : ContentStatus.Inactive)}");
    }

    public string LinkFor(ModerationItem i) => i.TargetType switch
    {
        TargetType.Thread => $"{SiteUrls.Community(Languages.Default)}/{i.TargetId}" + (i.Kind == "comment" ? $"#comment-{i.Id}" : ""),
        TargetType.News => $"/{Languages.Default}/news/{i.TargetId}#comment-{i.Id}",
        TargetType.Event => $"/{Languages.Default}/events/{i.TargetId}#comment-{i.Id}",
        _ => "#",
    };
}

using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/community: fans' comments and threads, waiting, live or refused, with buttons to publish or refuse each.</summary>
public sealed class CommunityModel(CurrentAdmin current, ISocialStore social, AdminService admins) : AdminPageModel(current)
{
    protected override string? RequiredSection => AdminSections.Community;

    [BindProperty(SupportsGet = true, Name = "status")] public string Status { get; set; } = ContentStatus.Inactive;
    public IReadOnlyList<ModerationItem> Items { get; private set; } = [];
    public IReadOnlyDictionary<long, Poll> Polls { get; private set; } = new Dictionary<long, Poll>();

    /// <summary>The thread pinned to the top of the Community page.</summary>
    public CommunityThread? Question { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Fan posts";
        Status = ContentStatus.List(Status);
        Items = await social.ListForModerationAsync(Status, 200, ct);
        Polls = await social.GetPollsAsync(Items.Where(i => i.Kind == "thread").Select(i => i.Id).ToList(), null, ct);
        Question = await social.GetWeeklyQuestionAsync(ct);
    }

    public async Task<IActionResult> OnPostSetAsync(string kind, long id, string status, string? tab, CancellationToken ct)
    {
        var outcome = await admins.SetCommentStatusAsync(Admin, kind, id, status, HttpContext.ClientIp(), ct);
        if (outcome == AdminOutcome.NotFound) return NotFound();
        if (outcome != AdminOutcome.Ok) return BadRequest();
        SetFlash(Done(status, tab));
        return Redirect($"/admin/community?status={ContentStatus.List(tab)}");
    }

    /// <summary>Pins a live thread as the question of the week; without an id, unpins the current one.</summary>
    public async Task<IActionResult> OnPostQuestionAsync(long? id, CancellationToken ct)
    {
        var outcome = await admins.SetWeeklyQuestionAsync(Admin, id, HttpContext.ClientIp(), ct);
        if (outcome == AdminOutcome.NotFound) return NotFound();
        if (outcome != AdminOutcome.Ok) return BadRequest();
        SetFlash(id is null ? "Unpinned. The Community page has no question of the week now." : "Pinned to the top of the Community page.");
        return Redirect("/admin/community?status=active");
    }

    public static string Done(string status, string? was) =>
        status == ContentStatus.Active ? "Published." : was == ContentStatus.Active ? "Taken down." : "Refused.";

    public static string LinkFor(ModerationItem i) => i.TargetType switch
    {
        TargetType.Thread => $"{SiteUrls.Community(Languages.Default)}/{i.TargetId}" + (i.Kind == "comment" ? $"#comment-{i.Id}" : ""),
        TargetType.News => $"/{Languages.Default}/news/{i.TargetId}#comment-{i.Id}",
        TargetType.Event => $"/{Languages.Default}/events/{i.TargetId}#comment-{i.Id}",
        TargetType.Playlist => $"{SiteUrls.Playlists(Languages.Default)}/{i.TargetId}#comment-{i.Id}",
        _ => "#",
    };
}

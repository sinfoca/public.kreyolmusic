using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/fans/{id}: one fan's history and posts, with the ways to warn, pause, suspend or restore them, and
/// whether their replies wait for approval.</summary>
public sealed class FanModel(CurrentAdmin current, IFanAccountStore fans, ISocialStore social, AdminService admins, FanDesk desk, IFanConnectionStore connections,
    TimeProvider time) : AdminPageModel(current)
{
    public const int MaxPosts = 100;
    protected override string? RequiredSection => AdminSections.Community;

    [BindProperty(SupportsGet = true)] public Guid Id { get; set; }
    public FanAccount Fan { get; private set; } = null!;
    public IReadOnlyList<FanActionEntry> History { get; private set; } = [];
    public IReadOnlyList<ModerationItem> Posts { get; private set; } = [];
    public IReadOnlyDictionary<long, Poll> Polls { get; private set; } = new Dictionary<long, Poll>();
    public FanTrust Trust { get; private set; } = new(TrustMode.Auto, false, null, 0, 0);
    /// <summary>What was typed, when it could not be saved.</summary>
    public string? Reason { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await fans.GetAsync(Admin.UserId, Id, time.GetUtcNow(), ct) is not { } fan) return NotFound();
        Fan = fan;
        Title = fan.Name;
        Reason = TempData["fan.reason"] as string;
        Trust = await connections.GetTrustAsync(Admin.UserId, Id, time.GetUtcNow(), ct) ?? Trust;
        History = await fans.ActionsAsync(Admin.UserId, Id, ct);
        Posts = await fans.PostsAsync(Admin.UserId, Id, MaxPosts, ct);
        Polls = await social.GetPollsAsync(Posts.Where(i => i.Kind == "thread").Select(i => i.Id).ToList(), null, ct);
        return Page();
    }

    /// <summary>act: warn, pause-7, pause-30, suspend or restore.</summary>
    public async Task<IActionResult> OnPostActAsync(string? act, string? reason, bool takeDown, CancellationToken ct)
    {
        var parts = (act ?? "").Split('-', 2);
        var days = parts.Length == 2 && int.TryParse(parts[1], out var d) ? d : 0;
        var answer = await desk.ActAsync(Admin, Id, parts[0], days, reason, takeDown, HttpContext.ClientIp(), ct);
        if (answer.StartsWith("Not saved", StringComparison.Ordinal) && reason is { Length: <= FanAction.MaxReason }) TempData["fan.reason"] = reason;
        SetFlash(answer);
        return Redirect($"/admin/fans/{Id}");
    }

    public async Task<IActionResult> OnPostTrustAsync(string? mode, CancellationToken ct)
    {
        SetFlash(await desk.TrustAsync(Admin, Id, mode, HttpContext.ClientIp(), ct));
        return Redirect($"/admin/fans/{Id}#trust");
    }

    public async Task<IActionResult> OnPostSetAsync(string kind, long id, string status, string? was, CancellationToken ct)
    {
        var outcome = await admins.SetCommentStatusAsync(Admin, kind, id, status, HttpContext.ClientIp(), ct);
        if (outcome == AdminOutcome.NotFound) return NotFound();
        if (outcome != AdminOutcome.Ok) return BadRequest();
        SetFlash(CommunityModel.Done(status, was));
        return Redirect($"/admin/fans/{RouteData.Values["id"]}#posts");
    }

    public static string ActionText(FanActionEntry a) => a.Action switch
    {
        FanAction.Warn => "Warned",
        FanAction.Pause => $"Paused until {a.Until:d MMM yyyy}",
        FanAction.Suspend => "Suspended",
        _ => "Allowed to post again",
    };
}

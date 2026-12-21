using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Social;

/// <summary>Where the comment and reaction forms post: /{lang}/social/{type}/{id}/comment|react.
/// Plain form posts redirect back to the page; the reaction script asks for JSON instead.</summary>
[Authorize]
[EnableRateLimiting("fan-write")]
public sealed class ActModel(SocialService social, ISocialStore store) : SitePageModel
{
    [BindProperty(SupportsGet = true)] public string Type { get; set; } = "";
    [BindProperty(SupportsGet = true)] public long Id { get; set; }

    /// <summary>A GET lands here after sign-in from a form; send the fan to the page itself.</summary>
    public IActionResult OnGet() => Redirect(TargetPath() + "#comments");

    public async Task<IActionResult> OnPostCommentAsync(string? body, string? returnUrl, CancellationToken ct)
    {
        var result = await social.AddCommentAsync(User.MemberId()!.Value, Type, Id, body, ct);
        if (result.Outcome == SocialOutcome.NotFound) return NotFound();
        TempData[SocialBlock.FlashKey] = result.Outcome switch
        {
            SocialOutcome.Ok => T("social.sentForReview"),
            SocialOutcome.Invalid => T("social.invalid", 2000),
            SocialOutcome.TooMany => T("social.tooMany"),
            SocialOutcome.Suspended => T("social.suspended"),
            _ => T("social.completeProfile"),
        };
        var anchor = result.Ok ? $"#comment-{result.Value!.CommentId}" : "#comments";
        return Redirect(Back(returnUrl) + anchor);
    }

    public async Task<IActionResult> OnPostReactAsync(string? emoji, string? returnUrl, CancellationToken ct)
    {
        var memberId = User.MemberId()!.Value;
        var result = await social.ToggleReactionAsync(memberId, Type, Id, emoji, ct);
        if (result.Outcome == SocialOutcome.NotFound) return NotFound();
        var wantsJson = Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);
        if (!wantsJson) return Redirect(Back(returnUrl) + "#comments");
        if (!result.Ok) return StatusCode(result.Outcome == SocialOutcome.Invalid ? 400 : 403);
        var reactions = await store.GetReactionsAsync(Type, Id, memberId, ct);
        return new JsonResult(new { counts = reactions.Counts, mine = reactions.Mine });
    }

    private string Back(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) && !returnUrl.StartsWith("//") ? returnUrl : TargetPath();

    // The article and thread pages redirect these short forms to their canonical address.
    private string TargetPath() => Type switch
    {
        TargetType.Thread => $"{SiteUrls.Community(Lang)}/{Id}",
        TargetType.Event => $"/{Lang}/events/{Id}",
        _ => $"/{Lang}/news/{Id}",
    };
}

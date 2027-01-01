using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;
using KreyolMusic.Web.Pages.Fans;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Social;

/// <summary>Where the comment, reaction and poll forms post: /{lang}/social/{type}/{id}/comment|react|vote.
/// Plain form posts redirect back to the page; the reaction script asks for JSON instead.
/// A visitor who isn't signed in can comment or vote too: it is kept while they sign in, then /resume posts it.</summary>
[IgnoreAntiforgeryToken] // checked in OnPageHandlerExecutionAsync, after finding out who is posting
[EnableRateLimiting("fan-write")]
public sealed class ActModel(SocialService social, ISocialStore store, CurrentFan current, PendingPosts pending,
    IAntiforgery antiforgery) : SitePageModel
{
    private const string Comment = "comment";
    private const string Vote = "vote";

    [BindProperty(SupportsGet = true)] public string Type { get; set; } = "";
    [BindProperty(SupportsGet = true)] public long Id { get; set; }

    private string BasePath => $"/{Lang}/social/{Type}/{Id}";
    private string ResumePath => BasePath + "/resume";

    public override async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        if (HttpMethods.IsPost(Request.Method))
        {
            var validForm = await antiforgery.IsRequestValidAsync(HttpContext);
            if (User.MemberId() is null)
            {
                // Only what was really typed on our own page is kept; anything else just gets the sign-in page.
                var kept = validForm && Keep();
                context.Result = kept ? Redirect(SignInThen(ResumePath)) : Challenge();
                return;
            }
            if (!validForm)
            {
                context.Result = BadRequest();
                return;
            }
        }
        await next();
    }

    /// <summary>A GET lands here after sign-in from a form; send the fan to the page itself.</summary>
    public IActionResult OnGet() => Redirect(TargetPath() + "#comments");

    /// <summary>Back from signing in: posts what the visitor had written or picked.</summary>
    public async Task<IActionResult> OnGetResumeAsync(CancellationToken ct)
    {
        if (User.MemberId() is null) return Challenge();
        if (pending.Read(HttpContext) is not { } post) return Redirect(TargetPath() + "#comments");
        if (await current.GetAsync(ct) is { } me && me.Status is not (MemberStatus.Active or MemberStatus.Suspended))
        {
            // New fans pick a display name first, then come back here.
            TempData[SignInModel.ReturnKey] = ResumePath;
            return Redirect(SiteUrls.Join(Lang));
        }
        pending.Forget(HttpContext, BasePath);
        return post.Action == Vote && long.TryParse(post.Value, out var optionId)
            ? await OnPostVoteAsync(optionId, post.ReturnUrl, ct)
            : await OnPostCommentAsync(post.Value, post.ReturnUrl, ct);
    }

    public async Task<IActionResult> OnPostCommentAsync(string? body, string? returnUrl, CancellationToken ct)
    {
        var result = await social.AddCommentAsync(User.MemberId()!.Value, Type, Id, body, ct);
        if (result.Outcome == SocialOutcome.NotFound) return NotFound();
        if (result is { Ok: true, Value.IsActive: true }) TempData[FanBell.LiveKey] = result.Value.CommentId.ToString(); // trusted: said under the comment
        else if (result.Ok || result.Outcome != SocialOutcome.Paused) // the page itself says that posting is paused
            TempData[SocialBlock.FlashKey] = result.Ok ? T("social.sentForReview") : Problem(result.Outcome);
        if (result.Ok) TempData[FanBell.PostedKey] = "1";
        var anchor = result.Ok ? $"#comment-{result.Value!.CommentId}" : "#comments";
        return Redirect(Back(returnUrl) + anchor);
    }

    public async Task<IActionResult> OnPostVoteAsync(long optionId, string? returnUrl, CancellationToken ct)
    {
        if (Type != TargetType.Thread) return NotFound();
        var outcome = await social.VoteAsync(User.MemberId()!.Value, Id, optionId, ct);
        if (outcome == SocialOutcome.NotFound) return NotFound();
        if (outcome == SocialOutcome.Ok) return Redirect(Back(returnUrl) + "#poll");
        if (outcome != SocialOutcome.Paused) TempData[SocialBlock.FlashKey] = Problem(outcome);
        return Redirect(Back(returnUrl) + "#comments");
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

    private bool Keep()
    {
        var action = RouteData.Values["handler"] as string;
        var value = Request.Form[action == Vote ? "optionId" : "body"].ToString();
        if (action is not (Comment or Vote) || !TargetType.IsValid(Type) || string.IsNullOrWhiteSpace(value)) return false;
        pending.Keep(HttpContext, BasePath, new PendingPost(action, value, Request.Form["returnUrl"]));
        return true;
    }

    private string SignInThen(string path) => $"{SiteUrls.SignIn(Lang)}?returnUrl={Uri.EscapeDataString(path)}";

    private string Problem(SocialOutcome outcome) => outcome switch
    {
        SocialOutcome.Invalid => T("social.invalid", 2000),
        SocialOutcome.TooMany => T("social.tooMany"),
        SocialOutcome.Suspended => T("social.suspended"),
        _ => T("social.completeProfile"),
    };

    private string Back(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) && !returnUrl.StartsWith("//") ? returnUrl : TargetPath();

    // The article, thread and playlist pages redirect these short forms to their canonical address.
    private string TargetPath() => Type switch
    {
        TargetType.Thread => $"{SiteUrls.Community(Lang)}/{Id}",
        TargetType.Event => $"/{Lang}/events/{Id}",
        TargetType.Playlist => $"{SiteUrls.Playlists(Lang)}/{Id}",
        _ => $"/{Lang}/news/{Id}",
    };
}

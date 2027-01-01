using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Fans;

/// <summary>Where the Follow and Block buttons of a fan post: /{lang}/fans/{id}/do/follow|block. Signed-out fans sign in first and
/// come back here by GET, which returns them to the fan's page.</summary>
[Authorize]
[EnableRateLimiting("fan-write")]
public sealed class FanActModel(IFanConnectionStore store, CurrentFan current, TimeProvider time) : SitePageModel
{
    [BindProperty(SupportsGet = true)] public Guid Id { get; set; }
    [BindProperty(SupportsGet = true)] public string Act { get; set; } = "";

    public IActionResult OnGet() => Redirect(SiteUrls.Fan(Lang, Id));

    public async Task<IActionResult> OnPostAsync(bool on, string? back, CancellationToken ct)
    {
        var me = User.MemberId()!.Value;
        var target = SignInModel.SafeReturnUrl(back) ?? SiteUrls.Fan(Lang, Id);
        if (Act == "follow")
        {
            if (!await store.FollowAsync(me, Id, on, time.GetUtcNow(), ct))
                TempData["site.flash"] = T((await current.GetAsync(ct))?.Status == Core.Fans.MemberStatus.Active ? "fans.cantFollow" : "fans.needsProfile");
            return Redirect(target);
        }
        if (!await store.BlockAsync(me, Id, on, time.GetUtcNow(), ct)) return NotFound();
        TempData["site.flash"] = T(on ? "fans.blocked" : "fans.unblocked");
        return Redirect(target);
    }
}

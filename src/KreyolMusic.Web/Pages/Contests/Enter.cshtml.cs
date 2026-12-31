using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Contests;

/// <summary>Where the entry form posts: /{lang}/contests/{id}/enter. Goes back to the contest.</summary>
[Authorize]
[EnableRateLimiting("fan-write")]
public sealed class EnterModel(IContestStore contests, CurrentFan current, TimeProvider time) : SitePageModel
{
    public async Task<IActionResult> OnGetAsync(long id, CancellationToken ct) =>
        await contests.GetAsync(id, ct) is { } c ? Redirect(SiteUrls.Contest(Lang, id, c.Slug(Lang))) : NotFound();

    public async Task<IActionResult> OnPostAsync(long id, string? country, bool adult, bool rules, CancellationToken ct)
    {
        if (await contests.GetAsync(id, ct) is not { } c) return NotFound();
        var path = SiteUrls.Contest(Lang, id, c.Slug(Lang));
        if (await current.GetAsync(ct) is { Status: MemberStatus.Pending })
        {
            TempData[Fans.SignInModel.ReturnKey] = path;
            return Redirect(SiteUrls.Join(Lang));
        }
        var outcome = !adult || !rules || string.IsNullOrEmpty(country) ? "checks"
            : await contests.EnterAsync(User.MemberId()!.Value, id, country, Lang, time.GetUtcNow(), ct);
        if (outcome is not ("ok" or "already"))
            TempData[ContestModel.FlashKey] = T(outcome switch
            {
                "checks" or "country" => "contests.errChecks",
                "team" => "contests.errTeam",
                _ => "contests.errClosed",
            });
        return Redirect(path + "#enter");
    }
}

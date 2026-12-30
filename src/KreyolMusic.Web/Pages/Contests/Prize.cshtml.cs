using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Contests;

/// <summary>/{lang}/account/prizes/{id}: a winner answers the math question and says where to send the prize.</summary>
[Authorize]
[EnableRateLimiting("fan-write")]
public sealed class PrizeModel(IContestStore contests, CurrentFan current, TimeProvider time) : SitePageModel
{
    [BindProperty] public string? Answer { get; set; }
    [BindProperty] public string? FullName { get; set; }
    [BindProperty] public string? Address { get; set; }
    [BindProperty] public string? Size { get; set; }
    [BindProperty] public bool ShowName { get; set; }

    public WonPrize Prize { get; private set; } = null!;
    public string? DisplayName { get; private set; }
    public string? Error { get; private set; }
    public bool IsLate => Prize.Status == "notified" && time.GetUtcNow() >= Prize.ClaimBy;

    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken ct) => await LoadAsync(id, ct) ? Page() : NotFound();

    public async Task<IActionResult> OnPostAsync(Guid id, CancellationToken ct)
    {
        var answer = int.TryParse(Answer?.Trim(), out var n) ? n : (int?)null;
        var outcome = await contests.ClaimAsync(User.MemberId()!.Value, id,
            new PrizeClaim(answer, FullName, Address, Size, ShowName), time.GetUtcNow(), ct);
        if (outcome != "invalid") return Redirect(SiteUrls.Prize(Lang, id));
        Error = T("contests.prize.invalid");
        return await LoadAsync(id, ct) ? Page() : NotFound();
    }

    private async Task<bool> LoadAsync(Guid id, CancellationToken ct)
    {
        if (await current.GetAsync(ct) is not { } fan || (await contests.PrizesAsync(fan.MemberId, id, ct)).FirstOrDefault() is not { } prize) return false;
        (Prize, DisplayName) = (prize, fan.DisplayName);
        Response.Headers.CacheControl = "no-store";
        Meta = new PageMeta { Title = T("contests.prize.drawn") + " | Kreyol Music", CanonicalPath = SiteUrls.Prize(Lang, id), NoIndex = true };
        return true;
    }
}

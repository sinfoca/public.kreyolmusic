using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Credits;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/credits (owners only): switches credits on or off, sets prices and packs, and gives credits to a fan.</summary>
public sealed class CreditsModel(CurrentAdmin current, ICreditStore credits, IPackPayments payments, IAdminStore admins,
    TimeProvider time) : AdminPageModel(current)
{
    protected override bool RequiresOwner => true;

    public CreditSummary Summary { get; private set; } = null!;
    public IReadOnlyDictionary<string, ServicePrice> Prices { get; private set; } = null!;
    public IReadOnlyList<CreditPack> Packs { get; private set; } = [];
    public IReadOnlyList<CreditEntry> Latest { get; private set; } = [];
    public bool CanSell => payments.IsReady;

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Credits";
        Summary = await credits.SummaryAsync(time.GetUtcNow(), ct);
        Prices = await credits.PricesAsync(ct);
        Packs = await credits.PacksAsync(ct);
        Latest = await credits.LatestAsync(50, ct);
    }

    public async Task<IActionResult> OnPostSwitchAsync(bool enabled, CancellationToken ct)
    {
        var ok = await credits.SwitchAsync(Admin.UserId, enabled, time.GetUtcNow(), ct);
        return await DoneAsync(ok ? "ok" : "not_allowed", "credits.switch", enabled ? "on" : "off",
            enabled ? "Credits are on." : "Credits are off: every listing shows everything for free.", ct);
    }

    public async Task<IActionResult> OnPostPriceAsync(string? code, int amount, CancellationToken ct) =>
        await DoneAsync(await credits.SetPriceAsync(Admin.UserId, code ?? "", amount, ct), "credits.price", $"{code} = {amount}", "Price saved.", ct);

    public async Task<IActionResult> OnPostPackAsync(int id, decimal usd, int amount, CancellationToken ct) =>
        await DoneAsync(usd is < 1 or > 10000 ? "invalid" : await credits.SetPackAsync(Admin.UserId, id, (int)Math.Round(usd * 100), amount, ct),
            "credits.pack", $"{id}: US${usd} = {amount}", "Pack saved.", ct);

    public async Task<IActionResult> OnPostAdjustAsync(string? email, int amount, string? note, CancellationToken ct) =>
        await DoneAsync(await credits.AdjustAsync(Admin.UserId, email ?? "", amount, note ?? "", time.GetUtcNow(), ct),
            "credits.adjust", $"{email}: {amount} ({note})", "Done. The fan sees it in their history.", ct);

    private async Task<IActionResult> DoneAsync(string outcome, string action, string detail, string message, CancellationToken ct)
    {
        if (outcome == "ok") await admins.LogAsync(Admin.UserId, Admin.Email, action, detail, HttpContext.ClientIp(), time.GetUtcNow(), ct);
        SetFlash(outcome switch
        {
            "ok" => message,
            "not_found" => "Nothing changed: no active fan has that email.",
            "too_low" => "Nothing changed: the fan doesn't have that many credits left.",
            "invalid" => "Nothing changed: check the numbers, and add a reason when you give or take credits.",
            _ => "Nothing changed.",
        });
        return Redirect("/admin/credits");
    }

    public static string ServiceName(string code) => code switch
    {
        CreditService.Way => "Each extra way to buy, a month", CreditService.Media => "Photos and video, a month",
        CreditService.Full => "Full listing: the most a listing costs a month", CreditService.Featured => "Featured first in its category, 7 days",
        CreditService.Event => "Event at the top of the events page, 7 days", CreditService.Newsletter => "One mention in the weekly email",
        CreditService.Home => "Homepage banner, 7 days", _ => code,
    };
}

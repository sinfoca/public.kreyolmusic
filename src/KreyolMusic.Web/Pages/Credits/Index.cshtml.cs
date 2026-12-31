using KreyolMusic.Core.Credits;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Credits;

/// <summary>/{lang}/account/credits: the fan's credits: what their listings use, promotions, packs to buy and the history.
/// Not found while credits are switched off.</summary>
[Authorize]
public sealed class IndexModel(ICreditStore credits, IPackPayments payments, IMemberEventStore events,
    KreyolMusic.Core.Alerts.IAlertStore emails, CurrentFan current, TimeProvider time, ILogger<IndexModel> log) : SitePageModel
{
    public int Balance { get; private set; }
    public IReadOnlyDictionary<string, ServicePrice> Prices { get; private set; } = new Dictionary<string, ServicePrice>();
    public IReadOnlyList<CreditListing> Listings { get; private set; } = [];
    public IReadOnlyList<MemberEvent> Events { get; private set; } = [];
    public IReadOnlyList<Promotion> Promotions { get; private set; } = [];
    public IReadOnlyList<CreditEntry> History { get; private set; } = [];
    public IReadOnlyList<CreditPack> Packs { get; private set; } = [];
    public bool CanBuy => payments.IsReady;
    public bool NewsletterOpen { get; private set; }
    public string? Flash { get; private set; }
    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync(string? paid, CancellationToken ct)
    {
        if (await GuardAsync(ct) is { } stop) return stop;
        if (paid is not null)
        {
            // Back from paying. The payment company also tells the site by itself; whichever comes first gives the credits.
            try
            {
                var done = await payments.FindAsync(paid, ct) is { } p
                    && await credits.OrderPaidAsync(p.OrderId, p.AmountCents, p.Currency, p.Reference, time.GetUtcNow(), ct) is "ok" or "already";
                TempData["credits.flash"] = T(done ? "credits.bought" : "credits.paymentWaits");
            }
            catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException && !ct.IsCancellationRequested)
            {
                log.LogWarning(e, "The payment could not be looked up");
                TempData["credits.flash"] = T("credits.paymentWaits");
            }
            return Redirect(SiteUrls.Credits(Lang));
        }
        Flash = TempData["credits.flash"] as string;
        Error = TempData["credits.error"] as string;
        return Page();
    }

    public async Task<IActionResult> OnPostPromoteAsync(string? service, long target, CancellationToken ct)
    {
        if (await GuardAsync(ct) is { } stop) return stop;
        var r = await credits.PromoteAsync(User.MemberId()!.Value, service ?? "", target, time.GetUtcNow(), ct);
        if (r.Outcome == "ok")
            TempData["credits.flash"] = service == CreditService.Newsletter
                ? T("credits.promotedNews", Day(r.StartsAt!.Value.AddDays(1)))
                : T("credits.promoted", Day(r.StartsAt!.Value), Day(r.EndsAt!.Value));
        else
            TempData["credits.error"] = T(r.Outcome switch
            {
                "no_credits" => "credits.notEnough", "full" => "credits.full", "unavailable" => "credits.noNewsletter",
                "not_ready" => "credits.notReady", _ => "credits.pickOne",
            });
        return Redirect(SiteUrls.Credits(Lang));
    }

    public async Task<IActionResult> OnPostBuyAsync(int pack, CancellationToken ct)
    {
        if (await GuardAsync(ct) is { } stop) return stop;
        if (!payments.IsReady) return NotFound();
        if (await credits.OrderAsync(User.MemberId()!.Value, pack, time.GetUtcNow(), ct) is not { } order) return BadRequest();
        var here = $"{Request.Scheme}://{Request.Host}{SiteUrls.Credits(Lang)}";
        try
        {
            return Redirect(await payments.StartAsync(order, "Kreyol Music: " + T("credits.amount", order.Credits), Lang, here, here + "#buy", ct));
        }
        catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogError(e, "The payment page could not be opened");
            TempData["credits.error"] = T("credits.paymentDown");
            return Redirect(SiteUrls.Credits(Lang) + "#buy");
        }
    }

    private async Task<IActionResult?> GuardAsync(CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null) return Redirect(SiteUrls.SignIn(Lang));
        if (me.Status == MemberStatus.Pending) return Redirect(SiteUrls.Join(Lang));
        var now = time.GetUtcNow();
        if (await credits.BalanceAsync(me.MemberId, now, ct) is not { } balance) return NotFound();
        Balance = balance;
        Prices = await credits.PricesAsync(ct);
        Listings = await credits.ListingsAsync(me.MemberId, now, ct);
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        Events = (await events.ListAsync(me.MemberId, ct)).Where(e => e.State == "live" && (e.End ?? e.Start) >= today).ToList();
        Promotions = await credits.PromotionsAsync(me.MemberId, now, ct);
        History = await credits.HistoryAsync(me.MemberId, 100, ct);
        Packs = await credits.PacksAsync(ct);
        NewsletterOpen = (await emails.GetSettingsAsync(now, ct)).IsOpen;
        Meta = new PageMeta { Title = T("credits.title") + " | Kreyol Music", CanonicalPath = SiteUrls.Credits(Lang), NoIndex = true };
        return null;
    }

    /// <summary>What a promotion can be bought for: listed businesses, or events still to come.</summary>
    public IReadOnlyList<(long Id, string Name)> Targets(string service) => service == CreditService.Event
        ? Events.Select(e => (e.EventId, e.Title ?? "—")).ToList()
        : Listings.Where(l => l.Status == StoreStatus.Active).Select(l => (l.StoreId, l.Name)).ToList();

    public string TargetName(Promotion p) => (p.Service == CreditService.Event
        ? Events.FirstOrDefault(e => e.EventId == p.TargetId)?.Title
        : Listings.FirstOrDefault(l => l.StoreId == p.TargetId)?.Name) ?? "—";

    public string Day(DateTimeOffset at) => at.UtcDateTime.ToString("d MMM yyyy", System.Globalization.CultureInfo.GetCultureInfo(Lang));

    public static string Dollars(int cents) => "US$" + (cents % 100 == 0 ? (cents / 100).ToString() : (cents / 100m).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
}

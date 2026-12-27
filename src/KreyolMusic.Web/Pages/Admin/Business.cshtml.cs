using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Market;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/business: approve new businesses (which starts their 6 free months), or suspend them.</summary>
public sealed class BusinessModel(CurrentAdmin current, IStoreRepository stores, AdminService admins, SiteRegistry sites,
    BusinessCatalog catalog, TimeProvider time) : AdminPageModel(current)
{
    protected override string? RequiredSection => AdminSections.Business;

    [BindProperty(SupportsGet = true, Name = "status")] public string Status { get; set; } = StoreStatus.Pending;
    public IReadOnlyList<StoreModerationItem> Items { get; private set; } = [];
    public IReadOnlyList<BusinessCategory> Categories { get; private set; } = [];
    public IReadOnlyList<Site> Sites { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Business directory";
        if (!StoreStatus.IsValid(Status)) Status = StoreStatus.Pending;
        Items = await stores.ListForModerationAsync(Status, time.GetUtcNow(), 500, ct);
        Sites = await sites.AllAsync(ct);
        Categories = await catalog.AllAsync(ct);
    }

    public async Task<IActionResult> OnPostSetAsync(long id, string status, string? tab, CancellationToken ct)
    {
        var outcome = await admins.SetBusinessStatusAsync(Admin, id, status, HttpContext.ClientIp(), ct);
        if (outcome == AdminOutcome.NotFound) return NotFound();
        if (outcome != AdminOutcome.Ok) return BadRequest();
        SetFlash(status == StoreStatus.Active ? "Approved." : "Suspended.");
        return Redirect($"/admin/business?status={(StoreStatus.IsValid(tab) ? tab : StoreStatus.Pending)}");
    }

    public string StatusLabel(string s) => s switch
    {
        StoreStatus.Pending => "Waiting",
        StoreStatus.Active => "Listed",
        _ => "Suspended",
    };

    public string CultureName(int siteId) => siteId == 0 ? "All cultures" : Sites.FirstOrDefault(s => s.SiteId == siteId)?.Name ?? "—";
}

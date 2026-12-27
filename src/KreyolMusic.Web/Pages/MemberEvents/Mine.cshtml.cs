using KreyolMusic.Core.Content;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.MemberEvents;

/// <summary>/{lang}/account/events: the events the signed-in member submitted, with their review state.</summary>
[Authorize]
public sealed class MineModel(IMemberEventStore events, SiteRegistry sites, CurrentFan current) : SitePageModel
{
    public IReadOnlyList<MemberEvent> Items { get; private set; } = [];
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public string? Flash { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null) return Redirect(SiteUrls.SignIn(Lang));
        if (me.Status == MemberStatus.Pending) return Redirect(SiteUrls.Join(Lang));
        Items = await events.ListAsync(me.MemberId, ct);
        Sites = await sites.AllAsync(ct);
        Flash = TempData["events.flash"] as string;
        Meta = new PageMeta { Title = T("myEvents.title") + " | Kreyol Music", CanonicalPath = SiteUrls.MyEvents(Lang), NoIndex = true };
        return Page();
    }

    public async Task<IActionResult> OnPostWithdrawAsync(long id, CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null) return Redirect(SiteUrls.SignIn(Lang));
        if (await events.WithdrawAsync(me.MemberId, id, ct)) TempData["events.flash"] = T("myEvents.withdrawn");
        return Redirect(SiteUrls.MyEvents(Lang));
    }

    public string CultureName(int siteId) => Sites.FirstOrDefault(s => s.SiteId == siteId)?.Name ?? T("myEvents.general");
}

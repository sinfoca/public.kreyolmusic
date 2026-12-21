using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Events;

/// <summary>/{lang}/events (every culture) and /{siteId}/{lang}/events (one culture).</summary>
public sealed class IndexModel(IEventRepository events, SiteRegistry sites, TimeProvider time) : SitePageModel
{
    [BindProperty(SupportsGet = true)] public int SiteId { get; set; }

    public Site? Site { get; private set; }
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public EventCalendar.Groups Groups { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (SiteId != SiteUrls.GlobalSiteId)
        {
            Site = await sites.FindAsync(SiteId, ct);
            if (Site is null) return NotFound();
        }
        Sites = await sites.AllAsync(ct);
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        Groups = EventCalendar.Group(await events.GetEventsAsync(SiteId, Lang, ct: ct), today);

        var meta = new PageMeta
        {
            Title = (Site is null ? T("events.title") : T("events.cultureTitle", Site.Name)) + " | Kreyol Music",
            Description = T("events.lead"),
            CanonicalPath = SiteUrls.Events(Lang, SiteId),
        };
        AddLanguageAlternates(meta, l => SiteUrls.Events(l, SiteId));
        Meta = meta;
        return Page();
    }
}

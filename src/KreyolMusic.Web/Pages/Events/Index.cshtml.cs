using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Events;

/// <summary>/{lang}/events (every culture) and /{siteId}/{lang}/events (one culture).
/// Narrowed by ?kind=, ?when=week, month or past, or searched with ?q=, it is one list instead of sections, and not indexed.</summary>
public sealed class IndexModel(IEventRepository events, SiteRegistry sites, TimeProvider time,
    KreyolMusic.Core.Credits.ICreditStore credits) : SitePageModel
{
    [BindProperty(SupportsGet = true)] public int SiteId { get; set; }

    public Site? Site { get; private set; }
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public EventCalendar.Groups Groups { get; private set; } = null!;
    /// <summary>Upcoming events whose organizers paid to be at the top; they aren't repeated below.</summary>
    public IReadOnlyList<EventSummary> Promoted { get; private set; } = [];

    public string? Kind { get; private set; }
    public string? When { get; private set; }
    public string? Search { get; private set; }
    /// <summary>The events of a filter or search; null for the whole page with its sections.</summary>
    public List<(EventSummary Event, DateOnly? Anniversary)>? Shown { get; private set; }
    /// <summary>Nothing is written as the visitor typed it; these are the closest.</summary>
    public bool Guessed { get; private set; }
    /// <summary>Only filters that lead to events, with how many.</summary>
    public IReadOnlyList<(string When, int Count)> Whens { get; private set; } = [];
    public IReadOnlyList<(string Kind, int Count)> Kinds { get; private set; } = [];
    public IReadOnlyList<(Site Site, string Url)> Cultures { get; private set; } = [];

    public string FilterUrl(string? kind, string? when) => SiteUrls.EventsFiltered(Lang, SiteId, kind, when);

    private static readonly string[] AllWhens = ["week", "month", "past"];
    private static readonly string[] AllKinds = [EventKind.Show, EventKind.Event, EventKind.Cultural, EventKind.Historical];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (SiteId != SiteUrls.GlobalSiteId)
        {
            Site = await sites.FindAsync(SiteId, ct);
            if (Site is null) return NotFound();
        }
        Sites = await sites.AllAsync(ct);
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var everywhere = await events.GetEventsAsync(SiteUrls.GlobalSiteId, Lang, ct: ct);
        var all = SiteId == SiteUrls.GlobalSiteId ? everywhere : everywhere.Where(e => e.SiteId == SiteId).ToList();
        Groups = EventCalendar.Group(all, today);
        Cultures = Sites.Where(s => s.SiteId == SiteId || everywhere.Any(e => e.SiteId == s.SiteId))
            .Select(s => (s, SiteUrls.Events(Lang, s.SiteId))).ToList();
        Narrow(all, today);
        var paid = await credits.PromotedAsync(KreyolMusic.Core.Credits.CreditService.Event, time.GetUtcNow(), ct);
        if (paid.Count > 0)
        {
            Promoted = Groups.Upcoming.Where(e => paid.Contains(e.EventId)).ToList();
            Groups = Groups with { Upcoming = Groups.Upcoming.Where(e => !paid.Contains(e.EventId)).ToList() };
        }

        var meta = new PageMeta
        {
            Title = (Site is null ? T("events.title") : T("events.cultureTitle", Site.Name)) + " | Kreyol Music",
            Description = T("events.lead"),
            CanonicalPath = SiteUrls.Events(Lang, SiteId),
            NoIndex = Shown is not null,
        };
        AddLanguageAlternates(meta, l => SiteUrls.Events(l, SiteId));
        Meta = meta;
        return Page();
    }

    private void Narrow(IReadOnlyList<EventSummary> all, DateOnly today)
    {
        var (kind, when) = (Request.Query["kind"].ToString(), Request.Query["when"].ToString());
        Kind = AllKinds.Contains(kind) ? kind : null;
        When = AllWhens.Contains(when) ? when : null;
        Search = KreyolMusic.Web.Pages.Search.IndexModel.Clean(Request.Query["q"]);

        // A search looks through everything, so the buttons only narrow the whole list.
        Whens = AllWhens.Select(w => (w, EventFilter.Apply(all, Kind, w, today).Count)).Where(w => w.Count > 0 || w.w == When).ToList();
        Kinds = AllKinds.Select(k => (k, EventFilter.Apply(all, k, When, today).Count)).Where(k => k.Count > 0 || k.k == Kind).ToList();
        if (Search is not null)
        {
            (Kind, When) = (null, null);
            var index = StoryCatalog.EventIndex(all, Sites, today, Lang);
            var found = index.Find(Search);
            if (Guessed = found.Count == 0) found = index.Guess(Search);
            Shown = found.Select(e => (e, (DateOnly?)null)).ToList();
        }
        else if (Kind is not null || When is not null) Shown = EventFilter.Apply(all, Kind, When, today);
    }
}

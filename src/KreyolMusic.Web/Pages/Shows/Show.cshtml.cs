using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Shows;

/// <summary>One show: /{lang}/shows/{id}/{slug}. Its host, episodes and the events that belong to it
/// (tevent.object_category 'show' with object_category_id = the show). A wrong slug gets a 301; the live
/// site's /show/{id} (no language) gets a 302.</summary>
public sealed class ShowModel(IShowRepository shows, IEventRepository events, SiteRegistry sites, StorageOptions storage,
    TimeProvider time) : SitePageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? Slug { get; set; }

    public Show Show { get; private set; } = null!;
    public Site? Site { get; private set; }
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public IReadOnlyList<EventSummary> Upcoming { get; private set; } = [];
    public IReadOnlyList<EventSummary> Past { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var langless = !Languages.IsSupported(RouteLang);
        var show = await shows.GetShowAsync(Id, ct);
        if (show is null) return NotFound();

        var canonicalPath = SiteUrls.Show(Lang, show.Summary.ShowId, show.Summary.Slug);
        if (langless) return Redirect(canonicalPath);
        if (!string.Equals(Request.Path.Value, canonicalPath, StringComparison.Ordinal))
            return RedirectPermanent(canonicalPath + Request.QueryString);

        Show = show;
        Sites = await sites.AllAsync(ct);
        Site = Sites.FirstOrDefault(s => s.SiteId == show.Summary.SiteId && s.SiteId != SiteUrls.GlobalSiteId);
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var showEvents = await events.GetShowEventsAsync(show.Summary.ShowId, Lang, ct);
        Upcoming = showEvents.Where(e => (e.EndsOn ?? e.StartsOn) >= today).OrderBy(e => e.StartsOn).ToList();
        Past = showEvents.Where(e => (e.EndsOn ?? e.StartsOn) < today).ToList();

        var description = TextSummary.Describe(show.Summary.Description, null) ?? T("shows.lead");
        var image = MediaUrls.Resolve(storage, show.Summary.CoverPath);
        var meta = new PageMeta
        {
            Title = $"{show.Summary.Title} | Kreyol Music",
            Description = description,
            CanonicalPath = canonicalPath,
            ImageUrl = image,
            ImageAlt = show.Summary.Title,
            JsonLd = JsonLd.Series(show, SiteUrls.Absolute(storage.SiteBaseUrl, canonicalPath), image, description),
        };
        AddLanguageAlternates(meta, l => SiteUrls.Show(l, show.Summary.ShowId, show.Summary.Slug));
        Meta = meta;
        return Page();
    }
}

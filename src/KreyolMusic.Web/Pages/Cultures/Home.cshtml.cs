using KreyolMusic.Core.Content;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Cultures;

/// <summary>Culture site home: /{siteId}/{lang}, for site_id 1 and up. A dashboard of everything the site has for
/// the culture: its description and languages, figures, the latest stories, what's coming up (events and
/// anniversaries), its artists, shows and businesses, then the other cultures. Each block links to its full page
/// inside the culture, and a block with nothing in it is left out (events and businesses invite instead).</summary>
public sealed class CultureHomeModel(IContentRepository content, ICultureRepository cultures, IEventRepository events,
    IArtistRepository artists, IShowRepository shows, IStoreRepository stores, SiteRegistry sites, TimeProvider time,
    KreyolMusic.Core.Follow.IFollowRepository follows, KreyolMusic.Core.Alerts.IAlertStore alerts) : SitePageModel
{
    public const int StoryCount = 7;
    public const int EventCount = 4;
    public const int ArtistCount = 12;
    public const int ShowCount = 4;
    public const int BusinessCount = 4;

    [BindProperty(SupportsGet = true)]
    public int SiteId { get; set; }

    public Site Site { get; private set; } = null!;
    public CultureProfile? Profile { get; private set; }
    public IReadOnlyList<CultureProfile> Others { get; private set; } = [];
    public IReadOnlyList<ArticleSummary> Latest { get; private set; } = [];
    public IReadOnlyList<EventSummary> Upcoming { get; private set; } = [];
    public IReadOnlyList<(EventSummary Event, DateOnly Anniversary)> Anniversaries { get; private set; } = [];
    public ArtistPage? ArtistPage { get; private set; }
    public IReadOnlyList<ShowSummary> Shows { get; private set; } = [];
    public int ShowTotal { get; private set; }
    public KreyolMusic.Core.Follow.FollowState Follow { get; private set; } = new(0, false);
    /// <summary>Asks a fan who follows whether to email them what is new.</summary>
    public EmailAsk? EmailAsk { get; private set; }
    public StorePage? Businesses { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var site = await sites.FindAsync(SiteId, ct);
        if (site is null) return NotFound();
        Site = site;
        var now = time.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        Latest = await content.GetLatestArticlesAsync(SiteId, Lang, StoryCount, ct);
        var all = await cultures.GetCulturesAsync(Lang, today, ct);
        Profile = all.FirstOrDefault(c => c.SiteId == SiteId);
        Others = all.Where(c => c.SiteId != SiteId).ToList();
        var groups = EventCalendar.Group(await events.GetEventsAsync(SiteId, Lang, ct: ct), today);
        Upcoming = groups.Upcoming.Take(EventCount).ToList();
        Anniversaries = groups.Anniversaries.Take(EventCount).ToList();
        ArtistPage = await artists.GetArtistsPageAsync(new ArtistListQuery(SiteId, Lang, PageSize: ArtistCount), ct);
        var allShows = await shows.GetShowsAsync(SiteId, ct);
        ShowTotal = allShows.Count;
        Shows = allShows.Take(ShowCount).ToList();
        Businesses = await stores.SearchAsync(new BusinessQuery(SiteId, Limit: BusinessCount), now, ct);

        Follow = await follows.GetCultureStateAsync(User.MemberId(), SiteId, ct);
        EmailAsk = await EmailAsk.AfterFollowAsync(alerts, User.MemberId(), Follow.Following, Lang, SiteUrls.CultureHome(SiteId, Lang) + "#follow", now, ct);

        var meta = new PageMeta
        {
            Title = T("culture.title", site.Name) + " | Kreyol Music",
            Description = Profile?.Description is { } d ? TextSummary.Describe(d, null) : null,
            CanonicalPath = SiteUrls.CultureHome(SiteId, Lang),
        };
        AddLanguageAlternates(meta, l => SiteUrls.CultureHome(SiteId, l));
        Meta = meta;
        return Page();
    }
}

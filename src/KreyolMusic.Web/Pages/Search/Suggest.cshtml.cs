using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Search;

/// <summary>/{lang}/search/suggest?q=[&amp;in=news|events][&amp;site=]: the list suggest.js puts under the site, article and event
/// search boxes. Without q: topics, cultures and coming events, for visitors who don't know what there is. Answered from caches.</summary>
[EnableRateLimiting("feed")]
public sealed class SuggestModel(StoryCatalog stories, SongCatalog songs, NewsCategories taxonomy, SiteRegistry sites) : SitePageModel
{
    public string Query { get; private set; } = "";
    public string? Within { get; private set; }
    public int SiteId { get; private set; }
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public IReadOnlyList<StoryTopic> Topics { get; private set; } = [];
    public IReadOnlyList<Site> Cultures { get; private set; } = [];
    public List<(EventSummary Event, DateOnly? Anniversary)> Events { get; private set; } = [];
    public IReadOnlyList<ArticleSummary> Articles { get; private set; } = [];
    public IReadOnlyList<SongCatalog.SongArtist> Artists { get; private set; } = [];
    public IReadOnlyList<TrackHit> Songs { get; private set; } = [];
    public bool Guessed { get; private set; }

    public bool Empty => Topics.Count + Cultures.Count + Events.Count + Articles.Count + Artists.Count + Songs.Count == 0;

    /// <summary>"See all": the search of the box itself.</summary>
    public string AllUrl => Within switch
    {
        "news" => SiteUrls.NewsList(Lang, SiteId) + "?q=" + Uri.EscapeDataString(Query),
        "events" => SiteUrls.EventsFiltered(Lang, SiteId, null, null, Query),
        _ => SiteUrls.Search(Lang, Query),
    };

    public string CultureUrl(Site s) => Within switch
    {
        "news" => SiteUrls.NewsList(Lang, s.SiteId),
        "events" => SiteUrls.Events(Lang, s.SiteId),
        _ => SiteUrls.CultureHome(s.SiteId, Lang),
    };

    public async Task<IActionResult> OnGetAsync(string? q, [FromQuery(Name = "in")] string? within, int site, CancellationToken ct)
    {
        Response.Headers["X-Robots-Tag"] = "noindex";
        Within = within is "news" or "events" ? within : null;
        SiteId = await sites.FindAsync(site, ct) is null ? SiteUrls.GlobalSiteId : site;
        Sites = await sites.AllAsync(ct);
        Query = IndexModel.Clean(q) ?? "";
        var topics = StoryTopic.From(await taxonomy.ForAsync(SiteId, Lang, ct));
        if (Query.Length == 0)
        {
            Topics = topics.Take(8).ToList();
            Cultures = SiteId == SiteUrls.GlobalSiteId ? Sites : [];
            Events = await stories.ComingAsync(Lang, SiteId, 3, ct);
            return Page();
        }
        if (Query.Length < IndexModel.MinLength) return new EmptyResult();

        var found = (await stories.GetAsync(Lang, ct)).Search(Query, Within == "events" ? [] : topics, SiteId, within: Within);
        var music = Within is null ? (await songs.GetAsync(ct)).Search(Query, 0, songs: 3, artists: 3, albums: 0) : null;
        // Another spelling only counts when nothing at all is written as typed.
        var musicExact = music is { Guessed: false, Empty: false };
        Guessed = found.Guessed && !musicExact;
        if (!found.Guessed || !musicExact)
        {
            Topics = found.Topics.Take(3).ToList();
            Cultures = found.Cultures.Take(3).ToList();
            Events = found.Events.Take(Within == "events" ? 7 : 3).Select(e => (e, (DateOnly?)null)).ToList();
            Articles = found.Articles.Take(Within == "news" ? 7 : 4).ToList();
        }
        if (music is not null && (musicExact || found.Guessed)) (Artists, Songs) = (music.Artists, music.Songs);
        return Page();
    }
}

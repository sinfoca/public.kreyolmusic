using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Web.Pages;

/// <summary>Global site (site_id 0) home: /{lang}</summary>
public sealed class HomeModel(IContentRepository content, SiteRegistry sites) : SitePageModel
{
    /// <summary>Stories in the hero slider; the rest go in the list below.</summary>
    public const int SlideCount = 4;

    public IReadOnlyList<ArticleSummary> Latest { get; private set; } = [];
    public IReadOnlyList<Site> Sites { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        Latest = await content.GetLatestArticlesAsync(SiteUrls.GlobalSiteId, Lang, 12, ct);
        Sites = await sites.AllAsync(ct);
        var meta = new PageMeta
        {
            Title = T("home.title"),
            Description = T("home.description"),
            CanonicalPath = SiteUrls.Home(Lang),
            JsonLd = JsonLd.Organization(),
        };
        AddLanguageAlternates(meta, SiteUrls.Home);
        Meta = meta;
    }
}

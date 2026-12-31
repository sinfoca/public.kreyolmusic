using System.Globalization;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.News;

/// <summary>News lists. Every culture: /{lang}/news. One culture: /{siteId}/{lang}/news.
/// Either can narrow to /category/{categoryId} and then /subcategory/{subcategoryId}.
/// Paging and search stay in the query string (?page=2&amp;q=).</summary>
public sealed class IndexModel(IContentRepository content, SiteRegistry sites, NewsCategories taxonomy, StoryCatalog stories) : SitePageModel
{
    /// <summary>These don't have pages, so they get a longer list.</summary>
    private const int CloseLimit = 48;

    [BindProperty(SupportsGet = true)] public int SiteId { get; set; }
    [BindProperty(SupportsGet = true)] public int? CategoryId { get; set; }
    [BindProperty(SupportsGet = true)] public int? SubcategoryId { get; set; }

    public Site? Site { get; private set; }
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public IReadOnlyList<NewsCategory> Categories { get; private set; } = [];
    public NewsCategory? Category { get; private set; }
    public NewsSubcategory? Subcategory { get; private set; }
    public NewsPage Results { get; private set; } = null!;
    public string? Search { get; private set; }
    /// <summary>Nothing is written as the visitor typed it; these are the closest.</summary>
    public bool Guessed { get; private set; }
    /// <summary>The cultures with articles, in the category being viewed.</summary>
    public IReadOnlyList<(Site Site, string Url)> Cultures { get; private set; } = [];
    public string DisplayHeading { get; private set; } = "";
    public string Heading { get; private set; } = "";

    public string ListUrl(int? categoryId = null, int? subcategoryId = null) =>
        SiteUrls.NewsList(Lang, SiteId, categoryId, subcategoryId);

    public string PageUrl(int page)
    {
        var query = new List<string>();
        if (page > 1) query.Add("page=" + page.ToString(CultureInfo.InvariantCulture));
        if (Search is not null) query.Add("q=" + Uri.EscapeDataString(Search));
        var path = ListUrl(Category?.Id, Subcategory?.Id);
        return query.Count == 0 ? path : path + "?" + string.Join("&", query);
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        // Filters sent as a query (?culture=1&category=3&subcategory=4) move into the path.
        if (QueryFilterRedirect() is { } moved) return RedirectPermanent(moved);

        if (SiteId != SiteUrls.GlobalSiteId)
        {
            Site = await sites.FindAsync(SiteId, ct);
            if (Site is null) return NotFound();
        }
        Sites = await sites.AllAsync(ct);
        Categories = await taxonomy.ForAsync(SiteId, Lang, ct);

        // The subcategory decides its category: a wrong category gets a 301 to the right one.
        if (SubcategoryId is { } subcategoryId)
        {
            Subcategory = NewsTaxonomy.FindSubcategory(Categories, subcategoryId);
            if (Subcategory is null) return NotFound();
            if (Subcategory.CategoryId != CategoryId)
                return RedirectPermanent(SiteUrls.NewsList(Lang, SiteId, Subcategory.CategoryId, Subcategory.Id) + Request.QueryString);
        }
        if (CategoryId is { } categoryId)
        {
            Category = Categories.FirstOrDefault(c => c.Id == categoryId);
            if (Category is null) return NotFound();
        }

        // One address per page: ?page=1 and broken page numbers drop the parameter.
        var page = 1;
        if (Request.Query.TryGetValue("page", out var rawPage))
        {
            if (!int.TryParse(rawPage, NumberStyles.None, CultureInfo.InvariantCulture, out page) || page < 2)
            {
                Search = CleanSearch();
                return RedirectPermanent(PageUrl(1));
            }
        }
        Search = CleanSearch();

        Results = await content.GetNewsPageAsync(new NewsListQuery(SiteId, Lang, Category?.Id, Subcategory?.Id, page,
            Search: Search), ct);
        if (page > 1 && Results.Items.Count == 0) return NotFound();

        var all = await stories.GetAsync(Lang, ct);
        // The category stays; its part doesn't, because another culture may have nothing there.
        Cultures = Sites.Where(s => s.SiteId == SiteId || all.ArticleCount(s.SiteId, Category?.Id) > 0)
            .Select(s => (s, SiteUrls.NewsList(Lang, s.SiteId, Category?.Id))).ToList();
        // The database looks for exactly these letters; without accents or spelled another way there may still be something.
        if (Search is { Length: > 1 } && Results.Items.Count == 0 && Subcategory is null)
        {
            var close = all.Search(Search, [], SiteId, Category?.Id, "news");
            if (close.Articles.Count > 0)
            {
                Results = new NewsPage(close.Articles.Take(CloseLimit).ToList(), Math.Min(close.Articles.Count, CloseLimit), 1, CloseLimit);
                Guessed = close.Guessed;
            }
        }

        var parts = new List<string>();
        if (Site is not null) parts.Add(Site.Name.Trim());
        if (Subcategory is not null) parts.Add(Subcategory.Title);
        else if (Category is not null) parts.Add(Category.Title);
        if (parts.Count == 0 || (Site is not null && parts.Count == 1)) parts.Add(T("news.title"));
        Heading = string.Join(" · ", parts);
        // Inside a culture the culture bar already names it, so the page heading reads like /news.
        DisplayHeading = Subcategory?.Title ?? Category?.Title ?? T("news.title");

        var title = Heading;
        if (page > 1) title += " · " + T("news.page", page, Results.PageCount);
        var canonical = page > 1 ? ListUrl(Category?.Id, Subcategory?.Id) + "?page=" + page : ListUrl(Category?.Id, Subcategory?.Id);
        var meta = new PageMeta
        {
            Title = title + " | Kreyol Music",
            Description = T("news.lead"),
            CanonicalPath = canonical,
            // Search results are not pages of their own.
            NoIndex = Search is not null,
        };
        AddLanguageAlternates(meta, l =>
            SiteUrls.NewsList(l, SiteId, Category?.Id, Subcategory?.Id) + (page > 1 ? "?page=" + page : ""));
        Meta = meta;
        return Page();
    }

    private string? CleanSearch()
    {
        var q = Request.Query["q"].ToString().Trim();
        if (q.Length == 0) return null;
        return q.Length > NewsListQuery.MaxSearchLength ? q[..NewsListQuery.MaxSearchLength] : q;
    }

    private string? QueryFilterRedirect()
    {
        var query = Request.Query;
        if (!query.ContainsKey("culture") && !query.ContainsKey("category") && !query.ContainsKey("subcategory"))
            return null;

        static int? Read(string? v) =>
            int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;

        var site = Read(query["culture"]) ?? SiteId;
        var category = Read(query["category"]) ?? CategoryId;
        var subcategory = Read(query["subcategory"]) ?? SubcategoryId;
        // A subcategory alone is fine: its own category is filled in by the next request's 301.
        if (subcategory is not null && category is null) category = 0;
        var path = SiteUrls.NewsList(Lang, site, category, subcategory);

        var rest = query.Where(kv => kv.Key is "page" or "q")
            .Select(kv => kv.Key + "=" + Uri.EscapeDataString(kv.Value.ToString())).ToList();
        return rest.Count == 0 ? path : path + "?" + string.Join("&", rest);
    }
}

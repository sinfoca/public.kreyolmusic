using KreyolMusic.Core.Content;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Market;

/// <summary>/{lang}/marketplace[/{category}[/{subcategory}]]: the business directory. Optional filters:
/// ?culture= (that culture's businesses plus the all-cultures ones), ?country=, ?q= (words in the name,
/// description or city), ?city= (with a country) and ?page=. The search form also sends ?category=, which is turned into the path.</summary>
public sealed class IndexModel(IStoreRepository stores, BusinessCatalog catalog, SiteRegistry sites, TimeProvider time) : SitePageModel
{
    public const int PageSize = 48;

    public IReadOnlyList<StoreCard> Items { get; private set; } = [];
    public long Total { get; private set; }
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public IReadOnlyList<BusinessCategory> Categories { get; private set; } = [];
    public Site? Culture { get; private set; }
    public BusinessCategory? Category { get; private set; }
    public BusinessSubcategory? Subcategory { get; private set; }
    public string? Country { get; private set; }
    public string? City { get; private set; }
    /// <summary>Cities with listed businesses in the chosen country, for the City menu.</summary>
    public IReadOnlyList<BusinessCity> Cities { get; private set; } = [];
    public string? Search { get; private set; }
    public int PageNumber { get; private set; } = 1;

    public async Task<IActionResult> OnGetAsync(string? category, string? subcategory, CancellationToken ct)
    {
        Sites = await sites.AllAsync(ct);
        Categories = await catalog.AllAsync(ct);
        if (int.TryParse(Request.Query["culture"], out var siteId) && siteId > 0)
        {
            Culture = Sites.FirstOrDefault(s => s.SiteId == siteId);
            if (Culture is null) return Redirect(SiteUrls.Marketplace(Lang));
        }
        Country = StoreRules.CleanCountry(Request.Query["country"]);
        if (Country is not null)
        {
            Cities = await stores.CitiesAsync(Country, Culture?.SiteId, time.GetUtcNow(), ct);
            var asked = StoreRules.CleanCity(Request.Query["city"]);
            City = asked is null ? null : Cities.FirstOrDefault(c => string.Equals(c.Name, asked, StringComparison.OrdinalIgnoreCase))?.Name ?? asked;
        }
        Search = string.IsNullOrWhiteSpace(Request.Query["q"]) ? null : Request.Query["q"].ToString().Trim();
        if (Search is { Length: > 100 }) Search = Search[..100];

        // The search form's category menu: move it into the path so every list has one address.
        if (Request.Query.ContainsKey("category"))
        {
            var picked = Categories.FirstOrDefault(c => c.Slug == Request.Query["category"]);
            return Redirect(SiteUrls.MarketCategory(Lang, picked?.Slug, null, Culture?.SiteId, Country, Search, City));
        }
        if (category is not null)
        {
            Category = Categories.FirstOrDefault(c => c.Slug == category);
            if (Category is null) return NotFound();
            if (subcategory is not null)
            {
                Subcategory = Category.Subcategories.FirstOrDefault(s => s.Slug == subcategory);
                if (Subcategory is null) return NotFound();
            }
        }
        if (int.TryParse(Request.Query["page"], out var page) && page > 1) PageNumber = Math.Min(page, 1000);

        var result = await stores.SearchAsync(new BusinessQuery(Culture?.SiteId, Category?.CategoryId, Subcategory?.SubcategoryId,
            Country, Search, PageSize, (PageNumber - 1) * PageSize, City), time.GetUtcNow(), ct);
        Items = result.Items;
        Total = result.Total;

        var heading = Heading();
        var meta = new PageMeta
        {
            Title = heading + " | Kreyol Music",
            Description = T("market.lead"),
            CanonicalPath = Url(PageNumber),
            NoIndex = Search is not null,
        };
        AddLanguageAlternates(meta, l => SiteUrls.MarketCategory(l, Category?.Slug, Subcategory?.Slug, Culture?.SiteId, Country, null, City));
        Meta = meta;
        return Page();
    }

    public string Heading()
    {
        var what = Subcategory?.Name(Lang) ?? Category?.Name(Lang) ?? T("market.title");
        var where = string.Join(" · ", new[] { City, Country is null ? null : Countries.Name(Country, Lang), Culture?.Name }.OfType<string>());
        return where.Length == 0 ? what : $"{what} · {where}";
    }

    /// <summary>This list's address with one filter changed.</summary>
    public string Url(int page = 1, string? category = "\0", string? subcategory = "\0", int? siteId = -1, string? country = "\0")
    {
        var cat = category == "\0" ? Category?.Slug : category;
        var sub = subcategory == "\0" ? (category == "\0" ? Subcategory?.Slug : null) : subcategory;
        var url = SiteUrls.MarketCategory(Lang, cat, sub, siteId == -1 ? Culture?.SiteId : siteId,
            country == "\0" ? Country : country, Search, country == "\0" ? City : null);
        return page > 1 ? url + (url.Contains('?') ? "&" : "?") + $"page={page}" : url;
    }

    public string CategoryName(int? id) => Categories.FirstOrDefault(c => c.CategoryId == id)?.Name(Lang) ?? "";

    public string? SubcategoryName(int? id) => id is null ? null
        : Categories.SelectMany(c => c.Subcategories).FirstOrDefault(s => s.SubcategoryId == id)?.Name(Lang);

    public string? CultureName(int siteId) => siteId == 0 ? null : Sites.FirstOrDefault(s => s.SiteId == siteId)?.Name;
}

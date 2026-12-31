using KreyolMusic.Core.Content;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Market;

/// <summary>/{lang}/marketplace[/{category}[/{subcategory}]]: the business directory, and inside a culture
/// /{siteId}/{lang}/businesses[/…] (that culture's businesses plus the all-cultures ones, under the culture's menu;
/// the older ?culture= address redirects there). Optional filters: ?country=, ?q= (words in the name,
/// description or city), ?city= (with a country), ?way= (a way to buy), ?verified=, ?sort= and ?page=. The search form also sends ?category=, which is turned into the path.</summary>
public sealed class IndexModel(IStoreRepository stores, BusinessCatalog catalog, SiteRegistry sites, TimeProvider time,
    KreyolMusic.Core.Credits.ICreditStore credits, ITrustStore trust) : SitePageModel
{
    public const int PageSize = 48;

    public IReadOnlyList<StoreCard> Items { get; private set; } = [];
    public long Total { get; private set; }
    /// <summary>Businesses shown first in this category because they paid for it.</summary>
    public IReadOnlyList<long> Featured { get; private set; } = [];
    public bool CreditsOn { get; private set; }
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
    /// <summary>?way=: only businesses with this way to buy (see <see cref="BusinessWay"/>).</summary>
    public string? Way { get; private set; }
    /// <summary>?verified=true: only businesses with the badge. ?sort=rated: the best rated first.</summary>
    public bool Verified { get; private set; }
    public bool BestRated { get; private set; }
    /// <summary>The badge and grade of each business in the list.</summary>
    public IReadOnlyDictionary<long, TrustCard> Trust { get; private set; } = new Dictionary<long, TrustCard>();
    public int PageNumber { get; private set; } = 1;
    /// <summary>?view=map: the same filters shown as pins on a map.</summary>
    public bool MapView { get; private set; }
    public IReadOnlyList<BusinessPin> Pins { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(int? siteId, string? category, string? subcategory, CancellationToken ct)
    {
        Sites = await sites.AllAsync(ct);
        Categories = await catalog.AllAsync(ct);
        CreditsOn = await credits.IsEnabledAsync(ct);
        Way = BusinessWay.IsValid(Request.Query["way"]) ? Request.Query["way"].ToString() : null;
        Verified = Request.Query["verified"] == "true";
        BestRated = Request.Query["sort"] == "rated";
        if (siteId is > 0)
        {
            Culture = Sites.FirstOrDefault(s => s.SiteId == siteId);
            if (Culture is null) return NotFound();
        }
        else if (Request.Query.ContainsKey("culture"))
        {
            // The older address (?culture=): the same list inside the culture, or the whole directory.
            var asked = int.TryParse(Request.Query["culture"], out var id) ? Sites.FirstOrDefault(s => s.SiteId == id) : null;
            var target = SiteUrls.MarketCategory(Lang, category, subcategory, asked?.SiteId,
                StoreRules.CleanCountry(Request.Query["country"]), Request.Query["q"], Request.Query["city"], Way, Verified, BestRated);
            if (Request.Query["category"].Count > 0)
                target = SiteUrls.MarketCategory(Lang, Categories.FirstOrDefault(c => c.Slug == Request.Query["category"])?.Slug, null,
                    asked?.SiteId, StoreRules.CleanCountry(Request.Query["country"]), Request.Query["q"], Request.Query["city"], Way, Verified, BestRated);
            target = WithView(target, Request.Query["view"] == "map");
            return asked is null ? Redirect(target) : RedirectPermanent(target);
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

        MapView = Request.Query["view"] == "map";
        // The search form's category menu: move it into the path so every list has one address.
        if (Request.Query.ContainsKey("category"))
        {
            var picked = Categories.FirstOrDefault(c => c.Slug == Request.Query["category"]);
            return Redirect(WithView(SiteUrls.MarketCategory(Lang, picked?.Slug, null, Culture?.SiteId, Country, Search, City, Way, Verified, BestRated), MapView));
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

        var query = new BusinessQuery(Culture?.SiteId, Category?.CategoryId, Subcategory?.SubcategoryId,
            Country, Search, PageSize, (PageNumber - 1) * PageSize, City, Way) { Verified = Verified, BestRated = BestRated };
        if (MapView)
        {
            Pins = await stores.MapAsync(query, time.GetUtcNow(), ct);
            if (Verified)
            {
                var cards = await trust.CardsAsync(Pins.Select(p => p.StoreId).ToArray(), time.GetUtcNow(), ct);
                Pins = Pins.Where(p => cards.GetValueOrDefault(p.StoreId) is { Verified: true }).ToList();
            }
            Total = Pins.Count;
        }
        else
        {
            var result = await stores.SearchAsync(query, time.GetUtcNow(), ct);
            Items = result.Items;
            Total = result.Total;
            Trust = await trust.CardsAsync(Items.Select(i => i.StoreId).ToArray(), time.GetUtcNow(), ct);
            if (Category is not null) Featured = await credits.PromotedAsync(KreyolMusic.Core.Credits.CreditService.Featured, time.GetUtcNow(), ct);
        }

        var heading = Heading();
        var meta = new PageMeta
        {
            Title = heading + " | Kreyol Music",
            Description = T("market.lead"),
            CanonicalPath = Url(PageNumber),
            NoIndex = Search is not null || MapView || Verified || BestRated,
        };
        AddLanguageAlternates(meta, l => SiteUrls.MarketCategory(l, Category?.Slug, Subcategory?.Slug, Culture?.SiteId, Country, null, City, Way));
        Meta = meta;
        return Page();
    }

    public string Heading()
    {
        var what = Subcategory?.Name(Lang) ?? Category?.Name(Lang) ?? T("market.title");
        var where = string.Join(" · ", new[] { Way is null ? null : T("market.way." + Way), City, Country is null ? null : Countries.Name(Country, Lang), Culture?.Name }.OfType<string>());
        return where.Length == 0 ? what : $"{what} · {where}";
    }

    /// <summary>This list's address with one filter changed.</summary>
    public string Url(int page = 1, string? category = "\0", string? subcategory = "\0", int? siteId = -1, string? country = "\0", string? way = "\0")
    {
        var cat = category == "\0" ? Category?.Slug : category;
        var sub = subcategory == "\0" ? (category == "\0" ? Subcategory?.Slug : null) : subcategory;
        var url = SiteUrls.MarketCategory(Lang, cat, sub, siteId == -1 ? Culture?.SiteId : siteId,
            country == "\0" ? Country : country, Search, country == "\0" ? City : null, way == "\0" ? Way : way, Verified, BestRated);
        url = page > 1 && !MapView ? url + (url.Contains('?') ? "&" : "?") + $"page={page}" : url;
        return WithView(url, MapView);
    }

    /// <summary>This list's address as a list or as a map.</summary>
    public string ViewUrl(bool map) => WithView(SiteUrls.MarketCategory(Lang, Category?.Slug, Subcategory?.Slug,
        Culture?.SiteId, Country, Search, City, Way, Verified, BestRated), map);

    private static string WithView(string url, bool map) => map ? url + (url.Contains('?') ? "&" : "?") + "view=map" : url;

    /// <summary>The pins as JSON for the map script: id, name, link, kind and place of each business.</summary>
    public string PinsJson() => System.Text.Json.JsonSerializer.Serialize(Pins.Select(p => new
    {
        n = p.Name,
        u = SiteUrls.Store(Lang, p.StoreId, Slug.From(p.Name, "store"), Culture?.SiteId),
        k = SubcategoryName(p.SubcategoryId) ?? CategoryName(p.CategoryId),
        w = string.Join(", ", new[] { p.City, p.CountryCode is null ? null : Countries.Name(p.CountryCode, Lang) }.OfType<string>()),
        a = p.Latitude,
        o = p.Longitude,
    }));

    public string CategoryName(int? id) => Categories.FirstOrDefault(c => c.CategoryId == id)?.Name(Lang) ?? "";

    public string? SubcategoryName(int? id) => id is null ? null
        : Categories.SelectMany(c => c.Subcategories).FirstOrDefault(s => s.SubcategoryId == id)?.Name(Lang);

    public string? CultureName(int siteId) => siteId == 0 ? null : Sites.FirstOrDefault(s => s.SiteId == siteId)?.Name;
}

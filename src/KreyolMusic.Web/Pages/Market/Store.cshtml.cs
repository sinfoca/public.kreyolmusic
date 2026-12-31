using KreyolMusic.Core.Content;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Market;

/// <summary>/{lang}/marketplace/{id}/{slug}, or /{siteId}/{lang}/businesses/{id}/{slug} from a culture's directory: one business, with its ways to buy. The public sees it only while it is listed;
/// its owner and admins always can (with a note saying why it isn't public).</summary>
public sealed class StoreModel(IStoreRepository stores, BusinessCatalog catalog, SiteRegistry sites, CurrentFan current,
    TimeProvider time, KreyolMusic.Core.Credits.ICreditStore credits, ITrustStore trust) : SitePageModel
{
    public BusinessCategory? Category { get; private set; }
    public BusinessSubcategory? Subcategory { get; private set; }

    /// <summary>Each way to buy with the details its buttons open: links first, and the phone, WhatsApp or email
    /// only for a way that has no link of its own.</summary>
    public IReadOnlyList<(string Way, IReadOnlyList<string> Fields)> Ways { get; private set; } = [];
    /// <summary>What the main button opens, or null when its way has several links (it then goes to the list).</summary>
    public string? MainField { get; private set; }
    /// <summary>The other buttons: the website, menu and contact details that no way shows.</summary>
    public IReadOnlyList<string> More { get; private set; } = [];
    public IReadOnlyList<StorePhoto> Photos { get; private set; } = [];
    public Store Store { get; private set; } = null!;
    /// <summary>The badge, the grade and the team's notice.</summary>
    public TrustDetail Trust { get; private set; } = TrustDetail.None;
    public TrustCard Card => new(Store.StoreId, Trust.Verified, Trust.Reviews, Trust.Average, Trust.HasNotice);
    public IReadOnlyList<StoreReview> Reviews { get; private set; } = [];
    public bool IsOwner { get; private set; }
    /// <summary>The main button is quiet while the team looks into a problem.</summary>
    public string MainStyle => Trust.HasNotice ? "secondary" : "accent";
    public const int FirstReviews = 4, MaxReviews = 200;
    /// <summary>The company that lists it, when the owner has a business account.</summary>
    public string? Company { get; private set; }
    public Site? Culture { get; private set; }
    public bool IsOwnerView { get; private set; }
    /// <summary>The culture whose directory the visitor came from (its links stay there), or null.</summary>
    public int? BrowseSiteId { get; private set; }
    public IReadOnlyList<string> Paragraphs { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(int? siteId, long id, string? slug, CancellationToken ct)
    {
        var store = await stores.GetAsync(id, time.GetUtcNow(), ct);
        if (store is null) return NotFound();
        // Inside a culture, a business of another culture is shown at its main address.
        if (siteId is > 0 && store.SiteId > 0 && store.SiteId != siteId)
            return RedirectPermanent(SiteUrls.Store(Lang, store.StoreId, Slug.From(store.Name, "store")));
        BrowseSiteId = siteId is > 0 && await sites.FindAsync(siteId.Value, ct) is not null ? siteId : null;
        if (siteId is > 0 && BrowseSiteId is null) return NotFound();
        if (!store.IsListed)
        {
            var me = await current.GetAsync(ct);
            if (me is null || (me.MemberId != store.MemberId && !me.CanModerate)) return NotFound();
            IsOwnerView = true;
        }
        var expected = Slug.From(store.Name, "store");
        if (slug != expected) return RedirectPermanent(SiteUrls.Store(Lang, store.StoreId, expected, BrowseSiteId));

        // Visitors see the ways to buy, photos and video that are free or paid for.
        var shown = await credits.ShownAsync(id, time.GetUtcNow(), ct);
        if (shown is not null)
        {
            var hidden = store.Ways.Except(shown.Ways).ToArray();
            if (hidden.Contains(BusinessWay.Online)) store = store with { ShopUrl = null };
            if (hidden.Contains(BusinessWay.Chat)) store = store with { Whatsapp = null };
            if (hidden.Contains(BusinessWay.Visit)) store = store with { Address = null };
            store = store with { Ways = store.Ways.Except(hidden).ToArray(), VideoUrl = shown.Media ? store.VideoUrl : null };
        }
        Store = store;
        IsOwner = User.MemberId() == store.MemberId;
        Trust = await trust.DetailAsync(id, time.GetUtcNow(), ct);
        if (Trust.Reviews > 0)
            Reviews = await trust.ReviewsAsync(id, Request.Query["reviews"] == "all" ? MaxReviews : FirstReviews, 0, ct);
        Culture = store.SiteId > 0 ? await sites.FindAsync(store.SiteId, ct) : null;
        Category = (await catalog.AllAsync(ct)).FirstOrDefault(c => c.CategoryId == store.CategoryId);
        Subcategory = Category?.Subcategories.FirstOrDefault(x => x.SubcategoryId == store.SubcategoryId);
        Ways = store.Ways.Select(w => (w, ButtonsFor(store, w))).ToArray();
        MainField = ButtonsFor(store, store.MainWay) is [var only] ? only : null;
        More = new[] { BusinessField.Website, BusinessField.Menu, BusinessField.Phone, BusinessField.Whatsapp, BusinessField.Email }
            .Where(f => !string.IsNullOrEmpty(store.Field(f)) && !Ways.Any(w => w.Fields.Contains(f))).ToArray();
        Photos = shown is { Media: false } ? [] : await stores.PhotosAsync(store.StoreId, ct);
        Company = await stores.CompanyAsync(store.StoreId, ct);
        Paragraphs = (store.Description ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var meta = new PageMeta
        {
            Title = $"{store.Name} | {Subcategory?.Name(Lang) ?? Category?.Name(Lang) ?? T("market.title")} | Kreyol Music",
            Description = store.Tagline ?? T("market.lead"),
            CanonicalPath = SiteUrls.Store(Lang, store.StoreId, expected),
            NoIndex = IsOwnerView,
        };
        AddLanguageAlternates(meta, l => SiteUrls.Store(l, store.StoreId, expected));
        Meta = meta;
        return Page();
    }

    private static IReadOnlyList<string> ButtonsFor(Store s, string way)
    {
        var fields = s.FieldsFor(way);
        if (way is not (BusinessWay.Book or BusinessWay.Delivery or BusinessWay.Remote)) return fields;
        var links = fields.Where(f => f is not (BusinessField.Phone or BusinessField.Whatsapp or BusinessField.Email)).ToArray();
        return links.Length > 0 ? links : fields;
    }

    /// <summary>The small line under a way: where it is, where it goes, or which countries it serves.</summary>
    public string? WayNote(string way) => way switch
    {
        BusinessWay.Visit when Store.VisitMode == VisitMode.Travel => null, // said once, under the name
        BusinessWay.Visit => Store.Address ?? Store.City,
        _ when BusinessWay.IsDistance(way) => BusinessText.Capital(BusinessText.Serves(Lang, Store.Worldwide, Store.Serves)),
        _ => null,
    };
}

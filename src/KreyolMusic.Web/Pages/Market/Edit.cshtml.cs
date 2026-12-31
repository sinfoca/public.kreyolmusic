using KreyolMusic.Core.Content;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Market;

/// <summary>/{lang}/account/stores/edit[/{id}]: lists a new business or edits one the member owns.</summary>
[Authorize]
[RequestFormLimits(MultipartBodyLengthLimit = 12 * 1024 * 1024)]
[RequestSizeLimit(12 * 1024 * 1024)]
public sealed class EditModel(IStoreRepository stores, MarketService market, SiteRegistry sites, CurrentFan current,
    TimeProvider time, BusinessCatalog catalog, KreyolMusic.Core.Credits.ICreditStore credits, ITrustStore trust) : SitePageModel
{
    [BindProperty] public string? Name { get; set; }
    [BindProperty] public string? Tagline { get; set; }
    [BindProperty] public string? Description { get; set; }
    [BindProperty] public string? ShopUrl { get; set; }
    [BindProperty] public int SiteId { get; set; }
    [BindProperty] public int CategoryId { get; set; }
    [BindProperty] public int? SubcategoryId { get; set; }
    [BindProperty] public string? CountryCode { get; set; }
    [BindProperty] public string? City { get; set; }
    [BindProperty] public string? Address { get; set; }
    [BindProperty] public string? Phone { get; set; }
    [BindProperty] public string? Whatsapp { get; set; }
    [BindProperty] public string? Email { get; set; }
    [BindProperty] public string? BookingUrl { get; set; }
    [BindProperty] public string? MenuUrl { get; set; }
    [BindProperty] public string? VideoUrl { get; set; }
    // How customers buy: the ticked ways, the main button's, and the details some of them need.
    [BindProperty] public List<string> Ways { get; set; } = [];
    [BindProperty] public string? MainWay { get; set; }
    [BindProperty] public string? VisitMode { get; set; }
    [BindProperty] public bool Worldwide { get; set; } = true;
    [BindProperty] public List<string> Serves { get; set; } = [];
    [BindProperty] public string? AppStoreUrl { get; set; }
    [BindProperty] public string? GooglePlayUrl { get; set; }
    [BindProperty] public string? DeliveryUrl { get; set; }
    [BindProperty] public string? DeliveryUrl2 { get; set; }
    [BindProperty] public string? RemoteUrl { get; set; }
    [BindProperty] public string? InstagramUrl { get; set; }
    [BindProperty] public string? FacebookUrl { get; set; }
    [BindProperty] public string? Hours { get; set; }
    // The pin as typed by the map script (invariant culture, whatever the page language).
    [BindProperty] public string? Latitude { get; set; }
    [BindProperty] public string? Longitude { get; set; }
    [BindProperty] public bool PinMoved { get; set; }
    public IReadOnlyList<BusinessCategory> Categories { get; private set; } = [];
    [BindProperty] public IFormFile? Logo { get; set; }
    [BindProperty] public bool RemoveLogo { get; set; }
    [BindProperty] public List<IFormFile> Photos { get; set; } = [];
    [BindProperty] public List<long> RemovePhotos { get; set; } = [];
    public IReadOnlyList<StorePhoto> ExistingPhotos { get; private set; } = [];

    public Store? Existing { get; private set; }
    /// <summary>It is verified: a new name, phone or address hides the badge until the team checks it.</summary>
    public bool HasBadge { get; private set; }
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public string? Error { get; private set; }
    /// <summary>The fan's credits, or null while credits are switched off.</summary>
    public int? Balance { get; private set; }
    public IReadOnlyDictionary<string, KreyolMusic.Core.Credits.ServicePrice> Prices { get; private set; } = new Dictionary<string, KreyolMusic.Core.Credits.ServicePrice>();

    public async Task<IActionResult> OnGetAsync(long? id, CancellationToken ct)
    {
        if (await GuardAsync(id, ct) is { } stop) return stop;
        if (Existing is { } s)
        {
            (Name, Tagline, Description, ShopUrl, SiteId) = (s.Name, s.Tagline, s.Description, s.ShopUrl, s.SiteId);
            (CategoryId, SubcategoryId, CountryCode, City, Address) = (s.CategoryId ?? 0, s.SubcategoryId, s.CountryCode, s.City, s.Address);
            (Phone, Whatsapp, Email, BookingUrl, MenuUrl) = (s.Phone, s.Whatsapp, s.Email, s.BookingUrl, s.MenuUrl);
            (VideoUrl, Hours) = (s.VideoUrl, s.Hours);
            (Ways, MainWay, VisitMode, Worldwide, Serves) = ([.. s.Ways], s.MainWay, s.VisitMode, s.Worldwide, [.. s.Serves]);
            (AppStoreUrl, GooglePlayUrl, DeliveryUrl, DeliveryUrl2) = (s.AppStoreUrl, s.GooglePlayUrl, s.DeliveryUrl, s.DeliveryUrl2);
            (RemoteUrl, InstagramUrl, FacebookUrl) = (s.RemoteUrl, s.InstagramUrl, s.FacebookUrl);
            if (await stores.LocationAsync(s.StoreId, ct) is { } pin) (Latitude, Longitude) = (Num(pin.Latitude), Num(pin.Longitude));
        }
        else if (int.TryParse(Request.Query["category"], out var c)) CategoryId = c;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(long? id, CancellationToken ct)
    {
        if (await GuardAsync(id, ct) is { } stop) return stop;
        byte[]? logo = null;
        if (Logo is { Length: > 0 })
        {
            if (Logo.Length > StoreRules.MaxLogoBytes) { Error = T("market.badLogo"); return Page(); }
            using var ms = new MemoryStream();
            await Logo.CopyToAsync(ms, ct);
            logo = ms.ToArray();
        }
        var photos = new List<(byte[] Bytes, string Type)>();
        foreach (var f in Photos.Where(f => f.Length > 0))
        {
            if (f.Length > StoreRules.MaxPhotoBytes) { Error = T("market.badPhoto"); return Page(); }
            using var ms = new MemoryStream();
            await f.CopyToAsync(ms, ct);
            if (StoreRules.SniffImage(ms.ToArray()) is not { } type) { Error = T("market.badPhoto"); return Page(); }
            photos.Add((ms.ToArray(), type));
        }
        var keep = ExistingPhotos.Count(p => !RemovePhotos.Contains(p.PhotoId));
        if (keep + photos.Count > StoreRules.MaxPhotos) { Error = T("market.tooManyPhotos", StoreRules.MaxPhotos); return Page(); }

        var siteId = SiteId > 0 && Sites.Any(s => s.SiteId == SiteId) ? SiteId : 0;
        var result = await market.SaveAsync(User.MemberId()!.Value, id, new BusinessForm(siteId, CategoryId, SubcategoryId, Name,
            Tagline, Description, CountryCode, City, Address, ShopUrl, Phone, Whatsapp, Email, BookingUrl, MenuUrl, logo, RemoveLogo, VideoUrl)
            { Pin = GeoPoint.From(Parse(Latitude), Parse(Longitude)), PinMoved = PinMoved,
              Ways = Ways, MainWay = MainWay, VisitMode = VisitMode, Worldwide = Worldwide, Serves = Serves,
              AppStoreUrl = AppStoreUrl, GooglePlayUrl = GooglePlayUrl, DeliveryUrl = DeliveryUrl, DeliveryUrl2 = DeliveryUrl2,
              RemoteUrl = RemoteUrl, InstagramUrl = InstagramUrl, FacebookUrl = FacebookUrl, Hours = Hours }, ct);
        switch (result.Outcome)
        {
            case MarketOutcome.Ok:
                var memberId = User.MemberId()!.Value;
                foreach (var pid in RemovePhotos.Where(r => ExistingPhotos.Any(p => p.PhotoId == r)))
                    await stores.DeletePhotoAsync(pid, memberId, ct);
                foreach (var (bytes, type) in photos)
                    await stores.AddPhotoAsync(result.StoreId!.Value, memberId, bytes, type, time.GetUtcNow(), ct);
                TempData["market.flash"] = T(id is null ? "market.created" : "market.saved");
                if (id is not null && HasBadge && !(await trust.DetailAsync(id.Value, time.GetUtcNow(), ct)).Verified)
                    TempData["market.flash"] = T("market.saved") + " " + T("trust.pausedText");
                if (Balance is not null)
                {
                    await credits.SettleAsync(result.StoreId!.Value, time.GetUtcNow(), ct);
                    if ((await credits.ListingsAsync(memberId, time.GetUtcNow(), ct)).Any(l => l.StoreId == result.StoreId && l.Waiting))
                        TempData["market.flash"] = T("market.saved") + " " + T("credits.waiting");
                }
                return Redirect(SiteUrls.MyStores(Lang));
            case MarketOutcome.NotFound: return NotFound();
            case MarketOutcome.NotAllowed: return Redirect(SiteUrls.Join(Lang));
        }
        Error = result.Outcome == MarketOutcome.TooMany ? T("market.tooMany", StoreRules.MaxStoresPerMember)
            : result.Field switch
            {
                "url" or "booking" or "menu" or "delivery" or "remote" => T("market.badUrl"), "logo" => T("market.badLogo"),
                "category" => T("market.badCategory"), "country" => T("market.badCountry"),
                "phone" or "whatsapp" => T("market.badPhone"), "email" => T("market.badEmail"),
                "ways" => T("market.badWays"), "serves" => T("market.badServes"), "social" => T("market.badSocial"),
                "appstore" or "googleplay" => T("market.badApp"),
                { } way when way.StartsWith("way.") => T("market.badWay." + way[4..]), "video" => T("market.badVideo"), _ => T("market.badName"),
            };
        return Page();
    }

    private static string Num(double d) => d.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);

    private static double? Parse(string? s) => double.TryParse(s, System.Globalization.NumberStyles.Float,
        System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;

    private async Task<IActionResult?> GuardAsync(long? id, CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null) return Redirect(SiteUrls.SignIn(Lang));
        if (me.Status == Core.Fans.MemberStatus.Pending) return Redirect(SiteUrls.Join(Lang));
        if (id is { } storeId)
        {
            Existing = await stores.GetAsync(storeId, time.GetUtcNow(), ct);
            if (Existing is null || Existing.MemberId != me.MemberId) return NotFound();
            ExistingPhotos = await stores.PhotosAsync(storeId, ct);
            HasBadge = (await trust.DetailAsync(storeId, time.GetUtcNow(), ct)).Verified;
        }
        Balance = await credits.BalanceAsync(me.MemberId, time.GetUtcNow(), ct);
        if (Balance is not null) Prices = await credits.PricesAsync(ct);
        Sites = await sites.AllAsync(ct);
        Categories = await catalog.AllAsync(ct);
        Meta = new PageMeta
        {
            Title = T(Existing is null ? "market.open" : "market.edit") + " | Kreyol Music",
            CanonicalPath = SiteUrls.StoreEdit(Lang, id), NoIndex = true,
        };
        return null;
    }
}

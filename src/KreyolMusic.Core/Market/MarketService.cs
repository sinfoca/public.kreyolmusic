using System.Net;
using KreyolMusic.Core.Fans;

namespace KreyolMusic.Core.Market;

public enum MarketOutcome { Ok, NotAllowed, NotFound, Invalid, TooMany }

public sealed record StoreSaveResult(MarketOutcome Outcome, long? StoreId = null, string? Field = null);

/// <summary>What an owner sent in the business form, as typed.</summary>
public sealed record BusinessForm(int SiteId, int CategoryId, int? SubcategoryId, string? Name, string? Tagline,
    string? Description, string? CountryCode, string? City, string? Address, string? ShopUrl, string? Phone,
    string? Whatsapp, string? Email, string? BookingUrl, string? MenuUrl, byte[]? Logo, bool RemoveLogo,
    string? VideoUrl = null)
{
    /// <summary>The pin the owner placed on the form's map, used when <see cref="PinMoved"/>.</summary>
    public GeoPoint? Pin { get; init; }
    /// <summary>True when the owner placed or moved the pin themselves; otherwise it is found from the address.</summary>
    public bool PinMoved { get; init; }
    /// <summary>The ways to buy that were ticked, and the one the main button is for.</summary>
    public IReadOnlyList<string> Ways { get; init; } = [];
    public string? MainWay { get; init; }
    public string? VisitMode { get; init; }
    public bool Worldwide { get; init; } = true;
    /// <summary>The countries it serves at a distance, when not worldwide.</summary>
    public IReadOnlyList<string> Serves { get; init; } = [];
    public string? AppStoreUrl { get; init; }
    public string? GooglePlayUrl { get; init; }
    public string? DeliveryUrl { get; init; }
    public string? DeliveryUrl2 { get; init; }
    public string? RemoteUrl { get; init; }
    public string? InstagramUrl { get; init; }
    public string? FacebookUrl { get; init; }
    public string? Hours { get; init; }
}

/// <summary>Store owners' and admins' actions on the marketplace, with the checks they need.</summary>
public sealed class MarketService(IStoreRepository stores, IFanStore fans, TimeProvider time, IGeocoder geocoder)
{
    /// <summary>Creates a business (storeId null) or saves one the member owns. A new business waits for
    /// approval. Field names the first bad input: category, name, ways (none picked), country, url, appstore,
    /// googleplay, booking, delivery, remote, social, menu, phone, whatsapp, email, way.{way} (nothing a customer
    /// can use for that way), serves, video, logo. Details the picked ways don't use are dropped.</summary>
    public async Task<StoreSaveResult> SaveAsync(Guid memberId, long? storeId, BusinessForm f, CancellationToken ct = default)
    {
        var member = await fans.GetMemberByIdAsync(memberId, ct);
        if (member is null || member.Status != MemberStatus.Active) return new(MarketOutcome.NotAllowed);
        var now = time.GetUtcNow();
        if (storeId is null && (await stores.MineAsync(memberId, now, ct)).Count >= StoreRules.MaxStoresPerMember)
            return new(MarketOutcome.TooMany);

        var category = (await stores.CategoriesAsync(ct)).FirstOrDefault(c => c.CategoryId == f.CategoryId);
        if (category is null) return Bad("category");
        int? subcategoryId = f.SubcategoryId is { } sid && sid > 0 ? sid : null;
        if (subcategoryId is { } sub && category.Subcategories.All(x => x.SubcategoryId != sub)) return Bad("category");
        if (StoreRules.CleanName(f.Name) is not { } cleanName) return Bad("name");

        // How customers buy: the picked ways decide which details are kept and which are needed.
        var ways = BusinessWay.All.Where(w => f.Ways.Contains(w)).ToArray();
        if (ways.Length == 0) return Bad("ways");
        var visitMode = !ways.Contains(BusinessWay.Visit) ? null
            : f.VisitMode is { } m && VisitMode.All.Contains(m) ? m : VisitMode.Place;
        var country = StoreRules.CleanCountry(f.CountryCode);
        if (country is null && BusinessWay.NeedsCountry(ways)) return Bad("country");

        // A detail kept for these ways ("": not given); false when what was typed can't be used.
        var kept = new Dictionary<string, string>();
        bool Keep(string field, string? typed, Func<string?, string?> clean, params string[] forWays)
        {
            if (!Has(typed) || (forWays.Length > 0 && !forWays.Any(ways.Contains))) return true;
            if (clean(typed) is not { } value) return false;
            kept[field] = value;
            return true;
        }
        if (!Keep(BusinessField.Website, f.ShopUrl, StoreRules.CleanShopUrl)) return Bad("url");
        if (!Keep(BusinessField.AppStore, f.AppStoreUrl, StoreRules.CleanAppStore, BusinessWay.App)) return Bad("appstore");
        if (!Keep(BusinessField.GooglePlay, f.GooglePlayUrl, StoreRules.CleanGooglePlay, BusinessWay.App)) return Bad("googleplay");
        if (!Keep(BusinessField.Booking, f.BookingUrl, StoreRules.CleanShopUrl, BusinessWay.Book)) return Bad("booking");
        if (!Keep(BusinessField.Delivery, f.DeliveryUrl, StoreRules.CleanShopUrl, BusinessWay.Delivery)) return Bad("delivery");
        if (!Keep(BusinessField.Delivery2, f.DeliveryUrl2, StoreRules.CleanShopUrl, BusinessWay.Delivery)) return Bad("delivery");
        if (!Keep(BusinessField.Remote, f.RemoteUrl, StoreRules.CleanShopUrl, BusinessWay.Remote)) return Bad("remote");
        if (!Keep(BusinessField.Instagram, f.InstagramUrl, StoreRules.CleanInstagram, BusinessWay.Chat)) return Bad("social");
        if (!Keep(BusinessField.Facebook, f.FacebookUrl, StoreRules.CleanFacebook, BusinessWay.Chat)) return Bad("social");
        if (category.Uses(BusinessField.Menu) && !Keep(BusinessField.Menu, f.MenuUrl, StoreRules.CleanShopUrl)) return Bad("menu");
        if (!Keep(BusinessField.Phone, f.Phone, StoreRules.CleanPhone)) return Bad("phone");
        if (!Keep(BusinessField.Whatsapp, f.Whatsapp, StoreRules.CleanPhone)) return Bad("whatsapp");
        if (!Keep(BusinessField.Email, f.Email, StoreRules.CleanEmail)) return Bad("email");
        var hasPlace = BusinessWay.HasPlace(ways, visitMode);
        var address = hasPlace ? StoreRules.CleanAddress(f.Address) : null;
        var city = StoreRules.CleanCity(f.City);
        if (hasPlace && (address ?? city) is { } place) kept[BusinessField.Address] = place;

        // Every picked way needs something a customer can use.
        foreach (var way in ways)
            if (!BusinessWay.Fields(way, visitMode).Any(kept.ContainsKey)) return Bad("way." + way);

        var distance = ways.Any(BusinessWay.IsDistance);
        var serves = f.Serves.Select(StoreRules.CleanCountry).OfType<string>().Distinct().Order(StringComparer.Ordinal).ToArray();
        if (distance && !f.Worldwide && serves.Length == 0) return Bad("serves");
        var worldwide = !distance || f.Worldwide;
        string? Kept(string field) => kept.GetValueOrDefault(field);

        string? video = null;
        if (!string.IsNullOrWhiteSpace(f.VideoUrl) && (video = StoreRules.CleanVideo(f.VideoUrl)) is null) return Bad("video");

        var logo = f.Logo;
        string? logoType = null;
        if (logo is { Length: > 0 })
        {
            logoType = StoreRules.SniffImage(logo);
            if (logoType is null || logo.Length > StoreRules.MaxLogoBytes) return Bad("logo");
        }
        else logo = null;

        var input = new StoreInput(Math.Max(f.SiteId, 0), cleanName, StoreRules.CleanTagline(f.Tagline),
            StoreRules.CleanDescription(f.Description), Kept(BusinessField.Website), logo, logoType, f.RemoveLogo && logo is null)
        {
            CategoryId = category.CategoryId, SubcategoryId = subcategoryId, CountryCode = country,
            City = city, Address = address, Phone = Kept(BusinessField.Phone), Whatsapp = Kept(BusinessField.Whatsapp),
            Email = Kept(BusinessField.Email), BookingUrl = Kept(BusinessField.Booking), MenuUrl = Kept(BusinessField.Menu),
            Hours = ways.All(BusinessWay.IsDistance) ? null : StoreRules.CleanHours(f.Hours),
            VideoUrl = video, AppStoreUrl = Kept(BusinessField.AppStore), GooglePlayUrl = Kept(BusinessField.GooglePlay),
            DeliveryUrl = Kept(BusinessField.Delivery), DeliveryUrl2 = Kept(BusinessField.Delivery2),
            RemoteUrl = Kept(BusinessField.Remote), InstagramUrl = Kept(BusinessField.Instagram),
            FacebookUrl = Kept(BusinessField.Facebook), Ways = ways, VisitMode = visitMode, Worldwide = worldwide,
            MainWay = f.MainWay is { } main && ways.Contains(main) ? main : ways[0], Serves = worldwide ? [] : serves,
        };
        var before = storeId is { } existingId ? await stores.GetAsync(existingId, now, ct) : null;
        var id = await stores.SaveAsync(storeId, memberId, input, now, ct);
        if (id is null) return new(MarketOutcome.NotFound);
        await PlacePinAsync(id.Value, memberId, f, input, before, ct);
        await fans.AuditAsync(new AuditEntry(storeId is null ? "store.create" : "store.update", memberId, member.Email,
            null, null, $"store:{id}"), now, ct);
        return new(MarketOutcome.Ok, id);

        static StoreSaveResult Bad(string field) => new(MarketOutcome.Invalid, Field: field);
        static bool Has(string? s) => !string.IsNullOrWhiteSpace(s);
    }

    /// <summary>The owner's own pin wins, and stays until the town changes. Otherwise the pin is found from the address when the business is new,
    /// has no pin yet or its location changed; if it can't be found, a changed location clears the old pin.
    /// A business customers can't go to (an app, an online shop, one that travels to them) has no pin.</summary>
    private async Task PlacePinAsync(long storeId, Guid memberId, BusinessForm f, StoreInput input, Store? before,
        CancellationToken ct)
    {
        if (!BusinessWay.HasPlace(input.Ways, input.VisitMode))
        {
            if (before is not null) await stores.SetPinAsync(storeId, memberId, null, false, ct);
            return;
        }
        if (f.PinMoved && f.Pin is { } pin)
        {
            await stores.SetPinAsync(storeId, memberId, pin, true, ct);
            return;
        }
        var moved = before is null || !Same(before.Address, input.Address) || !Same(before.City, input.City)
            || before.CountryCode != input.CountryCode;
        var current = before is null ? null : await stores.LocationAsync(storeId, ct);
        if (!moved && current is not null) return;
        // A pin placed by hand stays when only the address is reworded ("Stall 14" to "Stall 15") in the same town.
        if (current is not null && before is { PinPlaced: true } && Same(before.City, input.City)
            && before.CountryCode == input.CountryCode) return;
        GeoPoint? found = null;
        try { found = await geocoder.FindAsync(input.Address, input.City, input.CountryCode!, ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { }
        if (found is not null || current is not null) await stores.SetPinAsync(storeId, memberId, found, false, ct);

        static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public async Task<MarketOutcome> SetStatusAsync(Guid moderatorId, long storeId, string status, IPAddress? ip,
        string? userAgent, CancellationToken ct = default)
    {
        var moderator = await fans.GetMemberByIdAsync(moderatorId, ct);
        if (moderator is null || !moderator.CanModerate || moderator.Status != MemberStatus.Active) return MarketOutcome.NotAllowed;
        if (!StoreStatus.IsValid(status)) return MarketOutcome.Invalid;
        var now = time.GetUtcNow();
        if (!await stores.SetStatusAsync(storeId, status, moderatorId, now, ct)) return MarketOutcome.NotFound;
        await fans.AuditAsync(new AuditEntry($"store.{status}", moderatorId, moderator.Email, ip, userAgent, $"store:{storeId}"), now, ct);
        return MarketOutcome.Ok;
    }
}

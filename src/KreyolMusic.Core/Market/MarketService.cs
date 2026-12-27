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
}

/// <summary>Store owners' and admins' actions on the marketplace, with the checks they need.</summary>
public sealed class MarketService(IStoreRepository stores, IFanStore fans, TimeProvider time, IGeocoder geocoder)
{
    /// <summary>Creates a business (storeId null) or saves one the member owns. A new business waits for
    /// approval. Field names the first bad input: category, name, country, url, booking, menu, phone,
    /// whatsapp, email, contact (none given), video, logo. Contact details the category doesn't use are dropped.</summary>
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
        if (StoreRules.CleanCountry(f.CountryCode) is not { } country) return Bad("country");

        string? website = null, booking = null, menu = null, phone = null, whatsapp = null, email = null, address = null;
        foreach (var field in category.Fields)
        {
            switch (field)
            {
                case BusinessField.Website when Has(f.ShopUrl):
                    if ((website = StoreRules.CleanShopUrl(f.ShopUrl)) is null) return Bad("url");
                    break;
                case BusinessField.Booking when Has(f.BookingUrl):
                    if ((booking = StoreRules.CleanShopUrl(f.BookingUrl)) is null) return Bad("booking");
                    break;
                case BusinessField.Menu when Has(f.MenuUrl):
                    if ((menu = StoreRules.CleanShopUrl(f.MenuUrl)) is null) return Bad("menu");
                    break;
                case BusinessField.Phone when Has(f.Phone):
                    if ((phone = StoreRules.CleanPhone(f.Phone)) is null) return Bad("phone");
                    break;
                case BusinessField.Whatsapp when Has(f.Whatsapp):
                    if ((whatsapp = StoreRules.CleanPhone(f.Whatsapp)) is null) return Bad("whatsapp");
                    break;
                case BusinessField.Email when Has(f.Email):
                    if ((email = StoreRules.CleanEmail(f.Email)) is null) return Bad("email");
                    break;
                case BusinessField.Address:
                    address = StoreRules.CleanAddress(f.Address);
                    break;
            }
        }
        if (new[] { website, booking, menu, phone, whatsapp, email, address }.All(v => v is null)) return Bad("contact");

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
            StoreRules.CleanDescription(f.Description), website, logo, logoType, f.RemoveLogo && logo is null)
        {
            CategoryId = category.CategoryId, SubcategoryId = subcategoryId, CountryCode = country,
            City = StoreRules.CleanCity(f.City), Address = address, Phone = phone, Whatsapp = whatsapp, Email = email,
            BookingUrl = booking, MenuUrl = menu, VideoUrl = video,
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

    /// <summary>The owner's own pin wins. Otherwise the pin is found from the address when the business is new,
    /// has no pin yet or its location changed; if it can't be found, a changed location clears the old pin.</summary>
    private async Task PlacePinAsync(long storeId, Guid memberId, BusinessForm f, StoreInput input, Store? before,
        CancellationToken ct)
    {
        if (f.PinMoved && f.Pin is { } pin)
        {
            await stores.SetLocationAsync(storeId, memberId, pin, ct);
            return;
        }
        var moved = before is null || !Same(before.Address, input.Address) || !Same(before.City, input.City)
            || before.CountryCode != input.CountryCode;
        var current = before is null ? null : await stores.LocationAsync(storeId, ct);
        if (!moved && current is not null) return;
        GeoPoint? found = null;
        try { found = await geocoder.FindAsync(input.Address, input.City, input.CountryCode!, ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { }
        if (found is not null || current is not null) await stores.SetLocationAsync(storeId, memberId, found, ct);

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

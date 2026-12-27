using KreyolMusic.Core.Market;
using Microsoft.Extensions.Caching.Memory;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>The business categories and subcategories, cached for ten minutes (they change rarely).</summary>
public sealed class BusinessCatalog(IStoreRepository stores, IMemoryCache cache)
{
    public async Task<IReadOnlyList<BusinessCategory>> AllAsync(CancellationToken ct = default) =>
        (await cache.GetOrCreateAsync("business-categories", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
            return await stores.CategoriesAsync(ct);
        }))!;
}

/// <summary>Where each contact button of a business leads.</summary>
public static class BusinessLinks
{
    /// <summary>The address a contact detail opens: the link itself, a phone call, an email, a WhatsApp
    /// chat or a map search. Null when the value can't be used.</summary>
    public static string? Target(string field, string value) => field switch
    {
        BusinessField.Website or BusinessField.Booking or BusinessField.Menu =>
            Uri.TryCreate(value, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? u.AbsoluteUri : null,
        BusinessField.Phone => "tel:" + value,
        BusinessField.Email => "mailto:" + value,
        BusinessField.Whatsapp => "https://wa.me/" + new string(value.Where(char.IsAsciiDigit).ToArray()),
        BusinessField.Address => "https://www.google.com/maps/search/?api=1&query=" + Uri.EscapeDataString(value),
        _ => null,
    };

    /// <summary>Phone and email open directly on the device; the others go through the counted redirect.</summary>
    public static string Href(string lang, Store s, string field) => field switch
    {
        BusinessField.Phone => "tel:" + s.Phone,
        BusinessField.Email => "mailto:" + s.Email,
        _ => Core.Routing.SiteUrls.BusinessGo(lang, s.StoreId, field),
    };
}

/// <summary>How business details read on pages.</summary>
public static class BusinessText
{
    public static string CategoryName(IReadOnlyList<BusinessCategory> categories, string lang, int? categoryId, int? subcategoryId)
    {
        var c = categories.FirstOrDefault(x => x.CategoryId == categoryId);
        if (c is null) return "—";
        var sub = c.Subcategories.FirstOrDefault(x => x.SubcategoryId == subcategoryId);
        return sub is null ? c.Name(lang) : $"{c.Name(lang)} › {sub.Name(lang)}";
    }

    public static string Where(string lang, string? city, string? countryCode) =>
        string.Join(", ", new[] { city, countryCode is null ? null : Countries.Name(countryCode, lang) }.OfType<string>());

    /// <summary>US dollars, e.g. "$30" or "$12.50".</summary>
    public static string Money(int cents, string lang) =>
        "$" + (cents % 100 == 0 ? (cents / 100).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : (cents / 100m).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
}

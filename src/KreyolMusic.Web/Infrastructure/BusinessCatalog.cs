using KreyolMusic.Core.Market;
using Microsoft.AspNetCore.Html;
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
        BusinessField.Website or BusinessField.Booking or BusinessField.Menu or BusinessField.AppStore or BusinessField.GooglePlay
            or BusinessField.Delivery or BusinessField.Delivery2 or BusinessField.Remote or BusinessField.Instagram or BusinessField.Facebook =>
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

/// <summary>The line icons of the ways to buy (24 by 24, drawn with the text's colour).</summary>
public static class WayIcons
{
    public const string Any = "any";

    private static string Path(string way) => way switch
    {
        BusinessWay.Visit => "M12 21s7-6.2 7-11.5a7 7 0 0 0-14 0C5 14.8 12 21 12 21zM12 12a2.5 2.5 0 1 0 0-5 2.5 2.5 0 0 0 0 5z",
        BusinessWay.Online => "M5 8h14l-1 12H6zM9 8V7a3 3 0 0 1 6 0v1",
        BusinessWay.App => "M8 3h8a1 1 0 0 1 1 1v16a1 1 0 0 1-1 1H8a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1zM11 18h2",
        BusinessWay.Book => "M5 6h14v14H5zM5 10h14M9 3v4M15 3v4",
        BusinessWay.Chat => "M4 5h16v11H10l-4 4v-4H4z",
        BusinessWay.Delivery => "M5 16H3V7h11v9H9M14 10h4l3 3v3h-2M15 16h-1M7 18.5a2 2 0 1 0 0-4 2 2 0 0 0 0 4zM17 18.5a2 2 0 1 0 0-4 2 2 0 0 0 0 4z",
        BusinessWay.Remote => "M3 7h12v10H3zM15 11l6-3v8l-6-3",
        BusinessWay.Quote => "M6 3h9l4 4v14H6zM9 12h7M9 16h5",
        _ => "M4 4h6v6H4zM14 4h6v6h-6zM4 14h6v6H4zM14 14h6v6h-6z",
    };

    public static IHtmlContent Svg(string way) => new HtmlString(
        $"<svg class=\"way-icon\" aria-hidden=\"true\" width=\"20\" height=\"20\" viewBox=\"0 0 24 24\"><path d=\"{Path(way)}\"/></svg>");
}

/// <summary>How business details read on pages.</summary>
public static class BusinessText
{
    /// <summary>Where a business is or serves, in one line: "Montréal, Canada", "Comes to you around Toronto",
    /// "App only, available worldwide". Empty when it says nothing about it.</summary>
    public static string Place(string lang, IReadOnlyList<string> ways, string? visitMode, string? city, string? countryCode,
        bool worldwide, IReadOnlyList<string> serves)
    {
        var where = Where(lang, city, countryCode);
        if (ways.Count == 0) return where;
        if (ways.Contains(BusinessWay.Visit) && visitMode == VisitMode.Travel && where.Length > 0)
            return UiText.Format(lang, "market.comesTo", where);
        if (!ways.All(BusinessWay.IsDistance)) return where.Length > 0 ? where : Capital(Serves(lang, worldwide, serves));
        return UiText.Get(lang, ways is [BusinessWay.App] ? "market.onlyApp" : "market.onlyOnline")
            + (lang is "zh" or "ja" ? "，" : ", ") + Serves(lang, worldwide, serves);
    }

    /// <summary>The countries a business serves at a distance: "available worldwide", "available in Canada" or
    /// "available in 3 countries".</summary>
    public static string Serves(string lang, bool worldwide, IReadOnlyList<string> serves) =>
        worldwide || serves.Count == 0 ? UiText.Get(lang, "market.worldwide")
            : UiText.Format(lang, "market.availableIn", serves.Count == 1 ? Countries.Name(serves[0], lang)
                : UiText.Format(lang, "market.countries", serves.Count));

    public static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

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

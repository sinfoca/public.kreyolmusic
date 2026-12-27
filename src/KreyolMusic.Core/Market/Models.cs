namespace KreyolMusic.Core.Market;

public static class StoreStatus
{
    public const string Pending = "pending";
    public const string Active = "active";
    public const string Suspended = "suspended";
    public static bool IsValid(string? s) => s is Pending or Active or Suspended;
}

/// <summary>A business as listed in the directory and in the partner banner.</summary>
public sealed record StoreCard(long StoreId, int SiteId, string Name, string? Tagline, bool HasLogo, DateTimeOffset UpdatedAt,
    int? CategoryId = null, int? SubcategoryId = null, string? CountryCode = null, string? City = null);

/// <summary>One page of directory results and how many there are in all.</summary>
public sealed record StorePage(IReadOnlyList<StoreCard> Items, long Total);

/// <summary>What a visitor searched the directory for. Every part is optional.</summary>
public sealed record BusinessQuery(int? SiteId = null, int? CategoryId = null, int? SubcategoryId = null,
    string? CountryCode = null, string? Search = null, int Limit = 48, int Offset = 0, string? City = null);

/// <summary>A city with listed businesses, for the directory's City menu.</summary>
public sealed record BusinessCity(string Name, long Count);

/// <summary>Everything about one store, for its page, its owner and the admins.</summary>
public sealed record Store
{
    public required long StoreId { get; init; }
    public required Guid MemberId { get; init; }
    public required int SiteId { get; init; }
    public required string Name { get; init; }
    public string? Tagline { get; init; }
    public string? Description { get; init; }
    public string? ShopUrl { get; init; }
    public bool HasLogo { get; init; }
    public required string Status { get; init; }
    public int MonthlyPriceCents { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
    public DateTimeOffset? ApprovedAt { get; init; }
    public DateTimeOffset? TrialEndsAt { get; init; }
    public DateTimeOffset? PaidUntil { get; init; }
    public bool IsListed { get; init; }
    public long ClickCount { get; init; }
    public int? CategoryId { get; init; }
    public int? SubcategoryId { get; init; }
    public string? CountryCode { get; init; }
    public string? City { get; init; }
    public string? Address { get; init; }
    public string? Phone { get; init; }
    public string? Whatsapp { get; init; }
    public string? Email { get; init; }
    public string? BookingUrl { get; init; }
    public string? MenuUrl { get; init; }

    /// <summary>A YouTube (https://www.youtube.com/watch?v=…) or Vimeo (https://vimeo.com/…) link, or null.</summary>
    public string? VideoUrl { get; init; }

    /// <summary>The value behind one contact button (see <see cref="BusinessField"/>), or null.</summary>
    public string? Field(string field) => field switch
    {
        BusinessField.Website => ShopUrl, BusinessField.Phone => Phone, BusinessField.Whatsapp => Whatsapp,
        BusinessField.Email => Email, BusinessField.Booking => BookingUrl, BusinessField.Menu => MenuUrl,
        BusinessField.Address => Address ?? City,
        _ => null,
    };
}

public sealed record StoreModerationItem(long StoreId, int SiteId, string Name, string? Tagline, string? ShopUrl, bool HasLogo,
    string Status, DateTimeOffset CreatedAt, DateTimeOffset? TrialEndsAt, DateTimeOffset? PaidUntil, bool IsListed,
    long ClickCount, string? OwnerName, string OwnerEmail, int? CategoryId = null, int? SubcategoryId = null,
    string? CountryCode = null, string? City = null, int MonthlyPriceCents = 3000);

public sealed record StoreLogo(byte[] Bytes, string ContentType, DateTimeOffset UpdatedAt);

/// <summary>What an owner typed in the business form, after checking. Contact details the category
/// doesn't use are null.</summary>
public sealed record StoreInput(int SiteId, string Name, string? Tagline, string? Description, string? ShopUrl,
    byte[]? Logo, string? LogoType, bool RemoveLogo)
{
    public int CategoryId { get; init; }
    public int? SubcategoryId { get; init; }
    public string? CountryCode { get; init; }
    public string? City { get; init; }
    public string? Address { get; init; }
    public string? Phone { get; init; }
    public string? Whatsapp { get; init; }
    public string? Email { get; init; }
    public string? BookingUrl { get; init; }
    public string? MenuUrl { get; init; }
    public string? VideoUrl { get; init; }
}

/// <summary>The contact details a business category can use; each one is a button on the business page.</summary>
public static class BusinessField
{
    public const string Website = "website";
    public const string Phone = "phone";
    public const string Whatsapp = "whatsapp";
    public const string Email = "email";
    public const string Address = "address";
    public const string Booking = "booking";
    public const string Menu = "menu";
    public static readonly IReadOnlyList<string> All = [Website, Booking, Menu, Phone, Whatsapp, Email, Address];
    public static bool IsValid(string? f) => f is not null && All.Contains(f);
}

/// <summary>A business category: its names by language and the contact details it uses, in button order.</summary>
public sealed record BusinessCategory(int CategoryId, string Slug, IReadOnlyDictionary<string, string> Names,
    IReadOnlyList<string> Fields, IReadOnlyList<BusinessSubcategory> Subcategories)
{
    public string Name(string lang) => BusinessNames.Pick(Names, lang);
    public bool Uses(string field) => Fields.Contains(field);
}

public sealed record BusinessSubcategory(int SubcategoryId, int CategoryId, string Slug, IReadOnlyDictionary<string, string> Names)
{
    public string Name(string lang) => BusinessNames.Pick(Names, lang);
}

internal static class BusinessNames
{
    public static string Pick(IReadOnlyDictionary<string, string> names, string lang) =>
        names.TryGetValue(lang, out var n) && !string.IsNullOrWhiteSpace(n) ? n
        : names.TryGetValue("en", out var en) ? en : names.Values.FirstOrDefault() ?? "";
}

/// <summary>A photo in a business's gallery (the image itself is served by id).</summary>
public sealed record StorePhoto(long PhotoId, DateTimeOffset CreatedAt);

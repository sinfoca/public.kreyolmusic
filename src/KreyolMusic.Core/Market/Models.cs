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
    int? CategoryId = null, int? SubcategoryId = null, string? CountryCode = null, string? City = null)
{
    /// <summary>How customers buy from it (see <see cref="BusinessWay"/>), in the directory's order.</summary>
    public IReadOnlyList<string> Ways { get; init; } = [];
    /// <summary>The way its main button is for; one of <see cref="Ways"/>.</summary>
    public string MainWay { get; init; } = BusinessWay.Quote;
    /// <summary>For the "in person" way: at its address, at the customer's, or both (see <see cref="Market.VisitMode"/>).</summary>
    public string? VisitMode { get; init; }
    /// <summary>Whether its online shop, app or video calls serve every country; otherwise only <see cref="Serves"/>.</summary>
    public bool Worldwide { get; init; } = true;
    public IReadOnlyList<string> Serves { get; init; } = [];

    /// <summary>The <see cref="BusinessField"/> its card's button opens, or null when the button opens its page.</summary>
    public string? MainLink { get; init; }
    /// <summary>When it is open, in the owner's words ("Saturdays, 8 to 2").</summary>
    public string? Hours { get; init; }
}

/// <summary>One page of directory results and how many there are in all.</summary>
public sealed record StorePage(IReadOnlyList<StoreCard> Items, long Total);

/// <summary>What a visitor searched the directory for. Every part is optional.</summary>
public sealed record BusinessQuery(int? SiteId = null, int? CategoryId = null, int? SubcategoryId = null,
    string? CountryCode = null, string? Search = null, int Limit = 48, int Offset = 0, string? City = null,
    string? Way = null)
{
    /// <summary>Only businesses with the badge.</summary>
    public bool Verified { get; init; }
    /// <summary>The best rated first, instead of the newest.</summary>
    public bool BestRated { get; init; }
}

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
    /// <summary>Whether the owner put its map pin there by hand; directions then go to the pin.</summary>
    public bool PinPlaced { get; init; }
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

    public string? AppStoreUrl { get; init; }
    public string? GooglePlayUrl { get; init; }
    public string? DeliveryUrl { get; init; }
    public string? DeliveryUrl2 { get; init; }
    public string? RemoteUrl { get; init; }
    public string? InstagramUrl { get; init; }
    public string? FacebookUrl { get; init; }
    /// <summary>When it is open, in the owner's words ("Saturdays, 8 to 2").</summary>
    public string? Hours { get; init; }

    /// <summary>How customers buy from it (see <see cref="BusinessWay"/>), in the directory's order.</summary>
    public IReadOnlyList<string> Ways { get; init; } = [];
    /// <summary>The way its main button is for; one of <see cref="Ways"/>.</summary>
    public string MainWay { get; init; } = BusinessWay.Quote;
    /// <summary>For the "in person" way: at its address, at the customer's, or both (see <see cref="Market.VisitMode"/>).</summary>
    public string? VisitMode { get; init; }
    /// <summary>Whether its online shop, app or video calls serve every country; otherwise only <see cref="Serves"/>.</summary>
    public bool Worldwide { get; init; } = true;
    public IReadOnlyList<string> Serves { get; init; } = [];

    /// <summary>The details a customer can use for one way to buy, best first: the ones it gave.</summary>
    public IReadOnlyList<string> FieldsFor(string way) => BusinessWay.Fields(way, VisitMode)
        .Where(f => !string.IsNullOrEmpty(Field(f))).ToArray();

    /// <summary>The value behind one contact button (see <see cref="BusinessField"/>), or null.</summary>
    public string? Field(string field) => field switch
    {
        BusinessField.Website => ShopUrl, BusinessField.Phone => Phone, BusinessField.Whatsapp => Whatsapp,
        BusinessField.Email => Email, BusinessField.Booking => BookingUrl, BusinessField.Menu => MenuUrl,
        BusinessField.Address => BusinessWay.HasPlace(Ways, VisitMode) ? Address ?? City : null,
        BusinessField.AppStore => AppStoreUrl, BusinessField.GooglePlay => GooglePlayUrl,
        BusinessField.Delivery => DeliveryUrl, BusinessField.Delivery2 => DeliveryUrl2, BusinessField.Remote => RemoteUrl,
        BusinessField.Instagram => InstagramUrl, BusinessField.Facebook => FacebookUrl,
        _ => null,
    };
}

public sealed record StoreModerationItem(long StoreId, int SiteId, string Name, string? Tagline, string? ShopUrl, bool HasLogo,
    string Status, DateTimeOffset CreatedAt, DateTimeOffset? TrialEndsAt, DateTimeOffset? PaidUntil, bool IsListed,
    long ClickCount, string? OwnerName, string OwnerEmail, int? CategoryId = null, int? SubcategoryId = null,
    string? CountryCode = null, string? City = null, int MonthlyPriceCents = 3000);

public sealed record StoreLogo(byte[] Bytes, string ContentType, DateTimeOffset UpdatedAt);

/// <summary>What an owner typed in the business form, after checking. Details the ways to buy it picked
/// don't use are null.</summary>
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
    public string? AppStoreUrl { get; init; }
    public string? GooglePlayUrl { get; init; }
    public string? DeliveryUrl { get; init; }
    public string? DeliveryUrl2 { get; init; }
    public string? RemoteUrl { get; init; }
    public string? InstagramUrl { get; init; }
    public string? FacebookUrl { get; init; }
    /// <summary>When it is open, in the owner's words ("Saturdays, 8 to 2").</summary>
    public string? Hours { get; init; }

    /// <summary>How customers buy from it (see <see cref="BusinessWay"/>), in the directory's order.</summary>
    public IReadOnlyList<string> Ways { get; init; } = [];
    /// <summary>The way its main button is for; one of <see cref="Ways"/>.</summary>
    public string MainWay { get; init; } = BusinessWay.Quote;
    /// <summary>For the "in person" way: at its address, at the customer's, or both (see <see cref="Market.VisitMode"/>).</summary>
    public string? VisitMode { get; init; }
    /// <summary>Whether its online shop, app or video calls serve every country; otherwise only <see cref="Serves"/>.</summary>
    public bool Worldwide { get; init; } = true;
    public IReadOnlyList<string> Serves { get; init; } = [];
}

/// <summary>The ways to buy from a business (fans.store.ways). A business picks one or more, so an app or an
/// online shop needs no address.</summary>
public static class BusinessWay
{
    public const string Visit = "visit";
    public const string Online = "online";
    public const string App = "app";
    public const string Book = "book";
    public const string Chat = "chat";
    public const string Delivery = "delivery";
    public const string Remote = "remote";
    public const string Quote = "quote";
    public static readonly IReadOnlyList<string> All = [Visit, Online, App, Book, Chat, Delivery, Remote, Quote];
    public static bool IsValid(string? w) => w is not null && All.Contains(w);

    /// <summary>The ways that work at a distance, so a business can serve other countries with them.</summary>
    public static bool IsDistance(string way) => way is Online or App or Remote;

    /// <summary>Whether customers can go to the business (it has a place, and a pin on the map).</summary>
    public static bool HasPlace(IReadOnlyList<string> ways, string? visitMode) =>
        ways.Contains(Visit) && visitMode is not VisitMode.Travel;

    /// <summary>Whether a business with these ways must say its country: it meets or delivers to customers,
    /// or it has no way that works at a distance.</summary>
    public static bool NeedsCountry(IReadOnlyList<string> ways) =>
        ways.Contains(Visit) || ways.Contains(Delivery) || !ways.Any(IsDistance);

    /// <summary>The details a customer can use for a way, best first. A business needs at least one of them.</summary>
    public static IReadOnlyList<string> Fields(string way, string? visitMode = null) => way switch
    {
        Visit when visitMode is VisitMode.Travel => [BusinessField.Phone, BusinessField.Whatsapp, BusinessField.Email, BusinessField.Booking],
        Visit => [BusinessField.Address],
        Online => [BusinessField.Website],
        App => [BusinessField.AppStore, BusinessField.GooglePlay],
        Book => [BusinessField.Booking, BusinessField.Phone],
        Chat => [BusinessField.Whatsapp, BusinessField.Instagram, BusinessField.Facebook],
        Delivery => [BusinessField.Delivery, BusinessField.Delivery2, BusinessField.Phone, BusinessField.Whatsapp],
        Remote => [BusinessField.Remote, BusinessField.Whatsapp, BusinessField.Phone, BusinessField.Email],
        Quote => [BusinessField.Email, BusinessField.Phone, BusinessField.Whatsapp],
        _ => [],
    };
}

/// <summary>Where an "in person" business meets its customers.</summary>
public static class VisitMode
{
    public const string Place = "place";
    public const string Travel = "travel";
    public const string Both = "both";
    public static readonly IReadOnlyList<string> All = [Place, Travel, Both];
}

/// <summary>The contact details of a business; each one is a button on the business page.</summary>
public static class BusinessField
{
    public const string Website = "website";
    public const string Phone = "phone";
    public const string Whatsapp = "whatsapp";
    public const string Email = "email";
    public const string Address = "address";
    public const string Booking = "booking";
    public const string Menu = "menu";
    public const string AppStore = "appstore";
    public const string GooglePlay = "googleplay";
    public const string Delivery = "delivery";
    public const string Delivery2 = "delivery2";
    public const string Remote = "remote";
    public const string Instagram = "instagram";
    public const string Facebook = "facebook";
    public static readonly IReadOnlyList<string> All = [Website, Booking, Menu, Phone, Whatsapp, Email, Address,
        AppStore, GooglePlay, Delivery, Delivery2, Remote, Instagram, Facebook];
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

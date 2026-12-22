namespace KreyolMusic.Core.Market;

public static class StoreStatus
{
    public const string Pending = "pending";
    public const string Active = "active";
    public const string Suspended = "suspended";
    public static bool IsValid(string? s) => s is Pending or Active or Suspended;
}

/// <summary>A store as listed on the marketplace and in the partner banner.</summary>
public sealed record StoreCard(long StoreId, int SiteId, string Name, string? Tagline, bool HasLogo, DateTimeOffset UpdatedAt);

/// <summary>Everything about one store, for its page, its owner and the admins.</summary>
public sealed record Store
{
    public required long StoreId { get; init; }
    public required Guid MemberId { get; init; }
    public required int SiteId { get; init; }
    public required string Name { get; init; }
    public string? Tagline { get; init; }
    public string? Description { get; init; }
    public required string ShopUrl { get; init; }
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
}

public sealed record StoreModerationItem(long StoreId, int SiteId, string Name, string? Tagline, string ShopUrl, bool HasLogo,
    string Status, DateTimeOffset CreatedAt, DateTimeOffset? TrialEndsAt, DateTimeOffset? PaidUntil, bool IsListed,
    long ClickCount, string? OwnerName, string OwnerEmail);

public sealed record StoreLogo(byte[] Bytes, string ContentType, DateTimeOffset UpdatedAt);

/// <summary>What an owner typed in the store form, after trimming.</summary>
public sealed record StoreInput(int SiteId, string Name, string? Tagline, string? Description, string ShopUrl,
    byte[]? Logo, string? LogoType, bool RemoveLogo);

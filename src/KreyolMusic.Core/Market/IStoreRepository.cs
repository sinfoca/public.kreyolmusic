namespace KreyolMusic.Core.Market;

public interface IStoreRepository
{
    /// <summary>Listed businesses matching the query, newest first.</summary>
    Task<StorePage> SearchAsync(BusinessQuery query, DateTimeOffset now, CancellationToken ct = default);
    Task<StoreCard?> FeaturedAsync(int? siteId, DateTimeOffset now, CancellationToken ct = default);
    Task<Store?> GetAsync(long storeId, DateTimeOffset now, CancellationToken ct = default);
    Task<IReadOnlyList<Store>> MineAsync(Guid memberId, DateTimeOffset now, CancellationToken ct = default);
    Task<StoreLogo?> LogoAsync(long storeId, CancellationToken ct = default);

    /// <summary>Active categories with their subcategories, in order.</summary>
    Task<IReadOnlyList<BusinessCategory>> CategoriesAsync(CancellationToken ct = default);

    /// <summary>Creates (storeId null) or updates a business the member owns. Null when they don't own it,
    /// or the category or subcategory is unknown.</summary>
    Task<long?> SaveAsync(long? storeId, Guid memberId, StoreInput input, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Counts a visitor using one of a listed business's buttons and returns that detail
    /// (a link, a phone number, an address); null when it isn't available.</summary>
    Task<string?> GoAsync(long storeId, string field, string lang, DateTimeOffset now, CancellationToken ct = default);

    Task<IReadOnlyList<StoreModerationItem>> ListForModerationAsync(string status, DateTimeOffset now, int limit, CancellationToken ct = default);
    Task<bool> SetStatusAsync(long storeId, string status, Guid moderatorId, DateTimeOffset now, CancellationToken ct = default);
}

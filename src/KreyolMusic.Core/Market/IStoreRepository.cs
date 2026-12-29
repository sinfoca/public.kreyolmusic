namespace KreyolMusic.Core.Market;

public interface IStoreRepository
{
    /// <summary>Listed businesses matching the query, newest first.</summary>
    Task<StorePage> SearchAsync(BusinessQuery query, DateTimeOffset now, CancellationToken ct = default);
    /// <summary>Cities with listed businesses in a country (and culture), by name.</summary>
    Task<IReadOnlyList<BusinessCity>> CitiesAsync(string countryCode, int? siteId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>A business's map pin, or null.</summary>
    Task<GeoPoint?> LocationAsync(long storeId, CancellationToken ct = default);

    /// <summary>Sets (null clears) the pin of a business the member owns, and whether they placed it by hand.</summary>
    Task<bool> SetPinAsync(long storeId, Guid memberId, GeoPoint? point, bool placed, CancellationToken ct = default);

    /// <summary>Pins of listed businesses matching the filters (paging ignored), at most 2000.</summary>
    Task<IReadOnlyList<BusinessPin>> MapAsync(BusinessQuery q, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>The company that lists the business, when its owner has a business account.</summary>
    Task<string?> CompanyAsync(long storeId, CancellationToken ct = default);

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

    Task<IReadOnlyList<StorePhoto>> PhotosAsync(long storeId, CancellationToken ct = default);

    /// <summary>A photo's image: while its business is listed, or always for its owner (memberId) and admins (any).</summary>
    Task<StoreLogo?> PhotoImageAsync(long photoId, Guid? memberId, bool any, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Adds a photo to a business the member owns; null when they don't own it or it has 10 already.</summary>
    Task<long?> AddPhotoAsync(long storeId, Guid memberId, byte[] image, string imageType, DateTimeOffset now, CancellationToken ct = default);

    Task<bool> DeletePhotoAsync(long photoId, Guid memberId, CancellationToken ct = default);

    Task<IReadOnlyList<StoreModerationItem>> ListForModerationAsync(string status, DateTimeOffset now, int limit, CancellationToken ct = default);
    Task<bool> SetStatusAsync(long storeId, string status, Guid moderatorId, DateTimeOffset now, CancellationToken ct = default);
}

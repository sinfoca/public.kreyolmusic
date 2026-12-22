namespace KreyolMusic.Core.Market;

public interface IStoreRepository
{
    Task<IReadOnlyList<StoreCard>> ListAsync(int? siteId, DateTimeOffset now, int limit, int offset, CancellationToken ct = default);
    Task<StoreCard?> FeaturedAsync(int? siteId, DateTimeOffset now, CancellationToken ct = default);
    Task<Store?> GetAsync(long storeId, DateTimeOffset now, CancellationToken ct = default);
    Task<IReadOnlyList<Store>> MineAsync(Guid memberId, DateTimeOffset now, CancellationToken ct = default);
    Task<StoreLogo?> LogoAsync(long storeId, CancellationToken ct = default);

    /// <summary>Creates (storeId null) or updates a store the member owns. Null when they don't own it.</summary>
    Task<long?> SaveAsync(long? storeId, Guid memberId, StoreInput input, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Counts a visit and returns the shop link; null when the store isn't listed.</summary>
    Task<string?> VisitAsync(long storeId, string lang, DateTimeOffset now, CancellationToken ct = default);

    Task<IReadOnlyList<StoreModerationItem>> ListForModerationAsync(string status, DateTimeOffset now, int limit, CancellationToken ct = default);
    Task<bool> SetStatusAsync(long storeId, string status, Guid moderatorId, DateTimeOffset now, CancellationToken ct = default);
}

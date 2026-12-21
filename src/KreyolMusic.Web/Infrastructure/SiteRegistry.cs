using KreyolMusic.Core.Content;
using Microsoft.Extensions.Caching.Memory;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Active culture sites, cached for ten minutes.</summary>
public sealed class SiteRegistry(IContentRepository repo, IMemoryCache cache)
{
    private const string Key = "sites";

    public async Task<IReadOnlyList<Site>> AllAsync(CancellationToken ct = default) =>
        (await cache.GetOrCreateAsync(Key, async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
            return await repo.GetSitesAsync(ct);
        }))!;

    public async Task<Site?> FindAsync(int siteId, CancellationToken ct = default) =>
        (await AllAsync(ct)).FirstOrDefault(s => s.SiteId == siteId);

    /// <summary>Looks up a culture by its legacy key ("haiti", "Louisianecreole"), ignoring case.</summary>
    public async Task<Site?> FindByKeyAsync(string key, CancellationToken ct = default) =>
        (await AllAsync(ct)).FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));
}

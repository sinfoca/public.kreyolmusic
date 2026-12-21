using KreyolMusic.Core.Content;
using Microsoft.Extensions.Caching.Memory;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Active news categories per culture and language, cached for ten minutes.</summary>
public sealed class NewsCategories(IContentRepository repo, IMemoryCache cache)
{
    public async Task<IReadOnlyList<NewsCategory>> ForAsync(int siteId, string lang, CancellationToken ct = default) =>
        (await cache.GetOrCreateAsync($"news-categories:{siteId}:{lang}", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
            return await repo.GetCategoriesAsync(siteId, lang, ct);
        }))!;
}

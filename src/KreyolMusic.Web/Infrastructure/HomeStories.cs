using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using Microsoft.Extensions.Caching.Memory;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>The home page's stories, from every culture (<see cref="StoryMix"/>). Each culture is one query, so the lists are
/// kept for ten minutes.</summary>
public sealed class HomeStories(IContentRepository content, IMemoryCache cache)
{
    private const int PerCulture = 14;

    public async Task<IReadOnlyList<ArticleSummary>> GetAsync(string lang, IReadOnlyList<Site> sites, DateOnly today, DateTimeOffset now,
        CancellationToken ct = default)
    {
        var lists = await cache.GetOrCreateAsync("home-stories-" + lang, async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
            var ids = sites.Select(s => s.SiteId).Where(id => id != SiteUrls.GlobalSiteId).ToList();
            var found = new IReadOnlyList<ArticleSummary>[ids.Count + 1];
            // Articles about no culture in particular: the global list holds every culture's too.
            found[0] = (await content.GetLatestArticlesAsync(SiteUrls.GlobalSiteId, lang, 60, ct))
                .Where(a => a.SiteId == SiteUrls.GlobalSiteId).ToList();
            await Parallel.ForAsync(0, ids.Count, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
                async (i, c) => found[i + 1] = await content.GetLatestArticlesAsync(ids[i], lang, PerCulture, c));
            return found;
        });
        return StoryMix.Compose(today, now, lists!);
    }
}

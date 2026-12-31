using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Web.Pages.Contests;

/// <summary>/{lang}/contests: open contests first, then the ones coming up, then the closed ones.</summary>
public sealed class IndexModel(IContestStore contests, TimeProvider time) : SitePageModel
{
    public IReadOnlyList<Contest> Items { get; private set; } = [];
    public DateTimeOffset Now { get; } = time.GetUtcNow();

    public async Task OnGetAsync(CancellationToken ct)
    {
        Items = await contests.ListAsync(Now, ct);
        var meta = new PageMeta { Title = T("contests.title") + " | Kreyol Music", Description = T("contests.lead"), CanonicalPath = SiteUrls.Contests(Lang) };
        AddLanguageAlternates(meta, SiteUrls.Contests);
        Meta = meta;
    }
}

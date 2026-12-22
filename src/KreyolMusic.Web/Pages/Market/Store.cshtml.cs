using KreyolMusic.Core.Content;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Market;

/// <summary>/{lang}/marketplace/{id}/{slug}: one store. The public sees it only while it is listed;
/// its owner and admins always can (with a note saying why it isn't public).</summary>
public sealed class StoreModel(IStoreRepository stores, SiteRegistry sites, CurrentFan current, TimeProvider time) : SitePageModel
{
    public Store Store { get; private set; } = null!;
    public Site? Culture { get; private set; }
    public bool IsOwnerView { get; private set; }
    public IReadOnlyList<string> Paragraphs { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(long id, string? slug, CancellationToken ct)
    {
        var store = await stores.GetAsync(id, time.GetUtcNow(), ct);
        if (store is null) return NotFound();
        if (!store.IsListed)
        {
            var me = await current.GetAsync(ct);
            if (me is null || (me.MemberId != store.MemberId && !me.CanModerate)) return NotFound();
            IsOwnerView = true;
        }
        var expected = Slug.From(store.Name, "store");
        if (slug != expected) return RedirectPermanent(SiteUrls.Store(Lang, store.StoreId, expected));

        Store = store;
        Culture = store.SiteId > 0 ? await sites.FindAsync(store.SiteId, ct) : null;
        Paragraphs = (store.Description ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var meta = new PageMeta
        {
            Title = $"{store.Name} | {T("market.title")} | Kreyol Music",
            Description = store.Tagline ?? T("market.lead"),
            CanonicalPath = SiteUrls.Store(Lang, store.StoreId, expected),
            NoIndex = IsOwnerView,
        };
        AddLanguageAlternates(meta, l => SiteUrls.Store(l, store.StoreId, expected));
        Meta = meta;
        return Page();
    }
}

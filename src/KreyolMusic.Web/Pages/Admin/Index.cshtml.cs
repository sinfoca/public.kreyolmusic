using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin: the sections this admin may manage, with what is waiting in each.</summary>
public sealed class IndexModel(CurrentAdmin current, ISocialStore social, IStoreRepository stores, IAdminStore admins, TimeProvider time)
    : AdminPageModel(current)
{
    public int InactiveComments { get; private set; }
    public int PendingBusinesses { get; private set; }
    public long PendingArticles { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Overview";
        if (Admin.Can(AdminSections.Community))
            InactiveComments = (await social.ListForModerationAsync(ContentStatus.Inactive, 500, ct)).Count;
        if (Admin.Can(AdminSections.News))
            PendingArticles = (await admins.ArticleCountsAsync(ct)).GetValueOrDefault(ArticleStates.Pending);
        if (Admin.Can(AdminSections.Business))
            PendingBusinesses = (await stores.ListForModerationAsync(StoreStatus.Pending, time.GetUtcNow(), 500, ct)).Count;
    }
}

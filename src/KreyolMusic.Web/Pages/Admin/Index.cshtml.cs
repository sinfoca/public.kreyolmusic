using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin: what is waiting in each section this admin manages, what was published lately,
/// and (for owners) the latest admin activity.</summary>
public sealed class IndexModel(CurrentAdmin current, ISocialStore social, IStoreRepository stores, IAdminStore admins, TimeProvider time)
    : AdminPageModel(current)
{
    public const int ListSize = 5;

    public IReadOnlyDictionary<string, long> ArticleCounts { get; private set; } = new Dictionary<string, long>();
    public IReadOnlyList<AdminArticle> PendingArticles { get; private set; } = [];
    public IReadOnlyList<AdminArticle> RecentArticles { get; private set; } = [];
    public IReadOnlyList<ModerationItem> WaitingComments { get; private set; } = [];
    public IReadOnlyList<StoreModerationItem> PendingBusinesses { get; private set; } = [];
    public IReadOnlyList<AdminLogEntry> Activity { get; private set; } = [];
    public DateTimeOffset Now { get; private set; }

    public bool CanNews => Admin.Can(AdminSections.News);
    public bool CanCommunity => Admin.Can(AdminSections.Community);
    public bool CanBusiness => Admin.Can(AdminSections.Business);
    public long WaitingTotal => ArticleCounts.GetValueOrDefault(ArticleStates.Pending) + WaitingComments.Count + PendingBusinesses.Count;
    public IReadOnlyList<string> LegacySections => AdminSections.All.Where(s => Admin.Can(s) && AdminSections.LegacyPath(s) is not null).ToList();

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Overview";
        Now = time.GetUtcNow();
        if (CanNews)
        {
            ArticleCounts = await admins.ArticleCountsAsync(ct);
            PendingArticles = (await admins.ArticlesAsync(new AdminArticleQuery(State: ArticleStates.Pending, PageSize: ListSize), ct)).Items;
            RecentArticles = (await admins.ArticlesAsync(new AdminArticleQuery(State: ArticleStates.Live, PageSize: ListSize), ct)).Items;
        }
        if (CanCommunity)
            WaitingComments = await social.ListForModerationAsync(ContentStatus.Inactive, 500, ct);
        if (CanBusiness)
            PendingBusinesses = await stores.ListForModerationAsync(StoreStatus.Pending, Now, 500, ct);
        if (Admin.IsOwner)
            Activity = await admins.RecentLogAsync(8, ct);
    }

    /// <summary>"5 min ago", "3 h ago", "2 days ago", then a date.</summary>
    public string Ago(DateTimeOffset? at)
    {
        if (at is not { } t) return "";
        var d = Now - t;
        if (d < TimeSpan.FromMinutes(1)) return "just now";
        if (d < TimeSpan.FromHours(1)) return $"{(int)d.TotalMinutes} min ago";
        if (d < TimeSpan.FromDays(1)) return $"{(int)d.TotalHours} h ago";
        if (d < TimeSpan.FromDays(7)) return (int)d.TotalDays == 1 ? "yesterday" : $"{(int)d.TotalDays} days ago";
        return t.ToString("d MMM yyyy");
    }

    public static string Short(string? text, int max = 110) =>
        text is null ? "" : text.Length <= max ? text : text[..max].TrimEnd() + "…";

    public static string ActionLabel(string action) => action switch
    {
        "signin" => "Signed in",
        "signin.failed" => "Failed sign-in",
        "article.create" => "Created an article",
        "article.publish" => "Published an article",
        "article.review" => "Sent an article to review",
        "article.offline" => "Took an article offline",
        "article.keep" => "Edited an article",
        "signin.locked" => "Sign-in blocked (too many tries)",
        "signin.not_admin" => "Sign-in refused (not an admin)",
        "community.active" => "Published a comment",
        "community.inactive" => "Took down a comment",
        "business.active" => "Approved a business",
        "admins.access" => "Changed admin access",
        _ => action.Replace('.', ' ').Replace('_', ' '),
    };
}

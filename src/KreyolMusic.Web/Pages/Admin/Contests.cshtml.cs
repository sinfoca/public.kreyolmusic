using KreyolMusic.Core.Fans;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/contests (owners only): every contest, latest first.</summary>
public sealed class ContestsModel(CurrentAdmin current, IContestStore contests, TimeProvider time) : AdminPageModel(current)
{
    protected override bool RequiresOwner => true;

    public IReadOnlyList<Contest> Items { get; private set; } = [];
    public DateTimeOffset Now { get; } = time.GetUtcNow();

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Contests";
        Items = await contests.AdminListAsync(Admin.UserId, ct);
    }

    public static (string Label, string Css) State(Contest c, DateTimeOffset now) => c.Phase(now) switch
    {
        ContestPhase.Draft => ("Draft", "pending"),
        ContestPhase.Upcoming => ("Opens soon", "pending"),
        ContestPhase.Open => ("Open", "live"),
        ContestPhase.Cancelled => ("Cancelled", "removed"),
        _ => ("Closed", "offline"),
    };
}

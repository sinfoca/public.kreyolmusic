using KreyolMusic.Core.Admin;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/log (owners only): recent admin sign-ins and actions.</summary>
public sealed class LogModel(CurrentAdmin current, IAdminStore store) : AdminPageModel(current)
{
    protected override bool RequiresOwner => true;

    public IReadOnlyList<AdminLogEntry> Entries { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Activity log";
        Entries = await store.RecentLogAsync(200, ct);
    }
}

using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/menu: the side menu as a page, for phones.</summary>
public sealed class MenuModel(CurrentAdmin current, AdminQueue queue) : AdminPageModel(current)
{
    public WaitingCounts Waiting { get; private set; } = new();

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Menu";
        Waiting = await queue.CountsAsync(Admin, ct);
    }
}

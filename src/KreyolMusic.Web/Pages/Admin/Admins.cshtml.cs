using KreyolMusic.Core.Admin;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/admins (owners only): what each admin may manage, and who else is an owner.</summary>
public sealed class AdminsModel(CurrentAdmin current, IAdminStore store, AdminService admins) : AdminPageModel(current)
{
    protected override bool RequiresOwner => true;

    public IReadOnlyList<AdminUser> Admins { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Admins";
        Admins = await store.ListAsync(ct);
    }

    public async Task<IActionResult> OnPostAsync(Guid userId, string[]? sections, bool isOwner, CancellationToken ct)
    {
        var outcome = await admins.SaveAccessAsync(Admin, userId, sections, isOwner, HttpContext.ClientIp(), ct);
        SetFlash(outcome switch
        {
            AdminOutcome.Ok => "Saved.",
            AdminOutcome.LastOwner => "You can't remove your own owner access.",
            AdminOutcome.NotFound => "That account is no longer an admin.",
            _ => "Not saved.",
        });
        return Redirect("/admin/admins#admin-" + userId);
    }
}

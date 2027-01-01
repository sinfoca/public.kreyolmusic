using KreyolMusic.Core.Admin;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/admins (owners only): inviting an admin, what each admin may manage, who else is an owner, and
/// clearing the two-factor of an admin who lost their phone.</summary>
public sealed class AdminsModel(CurrentAdmin current, IAdminStore store, AdminService admins, IAdminSecurityStore securityStore,
    AdminSecurityService security, EmailLinks links, TimeProvider time) : AdminPageModel(current)
{
    protected override bool RequiresOwner => true;

    public IReadOnlyList<AdminUser> Admins { get; private set; } = [];
    public IReadOnlyList<AdminInvite> Invites { get; private set; } = [];
    public IReadOnlyDictionary<Guid, DateTimeOffset> Enrolled { get; private set; } = new Dictionary<Guid, DateTimeOffset>();
    public DateTimeOffset Now => time.GetUtcNow();

    // The invitation form, kept when something in it is wrong.
    public string? Error { get; private set; }
    public string? InviteName { get; private set; }
    public string? InviteEmail { get; private set; }
    public IReadOnlyList<string> InviteSections { get; private set; } = [];
    public bool InviteOwner { get; private set; }

    /// <summary>?invite=1 opens the invitation form, ?change= the panel of one admin.</summary>
    public bool Inviting { get; private set; }
    public AdminUser? Changing { get; private set; }

    public static string SectionHint(string section) => section switch
    {
        AdminSections.News => "Write, review and publish",
        AdminSections.Events => "Shows, concerts and history dates",
        AdminSections.Music => "Releases and songs",
        AdminSections.Artists => "Artist pages",
        AdminSections.Community => "Fan posts, fan accounts and the quiz",
        _ => "Listings, badges, reports and reviews",
    };

    public async Task OnGetAsync(bool invite, Guid? change, CancellationToken ct)
    {
        await LoadAsync(ct);
        Inviting = invite;
        Changing = Admins.FirstOrDefault(a => a.UserId == change && a.UserId != Admin.UserId);
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        Title = "Team";
        Admins = await store.ListAsync(ct);
        Invites = await securityStore.InvitesAsync(ct);
        Enrolled = await securityStore.EnrolledAsync(ct);
    }

    public async Task<IActionResult> OnPostInviteAsync(string? name, string? email, string[]? sections, bool isOwner, CancellationToken ct)
    {
        Error = await security.InviteAsync(Admin, email, name, sections, isOwner, links.BaseUrl, HttpContext.ClientIp(), ct);
        if (Error is null)
        {
            SetFlash($"Invitation sent to {email?.Trim()}.");
            return Redirect("/admin/admins");
        }
        (InviteName, InviteEmail, InviteSections, InviteOwner) = (name, email, sections ?? [], isOwner);
        Inviting = true;
        await LoadAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostCancelAsync(long linkId, CancellationToken ct)
    {
        SetFlash(await security.CancelInviteAsync(Admin, linkId, HttpContext.ClientIp(), ct) is { } to
            ? $"The invitation to {to} no longer works." : "That invitation was already used or cancelled.");
        return Redirect("/admin/admins");
    }

    public async Task<IActionResult> OnPostResetTwoFactorAsync(Guid userId, CancellationToken ct)
    {
        SetFlash(await security.ResetTwoFactorAsync(Admin, userId, HttpContext.ClientIp(), ct) switch
        {
            AdminOutcome.Ok => "Two-factor reset. They set up their new phone at their next sign-in.",
            AdminOutcome.NotFound => "They have no two-factor to reset.",
            _ => "Not saved.",
        });
        return Redirect("/admin/admins#admin-" + userId);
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

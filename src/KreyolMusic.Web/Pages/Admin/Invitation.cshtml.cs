using KreyolMusic.Core.Admin;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/invitation?token=…: where the emailed invitation leads. Opening it changes nothing (mail apps open links);
/// accepting makes the person an admin, who then signs in and sets up two-factor.</summary>
[EnableRateLimiting("fan-auth")]
public sealed class InvitationModel(AdminSecurityService security) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? Token { get; set; }
    /// <summary>Null when the invitation no longer works.</summary>
    public AdminLink? Link { get; private set; }
    public string? Name { get; private set; }
    public string? Error { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        HttpContext.Items[SecurityHeadersMiddleware.SecretAddressPage] = true;
        Link = await security.LinkAsync(Token, AdminLink.Invite, ct);
    }

    public async Task<IActionResult> OnPostAsync(string? name, string? password, string? again, CancellationToken ct)
    {
        await OnGetAsync(ct);
        if (Link is null) return Page();
        Name = name?.Trim();
        if (!Link.HasAccount)
        {
            Error = string.IsNullOrEmpty(Name) ? "Add your name."
                : Name.Length > ProfileAdminService.MaxNameLength ? $"The name is too long ({ProfileAdminService.MaxNameLength} characters at most)."
                : AdminSecurityService.PasswordProblem(password, again, Link.Email);
            if (Error is not null) return Page();
        }
        if (!await security.AcceptInviteAsync(Token!, Link.HasAccount ? null : Name, Link.HasAccount ? null : password, HttpContext.ClientIp(), ct))
        {
            Link = null;
            return Page();
        }
        // Someone else may be signed in to the admin in this browser, such as the owner who sent the invitation.
        await AdminAuth.SignOutAsync(HttpContext);
        TempData["admin.flash"] = "You're in. Sign in with your email and password, then set up your authenticator app.";
        return Redirect("/admin/sign-in");
    }
}

using KreyolMusic.Core.Admin;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/reset-password?token=…: where the emailed reset link leads.</summary>
[EnableRateLimiting("fan-auth")]
public sealed class ResetPasswordModel(AdminSecurityService security) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? Token { get; set; }
    /// <summary>Null when the link no longer works.</summary>
    public AdminLink? Link { get; private set; }
    public string? Error { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        HttpContext.Items[SecurityHeadersMiddleware.SecretAddressPage] = true;
        Link = await security.LinkAsync(Token, AdminLink.Reset, ct);
    }

    public async Task<IActionResult> OnPostAsync(string? password, string? again, CancellationToken ct)
    {
        await OnGetAsync(ct);
        if (Link is null) return Page();
        Error = AdminSecurityService.PasswordProblem(password, again, Link.Email);
        if (Error is not null) return Page();
        if (!await security.ResetPasswordAsync(Token!, password!, HttpContext.ClientIp(), ct))
        {
            Link = null;
            return Page();
        }
        await AdminAuth.SignOutAsync(HttpContext);
        TempData["admin.flash"] = "Your new password is saved. Sign in with it.";
        return Redirect("/admin/sign-in");
    }
}

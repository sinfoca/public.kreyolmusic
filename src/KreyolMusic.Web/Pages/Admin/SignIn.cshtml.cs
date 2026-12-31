using KreyolMusic.Core.Admin;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/sign-in: email and password of the admin's Supabase account, then a code from their authenticator app
/// (or setting one up). Five wrong passwords lock the email for 15 minutes; sign-ins are also limited per IP.</summary>
[EnableRateLimiting("fan-auth")]
public sealed class SignInModel(AdminService admins, IAdminSecurityStore security, CurrentAdmin current) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    public string? Email { get; private set; }
    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (await current.GetAsync(ct) is not null) return Redirect(AdminAuth.SafeReturn(ReturnUrl));
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? email, string? password, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        Email = email?.Trim();
        var (result, admin) = await admins.SignInAsync(email, password, HttpContext.ClientIp(), ct);
        switch (result)
        {
            case AdminSignIn.Ok:
                await AdminAuth.StartStepAsync(HttpContext, new(admin!.UserId, null, false));
                return RedirectToPage(await security.GetAsync(admin.UserId, ct) is { IsEnrolled: true } ? "/Admin/SignInCode" : "/Admin/TwoFactorSetUp",
                    new { returnUrl = AdminAuth.SafeReturn(ReturnUrl) });
            case AdminSignIn.Locked:
                Error = "Too many wrong passwords. Try again in 15 minutes.";
                break;
            case AdminSignIn.NotAdmin:
                Error = "This account is not an admin.";
                break;
            case AdminSignIn.Unavailable:
                Error = "Sign-in is unavailable right now. Try again in a few minutes.";
                break;
            default:
                Error = "Wrong email or password.";
                break;
        }
        Response.StatusCode = result == AdminSignIn.Locked ? StatusCodes.Status429TooManyRequests : StatusCodes.Status200OK;
        return Page();
    }
}

using KreyolMusic.Core.Admin;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/sign-in: email and password of the admin's Supabase account. Five wrong passwords lock
/// the email for 15 minutes; sign-ins are also limited per IP.</summary>
[EnableRateLimiting("fan-auth")]
public sealed class SignInModel(AdminService admins, CurrentAdmin current) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    public string? Email { get; private set; }
    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (await current.GetAsync(ct) is not null) return Redirect(SafeReturn());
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
                await AdminAuth.SignInAsync(HttpContext, admin!);
                return Redirect(SafeReturn());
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

    /// <summary>Only an /admin page of this site.</summary>
    private string SafeReturn() =>
        ReturnUrl is { } r && (r == "/admin" || r.StartsWith("/admin/", StringComparison.Ordinal)) && !r.StartsWith("/admin/sign-", StringComparison.Ordinal)
            && !r.Contains("//") && !r.Contains('\\') ? r : "/admin";
}

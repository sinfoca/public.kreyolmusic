using KreyolMusic.Core.Admin;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/sign-in/code: the second step of an admin sign-in, after the password.</summary>
[EnableRateLimiting("fan-auth")]
public sealed class SignInCodeModel(IAdminStore admins, IAdminSecurityStore store, AdminSecurityService security) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        return await AdminAuth.StepAsync(HttpContext) is null ? Redirect("/admin/sign-in") : Page();
    }

    public async Task<IActionResult> OnPostAsync(string? code, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (await AdminAuth.StepAsync(HttpContext) is not { } step || await admins.GetAsync(step.UserId, ct) is not { } admin)
            return Redirect("/admin/sign-in");
        var (result, recovery) = await security.CheckCodeAsync(admin, code, HttpContext.ClientIp(), ct);
        if (result == AdminCode.Ok && await store.GetAsync(admin.UserId, ct) is { IsEnrolled: true } current)
        {
            await AdminAuth.SignInAsync(HttpContext, admin, current.SessionStamp);
            await security.LogSignInAsync(admin, recovery, HttpContext.ClientIp(), ct);
            if (!recovery) return Redirect(AdminAuth.SafeReturn(ReturnUrl));
            TempData["admin.flash"] = $"You used a recovery code. {current.RecoveryLeft} left. If you lost your phone, set up your new one here.";
            return Redirect("/admin/two-factor");
        }
        Error = result == AdminCode.Locked
            ? "Too many wrong codes. Try again in 15 minutes."
            : "That code didn't work. Wait for the next one in your app and try again.";
        if (result == AdminCode.Locked) Response.StatusCode = StatusCodes.Status429TooManyRequests;
        return Page();
    }
}

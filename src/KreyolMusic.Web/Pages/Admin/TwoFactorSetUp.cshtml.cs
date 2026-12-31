using KreyolMusic.Core.Admin;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/two-factor/set-up: an admin without an authenticator app must set one up here before any admin page opens.
/// Someone who has one gets here from /admin/two-factor, after a code from it.</summary>
[EnableRateLimiting("fan-auth")]
public sealed class TwoFactorSetUpModel(IAdminStore admins, IAdminSecurityStore store, AdminSecurityService security) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    public string? Error { get; private set; }
    public string Uri { get; private set; } = "";
    public string SecretText { get; private set; } = "";
    /// <summary>Set once it is on: shown this one time.</summary>
    public IReadOnlyList<string>? RecoveryCodes { get; private set; }
    public string Continue => AdminAuth.SafeReturn(ReturnUrl);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (await StartAsync(ct) is not var (admin, step)) return Redirect("/admin/sign-in");
        // Kept in the encrypted step cookie, so reloading the page shows the same picture.
        if (step.Secret is null) await AdminAuth.StartStepAsync(HttpContext, step = step with { Secret = Totp.NewSecret() });
        Show(step.Secret!, admin);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? code, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (await StartAsync(ct) is not var (admin, step) || step.Secret is null) return Redirect("/admin/sign-in");
        if (await security.EnrollAsync(admin, step.Secret, code, step.Replace, HttpContext.ClientIp(), ct) is var (codes, stamp))
        {
            await AdminAuth.SignInAsync(HttpContext, admin, stamp);
            await security.LogSignInAsync(admin, false, HttpContext.ClientIp(), ct);
            RecoveryCodes = codes;
            return Page();
        }
        Error = "That code didn't work. Wait for the next one in your app and try again. Check that your phone sets its time automatically.";
        Show(step.Secret, admin);
        return Page();
    }

    /// <summary>Null unless the password was right, and they have no authenticator app yet or proved the one they have.</summary>
    private async Task<(AdminUser Admin, AdminAuth.Step Step)?> StartAsync(CancellationToken ct)
    {
        if (await AdminAuth.StepAsync(HttpContext) is not { } step || await admins.GetAsync(step.UserId, ct) is not { } admin) return null;
        return !step.Replace && await store.GetAsync(admin.UserId, ct) is { IsEnrolled: true } ? null : (admin, step);
    }

    private void Show(string secret, AdminUser admin)
    {
        Uri = Totp.Uri(secret, admin.Email);
        SecretText = string.Join(' ', secret.Chunk(4).Select(c => new string(c)));
    }
}

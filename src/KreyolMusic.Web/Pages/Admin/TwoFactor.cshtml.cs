using KreyolMusic.Core.Admin;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/two-factor: the signed-in admin's own two-factor set-up, and changing to another phone.</summary>
[EnableRateLimiting("fan-auth")]
public sealed class TwoFactorModel(CurrentAdmin current, IAdminSecurityStore store, AdminSecurityService security) : AdminPageModel(current)
{
    public AdminSecurity Security { get; private set; } = null!;
    public string? Error { get; private set; }

    public Task OnGetAsync(CancellationToken ct) => LoadAsync(ct);

    public async Task<IActionResult> OnPostAsync(string? code, CancellationToken ct)
    {
        var (result, _) = await security.CheckCodeAsync(Admin, code, HttpContext.ClientIp(), ct);
        if (result == AdminCode.Ok)
        {
            await AdminAuth.StartStepAsync(HttpContext, new(Admin.UserId, null, Replace: true));
            return Redirect("/admin/two-factor/set-up");
        }
        Error = result == AdminCode.Locked ? "Too many wrong codes. Try again in 15 minutes."
            : "That code didn't work. A code works once: wait for the next one in your app.";
        await LoadAsync(ct);
        return Page();
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        Title = "Two-factor sign-in";
        Security = (await store.GetAsync(Admin.UserId, ct))!;
    }
}

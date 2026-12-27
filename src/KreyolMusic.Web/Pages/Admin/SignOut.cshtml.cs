using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>POST /admin/sign-out ends the admin session.</summary>
public sealed class SignOutModel : PageModel
{
    public IActionResult OnGet() => Redirect("/admin");

    public async Task<IActionResult> OnPostAsync()
    {
        await AdminAuth.SignOutAsync(HttpContext);
        return Redirect("/admin/sign-in");
    }
}

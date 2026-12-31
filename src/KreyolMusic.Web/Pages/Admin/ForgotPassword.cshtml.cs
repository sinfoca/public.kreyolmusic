using KreyolMusic.Core.Admin;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/forgot-password: emails a reset link to an admin. The page answers the same, and as fast, for any address,
/// so it can't be used to find out who is an admin.</summary>
[EnableRateLimiting("fan-auth")]
public sealed class ForgotPasswordModel(IServiceScopeFactory scopes, EmailLinks links, ILogger<ForgotPasswordModel> log) : PageModel
{
    public bool Sent { get; private set; }

    public void OnGet() => Response.Headers.CacheControl = "no-store";

    public void OnPost(string? email)
    {
        Response.Headers.CacheControl = "no-store";
        Sent = true;
        var ip = HttpContext.ClientIp();
        _ = Task.Run(async () =>
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<AdminSecurityService>().RequestResetAsync(email, links.BaseUrl, ip);
            }
            catch (Exception e) { log.LogError(e, "A password reset link could not be sent"); }
        });
    }
}

using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using KreyolMusic.Core.Admin;

namespace KreyolMusic.Tests.Integration;

/// <summary>Signs an admin in the way a person would: password, then a code from "their phone" (set up the first time).</summary>
internal static partial class AdminSignIn
{
    /// <summary>What each admin's authenticator app holds. The database is reset for every test, so a set-up overwrites it.</summary>
    private static readonly ConcurrentDictionary<string, string> Phones = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The answer to the last step: a redirect to where the admin wanted to go, or the page with the error.</summary>
    public static async Task<HttpResponseMessage> AdminSignInAsync(this HttpClient client, KreyolWebFactory factory, Dictionary<string, string> fields)
    {
        var email = fields.First(f => f.Key.Equals("email", StringComparison.OrdinalIgnoreCase)).Value.Trim();
        var r = await client.SubmitFormAsync("/admin/sign-in", fields);
        if (r.StatusCode != HttpStatusCode.Redirect) return r;
        if (r.Location().StartsWith("/admin/two-factor/set-up", StringComparison.Ordinal))
        {
            var (page, _) = await client.SetUpPhoneAsync(factory, email, r.Location());
            // Follow "I saved them, continue", as a redirect with the cookies of the set-up.
            var next = new HttpResponseMessage(HttpStatusCode.Redirect);
            next.Headers.Location = new Uri(ContinueLink().Match(await page.Content.ReadAsStringAsync()).Groups[1].Value, UriKind.Relative);
            foreach (var c in page.Headers.GetValues("Set-Cookie")) next.Headers.TryAddWithoutValidation("Set-Cookie", c);
            return next;
        }
        // The tests' clock stands still, so let the same code be used again.
        await Fans.ExecAsync("update fans.admin_security set totp_last_step = 0");
        return await client.SubmitFormAsync(r.Location(), new() { ["code"] = Code(factory, email) });
    }

    public static async Task<(HttpResponseMessage Page, string[] RecoveryCodes)> SetUpPhoneAsync(this HttpClient client, KreyolWebFactory factory,
        string email, string url)
    {
        var html = await (await client.GetAsync(url)).Content.ReadAsStringAsync();
        Phones[email] = Secret().Match(html).Groups[1].Value;
        var page = await client.SubmitFormAsync(url, new() { ["code"] = Code(factory, email) });
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var codes = RecoveryCode().Matches(await page.Content.ReadAsStringAsync()).Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(AdminSecurityService.RecoveryCodes, codes.Length);
        return (page, codes);
    }

    public static string Code(KreyolWebFactory factory, string email, int stepsLater = 0) =>
        Totp.Code(Phones[email], Totp.StepAt(factory.Time.GetUtcNow()) + stepsLater);

    [GeneratedRegex("secret=([A-Z2-7]+)")]
    private static partial Regex Secret();
    [GeneratedRegex("<li>([A-Z2-7]{4}(?:-[A-Z2-7]{4}){3})</li>")]
    private static partial Regex RecoveryCode();
    [GeneratedRegex("class=\"admin-button\" href=\"([^\"]+)\"")]
    private static partial Regex ContinueLink();
}

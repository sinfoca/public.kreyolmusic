using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using KreyolMusic.Core.Admin;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Checks an admin's email and password with Supabase Auth (the accounts of the current
/// kreyolmusic.com admin), then signs that Supabase session out again: this site keeps its own session.
/// Needs Supabase:Url and Supabase:PublishableKey (the public "anon" key).</summary>
public sealed class SupabasePasswordAuth(HttpClient http, ILogger<SupabasePasswordAuth> log) : IPasswordAuth
{
    public async Task<AuthAccount?> CheckAsync(string email, string password, CancellationToken ct = default)
    {
        using var res = await http.PostAsJsonAsync("auth/v1/token?grant_type=password", new { email, password }, ct);
        if (res.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.UnprocessableEntity)
            return null; // wrong password, unknown email or unconfirmed email
        if (!res.IsSuccessStatusCode)
        {
            log.LogWarning("Supabase Auth answered {Status}", (int)res.StatusCode);
            throw new HttpRequestException($"Supabase Auth answered {(int)res.StatusCode}.");
        }

        using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var root = doc.RootElement;
        if (!root.TryGetProperty("user", out var user) || !Guid.TryParse(user.GetProperty("id").GetString(), out var id))
            throw new InvalidOperationException("Supabase Auth sent no user.");
        var accountEmail = user.TryGetProperty("email", out var e) ? e.GetString() ?? email : email;

        if (root.TryGetProperty("access_token", out var token) && token.GetString() is { Length: > 0 } accessToken)
        {
            try
            {
                using var signOut = new HttpRequestMessage(HttpMethod.Post, "auth/v1/logout?scope=local");
                signOut.Headers.Authorization = new("Bearer", accessToken);
                using var _ = await http.SendAsync(signOut, ct);
            }
            catch (HttpRequestException ex)
            {
                log.LogInformation(ex, "Could not end the Supabase session after an admin sign-in.");
            }
        }
        return new AuthAccount(id, accountEmail.ToLowerInvariant());
    }
}

/// <summary>Used when Supabase:Url or Supabase:PublishableKey is not set: admin sign-in is unavailable.</summary>
public sealed class NoPasswordAuth : IPasswordAuth
{
    public Task<AuthAccount?> CheckAsync(string email, string password, CancellationToken ct = default) =>
        throw new InvalidOperationException("Admin sign-in needs Supabase:Url and Supabase:PublishableKey.");
}

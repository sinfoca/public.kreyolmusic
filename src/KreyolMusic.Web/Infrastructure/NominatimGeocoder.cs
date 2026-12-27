using System.Globalization;
using System.Text.Json;
using KreyolMusic.Core.Market;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Finds a business's pin with OpenStreetMap's Nominatim service, only when an owner saves a business.
/// Follows its usage policy: one request a second at most, an identifying User-Agent, results cached.
/// Tries the street address first, then the city alone.</summary>
public sealed class NominatimGeocoder(HttpClient http, ILogger<NominatimGeocoder> log) : IGeocoder
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTimeOffset _last = DateTimeOffset.MinValue;

    public async Task<GeoPoint?> FindAsync(string? address, string? city, string countryCode, CancellationToken ct = default)
    {
        var country = Countries.Name(countryCode, "en");
        if (!string.IsNullOrWhiteSpace(address))
        {
            var point = await SearchAsync(string.Join(", ", new[] { address, city, country }.Where(s => !string.IsNullOrWhiteSpace(s))), ct);
            if (point is not null) return point;
        }
        return string.IsNullOrWhiteSpace(city) ? null : await SearchAsync($"{city}, {country}", ct);
    }

    private async Task<GeoPoint?> SearchAsync(string query, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var wait = _last.AddSeconds(1.1) - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            _last = DateTimeOffset.UtcNow;
            using var res = await http.GetAsync("search?format=jsonv2&limit=1&q=" + Uri.EscapeDataString(query), ct);
            if (!res.IsSuccessStatusCode)
            {
                log.LogWarning("Nominatim answered {Status}", (int)res.StatusCode);
                return null;
            }
            using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0) return null;
            var first = doc.RootElement[0];
            return double.TryParse(first.GetProperty("lat").GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
                && double.TryParse(first.GetProperty("lon").GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var lng)
                ? GeoPoint.From(lat, lng) : null;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            log.LogWarning(e, "Nominatim answer not understood");
            return null;
        }
        finally { Gate.Release(); }
    }
}

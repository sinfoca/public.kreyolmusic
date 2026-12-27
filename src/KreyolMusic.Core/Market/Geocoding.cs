namespace KreyolMusic.Core.Market;

/// <summary>A point on the map.</summary>
public sealed record GeoPoint(double Latitude, double Longitude)
{
    /// <summary>A point from form fields, or null when either is missing or out of range.</summary>
    public static GeoPoint? From(double? latitude, double? longitude) =>
        latitude is { } lat && longitude is { } lng && double.IsFinite(lat) && double.IsFinite(lng)
            && lat is >= -90 and <= 90 && lng is >= -180 and <= 180
            ? new GeoPoint(Math.Round(lat, 6), Math.Round(lng, 6)) : null;
}

/// <summary>A listed business's pin on the directory map.</summary>
public sealed record BusinessPin(long StoreId, string Name, int? CategoryId, int? SubcategoryId, string? CountryCode,
    string? City, double Latitude, double Longitude);

/// <summary>Finds where a typed address is. Returns null when it can't tell.</summary>
public interface IGeocoder
{
    Task<GeoPoint?> FindAsync(string? address, string? city, string countryCode, CancellationToken ct = default);
}

/// <summary>For when no geocoder is configured: never finds anything, so owners place their pin by hand.</summary>
public sealed class NoGeocoder : IGeocoder
{
    public Task<GeoPoint?> FindAsync(string? address, string? city, string countryCode, CancellationToken ct = default) =>
        Task.FromResult<GeoPoint?>(null);
}

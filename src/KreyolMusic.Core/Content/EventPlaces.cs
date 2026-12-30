using KreyolMusic.Core.Market;
using Npgsql;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Content;

/// <summary>Where an event takes place: online, or in a city, with its venue and street address when known.</summary>
public sealed record EventPlace(bool IsOnline, string? Venue = null, string? Address = null, string? City = null,
    string? CountryCode = null)
{
    public const int MaxVenue = 120;
    public const int MaxAddress = 200;

    public static readonly EventPlace Online = new(true);

    /// <summary>A place from form fields: online, a known country with a city, or null when it isn't complete.</summary>
    public static EventPlace? From(bool online, string? venue, string? address, string? city, string? countryCode)
    {
        if (online) return Online;
        if (StoreRules.CleanCity(city) is not { } c || StoreRules.CleanCountry(countryCode) is not { } country) return null;
        return new EventPlace(false, Clean(venue), Clean(address), c, country);
    }

    /// <summary>"Miami, United States", for event lists. Null for an online event.</summary>
    public string? CityLine(string lang) => IsOnline ? null : Join(City, CountryName(lang));

    /// <summary>"Parc Jarry, 285 rue Gary-Carter, Montréal, Canada". Null for an online event.</summary>
    public string? FullLine(string lang) => IsOnline ? null : Join(Venue, Address, City, CountryName(lang));

    private string? CountryName(string lang) => CountryCode is null ? null : Countries.Name(CountryCode, lang);
    private static string Join(params string?[] parts) => string.Join(", ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

internal static class EventPlaces
{
    /// <summary>The places of these events (fans.event_place); events without one are left out.</summary>
    public static async Task<IReadOnlyDictionary<long, EventPlace>> ReadAsync(NpgsqlDataSource db,
        IEnumerable<long> eventIds, CancellationToken ct)
    {
        var ids = eventIds.Distinct().ToArray();
        var places = new Dictionary<long, EventPlace>();
        if (ids.Length == 0) return places;
        await using var cmd = Call(db, "fans.fn_public_event_place_list", P("p_event_ids", ids));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            places[r.GetInt64(0)] = new EventPlace(r.GetBoolean(1), Str(r, 2), Str(r, 3), Str(r, 4), Str(r, 5));
        return places;
    }

    private static string? Str(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}

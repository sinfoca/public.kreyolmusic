namespace KreyolMusic.Core.Market;

/// <summary>Time zones (IANA names) of the countries in <see cref="Countries"/>, for the fan profile.</summary>
public static class TimeZones
{
    private static readonly Dictionary<string, string[]> ByCountry = new()
    {
        ["HT"] = ["America/Port-au-Prince"],
        ["US"] = ["America/New_York", "America/Chicago", "America/Denver", "America/Phoenix", "America/Los_Angeles",
            "America/Anchorage", "Pacific/Honolulu", "America/Puerto_Rico", "America/St_Thomas"],
        ["CA"] = ["America/St_Johns", "America/Halifax", "America/Moncton", "America/Toronto", "America/Winnipeg",
            "America/Regina", "America/Edmonton", "America/Vancouver", "America/Whitehorse"],
        ["FR"] = ["Europe/Paris"], ["GP"] = ["America/Guadeloupe"], ["MQ"] = ["America/Martinique"],
        ["GF"] = ["America/Cayenne"], ["RE"] = ["Indian/Reunion"], ["MU"] = ["Indian/Mauritius"], ["SC"] = ["Indian/Mahe"],
        ["MF"] = ["America/Marigot"], ["SX"] = ["America/Lower_Princes"], ["DM"] = ["America/Dominica"],
        ["LC"] = ["America/St_Lucia"], ["DO"] = ["America/Santo_Domingo"], ["CU"] = ["America/Havana"],
        ["JM"] = ["America/Jamaica"], ["BS"] = ["America/Nassau"], ["TC"] = ["America/Grand_Turk"],
        ["TT"] = ["America/Port_of_Spain"], ["GD"] = ["America/Grenada"], ["BB"] = ["America/Barbados"],
        ["SR"] = ["America/Paramaribo"],
        ["BR"] = ["America/Sao_Paulo", "America/Bahia", "America/Fortaleza", "America/Recife", "America/Belem",
            "America/Manaus", "America/Cuiaba", "America/Porto_Velho", "America/Rio_Branco", "America/Noronha"],
        ["CL"] = ["America/Santiago", "America/Punta_Arenas", "Pacific/Easter"],
        ["MX"] = ["America/Mexico_City", "America/Cancun", "America/Merida", "America/Monterrey", "America/Chihuahua",
            "America/Hermosillo", "America/Mazatlan", "America/Tijuana"],
        ["CV"] = ["Atlantic/Cape_Verde"], ["BE"] = ["Europe/Brussels"], ["CH"] = ["Europe/Zurich"],
        ["GB"] = ["Europe/London"], ["ES"] = ["Europe/Madrid", "Atlantic/Canary"],
        ["PT"] = ["Europe/Lisbon", "Atlantic/Madeira", "Atlantic/Azores"],
    };

    private static readonly HashSet<string> Known = ByCountry.Values.SelectMany(v => v).ToHashSet(StringComparer.Ordinal);

    public static IReadOnlyList<string> Of(string? countryCode) =>
        countryCode is not null && ByCountry.TryGetValue(countryCode, out var list) ? list : [];

    public static IEnumerable<(string Code, IReadOnlyList<string> Zones)> All() =>
        ByCountry.Select(kv => (kv.Key, (IReadOnlyList<string>)kv.Value));

    /// <summary>The zone when it is one of the listed ones, else null.</summary>
    public static string? Clean(string? zone) => zone is not null && Known.Contains(zone.Trim()) ? zone.Trim() : null;

    /// <summary>"Port-au-Prince (UTC−05:00)": the zone's city and its offset now.</summary>
    public static string Label(string zone, DateTimeOffset now)
    {
        var city = zone[(zone.LastIndexOf('/') + 1)..].Replace('_', ' ');
        try
        {
            var off = TimeZoneInfo.FindSystemTimeZoneById(zone).GetUtcOffset(now);
            return $"{city} (UTC{(off < TimeSpan.Zero ? "−" : "+")}{off.Duration():hh\\:mm})";
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return city;
        }
    }
}

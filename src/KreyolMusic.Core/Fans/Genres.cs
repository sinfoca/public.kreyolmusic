namespace KreyolMusic.Core.Fans;

/// <summary>The music styles fans can pick as favourites (stored by slug). Names are the styles' own names,
/// which fans use in every language.</summary>
public static class Genres
{
    public const int MaxPicks = 12;

    public static readonly IReadOnlyList<(string Slug, string Name)> All =
    [
        ("konpa", "Konpa"), ("zouk", "Zouk"), ("kadans", "Kadans"), ("rasin", "Rasin"), ("twoubadou", "Twoubadou"),
        ("rara", "Rara"), ("mizik-angaje", "Mizik angaje"), ("rap-kreyol", "Rap kreyòl"), ("gospel", "Gospel / mizik kretyen"),
        ("gwoka", "Gwoka"), ("bele", "Bèlè"), ("biguine", "Biguine"), ("bouyon", "Bouyon"), ("cadence-lypso", "Cadence-lypso"),
        ("soca", "Soca"), ("kompa-love", "Kompa love"), ("dancehall", "Dancehall"), ("reggae", "Reggae"),
        ("sega", "Séga"), ("maloya", "Maloya"), ("zydeco", "Zydeco / Cajun"), ("kizomba", "Kizomba"),
        ("afrobeats", "Afrobeats"), ("jazz", "Jazz kreyòl"),
    ];

    private static readonly Dictionary<string, string> BySlug = All.ToDictionary(g => g.Slug, g => g.Name);

    public static string? Name(string slug) => BySlug.GetValueOrDefault(slug);

    /// <summary>The known slugs among the picks, in the list's order, at most <see cref="MaxPicks"/>.</summary>
    public static string[] Clean(IEnumerable<string>? picks)
    {
        var set = (picks ?? []).Select(p => p?.Trim() ?? "").ToHashSet(StringComparer.Ordinal);
        return All.Where(g => set.Contains(g.Slug)).Select(g => g.Slug).Take(MaxPicks).ToArray();
    }
}

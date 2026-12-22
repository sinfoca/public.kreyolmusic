using System.Text.RegularExpressions;
using Npgsql;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Content;

/// <summary>A culture on the overview page: its text in one language and what it has on the site.</summary>
public sealed record CultureProfile(int SiteId, string Key, string Name, string? FlagPath, string? HeroUrl,
    string Title, string? Description, string? DescriptionLang, IReadOnlyList<string> LanguageCodes,
    int ArticleCount, int ArtistCount, int UpcomingEventCount);

public interface ICultureRepository
{
    /// <summary>Every active culture, in site order.</summary>
    Task<IReadOnlyList<CultureProfile>> GetCulturesAsync(string lang, DateOnly today, CancellationToken ct = default);
}

public static partial class Cultures
{
    /// <summary>Language codes from tsite.site_languages, stored as "{'ht','en','es'}". Unknown shapes give an empty list.</summary>
    public static IReadOnlyList<string> ParseLanguages(string? stored) =>
        string.IsNullOrWhiteSpace(stored)
            ? []
            : Code().Matches(stored).Select(m => m.Value.ToLowerInvariant()).Distinct().ToList();

    private static readonly Dictionary<string, (string En, string Fr)> LanguageNames = new()
    {
        ["ht"] = ("Haitian Creole", "Créole haïtien"),
        ["gcf"] = ("Antillean Creole", "Créole antillais"),
        ["kea"] = ("Cape Verdean Creole", "Créole capverdien"),
        ["acf"] = ("Kwéyòl", "Kwéyòl"),
        ["jam"] = ("Jamaican Patois", "Patois jamaïcain"),
        ["mfe"] = ("Mauritian Creole", "Créole mauricien"),
        ["rcf"] = ("Réunion Creole", "Créole réunionnais"),
        ["crs"] = ("Seychellois Creole", "Créole seychellois"),
        ["trf"] = ("Trinidadian Creole", "Créole trinidadien"),
        ["en"] = ("English", "Anglais"),
        ["fr"] = ("French", "Français"),
        ["es"] = ("Spanish", "Espagnol"),
        ["pt"] = ("Portuguese", "Portugais"),
        ["nl"] = ("Dutch", "Néerlandais"),
        ["pap"] = ("Papiamentu", "Papiamento"),
    };

    /// <summary>The language's name in French on French pages, otherwise in English; the code when unknown.</summary>
    public static string LanguageName(string code, string pageLang) =>
        LanguageNames.TryGetValue(code, out var n) ? (pageLang == "fr" ? n.Fr : n.En) : code.ToUpperInvariant();

    [GeneratedRegex("[A-Za-z]{2,3}")]
    private static partial Regex Code();
}

public sealed class NpgsqlCultureRepository(NpgsqlDataSource db) : ICultureRepository
{
    public async Task<IReadOnlyList<CultureProfile>> GetCulturesAsync(string lang, DateOnly today, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "public.fn_public_site_list", P("p_lang", lang), P("p_today", today));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<CultureProfile>();
        while (await r.ReadAsync(ct))
        {
            list.Add(new CultureProfile(
                r.GetInt32(0), r.GetString(1), r.GetString(2), Str(r, 3), Str(r, 4),
                r.GetString(5), Str(r, 6), Str(r, 7), Cultures.ParseLanguages(Str(r, 8)),
                (int)r.GetInt64(9), (int)r.GetInt64(10), (int)r.GetInt64(11)));
        }
        return list;
    }

    private static string? Str(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}

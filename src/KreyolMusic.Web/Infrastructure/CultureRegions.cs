namespace KreyolMusic.Web.Infrastructure;

/// <summary>Where each culture is, for grouping the Cultures page. By site id, as the cultures are fixed;
/// a culture added later shows under "More cultures" until it's placed here.</summary>
public static class CultureRegions
{
    public const string Caribbean = "caribbean";
    public const string IndianOcean = "indian-ocean";
    public const string Americas = "americas";
    public const string Africa = "africa";
    public const string Other = "other";

    /// <summary>Display order of the regions.</summary>
    public static readonly IReadOnlyList<string> All = [Caribbean, IndianOcean, Americas, Africa, Other];

    private static readonly Dictionary<int, string> BySite = new()
    {
        [1] = Caribbean, [2] = Caribbean, [3] = Caribbean, [5] = Caribbean, [6] = Caribbean, [10] = Caribbean,
        [11] = Caribbean, [13] = Caribbean, [17] = Caribbean, [18] = Caribbean,
        [7] = IndianOcean, [8] = IndianOcean, [9] = IndianOcean,
        [15] = Americas, [16] = Americas, [19] = Americas,
        [4] = Africa,
    };

    public static string Of(int siteId) => BySite.GetValueOrDefault(siteId, Other);

    /// <summary>The UiText key of a region's name.</summary>
    public static string LabelKey(string region) => "cultures.region." + region;
}

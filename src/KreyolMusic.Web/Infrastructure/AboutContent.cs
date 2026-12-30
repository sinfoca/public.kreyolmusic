namespace KreyolMusic.Web.Infrastructure;

/// <summary>Settings for the About page.</summary>
public sealed class AboutOptions
{
    public const string Section = "About";

    /// <summary>News subcategory whose articles are the live-productions photo archive ("Archive", 31).</summary>
    public int ArchiveSubcategoryId { get; set; } = 31;

    /// <summary>Archive photos (article ids) that lead the photo wall; the rest sit behind "Show all".
    /// Without any of them the first photos of the archive show instead.</summary>
    public long[] FeaturedPhotoIds { get; set; } = [1204, 1253, 1201, 1252, 1248, 1268, 1238, 1227, 1231];

    /// <summary>Archive photos beside the page title (a festival crowd) and the mission.</summary>
    public long HeroPhotoId { get; set; } = 1202;
    public long MissionPhotoId { get; set; } = 1272;

    /// <summary>The founder's row in tartist: gives the portrait and title, and is left out of the team list.</summary>
    public int FounderArtistId { get; set; } = 3;

    public string ContactEmail { get; set; } = "administration@kreyolmusic.com";
}

/// <summary>The About page's fixed content, carried over from the live /connect page. Names and links
/// that change often (team, archive photos) come from the database instead.</summary>
public static class AboutContent
{
    public const string FounderName = "Jeff Wainwright";

    /// <summary>The labels Jeff Wainwright founded, with the years shown on the live page.</summary>
    public static readonly IReadOnlyList<(int LabelId, int From, int? To)> Labels =
    [
        (3, 1988, 2010),
        (2, 1995, null),
        (1, 1999, null),
    ];

    /// <summary>Awards in the founder's profile: the year and the text label.</summary>
    public static readonly IReadOnlyList<(int Year, string LabelKey)> Awards =
    [
        (1989, "about.mMaracas"), (1996, "about.mProducer"), (2014, "about.mMayor"),
    ];

    /// <summary>Artists and groups Jeff Wainwright produced and promoted, in the live page's order.
    /// An id links to the artist's profile when that profile is public.</summary>
    public static readonly IReadOnlyList<(string Name, int? ArtistId)> ProducedArtists =
    [
        ("Skandal", 30), ("Tanya St-Val", 31), ("Riske", 27), ("Sakaj", null), ("Loubert Chancy", null),
        ("Shleu Shleu", 29), ("Gary Didier Perez", 10), ("Ronald Rodrigue", 26), ("Duckinss", 50), ("Jack Pina", null),
        ("Master DJII", null), ("Original Rap Staff", 22), ("Kazak Eksperyans", 15), ("Coupe Cloue", 4),
        ("Magnum Band", 19), ("Dadou Pasquet", 67), ("Mario Canonge", null), ("Volo Volo", 35), ("Eric Virgal", 66),
        ("Robert Martino", 17), ("Edith Lefel", 152), ("Sabine Francoeur", 13), ("Sonia Dersion", null),
        ("Nestor Azero", null), ("Jimmy Cliff", null), ("Thierry Cham", 36), ("Alaye", 93), ("Leila Chicot", 37),
        ("Top Adlerman", 33), ("Shino", 61), ("Lea Galva", 161), ("Zshea", 158), ("Saima", 65),
        ("Jocelyn Deloumeaux", null), ("Gessy Nataly", null), ("Ronald Rubinel", null), ("Jacky Rapon", null),
        ("Misty Jean", 21), ("Ralph Conde", null), ("Toto Necessite", 32), ("Princess Georgy", 25),
        ("Jean Claude Eugene", 11), ("Shabba", 89), ("Eddy François", 9), ("Patricia Val", 24), ("Molano", 52),
        ("Jean Bernard Thomas", 48), ("Tanayz Bertrand", null), ("Mark G", null), ("Olivier Duret", 57), ("Dug G", 5),
    ];

    public static readonly IReadOnlyList<(string Name, string Url)> Social =
    [
        ("Facebook", "https://www.facebook.com/kreyolmusicofficial"),
        ("Instagram", "https://www.instagram.com/kreyolmusic"),
        ("YouTube", "https://www.youtube.com/@KreyolMusic"),
        ("X", "https://x.com/kreyolmusic"),
    ];

    /// <summary>The official accounts shown as icons on the home page (and in the site's structured data).</summary>
    public static readonly IReadOnlyList<(string Name, string Url)> OfficialSocial =
    [
        ("YouTube", "https://www.youtube.com/@KreyolMusic"),
        ("Facebook", "https://www.facebook.com/kreyolmusicofficial"),
        ("Instagram", "https://www.instagram.com/kreyolmusic"),
    ];
}

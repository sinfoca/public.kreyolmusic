using System.Text.Encodings.Web;
using System.Text.Json;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;

namespace KreyolMusic.Web.Infrastructure;

public static class JsonLd
{
    private static readonly JsonSerializerOptions Options = new()
    {
        // Escapes "<" so the JSON can't close the surrounding <script> tag.
        Encoder = JavaScriptEncoder.Default,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private const string OrgId = "https://kreyolmusic.com/#organization";

    public static string Organization() => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["@context"] = "https://schema.org",
        ["@type"] = "Organization",
        ["@id"] = OrgId,
        ["name"] = "Kreyol Music",
        ["url"] = "https://kreyolmusic.com",
        ["sameAs"] = AboutContent.OfficialSocial.Select(x => x.Url).ToArray(),
    }, Options);

    public static string RadioStation(string siteBaseUrl, string path, string name, string description) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "RadioStation",
            ["name"] = name,
            ["description"] = description,
            ["url"] = SiteUrls.Absolute(siteBaseUrl, path),
            ["parentOrganization"] = new Dictionary<string, object?> { ["@id"] = OrgId },
        }, Options);

    /// <summary>A radio show (RadioSeries) or anything else (PodcastSeries), with its published episodes.</summary>
    public static string Series(Show show, string canonicalUrl, string? imageUrl, string? description)
    {
        var radio = Shows.TypeKey(show.Summary.Type) == "radio-show";
        return JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = radio ? "RadioSeries" : "PodcastSeries",
            ["name"] = show.Summary.Title,
            ["description"] = description,
            ["url"] = canonicalUrl,
            ["image"] = imageUrl,
            ["inLanguage"] = show.Summary.Language,
            ["actor"] = show.Host is null ? null : new Dictionary<string, object?> { ["@type"] = "Person", ["name"] = show.Host.Name },
            ["publisher"] = new Dictionary<string, object?> { ["@id"] = OrgId },
            ["episode"] = show.Episodes.Count == 0 ? null : show.Episodes.Take(20).Select(e => new Dictionary<string, object?>
            {
                ["@type"] = radio ? "RadioEpisode" : "PodcastEpisode",
                ["name"] = e.Title,
                ["url"] = canonicalUrl + "#episode-" + e.EpisodeId,
                ["episodeNumber"] = e.Number,
                ["datePublished"] = e.PublishedAt?.ToString("yyyy-MM-dd"),
                ["duration"] = KreyolMusic.Core.Content.Music.IsoDuration(e.DurationSeconds),
            }).ToList(),
        }, Options);
    }

    /// <summary>A contributor's profile page: a ProfilePage about a Person.</summary>
    public static string ProfilePage(KreyolMusic.Core.Content.Contributor c, string canonicalUrl, string? imageUrl) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "ProfilePage",
            ["url"] = canonicalUrl,
            ["mainEntity"] = new Dictionary<string, object?>
            {
                ["@type"] = "Person",
                ["name"] = c.Name,
                ["description"] = c.Bio,
                ["image"] = imageUrl,
                ["url"] = canonicalUrl,
            },
        }, Options);

    public static string NewsArticle(Article a, string canonicalUrl, string? imageUrl, string? description) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "NewsArticle",
            ["headline"] = a.Title.Length > 110 ? a.Title[..110] : a.Title,
            ["description"] = description,
            ["image"] = imageUrl is null ? null : new[] { imageUrl },
            ["datePublished"] = a.PublishedAt?.ToString("O"),
            ["inLanguage"] = a.Lang,
            ["articleSection"] = a.SubcategoryTitle,
            ["author"] = a.AuthorName is null
                ? new Dictionary<string, object?> { ["@id"] = OrgId }
                : new Dictionary<string, object?> { ["@type"] = "Person", ["name"] = a.AuthorName },
            ["publisher"] = new Dictionary<string, object?> { ["@id"] = OrgId },
            ["mainEntityOfPage"] = canonicalUrl,
        }, Options);

    /// <summary>A recipe (https://developers.google.com/search/docs/appearance/structured-data/recipe). Google needs a
    /// picture; the yield and the times are left out when the article doesn't give them.</summary>
    public static string Recipe(Article a, Recipe recipe, string? cuisine, string canonicalUrl, string imageUrl, string? description) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "Recipe",
            ["name"] = a.Title,
            ["description"] = description,
            ["image"] = new[] { imageUrl },
            ["datePublished"] = a.PublishedAt?.ToString("O"),
            ["inLanguage"] = a.Lang,
            ["author"] = new Dictionary<string, object?>
            {
                ["@type"] = a.AuthorName is null ? "Organization" : "Person",
                ["name"] = a.AuthorName ?? "Kreyol Music",
            },
            ["publisher"] = new Dictionary<string, object?> { ["@id"] = OrgId },
            ["recipeCuisine"] = cuisine,
            ["recipeYield"] = recipe.Yield,
            ["prepTime"] = Iso(recipe.PrepTime),
            ["cookTime"] = Iso(recipe.CookTime),
            ["recipeIngredient"] = recipe.Ingredients,
            ["recipeInstructions"] = recipe.Steps.Select(s => new Dictionary<string, object?> { ["@type"] = "HowToStep", ["text"] = s }).ToArray(),
            ["mainEntityOfPage"] = canonicalUrl,
        }.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value), Options);

    private static string? Iso(TimeSpan? time) => time is { } t ? System.Xml.XmlConvert.ToString(t) : null;

    /// <summary>An event with a known place. Null for the others: Google needs a location
    /// (https://developers.google.com/search/docs/appearance/structured-data/event). Dates carry no time, because
    /// the site doesn't know it.</summary>
    public static string? Event(Event e, string canonicalUrl, string? imageUrl, string? description)
    {
        if (e.IsHistorical || e.Place is not { IsOnline: false } p) return null;
        return JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "Event",
            ["name"] = e.Title,
            ["description"] = description,
            ["image"] = imageUrl is null ? null : new[] { imageUrl },
            ["url"] = canonicalUrl,
            ["startDate"] = e.StartsOn.ToString("yyyy-MM-dd"),
            ["endDate"] = e.LastDay.ToString("yyyy-MM-dd"),
            ["eventStatus"] = "https://schema.org/EventScheduled",
            ["location"] = new Dictionary<string, object?>
            {
                ["@type"] = "Place",
                ["name"] = p.Venue,
                ["address"] = new Dictionary<string, object?>
                {
                    ["@type"] = "PostalAddress",
                    ["streetAddress"] = p.Address,
                    ["addressLocality"] = p.City,
                    ["addressCountry"] = p.CountryCode,
                },
            },
        }.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value), Options);
    }

    /// <summary>Person for a solo artist, MusicGroup for a band or group.</summary>
    public static string Artist(KreyolMusic.Core.Content.Artist a, string canonicalUrl, string? imageUrl, string? description) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = a.IsGroup ? "MusicGroup" : "Person",
            ["name"] = a.Name,
            ["url"] = canonicalUrl,
            ["image"] = imageUrl,
            ["description"] = description,
            ["jobTitle"] = a.IsGroup || a.Roles.Count == 0 ? null : a.Roles[0],
            ["sameAs"] = a.Links.Count == 0 ? null : a.Links.Values.ToArray(),
        }, Options);

    public static string Album(KreyolMusic.Core.Content.Release r, string canonicalUrl, string? imageUrl, string? description,
        Func<KreyolMusic.Core.Content.TrackArtist, string> artistUrl) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "MusicAlbum",
            ["name"] = r.Title,
            ["url"] = canonicalUrl,
            ["image"] = imageUrl,
            ["description"] = description,
            ["datePublished"] = r.ReleaseDate?.ToString("yyyy-MM-dd"),
            ["recordLabel"] = new Dictionary<string, object?> { ["@type"] = "Organization", ["name"] = r.Label.Name },
            ["numTracks"] = r.Tracks.Count,
            ["track"] = r.Tracks.Select(t => new Dictionary<string, object?>
            {
                ["@type"] = "MusicRecording",
                ["position"] = t.Number,
                ["name"] = t.Title,
                ["duration"] = KreyolMusic.Core.Content.Music.IsoDuration(t.DurationSeconds),
                ["url"] = canonicalUrl + "?track=" + t.Number,
                ["byArtist"] = t.Artists.Count == 0 ? null : t.Artists.Select(a => new Dictionary<string, object?>
                {
                    ["@type"] = "Person", ["name"] = a.Name, ["url"] = artistUrl(a),
                }).ToArray(),
            }).ToArray(),
        }, Options);
}

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Everything the layout needs to write the &lt;head&gt;: title, description, canonical,
/// language alternates, Open Graph, Twitter card and JSON-LD. Every page sets one.</summary>
public sealed class PageMeta
{
    public const string ViewDataKey = "PageMeta";

    public required string Title { get; set; }
    public string? Description { get; set; }

    /// <summary>Site-relative canonical path ("/en/news/1/x").</summary>
    public required string CanonicalPath { get; set; }
    public string OgType { get; set; } = "website";
    /// <summary>Full address for og:url when it isn't the canonical one (see HttpContextExtensions.Origin).</summary>
    public string? ShareUrl { get; set; }
    public string? ImageUrl { get; set; }
    /// <summary>Pixel size of ImageUrl when known: Facebook then shows it the first time a link is shared.</summary>
    public (int Width, int Height)? ImageSize { get; set; }
    public string? ImageAlt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public string? Section { get; set; }

    /// <summary>language code → site-relative URL of this same page in that language.</summary>
    public Dictionary<string, string> Alternates { get; } = new();
    public string? XDefaultPath { get; set; }
    public bool NoIndex { get; set; }

    /// <summary>Raw JSON-LD object, already serialized.</summary>
    public string? JsonLd { get; set; }
}

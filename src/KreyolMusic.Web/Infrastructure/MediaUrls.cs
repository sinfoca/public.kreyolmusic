namespace KreyolMusic.Web.Infrastructure;

public sealed class StorageOptions
{
    public const string Section = "Storage";

    /// <summary>Public object URL prefix; database paths ("kreyolmusic/img/x.jpg") are appended.</summary>
    public string PublicBaseUrl { get; set; } = "https://fuspgzahuygrmwdrwrts.supabase.co/storage/v1/object/public/";

    /// <summary>Absolute site URL used for canonical and Open Graph links.</summary>
    public string SiteBaseUrl { get; set; } = "https://kreyolmusic.com";

    /// <summary>Shown when an article has no image.</summary>
    public string DefaultShareImage { get; set; } = "kreyolmusic/img/kreyol_music_logo.png";
}

public static class MediaUrls
{
    public static string? Resolve(StorageOptions o, string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (path.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return path;
        return o.PublicBaseUrl.TrimEnd('/') + "/" + Uri.EscapeDataString(path.TrimStart('/')).Replace("%2F", "/");
    }

    /// <summary>Like <see cref="Resolve"/>, but a full URL is kept only when it is on the storage host (the only
    /// image host the page's security policy allows); otherwise null.</summary>
    public static string? ResolveFromStorage(StorageOptions o, string? path)
    {
        var url = Resolve(o, path);
        if (url is null) return null;
        var host = new Uri(o.PublicBaseUrl).GetLeftPart(UriPartial.Authority);
        return url.StartsWith(host + "/", StringComparison.OrdinalIgnoreCase) ? url : null;
    }
}

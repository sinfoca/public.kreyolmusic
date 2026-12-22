using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Web.Pages.Contributors;

public static class Avatars
{
    /// <summary>The photo URL when it is a storage path or a URL on the storage host (the only image
    /// host the page's security policy allows); otherwise null, and initials are shown.</summary>
    public static string? Safe(StorageOptions storage, string? avatarUrl)
    {
        var url = MediaUrls.Resolve(storage, avatarUrl);
        if (url is null) return null;
        var host = new Uri(storage.PublicBaseUrl).GetLeftPart(UriPartial.Authority);
        return url.StartsWith(host + "/", StringComparison.OrdinalIgnoreCase) ? url : null;
    }
}

using KreyolMusic.Core.Admin;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Uploads article images to the "kreyolmusic" Storage bucket, folder img/, like the current admin does.
/// The bucket allows uploads with the publishable key; each image gets a new random name, so nothing is overwritten.</summary>
public sealed class SupabaseArticleImageStore(HttpClient http, StorageOptions storage, ILogger<SupabaseArticleImageStore> log) : IArticleImageStore
{
    public const string Bucket = "kreyolmusic";

    public async Task<string> UploadAsync(byte[] bytes, string contentType, string folder = "img", CancellationToken ct = default)
    {
        if (folder is not ("img" or "events" or "artists" or "covers" or "avatars")) throw new ArgumentOutOfRangeException(nameof(folder));
        var ext = contentType switch { "image/png" => "png", "image/webp" => "webp", _ => "jpg" };
        var name = $"{folder}/{Guid.NewGuid()}.{ext}";
        using var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new(contentType);
        using var req = new HttpRequestMessage(HttpMethod.Post, $"storage/v1/object/{Bucket}/{name}") { Content = content };
        req.Headers.Add("cache-control", "max-age=31536000");
        req.Headers.Add("x-upsert", "false");
        using var res = await http.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode)
        {
            log.LogWarning("Supabase Storage answered {Status} to an article image upload", (int)res.StatusCode);
            throw new HttpRequestException($"Storage answered {(int)res.StatusCode}.");
        }
        return $"{Bucket}/{name}";
    }

    public string PublicUrl(string path) => MediaUrls.Resolve(storage, path) ?? path;
}

public sealed class NoArticleImageStore : IArticleImageStore
{
    public Task<string> UploadAsync(byte[] bytes, string contentType, string folder = "img", CancellationToken ct = default) =>
        throw new InvalidOperationException("Image upload needs Supabase:Url and Supabase:PublishableKey.");

    public string PublicUrl(string path) => path;
}

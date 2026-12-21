using System.Globalization;
using System.Net;

namespace KreyolMusic.Core.Radio;

/// <summary>Where the radio stream lives. The live site plays a Shoutcast stream hosted by Fastcast4u.</summary>
public sealed class RadioOptions
{
    public const string Section = "Radio";

    /// <summary>The audio stream the player plays.</summary>
    public string StreamUrl { get; set; } = "https://usa20.fastcast4u.com:2080/;";

    /// <summary>Shoutcast's one-line status page: listeners, status, peak, max, unique, bitrate, song.</summary>
    public string StatusUrl { get; set; } = "https://usa20.fastcast4u.com:2080/7.html";

    public string? AppleAppUrl { get; set; } = "https://apps.apple.com/ca/app/kreyol-music/id6754980291";
    public string? GooglePlayUrl { get; set; } = "https://play.google.com/store/apps/details?id=com.kreyolmusic.radio";

    /// <summary>scheme://host:port of the stream, for the Content-Security-Policy media-src.</summary>
    public string StreamOrigin => new Uri(StreamUrl).GetLeftPart(UriPartial.Authority);
}

/// <summary>What the station is doing now. Listeners is null when the server didn't say.</summary>
public sealed record RadioStatus(bool OnAir, string? NowPlaying, int? Listeners)
{
    public static readonly RadioStatus Unknown = new(false, null, null);

    /// <summary>Parses Shoutcast's /7.html body, e.g. <c>&lt;html&gt;…&lt;body&gt;3,1,77,10000,2,128,Djet-X - Te Extrano&lt;/body&gt;</c>.
    /// The song title is everything after the sixth comma, so titles with commas survive.</summary>
    public static RadioStatus Parse(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return Unknown;
        var text = body;
        var start = text.IndexOf("<body>", StringComparison.OrdinalIgnoreCase);
        if (start >= 0)
        {
            text = text[(start + 6)..];
            var end = text.IndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            if (end >= 0) text = text[..end];
        }
        var parts = text.Trim().Split(',', 7);
        if (parts.Length < 7) return Unknown;
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var listeners)) return Unknown;
        var onAir = parts[1].Trim() == "1";
        var song = WebUtility.HtmlDecode(parts[6]).Trim();
        if (song.Length > 200) song = song[..200].TrimEnd();
        return new RadioStatus(onAir, onAir && song.Length > 0 ? song : null, listeners);
    }
}

public interface IRadioStatusSource
{
    Task<RadioStatus> GetAsync(CancellationToken ct = default);
}

/// <summary>Reads the status page server-side (it sends no CORS headers, so browsers can't).</summary>
public sealed class ShoutcastStatusSource(HttpClient http, RadioOptions options) : IRadioStatusSource
{
    private const int MaxBytes = 4096;

    public async Task<RadioStatus> GetAsync(CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, options.StatusUrl);
            // Shoutcast 1.x sends the audio stream instead of the status page to non-browser clients.
            req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (compatible; KreyolMusicWeb/1.0)");
            using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!res.IsSuccessStatusCode) return RadioStatus.Unknown;
            if (res.Content.Headers.ContentType?.MediaType is { } type && !type.StartsWith("text/", StringComparison.OrdinalIgnoreCase))
                return RadioStatus.Unknown;
            await using var stream = await res.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[MaxBytes];
            var read = 0;
            int n;
            while (read < MaxBytes && (n = await stream.ReadAsync(buffer.AsMemory(read, MaxBytes - read), ct)) > 0) read += n;
            return RadioStatus.Parse(System.Text.Encoding.UTF8.GetString(buffer, 0, read));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return RadioStatus.Unknown;
        }
    }
}

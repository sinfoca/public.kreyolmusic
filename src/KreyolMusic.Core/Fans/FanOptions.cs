namespace KreyolMusic.Core.Fans;

/// <summary>Settings for the fan portal login. Bound from the "Fans" configuration section.
/// SigningKey and CodePepper are secrets: set them as environment variables
/// (Fans__SigningKey, Fans__CodePepper), never in appsettings.json.</summary>
public sealed class FanOptions
{
    public const string Section = "Fans";

    /// <summary>Base64 key of at least 32 bytes used to sign access tokens (HMAC-SHA256).</summary>
    public string SigningKey { get; set; } = "";

    /// <summary>Base64 secret mixed into login-code hashes so a database leak does not reveal codes.</summary>
    public string CodePepper { get; set; } = "";

    public string Issuer { get; set; } = "https://kreyolmusic.com";
    public string Audience { get; set; } = "kreyolmusic-fans";

    public TimeSpan CodeLifetime { get; set; } = TimeSpan.FromMinutes(10);
    public int MaxCodeAttempts { get; set; } = 5;

    /// <summary>Codes one email address may request per <see cref="CodeRequestWindow"/>.</summary>
    public int MaxCodesPerEmail { get; set; } = 3;

    /// <summary>Codes one IP address may request per <see cref="CodeRequestWindow"/>.</summary>
    public int MaxCodesPerIp { get; set; } = 20;
    public TimeSpan CodeRequestWindow { get; set; } = TimeSpan.FromMinutes(15);

    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(15);
    public TimeSpan RefreshTokenLifetime { get; set; } = TimeSpan.FromDays(30);
}

using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;

namespace KreyolMusic.Core.Fans;

public static class FanCrypto
{
    /// <summary>A uniformly random 6-digit code, leading zeros kept.</summary>
    public static string NewCode() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    /// <summary>HMAC-SHA256(pepper, email + ":" + code). The email is part of the input so a code
    /// hash can't be reused for another address.</summary>
    public static byte[] HashCode(byte[] pepper, string email, string code) =>
        HMACSHA256.HashData(pepper, Encoding.UTF8.GetBytes(email + ":" + code));

    public static bool CodeMatches(byte[] pepper, string email, string code, byte[] storedHash) =>
        CryptographicOperations.FixedTimeEquals(HashCode(pepper, email, code), storedHash);

    /// <summary>A 256-bit random refresh token, URL-safe.</summary>
    public static string NewRefreshToken() => Base64Url(RandomNumberGenerator.GetBytes(32));

    /// <summary>Refresh tokens are high-entropy, so a plain SHA-256 is enough to store them.</summary>
    public static byte[] HashRefreshToken(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    /// <summary>Trimmed, lower-cased address, or null if it is not a plausible email.</summary>
    public static string? NormalizeEmail(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var email = input.Trim().ToLowerInvariant();
        if (email.Length > 254 || email.Contains(' ') || email.Count(c => c == '@') != 1) return null;
        try
        {
            var parsed = new MailAddress(email);
            if (parsed.Address != email) return null;
            var domain = email[(email.IndexOf('@') + 1)..];
            return domain.Contains('.') && !domain.StartsWith('.') && !domain.EndsWith('.') ? email : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Keeps only digits, so "123 456" or "123-456" are accepted.</summary>
    public static string? NormalizeCode(string? input)
    {
        if (input is null) return null;
        var digits = new string(input.Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 6 ? digits : null;
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

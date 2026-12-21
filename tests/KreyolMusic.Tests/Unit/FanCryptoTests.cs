using System.Security.Cryptography;
using KreyolMusic.Core.Fans;

namespace KreyolMusic.Tests.Unit;

public class FanCryptoTests
{
    [Theory]
    [InlineData(" Jeff@Example.COM ", "jeff@example.com")]
    [InlineData("a.b+c@sub.example.org", "a.b+c@sub.example.org")]
    [InlineData("not-an-email", null)]
    [InlineData("two@@example.com", null)]
    [InlineData("no-dot@localhost", null)]
    [InlineData("Name <x@example.com>", null)]
    [InlineData("", null)]
    public void Normalizes_or_rejects_emails(string input, string? expected) =>
        Assert.Equal(expected, FanCrypto.NormalizeEmail(input));

    [Theory]
    [InlineData("123456", "123456")]
    [InlineData("123 456", "123456")]
    [InlineData(" 012-345 ", "012345")]
    [InlineData("12345", null)]
    [InlineData("1234567", null)]
    [InlineData(null, null)]
    public void Normalizes_codes(string? input, string? expected) => Assert.Equal(expected, FanCrypto.NormalizeCode(input));

    [Fact]
    public void Codes_are_six_digits()
    {
        for (var i = 0; i < 200; i++) Assert.Matches("^[0-9]{6}$", FanCrypto.NewCode());
    }

    [Fact]
    public void Code_hash_is_bound_to_the_email_and_pepper()
    {
        var pepper = RandomNumberGenerator.GetBytes(32);
        var hash = FanCrypto.HashCode(pepper, "a@example.com", "123456");
        Assert.Equal(32, hash.Length);
        Assert.True(FanCrypto.CodeMatches(pepper, "a@example.com", "123456", hash));
        Assert.False(FanCrypto.CodeMatches(pepper, "b@example.com", "123456", hash));
        Assert.False(FanCrypto.CodeMatches(pepper, "a@example.com", "123457", hash));
        Assert.False(FanCrypto.CodeMatches(RandomNumberGenerator.GetBytes(32), "a@example.com", "123456", hash));
    }

    [Fact]
    public void Refresh_tokens_are_unique_and_url_safe()
    {
        var a = FanCrypto.NewRefreshToken();
        Assert.NotEqual(a, FanCrypto.NewRefreshToken());
        Assert.Matches("^[A-Za-z0-9_-]{43}$", a);
        Assert.Equal(32, FanCrypto.HashRefreshToken(a).Length);
    }
}

using System.Text;
using KreyolMusic.Core.Admin;

namespace KreyolMusic.Tests.Unit;

public sealed class TotpTests
{
    private static readonly string Secret = Totp.ToBase32(Encoding.ASCII.GetBytes("12345678901234567890"));

    // RFC 6238, appendix B (SHA-1), last six digits.
    [Theory]
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(1111111111, "050471")]
    [InlineData(1234567890, "005924")]
    [InlineData(2000000000, "279037")]
    [InlineData(20000000000, "353130")]
    public void Codes_match_the_standard(long seconds, string code)
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(seconds);
        Assert.Equal(code, Totp.Code(Secret, Totp.StepAt(now)));
        Assert.Equal(Totp.StepAt(now), Totp.Match(Secret, code, now));
        Assert.Equal(Totp.StepAt(now), Totp.Match(Secret, code, now.AddSeconds(30)));
        Assert.Null(Totp.Match(Secret, code, now.AddSeconds(90)));
    }

    [Fact]
    public void Secrets_are_base32() => Assert.Matches("^[A-Z2-7]{32}$", Totp.NewSecret());

    [Theory]
    [InlineData("short", "short", false)]
    [InlineData("a good long password", "another long password", false)]
    [InlineData("aaaaaaaaaaaaaaaa", "aaaaaaaaaaaaaaaa", false)]
    [InlineData("steeve-is-the-best", "steeve-is-the-best", false)]
    [InlineData("a good long password", "a good long password", true)]
    public void New_passwords_are_checked(string password, string again, bool fine) =>
        Assert.Equal(fine, AdminSecurityService.PasswordProblem(password, again, "steeve@example.com") is null);
}

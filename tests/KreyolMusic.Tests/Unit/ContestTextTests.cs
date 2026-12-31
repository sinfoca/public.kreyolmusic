using KreyolMusic.Core.Fans;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Tests.Unit;

public sealed class ContestTextTests
{
    private static Contest Contest(params ContestPrize[] prizes) => new(1, new string('A', 90), new string('B', 90), null, null, "Kreyol Music, Montréal",
        new DateTimeOffset(2027, 1, 4, 14, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 2, 1, 4, 59, 0, TimeSpan.Zero), ["CA", "US"], "draft", null, null,
        null, null, default, null, 0, prizes);

    [Fact]
    public void Times_are_shown_and_read_in_Montreal()
    {
        var closes = Contest().ClosesAt;
        Assert.Equal("31 January 2027, 11:59 PM (Montréal time)", ContestText.Moment(closes, "en"));
        Assert.Equal("31 janvier 2027 à 23\u00a0h\u00a059 (heure de Montréal)", ContestText.Moment(closes, "fr"));
        Assert.StartsWith("31 janvye 2027", ContestText.Moment(closes, "ht"));
        Assert.Equal(closes, ContestText.FromLocal(new DateTime(2027, 1, 31, 23, 59, 0)));
        // The hour that is skipped in March.
        Assert.Equal(new DateTimeOffset(2027, 3, 14, 7, 30, 0, TimeSpan.Zero), ContestText.FromLocal(new DateTime(2027, 3, 14, 2, 30, 0)).ToUniversalTime());
    }

    [Theory, InlineData("en"), InlineData("fr")]
    public void The_text_for_X_fits_with_the_longest_title(string lang) =>
        Assert.True(ContestText.ShortPost(Contest(new ContestPrize("other", "A", "A", 100, 99999.99m, false)), lang).Length + 1 + 23 <= 280);

    [Theory, InlineData("en"), InlineData("fr")]
    public void Rules_name_partners_only_when_there_are_some(string lang)
    {
        var alone = ContestText.Rules(Contest(new ContestPrize("product", "Shirt", "T-shirt", 2, 30, true)), lang);
        Assert.DoesNotContain(lang == "fr" ? "Offert par" : "Offered by", alone);
        Assert.Contains(lang == "fr" ? "60\u00a0$\u00a0US" : "US$60", alone);
        var shared = ContestText.Rules(Contest(new ContestPrize("product", "Shirt", "T-shirt", 1, 30, true, "Boutik Lakay"),
            new ContestPrize("product", "Cake", "Gâteau", 1, 30, false, "Patisri", PartnerShips: true)), lang);
        Assert.Contains("Boutik Lakay, Patisri", shared);
        // Only the partner that ships gets the address.
        Assert.Contains(lang == "fr" ? "\nPatisri envoie son prix" : "\nPatisri sends its prize", shared);
        Assert.DoesNotContain("\n\n", shared);
    }

    [Theory, InlineData("en", "Extra rules"), InlineData("fr", "Règles supplémentaires")]
    public void Extra_rules_come_before_the_last_part_and_only_when_written(string lang, string heading)
    {
        var contest = Contest(new ContestPrize("other", "Call", "Appel", 1, 30, false));
        Assert.DoesNotContain(heading, ContestText.Rules(contest, lang));
        var rules = ContestText.Rules(contest with { ExtraRulesEn = "# One each\r\n\r\n• Be kind", ExtraRulesFr = "# One each\r\n\r\n• Be kind" }, lang);
        Assert.Contains($"\n# {heading}\nOne each\n- Be kind\n# {(lang == "fr" ? "Autres" : "Other")} conditions", rules);
    }
}

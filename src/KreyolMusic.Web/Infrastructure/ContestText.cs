using System.Globalization;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Market;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Contest dates (always Montréal time), prize values, the rules written from what the owner filled in, and the
/// texts to post on social media.</summary>
public static class ContestText
{
    /// <summary>How long a winner has to answer.</summary>
    public const int ClaimDays = 10;
    /// <summary>New York and Florida want contests above this total registered first.</summary>
    public const decimal RegistrationLimit = 5000;

    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    public static DateTime Local(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, Zone).DateTime;
    public static DateTimeOffset FromLocal(DateTime local)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        // The hour skipped in March doesn't exist: use the next one.
        if (Zone.IsInvalidTime(local)) local = local.AddHours(1);
        return new DateTimeOffset(local, Zone.GetUtcOffset(local));
    }

    public static string Day(DateTimeOffset at, string lang)
    {
        var d = Local(at);
        if (lang == "ht") return $"{EventDates.MonthAndDay(d.Month, d.Day, lang)} {d.Year}";
        return d.ToString(lang is "zh" or "ja" ? "yyyy年M月d日" : lang is "es" or "pt" ? "d 'de' MMMM 'de' yyyy" : "d MMMM yyyy", CultureInfo.GetCultureInfo(lang));
    }

    /// <summary>"31 January 2027, 11:59 PM (Montréal time)".</summary>
    public static string Moment(DateTimeOffset at, string lang)
    {
        var time = Local(at).ToString(lang switch { "en" => "h:mm tt", "fr" => "H'\u00a0h\u00a0'mm", _ => "HH:mm" }, CultureInfo.InvariantCulture);
        return UiText.Format(lang, "contests.moment", Day(at, lang), time);
    }

    public static string Money(decimal usd, string lang)
    {
        var n = usd.ToString(usd == decimal.Truncate(usd) ? "#,0" : "#,0.00", CultureInfo.InvariantCulture);
        return lang is "fr" or "ht" ? n.Replace(',', '\u00a0').Replace('.', ',') + "\u00a0$\u00a0US" : "US$" + n;
    }

    public static string CountryList(Contest c, string lang)
    {
        var names = c.Countries.Select(x => x == "US" && lang == "en" ? "the United States" : Countries.Name(x, lang)).ToList();
        if (names.Count == 1) return names[0];
        var or = lang switch { "fr" or "pt" => " ou ", "ht" => " oswa ", "es" => " o ", "zh" => "或", "ja" => "、", _ => " or " };
        return string.Join(lang is "zh" or "ja" ? "、" : ", ", names[..^1]) + or + names[^1];
    }

    // ---- Rules --------------------------------------------------------------------------------------

    /// <summary>The rules in English or French. "# " starts a heading and "- " a list item.</summary>
    public static string Rules(Contest c, string lang) => ContestLang.For(lang) == "fr" ? RulesFr(c) : RulesEn(c);

    private static string RulesEn(Contest c)
    {
        string Prize(ContestPrize p) => $"- {p.Quantity} × {p.NameEn}, worth about {Money(p.ValueUsd, "en")}{(p.Quantity > 1 ? " each" : "")}."
            + (p.PartnerName is null ? "" : $" Offered by {p.PartnerName}{(p.PartnerShips ? ", who sends it to the winner" : "")}.");
        var ships = c.Prizes.Where(p => p is { PartnerShips: true, PartnerName: not null }).Select(p => p.PartnerName!).Distinct().ToList();
        return $"""
            # Who runs this contest
            {c.Sponsor}
            {(c.Partners.Count == 0 ? "" : "Prizes offered by: " + string.Join(", ", c.Partners.Select(p => p.PartnerName)) + ".")}
            # No purchase necessary
            Entering is free. Buying something, following us or sharing the contest is not required and never improves your chances.
            # Who can enter
            You can enter if you live in {CountryList(c, "en")}, have reached the age of majority where you live, and have a Kreyol Music account.
            The owners, employees and moderators of Kreyol Music{(c.Partners.Count == 0 ? "" : " and of the businesses that offer a prize")}, and the people they live with, can't win.
            # How to enter
            Sign in on this site, open the contest page and press "Enter for free". Entries are accepted from {Moment(c.OpensAt, "en")} to {Moment(c.ClosesAt, "en")}.
            One entry per person. Entries made with several accounts or by automatic means are not valid.
            # Prizes
            {string.Join("\n", c.Prizes.Select(Prize))}
            Total value: about {Money(c.TotalValue, "en")}. Prizes can't be exchanged for money or given to someone else. If a prize is no longer available, it is replaced by one of the same or higher value.
            Shipping is free. Any customs charges or taxes in the winner's country are paid by the winner.
            # The draw
            The site draws the winners at random among all valid entries within 24 hours after the contest closes. A person can win one prize in this contest. The chances of winning depend on the number of valid entries.
            # How a winner receives the prize
            We write to each winner at the email address of their account. Within {ClaimDays} days of that email, the winner must sign in and correctly answer a math question, alone and without any help. For a prize that is shipped, the winner must also give a name and address.
            If the winner doesn't answer in time, gives a wrong answer or can't enter under these rules, they lose the prize and another entry is drawn.
            # Personal information
            We keep your entry and your country to run the contest. A winner's address is used only to send the prize, and is deleted from the site once it is sent.
            {(ships.Count == 0 ? "" : $"{string.Join(", ", ships)} {(ships.Count == 1 ? "sends its" : "send their")} prize directly, so we give {(ships.Count == 1 ? "it" : "them")} the winner's name, address and size for that purpose only.")}
            A winner's name and city are shown on the site only if the winner agrees.
            # Social media
            This contest is not sponsored, endorsed, run by or associated with Facebook, Instagram, X or YouTube. By entering, you release them from any responsibility for this contest.
            {Extra("Extra rules", c.ExtraRulesEn)}
            # Other conditions
            By entering, you accept these rules. We may cancel, suspend or change the contest if fraud or a technical problem prevents it from running fairly, as far as the law allows. We are not responsible for entries or emails lost because of a technical problem outside our control.
            This contest follows the laws that apply in Quebec and Canada, and is void where the law forbids it. Nothing in these rules takes away rights that the law where you live gives you.
            """.Tidy();
    }

    private static string RulesFr(Contest c)
    {
        string Prize(ContestPrize p) => $"- {p.Quantity} × {p.NameFr}, d’une valeur d’environ {Money(p.ValueUsd, "fr")}{(p.Quantity > 1 ? " chacun" : "")}."
            + (p.PartnerName is null ? "" : $" Offert par {p.PartnerName}{(p.PartnerShips ? ", qui l’envoie à la personne gagnante" : "")}.");
        var ships = c.Prizes.Where(p => p is { PartnerShips: true, PartnerName: not null }).Select(p => p.PartnerName!).Distinct().ToList();
        return $"""
            # Qui organise ce concours
            {c.Sponsor}
            {(c.Partners.Count == 0 ? "" : "Avec des prix offerts par : " + string.Join(", ", c.Partners.Select(p => p.PartnerName)) + ".")}
            # Aucun achat requis
            La participation est gratuite. Acheter quelque chose, nous suivre ou partager le concours n’est pas nécessaire et n’augmente jamais vos chances.
            # Qui peut participer
            Vous pouvez participer si vous habitez dans l’un de ces pays : {CountryList(c, "fr")}, si vous avez atteint l’âge de la majorité là où vous habitez et si vous avez un compte Kreyol Music.
            Les propriétaires, employés et modérateurs de Kreyol Music{(c.Partners.Count == 0 ? "" : " et des entreprises qui offrent un prix")}, ainsi que les personnes qui habitent avec eux, ne peuvent pas gagner.
            # Comment participer
            Connectez-vous à ce site, ouvrez la page du concours et appuyez sur « Participer gratuitement ». Les participations sont acceptées du {Moment(c.OpensAt, "fr")} au {Moment(c.ClosesAt, "fr")}.
            Une seule participation par personne. Les participations faites avec plusieurs comptes ou par un moyen automatique ne sont pas valides.
            # Prix
            {string.Join("\n", c.Prizes.Select(Prize))}
            Valeur totale : environ {Money(c.TotalValue, "fr")}. Un prix ne peut être ni échangé contre de l’argent ni donné à quelqu’un d’autre. Si un prix n’est plus disponible, il est remplacé par un prix de valeur égale ou supérieure.
            La livraison est gratuite. Les droits de douane et les taxes du pays de la personne gagnante sont à sa charge.
            # Le tirage
            Le site tire les gagnants au hasard parmi toutes les participations valides, dans les 24 heures qui suivent la fin du concours. Une personne peut gagner un seul prix dans ce concours. Les chances de gagner dépendent du nombre de participations valides.
            # Comment recevoir le prix
            Nous écrivons à chaque personne gagnante à l’adresse courriel de son compte. Dans les {ClaimDays} jours suivant ce courriel, elle doit se connecter et répondre correctement à une question de mathématiques, seule et sans aide. Pour un prix livré, elle doit aussi donner un nom et une adresse.
            Si la personne gagnante ne répond pas à temps, donne une mauvaise réponse ou ne peut pas participer selon ce règlement, elle perd le prix et une autre participation est tirée.
            # Renseignements personnels
            Nous conservons votre participation et votre pays pour organiser le concours. L’adresse d’une personne gagnante sert seulement à envoyer le prix; elle est effacée du site après l’envoi.
            {(ships.Count == 0 ? "" : $"{string.Join(", ", ships)} {(ships.Count == 1 ? "envoie son prix directement : nous lui donnons" : "envoient leur prix directement : nous leur donnons")} le nom, l’adresse et la taille de la personne gagnante, seulement pour cet envoi.")}
            Le nom et la ville d’une personne gagnante sont affichés sur le site seulement si elle accepte.
            # Réseaux sociaux
            Ce concours n’est ni commandité, ni approuvé, ni administré par Facebook, Instagram, X ou YouTube, et n’est pas associé à eux. En participant, vous les dégagez de toute responsabilité liée à ce concours.
            {Extra("Règles supplémentaires", c.ExtraRulesFr)}
            # Autres conditions
            En participant, vous acceptez ce règlement. Nous pouvons annuler, suspendre ou modifier le concours si une fraude ou un problème technique l’empêche de se dérouler équitablement, dans les limites de la loi. Nous ne sommes pas responsables des participations ou des courriels perdus à cause d’un problème technique hors de notre contrôle.
            Ce concours suit les lois applicables au Québec et au Canada, et il est nul là où la loi l’interdit. Rien dans ce règlement ne vous enlève les droits que vous donne la loi là où vous habitez.
            """.Tidy();
    }

    /// <summary>The owner's own rules under one heading. They can have list items, but no headings of their own.</summary>
    private static string Extra(string heading, string? rules) => string.IsNullOrWhiteSpace(rules) ? "" : $"# {heading}\n"
        + string.Join("\n", rules.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim().TrimStart('#', ' '))
            .Select(l => l.StartsWith('•') || l.StartsWith("* ") ? "- " + l[1..].Trim() : l));

    private static string Tidy(this string text) =>
        string.Join("\n", text.ReplaceLineEndings("\n").Split('\n').Where(l => l.Trim().Length > 0));

    // ---- Social media ------------------------------------------------------------------------------

    /// <summary>The short rules a post must carry: number and value of the prizes, who can enter, the closing date, no
    /// purchase, the math question, and what the chances depend on.</summary>
    public static string Post(Contest c, string lang, string url)
    {
        var fr = ContestLang.For(lang) == "fr";
        lang = fr ? "fr" : "en";
        var prizes = c.Prizes.Select(p => $"🎁 {p.Quantity} × {p.Name(lang)} ({Money(p.ValueUsd, lang)}{(p.Quantity > 1 ? fr ? " chacun" : " each" : "")})"
            + (p.PartnerName is null ? "" : (fr ? ", offert par " : ", offered by ") + p.PartnerName));
        return string.Join("\n", new[]
        {
            c.Title(lang), "", string.Join("\n", prizes), "",
            fr ? $"Participez gratuitement avant le {Moment(c.ClosesAt, lang)} :" : $"Enter for free before {Moment(c.ClosesAt, lang)}:",
            url, "",
            fr ? $"Aucun achat requis. Réservé aux adultes qui habitent dans ces pays : {CountryList(c, lang)}. Les chances de gagner dépendent du nombre de participations. Question de mathématiques à résoudre pour recevoir le prix. Règlement complet sur la page du concours. Ce concours n’est pas associé à Facebook, Instagram, X ou YouTube."
               : $"No purchase necessary. Open to adults who live in {CountryList(c, lang)}. Chances of winning depend on the number of entries. Winners must answer a math question. Full rules on the contest page. This contest is not associated with Facebook, Instagram, X or YouTube.",
            "", "#KreyolMusic",
        });
    }

    /// <summary>The same within X's 280 characters, where a link counts for 23. The prizes stay on the picture.</summary>
    public static string ShortPost(Contest c, string lang)
    {
        var fr = ContestLang.For(lang) == "fr";
        lang = fr ? "fr" : "en";
        var end = fr ? $"{c.PrizeCount} prix, valeur totale {Money(c.TotalValue, lang)}. Jusqu’au {Day(c.ClosesAt, lang)}. Aucun achat requis, adultes, question de maths, chances selon les participations. Règlement :"
                     : $"{c.PrizeCount} {(c.PrizeCount == 1 ? "prize" : "prizes")}, total value {Money(c.TotalValue, lang)}. Until {Day(c.ClosesAt, lang)}. No purchase, adults, math question, odds depend on entries. Rules:";
        return $"{c.Title(lang)}\n{end}";
    }
}

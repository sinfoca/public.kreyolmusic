using System.Net;
using System.Text.Json;
using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Routing;
using Npgsql;
using NpgsqlTypes;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Fans;

/// <summary>Contest texts are written in English and French; fans reading in Kreyòl get the French ones, others the English.</summary>
public static class ContestLang
{
    public static string For(string lang) => lang is "fr" or "ht" ? "fr" : "en";
}

/// <summary>A prize. A product is shipped, so its winner gives an address. PartnerShips: the business that offers it sends
/// it, so it gets that address too.</summary>
public sealed record ContestPrize(string Kind, string NameEn, string NameFr, int Quantity, decimal ValueUsd, bool NeedsSize,
    string? PartnerName = null, string? PartnerUrl = null, Guid? PartnerLogo = null, bool PartnerShips = false)
{
    public const string Product = "product";
    public const string Other = "other";
    public static readonly string[] Sizes = ["S", "M", "L", "XL", "2XL"];

    public string Name(string lang) => ContestLang.For(lang) == "fr" ? NameFr : NameEn;
}

public enum ContestPhase { Draft, Upcoming, Open, Closed, Cancelled }

public sealed record Contest(long ContestId, string TitleEn, string TitleFr, string? IntroEn, string? IntroFr, string Sponsor,
    DateTimeOffset OpensAt, DateTimeOffset ClosesAt, IReadOnlyList<string> Countries, string Status, string? RulesEn, string? RulesFr,
    DateTimeOffset? DrawnAt, int? EntriesDrawn, DateTimeOffset UpdatedAt, Guid? ImageId, long Entries, IReadOnlyList<ContestPrize> Prizes,
    string? ExtraRulesEn = null, string? ExtraRulesFr = null)
{
    public string Title(string lang) => ContestLang.For(lang) == "fr" ? TitleFr : TitleEn;
    public string? Intro(string lang) => ContestLang.For(lang) == "fr" ? IntroFr : IntroEn;
    public string? Rules(string lang) => ContestLang.For(lang) == "fr" ? RulesFr : RulesEn;
    public string Slug(string lang) => Routing.Slug.From(Title(lang), "contest");
    public int PrizeCount => Prizes.Sum(p => p.Quantity);
    public decimal TotalValue => Prizes.Sum(p => p.Quantity * p.ValueUsd);

    /// <summary>The businesses that offer a prize, once each.</summary>
    public IReadOnlyList<ContestPrize> Partners => Prizes.Where(p => p.PartnerName is not null)
        .DistinctBy(p => p.PartnerName, StringComparer.OrdinalIgnoreCase).ToList();

    public ContestPhase Phase(DateTimeOffset now) => Status switch
    {
        "draft" => ContestPhase.Draft,
        "cancelled" => ContestPhase.Cancelled,
        _ when now >= ClosesAt => ContestPhase.Closed,
        _ when now < OpensAt => ContestPhase.Upcoming,
        _ => ContestPhase.Open,
    };
}

/// <summary>A fan's own entry. WinnerId: their prize, once they were told about it.</summary>
public sealed record ContestEntry(DateTimeOffset EnteredAt, Guid? WinnerId);

/// <summary>A winner who claimed and agreed to be named.</summary>
public sealed record ContestWinnerName(string DisplayName, string? City, string CountryCode, string PrizeEn, string PrizeFr);

/// <summary>A prize a fan won. Status: notified (waits for the answer), claimed, sent or lost.</summary>
public sealed record WonPrize(Guid WinnerId, long ContestId, string TitleEn, string TitleFr, string Kind, string PrizeEn, string PrizeFr,
    bool NeedsSize, string? PartnerName, bool PartnerShips, string Status, string Question, DateTimeOffset? ClaimBy)
{
    public string Title(string lang) => ContestLang.For(lang) == "fr" ? TitleFr : TitleEn;
    public string Prize(string lang) => ContestLang.For(lang) == "fr" ? PrizeFr : PrizeEn;
}

public sealed record PrizeClaim(int? Answer, string? FullName, string? Address, string? Size, bool ShowName);

public sealed record ContestWinner(Guid WinnerId, string Prize, string Status, string? DisplayName, string? Email, string? CountryCode,
    DateTimeOffset? MemberSince, DateTimeOffset? ClaimBy, string? FullName, string? Address, string? Size, string? PartnerName,
    bool PartnerShips, bool HasReplacement)
{
    public bool CanReplace(DateTimeOffset now) => Status is "drawn" or "lost" || Status == "notified" && now >= ClaimBy
        || Email is null && (Status is "notified" or "claimed");
}

public sealed record DrawnContest(long ContestId, string Title, int Entries, int Winners);
public sealed record WinnerToTell(Guid WinnerId, string Email, string Lang);

public sealed class ContestForm
{
    /// <summary>Where fans can enter for now: the rules are written for these countries' laws.</summary>
    public static readonly string[] AllowedCountries = ["CA", "US"];

    public string? TitleEn { get; init; }
    public string? TitleFr { get; init; }
    public string? IntroEn { get; init; }
    public string? IntroFr { get; init; }
    /// <summary>The owner's own rules, added to those the site writes.</summary>
    public string? ExtraRulesEn { get; init; }
    public string? ExtraRulesFr { get; init; }
    public string? Sponsor { get; init; }
    public DateTimeOffset? OpensAt { get; init; }
    public DateTimeOffset? ClosesAt { get; init; }
    public IReadOnlyList<string> Countries { get; init; } = [];
    public IReadOnlyList<ContestPrize> Prizes { get; init; } = [];
    public Guid? ImageId { get; init; }

    /// <summary>What to fix before it can be saved, or null.</summary>
    public string? Problem()
    {
        static bool Between(string? s, int min, int max) => s?.Trim().Length is { } n && n >= min && n <= max;
        if (!Between(TitleEn, 3, 90) || !Between(TitleFr, 3, 90)) return "Give the contest a title in English and in French, 3 to 90 letters.";
        if (IntroEn?.Length > 1000 || IntroFr?.Length > 1000) return "The description can have 1,000 letters at most.";
        if (ExtraRulesEn?.Length > 3000 || ExtraRulesFr?.Length > 3000) return "The extra rules can have 3,000 letters at most.";
        if (string.IsNullOrWhiteSpace(ExtraRulesEn) != string.IsNullOrWhiteSpace(ExtraRulesFr))
            return "Write the extra rules in English and in French, or leave both empty.";
        if (!Between(Sponsor, 5, 300)) return "Write who runs the contest, with a mailing address. The rules must say it.";
        if (OpensAt is not { } opens || ClosesAt is not { } closes) return "Choose when the contest opens and closes.";
        if (closes <= opens) return "The contest must close after it opens.";
        if (Countries.Count == 0 || Countries.Except(AllowedCountries).Any()) return "Choose at least one country.";
        if (Prizes.Count == 0) return "Add at least one prize.";
        foreach (var p in Prizes)
        {
            if (!Between(p.NameEn, 2, 80) || !Between(p.NameFr, 2, 80)) return "Give every prize a name in English and in French.";
            if (p.Quantity is < 1 or > 100) return $"“{p.NameEn}”: choose how many, from 1 to 100.";
            if (p.ValueUsd is <= 0 or > 1_000_000) return $"“{p.NameEn}”: write its value in US dollars. The rules must say it.";
            if (p.PartnerName is null && (p.PartnerUrl is not null || p.PartnerLogo is not null || p.PartnerShips))
                return $"“{p.NameEn}”: write the partner's name, or clear its link, logo and shipping box.";
            if (p.PartnerName is not null && !Between(p.PartnerName, 2, 100)) return $"“{p.NameEn}”: the partner's name needs 2 to 100 letters.";
            if (p.PartnerUrl is { } u && (u.Length > 500 || !Uri.TryCreate(u, UriKind.Absolute, out var uri) || uri.Scheme != "https"))
                return $"“{p.NameEn}”: the partner's link must start with https://";
        }
        return null;
    }
}

public interface IContestStore
{
    Task<IReadOnlyList<Contest>> ListAsync(DateTimeOffset now, CancellationToken ct = default);
    Task<Contest?> GetAsync(long contestId, CancellationToken ct = default);
    Task<(byte[] Bytes, string Type)?> ImageAsync(Guid imageId, CancellationToken ct = default);
    Task<ContestEntry?> MineAsync(Guid memberId, long contestId, CancellationToken ct = default);
    /// <summary>ok, already, closed, country, team or profile.</summary>
    Task<string> EnterAsync(Guid memberId, long contestId, string? countryCode, string lang, DateTimeOffset now, CancellationToken ct = default);
    Task<IReadOnlyList<ContestWinnerName>> WinnerNamesAsync(long contestId, CancellationToken ct = default);
    Task<IReadOnlyList<WonPrize>> PrizesAsync(Guid memberId, Guid? winnerId, CancellationToken ct = default);
    /// <summary>ok, wrong, late, invalid or not_found.</summary>
    Task<string> ClaimAsync(Guid memberId, Guid winnerId, PrizeClaim claim, DateTimeOffset now, CancellationToken ct = default);
    Task<string> ExportAsync(Guid memberId, CancellationToken ct = default);
    /// <summary>Draws the winners of every contest that closed, once each.</summary>
    Task<IReadOnlyList<DrawnContest>> DrawDueAsync(DateTimeOffset now, CancellationToken ct = default);

    Task<IReadOnlyList<Contest>> AdminListAsync(Guid actorId, CancellationToken ct = default);
    Task<Contest?> AdminGetAsync(Guid actorId, long contestId, CancellationToken ct = default);
    Task<Guid?> AddImageAsync(Guid actorId, byte[] image, string type, DateTimeOffset now, CancellationToken ct = default);
    Task<(long? Id, string Outcome)> SaveAsync(Guid actorId, long? contestId, ContestForm form, DateTimeOffset now, CancellationToken ct = default);
    Task<string> PublishAsync(Guid actorId, long contestId, DateTimeOffset version, string rulesEn, string rulesFr, DateTimeOffset now, CancellationToken ct = default);
    Task<string> SetStatusAsync(Guid actorId, long contestId, string status, DateTimeOffset now, CancellationToken ct = default);
    Task<IReadOnlyList<ContestWinner>> WinnersAsync(Guid actorId, long contestId, CancellationToken ct = default);
    /// <summary>Marks the next drawn winner as told and returns who to write to. Null when everyone was. skip: those whose email just failed.</summary>
    Task<WinnerToTell?> ClaimNotifyAsync(Guid actorId, long contestId, DateTimeOffset claimBy, IReadOnlyCollection<Guid> skip, DateTimeOffset now, CancellationToken ct = default);
    Task ReleaseNotifyAsync(Guid actorId, Guid winnerId, CancellationToken ct = default);
    Task<string> ReplaceAsync(Guid actorId, Guid winnerId, DateTimeOffset now, CancellationToken ct = default);
    Task<string> MarkSentAsync(Guid actorId, Guid winnerId, DateTimeOffset now, CancellationToken ct = default);
}

/// <summary>What owners do with contests, each noted in the activity log.</summary>
public sealed class ContestService(IContestStore store, IAdminStore admins, TimeProvider time)
{
    public async Task<(long? Id, string Outcome, string? Problem)> SaveAsync(AdminUser owner, long? id, ContestForm form, IPAddress? ip, CancellationToken ct)
    {
        if (form.Problem() is { } problem) return (id, "invalid", problem);
        var (savedId, outcome) = await store.SaveAsync(owner.UserId, id, form, time.GetUtcNow(), ct);
        if (outcome == "ok") await LogAsync(owner, id is null ? "contest.create" : "contest.edit", $"{form.TitleEn!.Trim()} (contest:{savedId})", ip, ct);
        return (savedId, outcome, outcome switch
        {
            "ok" => null,
            "locked" => "Not saved: the contest is published, so it can't change any more.",
            _ => "Not saved.",
        });
    }

    public async Task<string> PublishAsync(AdminUser owner, Contest contest, DateTimeOffset version, string rulesEn, string rulesFr, IPAddress? ip, CancellationToken ct)
    {
        var outcome = await store.PublishAsync(owner.UserId, contest.ContestId, version, rulesEn, rulesFr, time.GetUtcNow(), ct);
        if (outcome == "ok") await LogAsync(owner, "contest.publish", Name(contest), ip, ct);
        return outcome;
    }

    public async Task<string> SetStatusAsync(AdminUser owner, Contest contest, string status, IPAddress? ip, CancellationToken ct)
    {
        var outcome = await store.SetStatusAsync(owner.UserId, contest.ContestId, status, time.GetUtcNow(), ct);
        if (outcome == "ok") await LogAsync(owner, "contest." + status, Name(contest), ip, ct);
        return outcome;
    }

    public async Task<string> ReplaceAsync(AdminUser owner, Contest contest, Guid winnerId, IPAddress? ip, CancellationToken ct)
    {
        var outcome = await store.ReplaceAsync(owner.UserId, winnerId, time.GetUtcNow(), ct);
        if (outcome == "ok") await LogAsync(owner, "contest.replace", $"{Name(contest)}, winner:{winnerId}", ip, ct);
        return outcome;
    }

    public async Task<string> MarkSentAsync(AdminUser owner, Contest contest, Guid winnerId, IPAddress? ip, CancellationToken ct)
    {
        var outcome = await store.MarkSentAsync(owner.UserId, winnerId, time.GetUtcNow(), ct);
        if (outcome == "ok") await LogAsync(owner, "contest.sent", $"{Name(contest)}, winner:{winnerId}", ip, ct);
        return outcome;
    }

    private static string Name(Contest c) => $"{c.TitleEn} (contest:{c.ContestId})";
    private Task LogAsync(AdminUser owner, string action, string detail, IPAddress? ip, CancellationToken ct) =>
        admins.LogAsync(owner.UserId, owner.Email, action, detail, ip, time.GetUtcNow(), ct);
}

/// <summary>IContestStore over fans.fn_public_contest_* and fn_public_admin_contest_* (database/fans/033_contests.sql,
/// 040_contest_extra_rules.sql).</summary>
public sealed class NpgsqlContestStore(NpgsqlDataSource db) : IContestStore
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public Task<IReadOnlyList<Contest>> ListAsync(DateTimeOffset now, CancellationToken ct = default) =>
        ReadAsync(Call(db, "fans.fn_public_contest_list", P("p_now", now)), ToContest, ct);

    public async Task<Contest?> GetAsync(long contestId, CancellationToken ct = default) =>
        (await ReadAsync(Call(db, "fans.fn_public_contest_item", P("p_contest_id", contestId)), ToContest, ct)).FirstOrDefault();

    public async Task<(byte[] Bytes, string Type)?> ImageAsync(Guid imageId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_contest_image", P("p_image_id", imageId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? (r.GetFieldValue<byte[]>(0), r.GetString(1)) : null;
    }

    public async Task<ContestEntry?> MineAsync(Guid memberId, long contestId, CancellationToken ct = default) =>
        (await ReadAsync(Call(db, "fans.fn_public_contest_mine", P("p_member_id", memberId), P("p_contest_id", contestId)),
            r => new ContestEntry(Time(r, 0)!.Value, r.IsDBNull(1) ? null : r.GetGuid(1)), ct)).FirstOrDefault();

    public Task<string> EnterAsync(Guid memberId, long contestId, string? countryCode, string lang, DateTimeOffset now, CancellationToken ct = default) =>
        TextAsync(Call(db, "fans.fn_public_contest_enter", P("p_member_id", memberId), P("p_contest_id", contestId),
            P("p_country_code", NpgsqlDbType.Text, countryCode), P("p_lang", lang), P("p_now", now)), ct);

    public Task<IReadOnlyList<ContestWinnerName>> WinnerNamesAsync(long contestId, CancellationToken ct = default) =>
        ReadAsync(Call(db, "fans.fn_public_contest_winner_names", P("p_contest_id", contestId)),
            r => new ContestWinnerName(r.GetString(0), Text(r, 1), r.GetString(2), r.GetString(3), r.GetString(4)), ct);

    public Task<IReadOnlyList<WonPrize>> PrizesAsync(Guid memberId, Guid? winnerId, CancellationToken ct = default) =>
        ReadAsync(Call(db, "fans.fn_public_contest_prize_list", P("p_member_id", memberId), P("p_winner_id", NpgsqlDbType.Uuid, winnerId)),
            r => new WonPrize(r.GetGuid(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6),
                r.GetBoolean(7), Text(r, 8), r.GetBoolean(9), r.GetString(10), r.GetString(11), Time(r, 12)), ct);

    public Task<string> ClaimAsync(Guid memberId, Guid winnerId, PrizeClaim c, DateTimeOffset now, CancellationToken ct = default) =>
        TextAsync(Call(db, "fans.fn_public_contest_prize_claim", P("p_member_id", memberId), P("p_winner_id", winnerId),
            P("p_answer", NpgsqlDbType.Integer, c.Answer), P("p_full_name", NpgsqlDbType.Text, c.FullName),
            P("p_address", NpgsqlDbType.Text, c.Address), P("p_size", NpgsqlDbType.Text, c.Size), P("p_show_name", c.ShowName), P("p_now", now)), ct);

    public Task<string> ExportAsync(Guid memberId, CancellationToken ct = default) =>
        TextAsync(Call(db, "fans.fn_public_contest_export", P("p_member_id", memberId)), ct);

    public Task<IReadOnlyList<DrawnContest>> DrawDueAsync(DateTimeOffset now, CancellationToken ct = default) =>
        ReadAsync(Call(db, "fans.fn_public_contest_draw_due", P("p_now", now)),
            r => new DrawnContest(r.GetInt64(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3)), ct);

    public Task<IReadOnlyList<Contest>> AdminListAsync(Guid actorId, CancellationToken ct = default) =>
        ReadAsync(Call(db, "fans.fn_public_admin_contest_list", P("p_actor_id", actorId)), ToContest, ct);

    public async Task<Contest?> AdminGetAsync(Guid actorId, long contestId, CancellationToken ct = default) =>
        (await ReadAsync(Call(db, "fans.fn_public_admin_contest_item", P("p_actor_id", actorId), P("p_contest_id", contestId)), ToContest, ct)).FirstOrDefault();

    public async Task<Guid?> AddImageAsync(Guid actorId, byte[] image, string type, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_contest_image_add", P("p_actor_id", actorId), P("p_image", image),
            P("p_image_type", type), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) as Guid?;
    }

    public async Task<(long? Id, string Outcome)> SaveAsync(Guid actorId, long? contestId, ContestForm f, DateTimeOffset now, CancellationToken ct = default) =>
        (await ReadAsync(Call(db, "fans.fn_public_admin_contest_save", P("p_actor_id", actorId), P("p_contest_id", NpgsqlDbType.Bigint, contestId),
            P("p_title_en", f.TitleEn), P("p_title_fr", f.TitleFr), P("p_intro_en", NpgsqlDbType.Text, f.IntroEn), P("p_intro_fr", NpgsqlDbType.Text, f.IntroFr),
            P("p_sponsor", f.Sponsor), P("p_opens_at", f.OpensAt!.Value.ToUniversalTime()), P("p_closes_at", f.ClosesAt!.Value.ToUniversalTime()),
            P("p_countries", f.Countries.ToArray()), P("p_prizes", JsonSerializer.Serialize(f.Prizes, Json)),
            P("p_image_id", NpgsqlDbType.Uuid, f.ImageId), P("p_now", now),
            P("p_extra_rules_en", NpgsqlDbType.Text, f.ExtraRulesEn), P("p_extra_rules_fr", NpgsqlDbType.Text, f.ExtraRulesFr)),
            r => (r.IsDBNull(0) ? (long?)null : r.GetInt64(0), r.GetString(1)), ct))[0];

    public Task<string> PublishAsync(Guid actorId, long contestId, DateTimeOffset version, string rulesEn, string rulesFr, DateTimeOffset now, CancellationToken ct = default) =>
        TextAsync(Call(db, "fans.fn_public_admin_contest_publish", P("p_actor_id", actorId), P("p_contest_id", contestId),
            P("p_version", version.ToUniversalTime()), P("p_rules_en", rulesEn), P("p_rules_fr", rulesFr), P("p_now", now)), ct);

    public Task<string> SetStatusAsync(Guid actorId, long contestId, string status, DateTimeOffset now, CancellationToken ct = default) =>
        TextAsync(Call(db, "fans.fn_public_admin_contest_status", P("p_actor_id", actorId), P("p_contest_id", contestId), P("p_status", status), P("p_now", now)), ct);

    public Task<IReadOnlyList<ContestWinner>> WinnersAsync(Guid actorId, long contestId, CancellationToken ct = default) =>
        ReadAsync(Call(db, "fans.fn_public_admin_contest_winner_list", P("p_actor_id", actorId), P("p_contest_id", contestId)),
            r => new ContestWinner(r.GetGuid(0), r.GetString(1), r.GetString(2), Text(r, 3), Text(r, 4), Text(r, 5), Time(r, 6), Time(r, 7),
                Text(r, 8), Text(r, 9), Text(r, 10), Text(r, 11), r.GetBoolean(12), r.GetBoolean(13)), ct);

    public async Task<WinnerToTell?> ClaimNotifyAsync(Guid actorId, long contestId, DateTimeOffset claimBy, IReadOnlyCollection<Guid> skip, DateTimeOffset now, CancellationToken ct = default) =>
        (await ReadAsync(Call(db, "fans.fn_public_admin_contest_notify_claim", P("p_actor_id", actorId), P("p_contest_id", contestId),
            P("p_claim_by", claimBy.ToUniversalTime()), P("p_skip", skip.ToArray()), P("p_now", now)),
            r => new WinnerToTell(r.GetGuid(0), r.GetString(1), r.GetString(2)), ct)).FirstOrDefault();

    public async Task ReleaseNotifyAsync(Guid actorId, Guid winnerId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_contest_notify_release", P("p_actor_id", actorId), P("p_winner_id", winnerId));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public Task<string> ReplaceAsync(Guid actorId, Guid winnerId, DateTimeOffset now, CancellationToken ct = default) =>
        TextAsync(Call(db, "fans.fn_public_admin_contest_replace", P("p_actor_id", actorId), P("p_winner_id", winnerId), P("p_now", now)), ct);

    public Task<string> MarkSentAsync(Guid actorId, Guid winnerId, DateTimeOffset now, CancellationToken ct = default) =>
        TextAsync(Call(db, "fans.fn_public_admin_contest_sent", P("p_actor_id", actorId), P("p_winner_id", winnerId), P("p_now", now)), ct);

    /// <summary>A row of the view fans.contest_full.</summary>
    private static Contest ToContest(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2), Text(r, 3), Text(r, 4),
        r.GetString(5), Time(r, 6)!.Value, Time(r, 7)!.Value, r.GetFieldValue<string[]>(8), r.GetString(9), Text(r, 10), Text(r, 11), Time(r, 12),
        r.IsDBNull(13) ? null : r.GetInt32(13), Time(r, 14)!.Value, r.IsDBNull(15) ? null : r.GetGuid(15), r.GetInt64(16),
        JsonSerializer.Deserialize<List<ContestPrize>>(r.GetString(17), Json)!, Text(r, 18), Text(r, 19));

    private static string? Text(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static DateTimeOffset? Time(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateTimeOffset>(i);

    private static async Task<string> TextAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        await using (cmd) return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    private static async Task<IReadOnlyList<T>> ReadAsync<T>(NpgsqlCommand cmd, Func<NpgsqlDataReader, T> row, CancellationToken ct)
    {
        await using (cmd)
        {
            await using var r = await cmd.ExecuteReaderAsync(ct);
            var list = new List<T>();
            while (await r.ReadAsync(ct)) list.Add(row(r));
            return list;
        }
    }
}

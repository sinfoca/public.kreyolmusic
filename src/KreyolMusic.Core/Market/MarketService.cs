using System.Net;
using KreyolMusic.Core.Fans;

namespace KreyolMusic.Core.Market;

public enum MarketOutcome { Ok, NotAllowed, NotFound, Invalid, TooMany }

public sealed record StoreSaveResult(MarketOutcome Outcome, long? StoreId = null, string? Field = null);

/// <summary>Store owners' and admins' actions on the marketplace, with the checks they need.</summary>
public sealed class MarketService(IStoreRepository stores, IFanStore fans, TimeProvider time)
{
    /// <summary>Creates a store (storeId null) or saves one the member owns. A new store waits for approval.
    /// Field names the first bad input: name, url, logo.</summary>
    public async Task<StoreSaveResult> SaveAsync(Guid memberId, long? storeId, int siteId, string? name, string? tagline,
        string? description, string? shopUrl, byte[]? logo, bool removeLogo, CancellationToken ct = default)
    {
        var member = await fans.GetMemberByIdAsync(memberId, ct);
        if (member is null || member.Status != MemberStatus.Active) return new(MarketOutcome.NotAllowed);
        var now = time.GetUtcNow();
        if (storeId is null && (await stores.MineAsync(memberId, now, ct)).Count >= StoreRules.MaxStoresPerMember)
            return new(MarketOutcome.TooMany);

        if (StoreRules.CleanName(name) is not { } cleanName) return new(MarketOutcome.Invalid, Field: "name");
        if (StoreRules.CleanShopUrl(shopUrl) is not { } cleanUrl) return new(MarketOutcome.Invalid, Field: "url");
        string? logoType = null;
        if (logo is { Length: > 0 })
        {
            logoType = StoreRules.SniffImage(logo);
            if (logoType is null || logo.Length > StoreRules.MaxLogoBytes) return new(MarketOutcome.Invalid, Field: "logo");
        }
        else logo = null;

        var input = new StoreInput(Math.Max(siteId, 0), cleanName, StoreRules.CleanTagline(tagline),
            StoreRules.CleanDescription(description), cleanUrl, logo, logoType, removeLogo && logo is null);
        var id = await stores.SaveAsync(storeId, memberId, input, now, ct);
        if (id is null) return new(MarketOutcome.NotFound);
        await fans.AuditAsync(new AuditEntry(storeId is null ? "store.create" : "store.update", memberId, member.Email,
            null, null, $"store:{id}"), now, ct);
        return new(MarketOutcome.Ok, id);
    }

    public async Task<MarketOutcome> SetStatusAsync(Guid moderatorId, long storeId, string status, IPAddress? ip,
        string? userAgent, CancellationToken ct = default)
    {
        var moderator = await fans.GetMemberByIdAsync(moderatorId, ct);
        if (moderator is null || !moderator.CanModerate || moderator.Status != MemberStatus.Active) return MarketOutcome.NotAllowed;
        if (!StoreStatus.IsValid(status)) return MarketOutcome.Invalid;
        var now = time.GetUtcNow();
        if (!await stores.SetStatusAsync(storeId, status, moderatorId, now, ct)) return MarketOutcome.NotFound;
        await fans.AuditAsync(new AuditEntry($"store.{status}", moderatorId, moderator.Email, ip, userAgent, $"store:{storeId}"), now, ct);
        return MarketOutcome.Ok;
    }
}

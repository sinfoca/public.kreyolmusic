using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Social;

namespace KreyolMusic.Web.Infrastructure;

public enum ViewerState { Anonymous, ProfileIncomplete, Suspended, Paused, CanPost }

/// <summary>Everything the comments-and-reactions block needs (Pages/Shared/_Social.cshtml).</summary>
public sealed record SocialBlock
{
    /// <summary>TempData key for the one-time message shown after posting.</summary>
    public const string FlashKey = "social_flash";

    public required string Lang { get; init; }
    public required string TargetType { get; init; }
    public required long TargetId { get; init; }
    public required IReadOnlyList<Comment> Comments { get; init; }
    public required ReactionSummary Reactions { get; init; }
    public required ViewerState Viewer { get; init; }
    public Guid? ViewerId { get; init; }
    /// <summary>When the viewer is Paused: until then.</summary>
    public DateTimeOffset? PausedUntil { get; init; }

    /// <summary>The page the block is on; forms come back here after posting.</summary>
    public required string ReturnPath { get; init; }
    public required string HeadingKey { get; init; }
    public string? Flash { get; init; }
}

public sealed class SocialBlockLoader(ISocialStore social, SocialService rules, CurrentFan current)
{
    public async Task<SocialBlock> LoadAsync(string lang, string targetType, long targetId, string returnPath,
        string headingKey, string? flash, CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        var pausedUntil = me?.Status == MemberStatus.Active ? await rules.PausedUntilAsync(me.MemberId, ct) : null;
        var viewer = me?.Status switch
        {
            null => ViewerState.Anonymous,
            MemberStatus.Active => pausedUntil is null ? ViewerState.CanPost : ViewerState.Paused,
            MemberStatus.Suspended => ViewerState.Suspended,
            _ => ViewerState.ProfileIncomplete,
        };
        return new SocialBlock
        {
            Lang = lang,
            TargetType = targetType,
            TargetId = targetId,
            Comments = await social.GetCommentsAsync(targetType, targetId, me?.MemberId, ct: ct),
            Reactions = await social.GetReactionsAsync(targetType, targetId, me?.MemberId, ct),
            Viewer = viewer,
            ViewerId = me?.MemberId,
            PausedUntil = pausedUntil,
            ReturnPath = returnPath,
            HeadingKey = headingKey,
            Flash = flash,
        };
    }
}

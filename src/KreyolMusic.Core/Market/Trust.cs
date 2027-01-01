namespace KreyolMusic.Core.Market;

/// <summary>What the team confirmed about a verified business (fans.store_badge.checks), in the order shown.</summary>
public static class TrustCheck
{
    public const string Phone = "phone";
    public const string Address = "address";
    public const string City = "city";
    public const string Registration = "registration";
    public const string Id = "id";
    public const string Video = "video";
    public static readonly IReadOnlyList<string> All = [Phone, Address, City, Registration, Id, Video];
    /// <summary>How a business can show who it is: a registration, the owner's ID, or a video call.</summary>
    public static readonly IReadOnlyList<string> Business = [Registration, Id, Video];
}

/// <summary>The rules a review can break; nothing else is a reason to take one down.</summary>
public static class ReviewRule
{
    public static readonly IReadOnlyList<string> All = ["customer", "other_business", "private", "competitor"];
    public static bool IsValid(string? r) => r is not null && All.Contains(r);
}

public static class ReportReason
{
    /// <summary>A report about one of the reviews, not about the business.</summary>
    public const string Review = "review";
    public static readonly IReadOnlyList<string> ForBusiness = ["paid", "promised", "fake", "contact", "other"];
}

public static class ReviewStatus
{
    public const string Waiting = "waiting";
    public const string Shown = "shown";
    public const string Refused = "refused";
    public const string Removed = "removed";
}

/// <summary>The badge, grade and warning of a business in a list.</summary>
public sealed record TrustCard(long StoreId, bool Verified, int Reviews, decimal? Average, bool HasNotice)
{
    /// <summary>A grade says little below this many reviews, so only their number is shown.</summary>
    public const int MinForAverage = 3;
    public decimal? Grade => Reviews >= MinForAverage ? Average : null;
}

/// <summary>The trust box of a business page. StarCounts: how many reviews gave 1, 2, 3, 4 and 5 stars.</summary>
public sealed record TrustDetail(bool Verified, IReadOnlyList<string> Checks, DateTimeOffset? VerifiedAt, DateTimeOffset? ExpiresAt,
    DateTimeOffset? PausedAt, int Reviews, decimal? Average, IReadOnlyList<int> StarCounts, bool HasNotice, string? Notice,
    DateTimeOffset? NoticeAt)
{
    public static readonly TrustDetail None = new(false, [], null, null, null, 0, null, [0, 0, 0, 0, 0], false, null, null);
    public decimal? Grade => Reviews >= TrustCard.MinForAverage ? Average : null;
}

public sealed record StoreReview(long ReviewId, string? ReviewerName, int Stars, string Bought, DateOnly BoughtOn, string Body,
    bool ReceiptChecked, DateTimeOffset CreatedAt, string? Reply, DateTimeOffset? RepliedAt)
{
    /// <summary>For the owner: "open" or "asked" while the team checks it, "kept" once it decided to keep it.</summary>
    public string? DisputeState { get; init; }
    public string Reviewer => PublicName(ReviewerName);

    /// <summary>"Marie-Ange Pierre" as "Marie-Ange P.": enough to be a person, not enough to be found.</summary>
    public static string PublicName(string? name)
    {
        var parts = (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length switch
        {
            0 => "—",
            1 => parts[0],
            _ => $"{parts[0]} {System.Globalization.StringInfo.GetNextTextElement(parts[^1]).ToUpperInvariant()}.",
        };
    }
}

/// <summary>A member's own review of a business, to correct it.</summary>
public sealed record MyReview(long ReviewId, int Stars, string Bought, DateOnly BoughtOn, string Body, string Status,
    string? DecisionReason, string? DisputeState);

/// <summary>A picture or paper only the team sees.</summary>
public sealed record PrivateFile(byte[] Content, string FileType);

/// <summary>A review as sent, after checking.</summary>
public sealed record ReviewInput(int Stars, string Bought, DateOnly BoughtOn, string Body, PrivateFile? Receipt);

/// <summary>A request for the badge as sent, after checking.</summary>
public sealed record BadgeInput(string Phone, string? BestTime, string PlaceKind, string BusinessKind, PrivateFile? Place, PrivateFile? Business);

/// <summary>Where one of the owner's businesses stands: its badge, its latest request and its reviews.</summary>
public sealed record OwnerTrust(long StoreId, bool Verified, DateTimeOffset? ExpiresAt, DateTimeOffset? PausedAt,
    IReadOnlyList<string> PausedFields, string? RequestStatus, string? RequestMessage, string? RequestPhone, string? RequestBestTime,
    string? RequestPlace, string? RequestBusiness, IReadOnlyList<string> RequestFiles, int Reviews, decimal? Average, int Unanswered,
    bool HasNotice)
{
    /// <summary>The badge can be asked for again this long before it ends.</summary>
    public static readonly TimeSpan RenewFrom = TimeSpan.FromDays(60);
    public bool IsWaiting => RequestStatus == "waiting";
    public bool IsAsked => RequestStatus == "asked";
    public bool CanAsk(DateTimeOffset now) => !IsWaiting && !(Verified && ExpiresAt > now + RenewFrom);
}

public sealed record Contact(string? Name, string Email, string Lang);

public sealed record TrustCounts(int Requests, int Paused, int Reports, int Reviews, int Disputes)
{
    public static readonly TrustCounts None = new(0, 0, 0, 0, 0);
    public int Total => Requests + Paused + Reports + Reviews + Disputes;
}

public sealed record BadgeRequest(long RequestId, long StoreId, string StoreName, string Status, string Phone, string? BestTime,
    string PlaceKind, string BusinessKind, IReadOnlyList<string> Done, string? AdminNote, string? Message, DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt, string? StorePhone, string? Address, string? City, string? CountryCode, int? CategoryId,
    int? SubcategoryId, Contact Owner, Guid? PlaceFile, Guid? BusinessFile);

public sealed record BadgeHolder(long StoreId, string StoreName, string? Phone, string? Whatsapp, string? Address, string? City,
    string? CountryCode, DateTimeOffset VerifiedAt, DateTimeOffset ExpiresAt, DateTimeOffset? PausedAt,
    IReadOnlyList<string> PausedFields, Contact Owner);

/// <summary>A business with open reports or a notice.</summary>
public sealed record TrustCase(long StoreId, string StoreName, string Status, DateTimeOffset CreatedAt, int? CategoryId, string? City,
    string? CountryCode, bool Verified, string? Notice, DateTimeOffset? NoticeAt, int OpenReports, Contact Owner);

public sealed record StoreReport(long ReportId, long StoreId, string Reason, string Details, DateTimeOffset CreatedAt, string? Reporter,
    string ReporterEmail, IReadOnlyList<Guid> Files, long? ReviewId, string? ReviewBody, int? ReviewStars, string? Reviewer);

public sealed record TrustEvent(long StoreId, string StoreName, string Action, string? Note, DateTimeOffset CreatedAt);

public sealed record AdminReview(long ReviewId, long StoreId, string StoreName, string Status, int Stars, string Bought, DateOnly BoughtOn,
    string Body, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, bool ReceiptChecked, Guid? ReceiptFile, string? Reply,
    string? Dispute, string? DisputeText, string? DisputeState, DateTimeOffset? DisputedAt, Contact Reviewer,
    DateTimeOffset ReviewerSince, int ReviewerReviews, Contact Owner);

/// <summary>Checks on what members send, matching the constraints in database/fans/038_business_trust.sql.</summary>
public static class TrustRules
{
    public const int MaxFileBytes = 8 * 1024 * 1024;
    public const int MaxReportFiles = 3;
    public const int MaxBought = 80, MaxReview = 1500, MaxReply = 1000, MaxDetails = 2000, MaxMessage = 1000, MaxNotice = 600, MaxBestTime = 120;

    /// <summary>The trimmed text with one kind of line break, or null when it is too short or too long.</summary>
    public static string? Text(string? s, int max, int min = 2)
    {
        var t = s?.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        return t is not null && t.Length >= min && t.Length <= max && !t.Contains('\0') ? t : null;
    }

    /// <summary>A photo (PNG, JPEG or WebP), or a PDF where papers are asked for; null for anything else or too big.</summary>
    public static PrivateFile? File(byte[] content, bool allowPdf)
    {
        if (content.Length is 0 or > MaxFileBytes) return null;
        var type = StoreRules.SniffImage(content) ?? (allowPdf && content.AsSpan().StartsWith("%PDF-"u8) ? "application/pdf" : null);
        return type is null ? null : new PrivateFile(content, type);
    }

    /// <summary>The first day of a "2026-11" month that isn't in the future or more than ten years ago; null otherwise.</summary>
    public static DateOnly? Month(string? s, DateOnly today) =>
        DateOnly.TryParseExact(s + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var d) && d <= today.AddDays(1) && d >= today.AddYears(-10) ? d : null;
}

public interface ITrustStore
{
    // What visitors see.
    Task<IReadOnlyDictionary<long, TrustCard>> CardsAsync(IReadOnlyCollection<long> storeIds, DateTimeOffset now, CancellationToken ct = default);
    Task<TrustDetail> DetailAsync(long storeId, DateTimeOffset now, CancellationToken ct = default);
    Task<IReadOnlyList<StoreReview>> ReviewsAsync(long storeId, int limit, int offset, CancellationToken ct = default);

    // Members.
    Task<MyReview?> MyReviewAsync(long storeId, Guid memberId, CancellationToken ct = default);
    /// <summary>"waiting", "shown", "own", "not_found" or "not_allowed".</summary>
    Task<string> SaveReviewAsync(long storeId, Guid memberId, ReviewInput review, DateTimeOffset now, CancellationToken ct = default);
    Task<bool> DeleteReviewAsync(long storeId, Guid memberId, CancellationToken ct = default);
    Task<bool> ReportAsync(long storeId, Guid memberId, long? reviewId, string reason, string details, IReadOnlyList<PrivateFile> files,
        DateTimeOffset now, CancellationToken ct = default);

    // Owners.
    Task<IReadOnlyDictionary<long, OwnerTrust>> MineAsync(Guid memberId, DateTimeOffset now, CancellationToken ct = default);
    /// <summary>"ok", "not_found", "already" or "missing".</summary>
    Task<string> AskBadgeAsync(long storeId, Guid memberId, BadgeInput request, DateTimeOffset now, CancellationToken ct = default);
    Task<IReadOnlyList<StoreReview>> OwnerReviewsAsync(long storeId, Guid memberId, int limit, CancellationToken ct = default);
    Task<bool> ReplyAsync(long reviewId, Guid memberId, string? reply, DateTimeOffset now, CancellationToken ct = default);
    Task<bool> DisputeAsync(long reviewId, Guid memberId, string reason, string? text, DateTimeOffset now, CancellationToken ct = default);

    // The team. Every call checks again that this admin has the Business section.
    Task<TrustCounts> CountsAsync(Guid actorId, DateTimeOffset now, CancellationToken ct = default);
    Task<IReadOnlyList<BadgeRequest>> RequestsAsync(Guid actorId, CancellationToken ct = default);
    Task<string> DecideRequestAsync(Guid actorId, long requestId, DateTimeOffset seen, string action, IReadOnlyList<string> done,
        string? note, string? message, DateTimeOffset now, CancellationToken ct = default);
    Task<IReadOnlyList<BadgeHolder>> BadgesAsync(Guid actorId, DateTimeOffset now, CancellationToken ct = default);
    Task<string> SetBadgeAsync(Guid actorId, long storeId, bool keep, DateTimeOffset now, CancellationToken ct = default);
    Task<IReadOnlyList<TrustCase>> CasesAsync(Guid actorId, DateTimeOffset now, CancellationToken ct = default);
    Task<IReadOnlyList<StoreReport>> ReportsAsync(Guid actorId, CancellationToken ct = default);
    Task<IReadOnlyList<TrustEvent>> EventsAsync(Guid actorId, int limit, CancellationToken ct = default);
    Task<string> ActOnCaseAsync(Guid actorId, long storeId, string action, string? text, long lastReport, DateTimeOffset now, CancellationToken ct = default);
    /// <summary>tab: waiting, disputes or shown; or, given a review’s id, an empty tab.</summary>
    Task<IReadOnlyList<AdminReview>> AdminReviewsAsync(Guid actorId, string tab, long? reviewId, int limit, CancellationToken ct = default);
    Task<string> DecideReviewAsync(Guid actorId, long reviewId, DateTimeOffset seen, string action, bool receiptOk, string? reason,
        DateTimeOffset now, CancellationToken ct = default);
    Task<PrivateFile?> FileAsync(Guid actorId, Guid fileId, CancellationToken ct = default);
}

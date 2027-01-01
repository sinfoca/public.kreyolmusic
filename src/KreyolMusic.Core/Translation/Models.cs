namespace KreyolMusic.Core.Translation;

/// <summary>What can be translated automatically. The keys are stored in fans.translation.</summary>
public static class TranslationKind
{
    public const string News = "news";
    public const string Event = "event";
    public const string Artist = "artist";
    public const string Contributor = "contributor";
    public const string Thread = "thread";
    /// <summary>Approved questions of the daily culture quiz.</summary>
    public const string Quiz = "quiz";

    public static readonly IReadOnlyList<string> All = [News, Event, Artist, Contributor, Thread, Quiz];

    public static string Label(string kind) => kind switch
    {
        News => "Articles",
        Event => "Events",
        Artist => "Artist biographies",
        Contributor => "Contributor bios",
        Thread => "Community threads",
        Quiz => "Quiz questions",
        _ => kind,
    };
}

/// <summary>One text to translate into one language. Fields are named title, summary, body and action,
/// and answer_1 to answer_6 for a thread's poll; bodies may be HTML.</summary>
public sealed record TranslationJob(string Kind, string ItemId, string Lang, string SourceLang,
    IReadOnlyDictionary<string, string> Fields, string SourceHash);

/// <summary>A translated thread or bio, to show in place of the original.</summary>
public sealed record TranslatedText(string? Title, string Body);

public sealed record TranslationSettings(bool Enabled, decimal MonthlyCapUsd, IReadOnlyList<string> Kinds,
    DateTimeOffset? LastRunAt, string? LastError, decimal MonthUsd, int MonthRequests);

public sealed record TranslationProgress(string Kind, int Done, int Waiting, int Failed, string? LastError);

/// <summary>A request ready to send, and the most it can cost.</summary>
public sealed record PreparedTranslation(TranslationJob Job, string RequestJson, decimal MaxUsd);

/// <summary>The service's answer. Fields is null when the text was already in the target language;
/// Problem is set when the answer can't be used (it is paid for all the same).</summary>
public sealed record TranslationAnswer(IReadOnlyDictionary<string, string>? Fields, string? Problem, decimal Usd,
    int InputTokens, int OutputTokens);

/// <summary>The service refused the request, so it costs nothing. <see cref="StopRun"/>: nothing else will work
/// right now either (wrong key, no credit left, too many requests, outage).</summary>
public sealed class TranslationRefusedException(string message, bool stopRun) : Exception(message)
{
    public bool StopRun { get; } = stopRun;
}

public interface ITranslator
{
    /// <summary>False when no API key is set.</summary>
    bool IsConfigured { get; }
    string Model { get; }
    PreparedTranslation Prepare(TranslationJob job);

    /// <exception cref="TranslationRefusedException">Refused, and not billed.</exception>
    Task<TranslationAnswer> SendAsync(PreparedTranslation request, CancellationToken ct = default);
}

public sealed class NoTranslator : ITranslator
{
    public bool IsConfigured => false;
    public string Model => "";
    public PreparedTranslation Prepare(TranslationJob job) => throw new InvalidOperationException("No translation service is set up.");
    public Task<TranslationAnswer> SendAsync(PreparedTranslation request, CancellationToken ct = default) =>
        throw new InvalidOperationException("No translation service is set up.");
}

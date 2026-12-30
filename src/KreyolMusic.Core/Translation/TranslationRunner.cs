using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace KreyolMusic.Core.Translation;

/// <summary>One run of the automatic translation: takes missing translations one by one, a few at the same time, until
/// the run is full, nothing is left, or the month's spending limit would be passed.</summary>
public sealed class TranslationRunner(ITranslationStore store, ITranslator translator, TimeProvider time, ILogger<TranslationRunner> log)
{
    public const int MaxPerRun = 15;
    private const int AtOnce = 3;
    private static readonly TimeSpan StartNoneAfter = TimeSpan.FromSeconds(90);

    /// <summary>Returns how many translations were saved.</summary>
    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        if (!translator.IsConfigured) return 0;
        var clock = Stopwatch.StartNew();
        var (started, saved) = (0, 0);
        string? stopped = null;

        async Task WorkAsync()
        {
            while (stopped is null && clock.Elapsed < StartNoneAfter && Interlocked.Increment(ref started) <= MaxPerRun)
            {
                if (await store.ClaimAsync(time.GetUtcNow(), ct) is not { } job) return;
                var (ok, stop) = await TranslateAsync(job, ct);
                if (ok) Interlocked.Increment(ref saved);
                if (stop is not null) stopped = stop;
            }
        }

        await Task.WhenAll(Enumerable.Range(0, AtOnce).Select(_ => WorkAsync()));
        await store.NoteRunAsync(stopped, time.GetUtcNow(), ct);
        return saved;
    }

    private async Task<(bool Saved, string? Stop)> TranslateAsync(TranslationJob job, CancellationToken ct)
    {
        var request = translator.Prepare(job);
        if (await store.ReserveAsync(request, translator.Model, time.GetUtcNow(), ct) is not { } spendId)
        {
            await store.ReleaseAsync(job, ct);
            return (false, "The monthly limit is reached, or automatic translation was switched off.");
        }
        try
        {
            var answer = await translator.SendAsync(request, ct);
            await store.SettleAsync(spendId, answer.Usd, answer.InputTokens, answer.OutputTokens, ct);
            if (answer.Problem is null) return (await store.SaveAsync(job, answer.Fields, time.GetUtcNow(), ct), null);
            log.LogWarning("Translation of {Kind} {Id} into {Lang} was not usable: {Problem}", job.Kind, job.ItemId, job.Lang, answer.Problem);
            await store.FailAsync(job, answer.Problem, time.GetUtcNow(), ct);
            return (false, null);
        }
        catch (TranslationRefusedException e)
        {
            await store.SettleAsync(spendId, 0, 0, 0, ct);
            log.LogWarning("Translation of {Kind} {Id} into {Lang} was refused: {Problem}", job.Kind, job.ItemId, job.Lang, e.Message);
            if (e.StopRun) await store.ReleaseAsync(job, ct);
            else await store.FailAsync(job, e.Message, time.GetUtcNow(), ct);
            return (false, e.StopRun ? e.Message : null);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            // It may have been billed: the amount set aside keeps counting.
            log.LogWarning(e, "Translation of {Kind} {Id} into {Lang} failed", job.Kind, job.ItemId, job.Lang);
            await store.FailAsync(job, "No usable answer from the translation service.", time.GetUtcNow(), ct);
            return (false, null);
        }
    }
}

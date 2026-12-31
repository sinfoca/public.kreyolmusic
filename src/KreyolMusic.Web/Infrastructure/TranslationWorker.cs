using KreyolMusic.Core.Translation;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Every 2 minutes, one run at a time: drafts quiz questions while too few wait, then translates.</summary>
public sealed class TranslationWorker(TranslationRunner runner, KreyolMusic.Core.Quiz.QuizDrafter quiz, TimeProvider time, ILogger<TranslationWorker> log) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(Every, time, stoppingToken);
                try
                {
                    await quiz.RunAsync(DateOnly.FromDateTime(ContestText.Local(time.GetUtcNow())), stoppingToken);
                }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested)
                {
                    log.LogError(e, "Drafting quiz questions failed; trying again in 2 minutes");
                }
                try
                {
                    var saved = await runner.RunAsync(stoppingToken);
                    if (saved > 0) log.LogInformation("Saved {Count} automatic translations", saved);
                }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested)
                {
                    log.LogError(e, "The automatic translation run failed; trying again in 2 minutes");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}

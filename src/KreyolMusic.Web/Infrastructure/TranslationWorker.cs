using KreyolMusic.Core.Translation;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Runs the automatic translation every 2 minutes, one run at a time.</summary>
public sealed class TranslationWorker(TranslationRunner runner, TimeProvider time, ILogger<TranslationWorker> log) : BackgroundService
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

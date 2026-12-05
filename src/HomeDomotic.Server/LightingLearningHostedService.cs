namespace HomeDomotic.Server;

public sealed class LightingLearningHostedService(LightingLearningService learning,
    ILogger<LightingLearningHostedService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try { await learning.RefreshAsync(); }
            catch (Exception error) { log.LogWarning(error, "Analyse des habitudes d'éclairage en échec"); }
            await Task.Delay(TimeSpan.FromMinutes(30), token);
        }
    }
}

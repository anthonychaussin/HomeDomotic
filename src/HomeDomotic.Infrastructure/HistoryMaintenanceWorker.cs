namespace HomeDomotic.Infrastructure;

public sealed class HistoryMaintenanceWorker(IDeviceStore store, ILogger<HistoryMaintenanceWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try { await store.PruneHistoryAsync(); }
            catch (Exception ex) { log.LogWarning(ex, "Nettoyage de l'historique en échec"); }
            await Task.Delay(TimeSpan.FromDays(1), token);
        }
    }
}

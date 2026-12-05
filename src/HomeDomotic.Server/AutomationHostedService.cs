namespace HomeDomotic.Server;

public sealed class AutomationHostedService(AutomationEngine engine) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => engine.RunAsync(stoppingToken);
}

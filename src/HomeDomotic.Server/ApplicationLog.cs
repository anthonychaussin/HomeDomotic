namespace HomeDomotic.Server;

public sealed class ApplicationLog(ILogger<ApplicationLog> logger) : IApplicationLog
{
    public void EventFailed(Exception error, string kind) =>
        logger.LogError(error, "Événement d'automatisation {Kind} ignoré", kind);
    public void RuleFailed(Exception error, string name) =>
        logger.LogError(error, "Scénario {Name} échoué", name);
    public void CommandHistoryFailed(Exception error, string deviceId) =>
        logger.LogWarning(error, "Historique de commande manquant pour {DeviceId}", deviceId);
}

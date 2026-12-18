using System.Text.Json;

namespace HomeDomotic.Application;

public interface IDeviceStore
{
    Task<List<Device>> GetDevicesAsync();
    Task<bool> DeviceExistsAsync(string id);
    Task<bool> DeleteDeviceAsync(string id);
    Task<List<string>> PendingDeviceDeletionsAsync();
    Task MarkDeviceDeletionSyncedAsync(string id);
    Task UpsertDeviceAsync(string id, string name, string? model = null);
    Task UpsertDiscoveredDeviceAsync(DeviceUpsertIntent intent);
    Task<IReadOnlyList<KnownDeviceKey>> ListKnownDeviceKeysAsync();
    Task SetDeviceCapabilitiesAsync(string id, IReadOnlyList<DeviceCapability> capabilities);
    /// <summary>Nom MQTT (friendly_name Z2M) pour publier / écouter ; repli sur l’id.</summary>
    Task<string?> GetMqttNameAsync(string id);
    Task<bool> RenameDeviceAsync(string id, string name);
    Task<StateChange?> ApplyStateAsync(string id, JsonElement state, bool retained = false);
    Task<StateChange?> ApplyAvailabilityAsync(string id, string availability);
    Task<List<MetricHour>> GetMetricHoursAsync(string? deviceId = null, int hours = 48);
    Task<List<MetricHour>> GetMetricHoursUpdatedSinceAsync(DateTimeOffset since);
    Task<List<MetricHour>> GetClosedEnvironmentHoursPendingSyncAsync();
    Task MarkEnvironmentHoursSyncedAsync(IReadOnlyList<MetricHour> hours);
    Task<List<MetricEvent>> GetMetricEventsAsync(string id, int limit = 100);
    /// <summary>Événements multi-appareils dans une fenêtre (max ~36 h côté API).
    /// <paramref name="powerDeviceIds"/> : si non null, la propriété <c>power</c> n’est chargée que pour ces appareils
    /// (liste vide = aucun power). Les autres propriétés restent multi-appareils.</summary>
    Task<MetricEventsPage> GetMetricEventsInRangeAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        IReadOnlyList<string> properties,
        int limit = 50000,
        IReadOnlyList<string>? powerDeviceIds = null);
    Task PruneHistoryAsync();
    Task<bool> WasLightTurnedOnSinceAsync(string deviceId, DateTimeOffset since);
    Task<bool> CoverOverriddenSinceAsync(string deviceId, DateTimeOffset since);
    Task<bool> SensorChangedSinceAsync(string deviceId, DateTimeOffset since);
    Task<bool> WasOccupiedSinceAsync(string deviceId, DateTimeOffset since, DateTimeOffset? until = null);
    /// <summary>Dernier passage à absent (<c>occupancy</c>/<c>presence</c> false), ou null.</summary>
    Task<DateTimeOffset?> LastPresenceClearAtAsync(string deviceId);
    Task RecordCommandAsync(string deviceId, string source, DateTimeOffset at);
    Task<List<LearningObservation>> GetLearningObservationsAsync(DateTimeOffset since);
}

public interface IConfigStore
{
    Task<List<ConfigItem>> ListAsync(string? kind = null, bool includeDeleted = false);
    Task<IReadOnlyList<(Guid Id, AutomationRule Rule)>> RulesAsync();
    Task<ConfigItem?> FindAsync(Guid id);
    Task<ConfigItem> SaveLocalAsync(Guid? id, ConfigInput input);
    Task<bool> DeleteLocalAsync(Guid id);
    Task MergeAsync(ConfigItem item);
    Task<bool> BeginRunAsync(Guid automationId, string eventKey, JsonElement details);
    Task FinishRunAsync(Guid automationId, string eventKey, string status, string details);
    Task<List<AutomationRun>> RunsAsync(int limit = 100, Guid? automationId = null);
    Task LogDecisionAsync(string kind, string subject, string outcome, string reason, object? details = null);
    Task<List<DecisionLog>> DecisionsAsync(int limit = 100);
    Task SetFactAsync(string key, JsonElement value);
    Task<JsonElement?> GetFactAsync(string key);
    Task DeleteFactAsync(string key);
    Task<List<RuntimeFact>> FactsAsync();
    Task StartRampAsync(string deviceId, int from, int to, int minutes, Guid automationId, string eventKey, bool wake = false);
    Task<List<ActiveRamp>> ActiveRampsAsync();
    Task MarkRampStepAsync(string id, DateTimeOffset startedAt, int step);
    Task FinishRunIfNoRampsAsync(Guid automationId, string eventKey);
    Task FailRampAsync(ActiveRamp ramp, string reason);
}

public interface ICommandPublisher
{
    bool IsConnected { get; }
    Task PublishAsync(string topic, object payload);
    Task PublishTrackedAsync(string topic, object payload, string source, DateTimeOffset issued, Guid? requestId) =>
        PublishAsync(topic, payload);
}

public interface IDeviceRemovalGateway
{
    Task RemoveIfPairedAsync(string id, CancellationToken token = default);
}

public interface IApplicationLog
{
    void EventFailed(Exception error, string kind);
    void RuleFailed(Exception error, string name);
    void CommandHistoryFailed(Exception error, string deviceId);
}


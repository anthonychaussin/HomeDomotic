using System.Text.Json;
using HomeDomotic.Domain;
using HomeDomotic.Application;
using Xunit;

namespace HomeDomotic.Tests;

public sealed class ApplicationTests
{
    [Fact]
    public async Task CommandValidatesBeforePublishing()
    {
        var publisher = new FakePublisher();
        var service = new CommandService(new FakeDevices(), publisher, new FakeLog());
        await Assert.ThrowsAsync<ArgumentException>(() => service.ExecuteAsync(
            new("missing", "state", JsonSerializer.SerializeToElement("ON"))));
        Assert.Empty(publisher.Messages);
        await service.ExecuteAsync(new("lamp", "state", JsonSerializer.SerializeToElement("ON")));
        Assert.Single(publisher.Messages);
        Assert.Equal("zigbee2mqtt/lamp/set", publisher.Messages[0]);
    }

    private sealed class FakePublisher : ICommandPublisher
    {
        public bool IsConnected => true;
        public List<string> Messages { get; } = [];
        public Task PublishAsync(string topic, object payload) { Messages.Add(topic); return Task.CompletedTask; }
    }
    private sealed class FakeLog : IApplicationLog
    {
        public void EventFailed(Exception error, string kind) { }
        public void RuleFailed(Exception error, string name) { }
        public void CommandHistoryFailed(Exception error, string deviceId) { }
    }
    private sealed class FakeDevices : IDeviceStore
    {
        public Task<bool> DeviceExistsAsync(string id) => Task.FromResult(id == "lamp");
        public Task<bool> DeleteDeviceAsync(string id) => Task.FromResult(id == "lamp");
        public Task<List<string>> PendingDeviceDeletionsAsync() => Task.FromResult(new List<string>());
        public Task MarkDeviceDeletionSyncedAsync(string id) => Task.CompletedTask;
        public Task<List<Device>> GetDevicesAsync() => Task.FromResult(new List<Device>());
        public Task UpsertDeviceAsync(string id, string name, string? model = null) => Task.CompletedTask;
        public Task UpsertDiscoveredDeviceAsync(DeviceUpsertIntent intent) => Task.CompletedTask;
        public Task<IReadOnlyList<KnownDeviceKey>> ListKnownDeviceKeysAsync() =>
            Task.FromResult<IReadOnlyList<KnownDeviceKey>>([]);
        public Task<string?> GetMqttNameAsync(string id) => Task.FromResult<string?>(id);
        public Task SetDeviceCapabilitiesAsync(string id, IReadOnlyList<DeviceCapability> capabilities) => Task.CompletedTask;
        public Task<bool> RenameDeviceAsync(string id, string name) => Task.FromResult(id == "lamp");
        public Task<StateChange?> ApplyStateAsync(string id, JsonElement state, bool retained = false) => Task.FromResult<StateChange?>(null);
        public Task<StateChange?> ApplyAvailabilityAsync(string id, string availability) => Task.FromResult<StateChange?>(null);
        public Task<List<MetricHour>> GetMetricHoursAsync(string? id = null, int hours = 48) => Task.FromResult(new List<MetricHour>());
        public Task<List<MetricHour>> GetMetricHoursUpdatedSinceAsync(DateTimeOffset since) => Task.FromResult(new List<MetricHour>());
        public Task<List<MetricHour>> GetClosedEnvironmentHoursPendingSyncAsync() => Task.FromResult(new List<MetricHour>());
        public Task MarkEnvironmentHoursSyncedAsync(IReadOnlyList<MetricHour> hours) => Task.CompletedTask;
        public Task<List<MetricEvent>> GetMetricEventsAsync(string id, int limit = 100) => Task.FromResult(new List<MetricEvent>());
        public Task<MetricEventsPage> GetMetricEventsInRangeAsync(
            DateTimeOffset from,
            DateTimeOffset to,
            IReadOnlyList<string> properties,
            int limit = 50000,
            IReadOnlyList<string>? powerDeviceIds = null) =>
            Task.FromResult(new MetricEventsPage([], [], new Dictionary<string, int>()));
        public Task PruneHistoryAsync() => Task.CompletedTask;
        public Task<bool> WasLightTurnedOnSinceAsync(string deviceId, DateTimeOffset since) => Task.FromResult(false);
        public Task<bool> CoverOverriddenSinceAsync(string deviceId, DateTimeOffset since) => Task.FromResult(false);
        public Task<bool> SensorChangedSinceAsync(string deviceId, DateTimeOffset since) => Task.FromResult(false);
        public Task<bool> WasOccupiedSinceAsync(string id, DateTimeOffset since, DateTimeOffset? until = null) => Task.FromResult(false);
        public Task<DateTimeOffset?> LastPresenceClearAtAsync(string id) => Task.FromResult<DateTimeOffset?>(null);
        public Task RecordCommandAsync(string id, string source, DateTimeOffset at) => Task.CompletedTask;
        public Task<List<LearningObservation>> GetLearningObservationsAsync(DateTimeOffset since) => Task.FromResult(new List<LearningObservation>());
    }
}

using System.Reflection;
using System.Text.Json;
using HomeDomotic.Application;
using HomeDomotic.Domain;
using Xunit;

namespace HomeDomotic.Tests;

public sealed class WakeUpRuleTests
{
    private const string Bedroom = "11111111-1111-1111-1111-111111111111";
    private const string Living = "22222222-2222-2222-2222-222222222222";
    private const string Bath = "33333333-3333-3333-3333-333333333333";

    // Horaires fictifs (heure de Paris, UTC+1).
    [Theory]
    [InlineData("2030-01-05T23:00", "2030-01-06T09:00", "volet", true)]
    [InlineData("2030-01-05T23:00", "2030-01-06T09:00", "salon", true)]
    [InlineData("2030-01-05T23:00", "2030-01-06T07:00", "toilettes", false)] // retour au lit ensuite
    [InlineData("2030-01-05T21:00", "2030-01-06T01:00", "salon", false)]
    [InlineData("2030-01-05T20:00", "2030-01-05T20:15", "salon", false)]
    [InlineData("2030-01-06T05:30", "2030-01-06T05:35", "salon", false)] // couché à l’aube
    [InlineData("2030-01-05T23:00", "2030-01-06T09:00", "chambre", false)]
    [InlineData("2030-01-05T23:00", "2030-01-06T09:00", "volet-ferme", false)]
    public async Task NightEndsOnlyWhenSomeoneIsReallyUp(string night, string at, string what, bool ends)
    {
        var (service, config) = Create();
        await service.BeginNightHoldAsync(Bedroom, Paris(night));
        await service.HandleEventAsync(what switch
        {
            "volet" => Change("shutter", at, new { position = 100 }, new { position = 0 }),
            "volet-ferme" => Change("shutter", at, new { position = 0 }, new { position = 100 }),
            "salon" => Change("pir", at, new { occupancy = false }, new { occupancy = true }),
            "toilettes" => Change("bath-radar", at, new { presence = false }, new { presence = true }),
            _ => Change("bed-pir", at, new { occupancy = false }, new { occupancy = true })
        });
        Assert.Equal(!ends, (await service.GetSnapshotAsync()).NightHold);
        // La fin de nuit doit survivre à un redémarrage du serveur.
        Assert.Equal(!ends, config.Facts[CurrentRoomService.FactKey].GetProperty("nightHold").GetBoolean());
    }

    [Fact]
    public async Task NightRecordedBeforeThisRuleCanStillEnd()
    {
        var (service, config) = Create();
        config.Facts[CurrentRoomService.FactKey] = JsonSerializer.SerializeToElement(
            new { roomId = Bedroom, away = false, nightHold = true, nightRoomId = Bedroom });
        await service.HandleEventAsync(Change("pir", "2030-01-06T09:00", new { occupancy = false }, new { occupancy = true }));
        var after = await service.GetSnapshotAsync();
        Assert.False(after.NightHold);
        Assert.Equal(Living, after.RoomId);
    }

    [Theory]
    [InlineData("04:00", 120, "2030-01-06T04:30", true)]
    [InlineData("05:00", 120, "2030-01-06T04:30", false)]
    [InlineData("05:00", 600, "2030-01-06T07:00", false)]
    public async Task NightFollowsTheSavedSettings(string from, int minNightMinutes, string at, bool ends)
    {
        var (service, config) = Create();
        config.Settings = new { wakeUp = new { from, minNightMinutes } };
        await service.BeginNightHoldAsync(Bedroom, Paris("2030-01-05T23:00"));
        await service.HandleEventAsync(Change("pir", at, new { occupancy = false }, new { occupancy = true }));
        Assert.Equal(!ends, (await service.GetSnapshotAsync()).NightHold);
    }

    [Theory]
    [InlineData("""{"wakeUp":{"from":"19:00"}}""")]
    [InlineData("""{"wakeUp":{"from":"5h"}}""")]
    [InlineData("""{"wakeUp":{"from":"00:00","to":"24:00"}}""")]
    [InlineData("""{"wakeUp":{"minNightMinutes":-1}}""")]
    [InlineData("""{"wakeUp":{"minNightMinutes":1.5}}""")]
    [InlineData("""{"wakeUp":"matin"}""")]
    public void InvalidSettingsCannotBeSaved(string json)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.Throws<ArgumentException>(() => ConfigValidator.Validate("settings", doc.RootElement));
    }

    private static DateTimeOffset Paris(string local) => DateTimeOffset.Parse(local + ":00+01:00");

    private static AutomationEvent Change(string deviceId, string at, object previous, object current) =>
        new("device.changed", JsonSerializer.SerializeToElement(new { deviceId, previous, current }), "k", Paris(at));

    private static (CurrentRoomService, Fake) Create()
    {
        var config = DispatchProxy.Create<IConfigStore, Fake>();
        var store = DispatchProxy.Create<IDeviceStore, Fake>();
        var commands = new CommandService(store, DispatchProxy.Create<ICommandPublisher, Fake>(), DispatchProxy.Create<IApplicationLog, Fake>());
        return (new(config, store, commands, DispatchProxy.Create<IAutomationEventBus, Fake>()), (Fake)(object)config);
    }

    public class Fake : DispatchProxy
    {
        public Dictionary<string, JsonElement> Facts { get; } = [];
        public object? Settings { get; set; }

        private static ConfigItem Item(string id, string kind, object data) =>
            new(Guid.Parse(id), kind, JsonSerializer.SerializeToElement(data), DateTimeOffset.UnixEpoch, false, "pi");
        private static ConfigItem Link(string deviceId, string role, string roomId) =>
            Item(Guid.NewGuid().ToString(), "assignment", new { deviceId, role, roomId });

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            switch (method!.Name)
            {
                case "SetFactAsync": Facts[(string)args![0]!] = (JsonElement)args[1]!; return Task.CompletedTask;
                case "GetFactAsync":
                    return Task.FromResult(Facts.TryGetValue((string)args![0]!, out var f) ? f : (JsonElement?)null);
                case "ListAsync":
                    return Task.FromResult((string?)args![0] switch
                    {
                        "settings" when Settings is not null => [Item(Guid.NewGuid().ToString(), "settings", Settings)],
                        "room" => new List<ConfigItem>
                        {
                            Item(Bedroom, "room", new { name = "Chambre" }), Item(Living, "room", new { name = "Séjour-cuisine" }),
                            Item(Bath, "room", new { name = "Salle de bains" })
                        },
                        "assignment" =>
                        [
                            Link("shutter", "shutter", Bedroom), Link("bed-pir", "sensor", Bedroom),
                            Link("pir", "sensor", Living), Link("bath-radar", "sensor", Bath)
                        ],
                        _ => []
                    });
                case "GetDevicesAsync":
                    return Task.FromResult(new List<Device>
                    {
                        new("pir", "Capteur Salon", """{"occupancy":false}""", DateTimeOffset.UnixEpoch, "online"),
                        new("bed-pir", "Chambre", """{"occupancy":false}""", DateTimeOffset.UnixEpoch, "online"),
                        new("bath-radar", "Salle de bains", """{"presence":false}""", DateTimeOffset.UnixEpoch, "online")
                    });
                case "LogDecisionAsync": return Task.CompletedTask;
            }
            if (method.ReturnType == typeof(void)) return null;
            if (method.ReturnType == typeof(Task)) return Task.CompletedTask;
            throw new NotSupportedException(method.Name);
        }
    }
}

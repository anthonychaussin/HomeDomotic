using System.Text.Json;
using HomeDomotic.Domain;
using HomeDomotic.Infrastructure;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace HomeDomotic.Tests;

public sealed class LocalStoreTests
{
    [Fact]
    public async Task AutomationRuleCacheUpdatesAfterEditAndDeletion()
    {
        var connection = Environment.GetEnvironmentVariable("HOMEDOMOTIC_TEST_DB");
        if (string.IsNullOrWhiteSpace(connection)) return;
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["ConnectionStrings:Local"] = connection }).Build();
        var devices = new Store(settings); await devices.InitializeAsync();
        var config = new ConfigStore(settings); await config.InitializeAsync();
        var scenario = JsonSerializer.SerializeToElement(new
        {
            schemaVersion = 1, name = "Test cache", enabled = true,
            trigger = new { kind = "clock.at", time = "18:00", profile = "all" },
            conditions = new { all = Array.Empty<object>() },
            actions = new[] { new { kind = "home.lights.off" } }
        });
        var saved = await config.SaveLocalAsync(null, new("automation", scenario));
        Assert.True(Assert.Single(await config.RulesAsync(), x => x.Id == saved.Id).Rule.Enabled);
        using var changed = JsonDocument.Parse(scenario.GetRawText().Replace("\"enabled\":true", "\"enabled\":false"));
        await config.SaveLocalAsync(saved.Id, new("automation", changed.RootElement));
        Assert.False(Assert.Single(await config.RulesAsync(), x => x.Id == saved.Id).Rule.Enabled);
        await config.DeleteLocalAsync(saved.Id);
        Assert.DoesNotContain(await config.RulesAsync(), x => x.Id == saved.Id);
    }

    [Fact]
    public async Task OldLinkyReportsBecomeOneConsumptionPerDay()
    {
        var connection = Environment.GetEnvironmentVariable("HOMEDOMOTIC_TEST_DB");
        if (string.IsNullOrWhiteSpace(connection)) return;
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["ConnectionStrings:Local"] = connection }).Build();
        var store = new Store(settings); await store.InitializeAsync();
        var id = "meter-" + Guid.NewGuid().ToString("N");
        await store.UpsertDeviceAsync(id, id);

        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).Date;
        DateTimeOffset Local(int daysAgo, int hour, int minute = 0)
        {
            var t = today.AddDays(-daysAgo).AddHours(hour).AddMinutes(minute);
            return new DateTimeOffset(t, zone.GetUtcOffset(t)).ToUniversalTime();
        }
        await using (var db = new NpgsqlConnection(connection))
        {
            await db.OpenAsync();
            async Task Report(DateTimeOffset at, double tier1)
            {
                await using var cmd = new NpgsqlCommand("insert into linky_reports(device_id,recorded_at,payload) values(@id,@at,jsonb_build_object('current_tier1_summ_delivered',@v,'rms_current',3))", db);
                cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("at", at); cmd.Parameters.AddWithValue("v", tier1);
                await cmd.ExecuteNonQueryAsync();
            }
            await Report(Local(40, 0, 5), 100); await Report(Local(40, 12), 104); await Report(Local(40, 23, 55), 110);
            await Report(Local(39, 0, 5), 110); await Report(Local(39, 20), 113);
            await Report(Local(2, 8, 5), 200); await Report(Local(2, 8, 50), 201);
        }

        await store.PruneHistoryAsync();
        await store.PruneHistoryAsync(); // Un second passage ne change rien.

        var points = await new LinkyStatistics(settings).ReadAsync(id, Local(60, 0), default);
        var daily = points.Where(p => p.Daily).ToList();
        Assert.Equal([Local(40, 0), Local(39, 0)], daily.Select(p => p.Hour));
        Assert.Equal([10d, 3d], daily.Select(p => p.Last - p.First));
        Assert.All(daily, p => Assert.Equal("current_tier1_summ_delivered", p.Property));
        var recent = Assert.Single(points, p => !p.Daily && p.Property == "current_tier1_summ_delivered");
        Assert.Equal(1, recent.Last - recent.First);
    }

    [Fact]
    public async Task StateChangesWriteEventsAndHourlySummaryOnce()
    {
        var connection = Environment.GetEnvironmentVariable("HOMEDOMOTIC_TEST_DB");
        if (string.IsNullOrWhiteSpace(connection)) return;
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Local"] = connection
        }).Build();
        var store = new Store(settings);
        await store.InitializeAsync();
        await new ConfigStore(settings).InitializeAsync();
        var id = "sensor-" + Guid.NewGuid().ToString("N");
        await store.UpsertDeviceAsync(id, id);
        var state = JsonSerializer.SerializeToElement(new { temperature = 22.5, occupancy = true });
        Assert.NotNull(await store.ApplyStateAsync(id, state));
        Assert.Null(await store.ApplyStateAsync(id, state));
        var events = await store.GetMetricEventsAsync(id);
        Assert.Equal(2, events.Count);
        var hours = await store.GetMetricHoursAsync(id, 1);
        Assert.Equal(2, hours.Count);
        Assert.All(hours, h => Assert.Equal(1, h.ChangeCount));
        Assert.Equal(1, Assert.Single(hours, h => h.Property == "occupancy").ActivationCount);
    }

    [Fact]
    public async Task UnchangedEnvironmentReportStaysLocalAndClosedChangesSyncOnce()
    {
        var connection = Environment.GetEnvironmentVariable("HOMEDOMOTIC_TEST_DB");
        if (string.IsNullOrWhiteSpace(connection)) return;
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["ConnectionStrings:Local"] = connection }).Build();
        var store = new Store(settings);
        await store.InitializeAsync();
        var id = "sensor-" + Guid.NewGuid().ToString("N");
        await store.UpsertDeviceAsync(id, id);
        var report = JsonSerializer.SerializeToElement(new { temperature = 22.5, humidity = 40.0 });
        await store.ApplyStateAsync(id, report);

        await using (var db = new NpgsqlConnection(connection))
        {
            await db.OpenAsync();
            await using var move = new NpgsqlCommand("""
                update metric_hourly set bucket_start=date_trunc('hour',now())-interval '1 hour'
                where device_id=@id and property in ('temperature','humidity')
                """, db);
            move.Parameters.AddWithValue("id", id);
            await move.ExecuteNonQueryAsync();
        }

        await store.ApplyStateAsync(id, JsonSerializer.SerializeToElement(new { occupancy = true }));
        Assert.Single(await store.GetMetricHoursAsync(id, 3), h => h.Property == "temperature");
        Assert.Null(await store.ApplyStateAsync(id, report));
        var hours = (await store.GetMetricHoursAsync(id, 3)).Where(h => h.Property is "temperature" or "humidity").ToList();
        Assert.Equal(4, hours.Count);
        Assert.Contains(hours, h => h.Property == "temperature" && h.ChangeCount == 0 && h.LastValue == 22.5);
        Assert.Contains(hours, h => h.Property == "humidity" && h.ChangeCount == 0 && h.LastValue == 40);
        Assert.Single(await store.GetMetricEventsAsync(id), e => e.Property == "temperature");
        Assert.Single(await store.GetMetricEventsAsync(id), e => e.Property == "humidity");
        var ready = (await store.GetClosedEnvironmentHoursPendingSyncAsync()).Where(h => h.DeviceId == id).ToList();
        Assert.Equal(2, ready.Count);
        Assert.All(ready, h => Assert.Equal(1, h.ChangeCount));
        await store.MarkEnvironmentHoursSyncedAsync(ready);
        Assert.DoesNotContain(await store.GetClosedEnvironmentHoursPendingSyncAsync(), h => h.DeviceId == id);
    }

    [Fact]
    public async Task OfflineLightChangesEffectiveStateAndShutterDoesNot()
    {
        var connection = Environment.GetEnvironmentVariable("HOMEDOMOTIC_TEST_DB");
        if (string.IsNullOrWhiteSpace(connection)) return;
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["ConnectionStrings:Local"] = connection }).Build();
        var store = new Store(settings); await store.InitializeAsync();
        var config = new ConfigStore(settings); await config.InitializeAsync();
        var light = "light-" + Guid.NewGuid().ToString("N");
        var shutter = "shutter-" + Guid.NewGuid().ToString("N");
        await store.UpsertDeviceAsync(light, light); await store.UpsertDeviceAsync(shutter, shutter);
        await config.SaveLocalAsync(null, new("assignment", JsonSerializer.SerializeToElement(new
        { deviceId = light, roomId = Guid.NewGuid(), role = "light" })));
        await config.SaveLocalAsync(null, new("assignment", JsonSerializer.SerializeToElement(new
        { deviceId = shutter, roomId = Guid.NewGuid(), role = "shutter" })));
        await store.ApplyStateAsync(light, JsonSerializer.SerializeToElement(new { state = "ON" }));
        await store.ApplyStateAsync(shutter, JsonSerializer.SerializeToElement(new { position = 65 }));
        var off = await store.ApplyAvailabilityAsync(light, "offline");
        Assert.Equal("ON", off!.Previous.GetProperty("state").GetString());
        Assert.Equal("OFF", off.Current.GetProperty("state").GetString());
        Assert.Null(await store.ApplyAvailabilityAsync(shutter, "offline"));
        var rows = await store.GetDevicesAsync();
        Assert.Equal("OFF", JsonDocument.Parse(rows.Single(x => x.Id == light).State).RootElement.GetProperty("state").GetString());
        Assert.Equal(65, JsonDocument.Parse(rows.Single(x => x.Id == shutter).State).RootElement.GetProperty("position").GetInt32());
        Assert.Null(await store.ApplyAvailabilityAsync(light, "online"));
        Assert.Equal("OFF", JsonDocument.Parse((await store.GetDevicesAsync()).Single(x => x.Id == light).State).RootElement.GetProperty("state").GetString());
        var back = await store.ApplyStateAsync(light, JsonSerializer.SerializeToElement(new { state = "ON" }));
        Assert.Equal("ON", back!.Current.GetProperty("state").GetString());
        var learning = (await store.GetLearningObservationsAsync(DateTimeOffset.UtcNow.AddMinutes(-5)))
            .Where(x => x.DeviceId == light).ToArray();
        Assert.Contains(learning, x => x.Kind == "availability" && x.Value == "offline");
        Assert.Contains(learning, x => x.Kind == "availability" && x.Value == "online");
        Assert.Contains(learning, x => x.Kind == "state" && x.Value == "ON");
    }

    [Fact]
    public async Task RampRunCompletesOnlyAfterFinalStep()
    {
        var connection = Environment.GetEnvironmentVariable("HOMEDOMOTIC_TEST_DB");
        if (string.IsNullOrWhiteSpace(connection)) return;
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Local"] = connection
        }).Build();
        var devices = new Store(settings);
        await devices.InitializeAsync();
        var config = new ConfigStore(settings);
        await config.InitializeAsync();
        var automation = Guid.NewGuid(); var key = Guid.NewGuid().ToString("N");
        Assert.True(await config.BeginRunAsync(automation, key, JsonSerializer.SerializeToElement(new { test = true })));
        await config.StartRampAsync("test-lamp", 0, 200, 1, automation, key);
        await config.FinishRunIfNoRampsAsync(automation, key);
        Assert.Contains(await config.RunsAsync(), run => run.Status == "started" && run.EventKey == key);
        var ramp = Assert.Single(await config.ActiveRampsAsync(), x => x.EventKey == key);
        await config.MarkRampStepAsync(ramp.DeviceId, ramp.StartedAt, 20);
        Assert.Contains(await config.RunsAsync(), run => run.Status == "done" && run.EventKey == key);
    }

    [Fact]
    public async Task ReplacingRampFailsPreviousRun()
    {
        var connection = Environment.GetEnvironmentVariable("HOMEDOMOTIC_TEST_DB");
        if (string.IsNullOrWhiteSpace(connection)) return;
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Local"] = connection
        }).Build();
        var store = new Store(settings);
        await store.InitializeAsync();
        var config = new ConfigStore(settings);
        await config.InitializeAsync();
        var firstId = Guid.NewGuid(); var firstKey = Guid.NewGuid().ToString("N");
        var secondId = Guid.NewGuid(); var secondKey = Guid.NewGuid().ToString("N");
        var device = "ramp-" + Guid.NewGuid().ToString("N");
        await config.BeginRunAsync(firstId, firstKey, JsonSerializer.SerializeToElement(new { test = true }));
        await config.BeginRunAsync(secondId, secondKey, JsonSerializer.SerializeToElement(new { test = true }));
        await config.StartRampAsync(device, 0, 100, 1, firstId, firstKey);
        await config.StartRampAsync(device, 100, 200, 1, secondId, secondKey);
        Assert.Contains(await config.RunsAsync(), run => run.EventKey == firstKey && run.Status == "failed");
        var ramp = Assert.Single(await config.ActiveRampsAsync(), x => x.EventKey == secondKey);
        await config.MarkRampStepAsync(ramp.DeviceId, ramp.StartedAt, 20);
    }
}

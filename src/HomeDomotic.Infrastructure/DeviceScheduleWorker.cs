using System.Text.Json;
using HomeDomotic.Application;
using HomeDomotic.Domain;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HomeDomotic.Infrastructure;

/// <summary>Applique les plannings d’allumage appareil (hors scénarios) chaque minute et au démarrage.</summary>
public sealed class DeviceScheduleWorker(
    IConfigStore config,
    IDeviceStore devices,
    CommandService commands,
    ILogger<DeviceScheduleWorker> log) : BackgroundService
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById(
        OperatingSystem.IsWindows() ? "W. Europe Standard Time" : "Europe/Berlin");

    private bool migrated;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Laisser l’API et MQTT démarrer
        await Task.Delay(TimeSpan.FromSeconds(8), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!migrated)
                {
                    await MigrateAquariumSchedulesAsync();
                    migrated = true;
                }
                await ReconcileAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Planning appareil : erreur de réconciliation");
            }
            try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task ReconcileAsync(CancellationToken token)
    {
        var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Berlin);
        var schedules = await config.ListAsync("device_schedule");
        var allDevices = (await devices.GetDevicesAsync()).ToDictionary(d => d.Id, StringComparer.Ordinal);
        foreach (var item in schedules)
        {
            if (token.IsCancellationRequested) break;
            DeviceScheduleData schedule;
            try { schedule = DeviceScheduleLogic.Parse(item.Data); }
            catch { continue; }
            var desired = DeviceScheduleLogic.DesiredState(schedule, now);
            if (desired is null) continue;
            if (!allDevices.TryGetValue(schedule.DeviceId, out var device)) continue;
            string? current = null;
            try
            {
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(device.State) ? "{}" : device.State);
                if (doc.RootElement.TryGetProperty("state", out var st) && st.ValueKind == JsonValueKind.String)
                    current = st.GetString();
            }
            catch { /* ignore */ }
            if (string.Equals(current, desired, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                await commands.ExecuteAsync(new ActionRequest(schedule.DeviceId, "state",
                    JsonSerializer.SerializeToElement(desired)), "device_schedule");
                log.LogInformation("Planning {Device}: {From} → {To}", schedule.DeviceId, current ?? "?", desired);
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Planning {Device}: commande refusée", schedule.DeviceId);
            }
        }
    }

    /// <summary>Une fois : Aquarium allumage 14:00 + extinction 22:00 → planning, scénarios archivés.</summary>
    private async Task MigrateAquariumSchedulesAsync()
    {
        var automations = await config.ListAsync("automation");
        var on = automations.FirstOrDefault(a => string.Equals(a.Data.GetProperty("name").GetString(), "Aquarium - allumage", StringComparison.Ordinal));
        var off = automations.FirstOrDefault(a => string.Equals(a.Data.GetProperty("name").GetString(), "Aquarium - extinction", StringComparison.Ordinal));
        if (on is null && off is null) return;

        string? deviceId = null;
        string? start = null;
        string? end = null;
        if (on is not null)
        {
            deviceId = on.Data.GetProperty("actions")[0].GetProperty("deviceId").GetString();
            start = on.Data.GetProperty("trigger").GetProperty("time").GetString();
        }
        if (off is not null)
        {
            deviceId ??= off.Data.GetProperty("actions")[0].GetProperty("deviceId").GetString();
            end = off.Data.GetProperty("trigger").GetProperty("time").GetString();
        }
        if (string.IsNullOrEmpty(deviceId) || string.IsNullOrEmpty(start) || string.IsNullOrEmpty(end)) return;

        var existing = (await config.ListAsync("device_schedule"))
            .FirstOrDefault(s => s.Data.TryGetProperty("deviceId", out var d) && d.GetString() == deviceId);
        if (existing is null)
        {
            var data = JsonSerializer.SerializeToElement(new
            {
                deviceId,
                enabled = true,
                windows = new[]
                {
                    new { days = new[] { 1, 2, 3, 4, 5, 6, 7 }, start, end, enabled = true }
                }
            });
            await config.SaveLocalAsync(null, new ConfigInput("device_schedule", data));
            log.LogInformation("Planning Aquarium migré sur {Device} ({Start}–{End})", deviceId, start, end);
        }

        foreach (var sc in new[] { on, off })
        {
            if (sc is null) continue;
            var name = sc.Data.GetProperty("name").GetString() ?? "Scénario";
            if (name.StartsWith("[archivé]", StringComparison.Ordinal)) continue;
            using var doc = JsonDocument.Parse(sc.Data.GetRawText());
            using var stream = new MemoryStream();
            await using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                foreach (var p in doc.RootElement.EnumerateObject())
                {
                    if (p.Name == "name") writer.WriteString("name", "[archivé] " + name);
                    else if (p.Name == "enabled") writer.WriteBoolean("enabled", false);
                    else p.WriteTo(writer);
                }
                writer.WriteEndObject();
            }
            var updated = JsonSerializer.Deserialize<JsonElement>(stream.ToArray());
            await config.SaveLocalAsync(sc.Id, new ConfigInput("automation", updated));
        }
    }
}

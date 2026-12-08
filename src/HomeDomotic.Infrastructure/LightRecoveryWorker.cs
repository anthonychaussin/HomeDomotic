using System.Text.Json;

namespace HomeDomotic.Infrastructure;

public sealed class LightRecoveryWorker(IConfigStore config, IDeviceStore devices, ZigbeeGateway gateway,
    CommandService commands, ILogger<LightRecoveryWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        if (!OperatingSystem.IsLinux()) return;
        var line = File.ReadLines("/proc/stat").First(s => s.StartsWith("btime ", StringComparison.Ordinal));
        var boot = DateTimeOffset.FromUnixTimeSeconds(long.Parse(line[6..]));
        // Fenêtre liée au démarrage du serveur (pas seulement au boot hôte) :
        // si Docker/DB arrivent tard après une coupure, on doit quand même restaurer.
        var started = DateTimeOffset.UtcNow;
        while (DateTimeOffset.UtcNow - started < TimeSpan.FromMinutes(5) && !token.IsCancellationRequested)
        {
            if (gateway.IsConnected)
                foreach (var device in await devices.GetDevicesAsync())
                {
                    try { await RestoreAsync(device.Id, boot, token); }
                    catch (Exception e) when (!token.IsCancellationRequested)
                    { log.LogWarning(e, "Reprise différée pour {Device}", device.Id); }
                }
            await Task.Delay(TimeSpan.FromSeconds(5), token);
        }
    }

    private async Task RestoreAsync(string id, DateTimeOffset boot, CancellationToken token)
    {
        var key = "local:boot-power:" + id;
        var target = await config.GetFactAsync(key);
        if (target is null || target.Value.GetProperty("boot").GetDateTimeOffset() != boot ||
            target.Value.TryGetProperty("done", out _) ||
            target.Value.GetProperty("state").GetString() is not ("ON" or "OFF")) return;
        var state = target.Value.GetProperty("state");
        async Task<bool> Current()
        {
            var intent = await config.GetFactAsync("local:power-intent:" + id);
            return intent is null || intent.Value.GetProperty("issued").GetDateTimeOffset() < boot;
        }
        if (await Current())
        {
            var power = await gateway.ReadAttributeAsync(id, "genOnOff", "onOff", token);
            var on = power.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number when power.TryGetInt32(out var n) && n is 0 or 1 => n == 1,
                _ => (bool?)null
            };
            if (on is null) return;
            if (on != state.ValueEquals("ON"))
                await commands.RestoreIfCurrentAsync(new(id, "state", state), Current);
        }
        await config.SetFactAsync(key, JsonSerializer.SerializeToElement(new { boot, state, done = true }));
    }
}

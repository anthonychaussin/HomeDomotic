using System.Diagnostics;
using System.Text.Json;

namespace HomeDomotic.Infrastructure;

/// <summary>Après un redémarrage du Pi, remet chaque lampe dans son état d’avant la coupure.</summary>
public sealed class LightRecoveryWorker(IConfigStore config, IDeviceStore devices, ZigbeeGateway gateway,
    CommandService commands, ILogger<LightRecoveryWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        if (!OperatingSystem.IsLinux() || !LightRecoveryRule.FollowsPiRestart(HostBoot.Uptime())) return;
        var boot = HostBoot.Id();
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < LightRecoveryRule.Window && !token.IsCancellationRequested)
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

    private async Task RestoreAsync(string id, string boot, CancellationToken token)
    {
        var key = "local:boot-power:" + id;
        if (await config.GetFactAsync(key) is not { } target || target.GetProperty("boot").GetString() != boot ||
            target.TryGetProperty("done", out _) ||
            target.GetProperty("state").GetString() is not ("ON" or "OFF")) return;
        var state = target.GetProperty("state");
        var before = target.GetProperty("intent").GetString();
        async Task<bool> Current() =>
            !LightRecoveryRule.Superseded(await config.GetFactAsync("local:power-intent:" + id), before);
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
            {
                await commands.RestoreIfCurrentAsync(new(id, "state", state), Current);
                return; // Relu au passage suivant : la reprise n’est close qu’une fois l’état constaté.
            }
        }
        await config.SetFactAsync(key, JsonSerializer.SerializeToElement(new { boot, state, done = true }));
    }
}

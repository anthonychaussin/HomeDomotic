using System.Text.Json;
namespace HomeDomotic.Infrastructure;

public sealed class RampWorker(IConfigStore config, CommandService commands, ILogger<RampWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                foreach (var ramp in await config.ActiveRampsAsync())
                {
                    var progress = (DateTimeOffset.UtcNow - ramp.StartedAt).TotalSeconds / ramp.DurationSeconds;
                    var step = Math.Clamp((int)Math.Floor(progress * ramp.Steps), 0, ramp.Steps);
                    if (step <= ramp.LastStep) continue;

                    try
                    {
                        if (ramp.Wake) await commands.ApplyWakeStepAsync(ramp, step);
                        else await commands.ExecuteAsync(new(ramp.DeviceId, "brightness", JsonSerializer.SerializeToElement(ramp.BrightnessAt(step))), "automation");
                        await config.MarkRampStepAsync(ramp.DeviceId, ramp.StartedAt, step);
                    }
                    catch (ArgumentException ex)
                    {
                        await config.FailRampAsync(ramp, ex.Message);
                        log.LogWarning(ex, "Rampe lumineuse impossible pour {DeviceId}", ramp.DeviceId);
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogWarning(ex, "Rampe lumineuse en attente de reprise"); }
            await Task.Delay(TimeSpan.FromSeconds(1), token);
        }
    }
}


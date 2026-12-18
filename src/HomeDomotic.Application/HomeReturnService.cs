using System.Text.Json;

namespace HomeDomotic.Application;

public sealed class HomeReturnService(IConfigStore config, IDeviceStore store)
{
    private readonly EastWindowProtection eastWindow = new(config, store);
    private sealed record Visit(DateTimeOffset Arrival, DateTimeOffset? MotionAt, DateTimeOffset? FinishedAt = null);
    private static string Key(string phone) => "return:" + phone;

    /// <summary>
    /// Arrivée en cours, détectée par la porte d’entrée (maison vide puis porte ouverte).
    /// Le téléphone n’est plus nécessaire : <paramref name="phone"/> ne sert que de clé de parcours.
    /// </summary>
    private async Task<DateTimeOffset?> CurrentArrivalAsync(string phone, DateTimeOffset at)
    {
        _ = phone;
        var f = await config.GetFactAsync(HomeArrivalRule.FactKey);
        DateTimeOffset? arrival = f is { ValueKind: JsonValueKind.Object } fact &&
            fact.TryGetProperty("at", out var atEl) && atEl.TryGetDateTimeOffset(out var parsed) ? parsed : null;
        return HomeArrivalRule.Current(arrival, at);
    }

    /// <summary>Appareil réseau (PC) vu en ligne à l’instant <paramref name="at"/> : depuis quand.</summary>
    private async Task<DateTimeOffset?> NetworkPresentSinceAsync(string networkDeviceId, DateTimeOffset at)
    {
        var f = await config.GetFactAsync("network:" + networkDeviceId);
        if (f is null || !f.Value.GetProperty("status").ValueEquals("present") ||
            !f.Value.TryGetProperty("presentSince", out var since) ||
            !f.Value.GetProperty("lastSeen").TryGetDateTimeOffset(out var seen) ||
            seen > at.AddSeconds(1) || seen < at.AddSeconds(-90)) return null;
        return since.GetDateTimeOffset();
    }

    public async Task<bool> PendingAsync(string phone, DateTimeOffset at, bool protect = false)
    {
        var visit = (await config.GetFactAsync(Key(phone)))?.Deserialize<Visit>(JsonSerializerOptions.Web);
        if (visit is null) return false;
        if (visit.MotionAt.HasValue) return protect && visit.MotionAt == at;
        return visit.Arrival <= at && at - visit.Arrival <= TimeSpan.FromMinutes(30) &&
            await CurrentArrivalAsync(phone, at) == visit.Arrival;
    }

    public async Task<bool> ArmAsync(string phone, AutomationEvent? e)
    {
        if (e?.Kind != HomeArrivalRule.EventKind || DateTimeOffset.UtcNow - e.At > TimeSpan.FromSeconds(60)) return false;
        var arrival = await CurrentArrivalAsync(phone, DateTimeOffset.UtcNow);
        if (arrival is null || (e.At - arrival.Value).Duration() > TimeSpan.FromSeconds(60)) return false;
        var prior = (await config.GetFactAsync(Key(phone)))?.Deserialize<Visit>(JsonSerializerOptions.Web);
        if (prior?.Arrival == arrival || prior?.FinishedAt >= e.At) return false;
        await config.SetFactAsync(Key(phone), JsonSerializer.SerializeToElement(new Visit(arrival.Value, null), JsonSerializerOptions.Web));
        return true;
    }

    public async Task<bool> ConsumeAsync(string phone, AutomationEvent? e)
    {
        if (e?.Kind != "device.changed" || DateTimeOffset.UtcNow - e.At > TimeSpan.FromSeconds(60) ||
            !await PendingAsync(phone, DateTimeOffset.UtcNow) || !await PendingAsync(phone, e.At)) return false;
        var arrival = await CurrentArrivalAsync(phone, DateTimeOffset.UtcNow);
        if (arrival is null) return false;
        await config.SetFactAsync(Key(phone), JsonSerializer.SerializeToElement(new Visit(arrival.Value, e.At), JsonSerializerOptions.Web));
        return true;
    }

    public async Task<bool> ComputerReadyAsync(string phone, AutomationEvent e)
    {
        if (e.Kind != "network.enter" || !e.Payload.TryGetProperty("lastAbsentCheck", out var sample) ||
            sample.ValueKind != JsonValueKind.String || !sample.TryGetDateTimeOffset(out var absent)) return false;
        var visit = (await config.GetFactAsync(Key(phone)))?.Deserialize<Visit>(JsonSerializerOptions.Web);
        if (visit?.MotionAt is not DateTimeOffset motion || visit.FinishedAt is not null ||
            absent < motion || absent >= e.At || e.At - visit.Arrival > TimeSpan.FromMinutes(30)) return false;
        return await CurrentArrivalAsync(phone, e.At) == visit.Arrival;
    }

    public async Task<bool> FinishAsync(string phone, AutomationEvent e)
    {
        if (DateTimeOffset.UtcNow - e.At > TimeSpan.FromSeconds(60) || !await ComputerReadyAsync(phone, e)) return false;
        var visit = (await config.GetFactAsync(Key(phone)))?.Deserialize<Visit>(JsonSerializerOptions.Web);
        if (visit is null || await CurrentArrivalAsync(phone, DateTimeOffset.UtcNow) != visit.Arrival) return false;
        var pc = e.Payload.GetProperty("networkDeviceId").GetString()!;
        var online = await NetworkPresentSinceAsync(pc, DateTimeOffset.UtcNow);
        if (online is null || (online.Value - e.At).Duration() > TimeSpan.FromSeconds(60)) return false;
        await config.SetFactAsync(Key(phone), JsonSerializer.SerializeToElement(visit with { FinishedAt = e.At }, JsonSerializerOptions.Web));
        return true;
    }

    public Task CancelAsync(string phone) => config.SetFactAsync(Key(phone),
        JsonSerializer.SerializeToElement(new Visit(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow), JsonSerializerOptions.Web));

    public async Task<bool> CanOpenAsync(string phone, string coverId, DateTimeOffset at)
    {
        var arrival = await CurrentArrivalAsync(phone, at);
        var sun = await config.GetFactAsync("sun");
        if (arrival is null || sun is null || at < sun.Value.GetProperty("sunrise").GetDateTimeOffset() ||
            at >= sun.Value.GetProperty("sunset").GetDateTimeOffset()) return false;
        if (await eastWindow.BlocksAsync(coverId, at, sun.Value.GetProperty("sunrise").GetDateTimeOffset(),
            sun.Value.GetProperty("sunset").GetDateTimeOffset())) return false;
        var mode = (await config.ListAsync("mode")).FirstOrDefault();
        if (mode?.Data.GetProperty("value").ValueEquals("away") == true) return false;
        var cover = (await store.GetDevicesAsync()).FirstOrDefault(d => d.Id == coverId);
        if (cover is not { Availability: "online", StateFresh: true }) return false;
        using var state = JsonDocument.Parse(cover.State);
        return state.RootElement.TryGetProperty("position", out var p) && p.ValueKind == JsonValueKind.Number &&
            p.TryGetDouble(out var position) && position is > 0 and <= 100 &&
            !await store.CoverOverriddenSinceAsync(coverId, arrival.Value);
    }
}

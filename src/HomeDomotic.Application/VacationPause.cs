using System.Text.Json;
using HomeDomotic.Domain;

namespace HomeDomotic.Application;

/// <summary>
/// Pause « vacances » : fait runtime <c>vacation-pause</c> (scripts) OU config <c>mode</c> = <c>vacation</c>
/// (choisi depuis l'app ou le web). Les deux suspendent pièce courante et automatisations.
/// </summary>
public static class VacationPause
{
    public static bool IsActive(JsonElement? fact, IEnumerable<ConfigItem> modes)
    {
        if (fact is { } f)
        {
            if (f.ValueKind == JsonValueKind.True) return true;
            if (f.ValueKind == JsonValueKind.Object && f.TryGetProperty("active", out var active) &&
                active.ValueKind == JsonValueKind.True) return true;
        }
        var mode = modes.FirstOrDefault(m => !m.Deleted);
        return mode is not null && mode.Data.ValueKind == JsonValueKind.Object &&
               mode.Data.TryGetProperty("value", out var value) && value.ValueEquals("vacation");
    }

    public static async Task<bool> IsActiveAsync(IConfigStore config) =>
        IsActive(await config.GetFactAsync(CurrentRoomService.VacationPauseFactKey), await config.ListAsync("mode"));
}

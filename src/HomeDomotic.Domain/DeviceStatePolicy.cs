using System.Text.Json;
using System.Text.Json.Nodes;

namespace HomeDomotic.Domain;

public static class DeviceStatePolicy
{
    public static string EffectiveState(string reportedState, string? role, string availability, bool stateFresh)
    {
        if (role != "light" || availability != "offline" && stateFresh) return reportedState;
        var state = JsonNode.Parse(reportedState)?.AsObject() ?? new JsonObject();
        state["state"] = "OFF";
        return state.ToJsonString();
    }

    public static bool ReportedPlainLightOn(JsonElement previous, JsonElement report)
    {
        if (!previous.TryGetProperty("state", out var before) || before.ValueKind != JsonValueKind.String || !before.ValueEquals("OFF") ||
            !report.TryGetProperty("state", out var after) || after.ValueKind != JsonValueKind.String || !after.ValueEquals("ON")) return false;
        foreach (var property in new[] { "color", "color_temp", "color_mode" })
            if (report.TryGetProperty(property, out var next) &&
                (!previous.TryGetProperty(property, out var last) || !JsonElement.DeepEquals(last, next))) return false;
        return true;
    }

    public static int? DefaultWhiteMired(DateTimeOffset at, DateTimeOffset sunrise, DateTimeOffset sunset, DeviceCapability? capability)
    {
        if (capability is not { Property: "color_temp", CanWrite: true, Minimum: >= 1, Maximum: >= 1 } ||
            capability.Maximum < capability.Minimum) return null;
        var target = capability.Maximum.Value;
        if (at >= sunrise.AddMinutes(-30) && at < sunrise.AddMinutes(90)) target = 286;
        else if (at >= sunrise.AddMinutes(90) && at < sunset.AddMinutes(-90)) target = 222;
        else if (at >= sunset.AddMinutes(-90) && at < sunset.AddMinutes(60)) target = 370;
        return (int)Math.Round(Math.Clamp(target, capability.Minimum.Value, capability.Maximum.Value));
    }

    public static bool PowerProbablyCut(string? role, string availability) =>
        role == "light" && availability == "offline";

    public static StateChange? Change(string before, string after)
    {
        using var previous = JsonDocument.Parse(before);
        using var current = JsonDocument.Parse(after);
        return JsonElement.DeepEquals(previous.RootElement, current.RootElement)
            ? null : new(previous.RootElement.Clone(), current.RootElement.Clone());
    }
}

using System.Text.Json;

namespace HomeDomotic.Domain;

public sealed record AutomationRule(
    string Name, bool Enabled, IReadOnlyList<AutomationTrigger> Triggers, AutomationCondition Conditions,
    IReadOnlyList<AutomationAction> Actions, ThermalPlan? ThermalPlan)
{
    /// <summary>Premier déclencheur — compatibilité avec l’ancien champ unique <c>trigger</c>.</summary>
    public AutomationTrigger Trigger => Triggers[0];

    public static AutomationRule Parse(JsonElement data)
    {
        ConfigValidator.Validate("automation", data);
        IReadOnlyList<AutomationTrigger> triggers =
            data.TryGetProperty("triggers", out var many) && many.ValueKind == JsonValueKind.Array
                ? [.. many.EnumerateArray().Select(AutomationTrigger.Parse)]
                : [AutomationTrigger.Parse(data.GetProperty("trigger"))];
        return new(ConfigValidator.String(data, "name"), data.GetProperty("enabled").GetBoolean(),
            triggers,
            data.TryGetProperty("conditions", out var c) ? AutomationCondition.Parse(c) : new AllCondition([]),
            [.. data.GetProperty("actions").EnumerateArray().Select(AutomationAction.Parse)],
                data.TryGetProperty("thermalPlan", out var p) ? new ThermalPlan(p.GetProperty("indoorSensorId").GetString()!, p.GetProperty("targetC").GetDouble(), p.GetProperty("minutesPerDegree").GetDouble(), p.GetProperty("outdoorPenaltyMinutesPerDegree").GetDouble(), p.GetProperty("desiredTime").GetString()!) : null);
    }
}

public sealed record AutomationTrigger(string Kind, string? DeviceId, string? Property, string? Operator,
    JsonElement? Value, string? NetworkDeviceId, string? Time, string? Profile, int OffsetMinutes)
{
    public static AutomationTrigger Parse(JsonElement data) => new(
        ConfigValidator.String(data, "kind"), Text(data, "deviceId"), Text(data, "property"), Text(data, "operator"),
        data.TryGetProperty("value", out var value) ? value.Clone() : null, Text(data, "networkDeviceId"),
        Text(data, "time"), Text(data, "profile"), data.TryGetProperty("offsetMinutes", out var offset) ? offset.GetInt32() : 0);
    internal static string? Text(JsonElement data, string name) => data.TryGetProperty(name, out var value) ? value.GetString() : null;
}

public abstract record AutomationCondition
{
    public static AutomationCondition Parse(JsonElement data)
    {
        if (data.TryGetProperty("all", out var all)) return new AllCondition([.. all.EnumerateArray().Select(Parse)]);
        if (data.TryGetProperty("any", out var any)) return new AnyCondition([.. any.EnumerateArray().Select(Parse)]);
        if (data.TryGetProperty("not", out var negated)) return new NotCondition(Parse(negated));
        return new PredicateCondition(ConfigValidator.String(data, "kind"), AutomationTrigger.Text(data, "deviceId"),
            AutomationTrigger.Text(data, "property"), AutomationTrigger.Text(data, "operator"),
            data.TryGetProperty("value", out var value) ? value.Clone() : null,
            AutomationTrigger.Text(data, "roomId"), AutomationTrigger.Text(data, "networkDeviceId"),
            data.TryGetProperty("sinceSunrise", out var flag) && flag.ValueKind == JsonValueKind.True,
            AutomationTrigger.Text(data, "start"), AutomationTrigger.Text(data, "end"), AutomationTrigger.Text(data, "sessionId"), AutomationTrigger.Text(data, "sensorId"),
            data.TryGetProperty("allowSun", out var sun) && sun.ValueKind == JsonValueKind.True);
    }
}
public sealed record AllCondition(IReadOnlyList<AutomationCondition> Children) : AutomationCondition;
public sealed record AnyCondition(IReadOnlyList<AutomationCondition> Children) : AutomationCondition;
public sealed record NotCondition(AutomationCondition Inner) : AutomationCondition;
public sealed record PredicateCondition(string Kind, string? DeviceId, string? Property, string? Operator,
    JsonElement? Value, string? RoomId, string? NetworkDeviceId, bool SinceSunrise, string? Start, string? End, string? SessionId = null, string? SensorId = null, bool AllowSun = false) : AutomationCondition;

public sealed record AutomationAction(string Kind, string? DeviceId, string? Property, JsonElement? Value,
    string? RoomId, string? State, int? From, int? To, int? Minutes, string? SessionId = null, string? NetworkDeviceId = null, string? SensorId = null, bool AllowSun = false,
    string? AwaitKind = null, string? OnTimeout = null, string? Operator = null,
    AutomationCondition? When = null, IReadOnlyList<AutomationTrigger>? AwaitAny = null)
{
    public const string EventDeviceId = "$event";

    public static AutomationAction Parse(JsonElement data) => new(ConfigValidator.String(data, "kind"),
        AutomationTrigger.Text(data, "deviceId"), AutomationTrigger.Text(data, "property"),
        data.TryGetProperty("value", out var value) ? value.Clone() : null, AutomationTrigger.Text(data, "roomId"),
        AutomationTrigger.Text(data, "state"), Number(data, "from"), Number(data, "to"),
        Number(data, "timeoutMinutes") ?? Number(data, "minutes") ?? Number(data, "seconds"), AutomationTrigger.Text(data, "sessionId"), AutomationTrigger.Text(data, "networkDeviceId"),
        AutomationTrigger.Text(data, "sensorId"), data.TryGetProperty("allowSun", out var sun) && sun.ValueKind == JsonValueKind.True,
        AutomationTrigger.Text(data, "awaitKind"), AutomationTrigger.Text(data, "onTimeout"), AutomationTrigger.Text(data, "operator"),
        data.TryGetProperty("when", out var when) ? AutomationCondition.Parse(when)
            : data.TryGetProperty("if", out var iff) ? AutomationCondition.Parse(iff) : null,
        data.TryGetProperty("awaitAny", out var any) && any.ValueKind == JsonValueKind.Array
            ? [.. any.EnumerateArray().Select(AutomationTrigger.Parse)] : null);
    private static int? Number(JsonElement data, string name) => data.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : null;

    public IReadOnlyList<AutomationTrigger> AwaitTriggers()
    {
        if (AwaitAny is { Count: > 0 }) return AwaitAny;
        if (!string.IsNullOrWhiteSpace(AwaitKind))
            return [AsAwaitTrigger()];
        return [];
    }

    public AutomationTrigger AsAwaitTrigger() => new(
        AwaitKind ?? "", DeviceId, Property, Operator, Value, NetworkDeviceId, null, null, 0);

    public string? ResolveDeviceId(AutomationEvent? e)
    {
        if (DeviceId is null) return null;
        if (DeviceId != EventDeviceId) return DeviceId;
        if (e?.Payload.TryGetProperty("deviceId", out var id) == true && id.ValueKind == JsonValueKind.String)
            return id.GetString();
        return null;
    }
}

public sealed record ThermalPlan(string IndoorSensorId, double TargetC, double MinutesPerDegree,
    double OutdoorPenaltyMinutesPerDegree, string DesiredTime);


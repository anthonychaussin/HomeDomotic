using System.Text.Json;
namespace HomeDomotic.Domain;

public static class ScenarioEvaluator
{
    public static bool ValidOperator(string? value) => value is "eq" or "gt" or "gte" or "lt" or "lte";
    public static bool Matches(JsonElement actual, string op, JsonElement expected)
    {
        if (op == "eq") return JsonElement.DeepEquals(actual, expected);
        if (actual.ValueKind != JsonValueKind.Number || expected.ValueKind != JsonValueKind.Number ||
            !actual.TryGetDouble(out var a) || !expected.TryGetDouble(out var b)) return false;
        return op switch { "gt" => a > b, "gte" => a >= b, "lt" => a < b, "lte" => a <= b, _ => false };
    }
    public static bool Entered(Scenario scenario, JsonElement previous, JsonElement current) =>
        current.TryGetProperty(scenario.TriggerProperty, out var now) &&
        previous.TryGetProperty(scenario.TriggerProperty, out var before) &&
        !Matches(before, scenario.TriggerOperator, scenario.TriggerValue) &&
        Matches(now, scenario.TriggerOperator, scenario.TriggerValue);
}


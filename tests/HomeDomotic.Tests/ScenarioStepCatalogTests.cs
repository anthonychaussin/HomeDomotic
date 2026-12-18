using System.Text.Json;
using System.Text.Json.Nodes;
using HomeDomotic.Domain;
using Xunit;

namespace HomeDomotic.Tests;

/// <summary>
/// Parité entre le catalogue partagé <c>shared/scenario-steps.json</c> (éditeurs web/Android)
/// et ce que le moteur accepte réellement (<see cref="ConfigValidator"/>).
/// </summary>
public sealed class ScenarioStepCatalogTests
{
    private static readonly string Guid1 = "11111111-1111-1111-1111-111111111111";

    private static JsonObject Catalog()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "shared", "scenario-steps.json"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return JsonNode.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "shared", "scenario-steps.json")))!.AsObject();
    }

    private static IEnumerable<string> Keys(JsonObject catalog, string section) =>
        catalog[section]!.AsObject().Select(p => p.Key);

    [Theory]
    [InlineData("triggers")]
    [InlineData("conditions")]
    [InlineData("actions")]
    public void CatalogCoversExactlyTheKindsTheEngineAccepts(string section)
    {
        var expected = section switch
        {
            "triggers" => ConfigValidator.TriggerKinds,
            "conditions" => ConfigValidator.ConditionKinds,
            _ => ConfigValidator.ActionKinds,
        };
        var catalog = Keys(Catalog(), section).ToHashSet();
        Assert.Empty(expected.Except(catalog));
        Assert.Empty(catalog.Except(expected));
    }

    [Fact]
    public void ServedCopiesMatchSharedCatalog()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "shared", "scenario-steps.json"))) dir = dir.Parent;
        var shared = File.ReadAllText(Path.Combine(dir!.FullName, "shared", "scenario-steps.json"));
        foreach (var copy in new[] { "src/HomeDomotic.Server/wwwroot/scenario-steps.json", "android/app/src/main/assets/scenario-steps.json" })
            Assert.True(shared == File.ReadAllText(Path.Combine(dir.FullName, copy)),
                $"{copy} n’est pas synchronisé : lancer scripts/sync-labels.ps1");
    }

    public static TheoryData<string, string> AllSteps()
    {
        var data = new TheoryData<string, string>();
        var catalog = Catalog();
        foreach (var section in new[] { "triggers", "conditions", "actions" })
            foreach (var kind in Keys(catalog, section)) data.Add(section, kind);
        return data;
    }

    /// <summary>Une étape remplie avec les valeurs par défaut du catalogue doit être acceptée par le moteur.</summary>
    [Theory]
    [MemberData(nameof(AllSteps))]
    public void CatalogDefaultsProduceAValidScenario(string section, string kind)
    {
        var catalog = Catalog();
        var step = SampleStep(catalog, section, kind);
        JsonObject trigger = new() { ["kind"] = "manual.only" };
        JsonNode conditions = new JsonObject { ["all"] = new JsonArray() };
        JsonArray actions = [new JsonObject { ["kind"] = "home.lights.off" }];
        if (section == "triggers") trigger = step;
        else if (section == "conditions") conditions = new JsonObject { ["all"] = new JsonArray(step) };
        else
        {
            actions = [step];
            if (kind == "room.regulate_lux")
                trigger = new JsonObject { ["kind"] = "sensor.lux", ["deviceId"] = step["sensorId"]!.GetValue<string>() };
        }
        var scenario = new JsonObject
        {
            ["schemaVersion"] = 1, ["name"] = "Test " + kind, ["enabled"] = true,
            ["triggers"] = new JsonArray(trigger), ["conditions"] = conditions, ["actions"] = actions,
        };
        var element = JsonSerializer.SerializeToElement(scenario);
        ConfigValidator.Validate("automation", element);
        AutomationRule.Parse(element);
    }

    private static JsonObject SampleStep(JsonObject catalog, string section, string kind)
    {
        var def = catalog[section]![kind]!.AsObject();
        var step = new JsonObject { ["kind"] = kind };
        foreach (var field in def["fields"]!.AsArray().Select(f => f!.AsObject()))
        {
            var key = field["key"]!.GetValue<string>();
            var type = field["type"]!.GetValue<string>();
            var fallback = field["default"]?.DeepClone();
            switch (type)
            {
                case "device": step[key] = "0x00158d0001a2b3c4"; break;
                case "room": case "network": case "session": step[key] = Guid1; break;
                case "compare":
                    step["property"] = "state"; step["operator"] = "eq"; step["value"] = "ON"; break;
                case "weatherCompare":
                    step["property"] = "temperature_2m"; step["operator"] = "lt"; step["value"] = 10; break;
                case "command":
                    step["property"] = "state"; step["value"] = "ON"; break;
                case "awaitEvents":
                    step["awaitKind"] = "network.enter"; step["networkDeviceId"] = Guid1; break;
                case "number": case "level": case "offset":
                    step[key] = fallback ?? field["min"]!.DeepClone(); break;
                case "time": step[key] = fallback ?? "12:00"; break;
                case "text": step[key] = "Message"; break;
                case "bool": step[key] = fallback ?? false; break;
                case "enum":
                    var options = field["options"]?.AsArray() ?? catalog["optionSets"]?[field["optionsRef"]?.GetValue<string>() ?? ""]?.AsArray();
                    step[key] = fallback ?? options?[0]?["value"]?.DeepClone() ?? "network.enter";
                    break;
                default: throw new InvalidOperationException($"Type de champ inconnu : {type} ({kind}.{key})");
            }
        }
        return step;
    }
}

using System.Text.Json;
using HomeDomotic.Domain;
using HomeDomotic.Infrastructure;
using Xunit;

namespace HomeDomotic.Tests;

public sealed class ZigbeeDiscoveryTests
{
    private static JsonElement LoadFixture()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "z2m-bridge-devices.json");
        if (!File.Exists(path))
            path = Path.GetFullPath(Path.Combine("fixtures", "z2m-bridge-devices.json"));
        if (!File.Exists(path))
            path = Path.GetFullPath(Path.Combine("..", "..", "..", "fixtures", "z2m-bridge-devices.json"));
        return JsonDocument.Parse(File.ReadAllText(path)).RootElement.Clone();
    }

    private static List<ZigbeeInventoryEntry> ParseAll(JsonElement root) =>
        root.EnumerateArray()
            .Select(el => ZigbeeCapabilityMapper.TryParseInventoryEntry(el))
            .Where(e => e is not null)
            .Select(e => e!)
            .ToList();

    [Fact]
    public void CoverWithPositionIsCoverAndExposesWritablePosition()
    {
        var entry = ParseAll(LoadFixture()).Single(e => e.IeeeAddress.EndsWith("0001"));
        Assert.Equal(DeviceTypeCatalog.Cover, entry.Classification.TypeId);
        Assert.False(entry.Classification.NeedsReview);
        Assert.Equal("MOT-C1ZxxC/F", entry.Classification.MatchedModelKey);
        Assert.Contains("Catalogue modèles", entry.Classification.Reason);
        Assert.Contains(entry.Capabilities, c => c.Property == "position" && c.CanWrite);
        Assert.Contains(entry.Capabilities, c => c.Property == "state" && c.CanWrite &&
            c.Values!.Contains("OPEN") && c.Values.Contains("STOP"));
    }

    [Fact]
    public void NousA7ZExposesWritableIndicatorModeAsVoyantSetting()
    {
        var entry = ParseAll(LoadFixture()).Single(e => e.FriendlyName == "aquarium-nous");
        Assert.Equal(DeviceTypeCatalog.Switch, entry.Classification.TypeId);
        var led = Assert.Single(entry.Capabilities, c => c.Property == "indicator_mode");
        Assert.True(led.CanWrite);
        Assert.Equal(["off", "off/on", "on/off", "on"], led.Values);
        var device = new Device(entry.IeeeAddress, entry.FriendlyName,
            """{"state":"ON","indicator_mode":"off/on"}""",
            DateTimeOffset.UtcNow, Capabilities: entry.Capabilities,
            DiscoveredTypeId: entry.Classification.TypeId);
        var profile = DeviceProfileResolver.Resolve(device);
        var voyant = Assert.Single(profile.Settings, s => s.Property == "indicator_mode" && s.Write);
        Assert.Equal("Voyant", voyant.Label);
        Assert.Equal("enum", voyant.Ui);
        Assert.Contains(profile.ScenarioOptions!, o =>
            o.Slot == "action" && o.Property == "indicator_mode" && o.Label == "Voyant");
    }

    [Fact]
    public void KnownHouseModelsResolveFromCatalog()
    {
        var all = ParseAll(LoadFixture());
        Assert.Equal(DeviceTypeCatalog.Switch, all.Single(e => e.FriendlyName == "aquarium-nous").Classification.TypeId);
        Assert.Equal("A7Z", all.Single(e => e.FriendlyName == "aquarium-nous").Classification.MatchedModelKey);
        Assert.Equal(DeviceTypeCatalog.ClimateSensor, all.Single(e => e.FriendlyName == "capteur-sonoff").Classification.TypeId);
        Assert.Equal(DeviceTypeCatalog.Presence, all.Single(e => e.FriendlyName == "radar-hobeian").Classification.TypeId);
        Assert.Equal(DeviceTypeCatalog.Meter, all.Single(e => e.FriendlyName == "linky").Classification.TypeId);
        Assert.Equal(DeviceTypeCatalog.Remote, all.Single(e => e.FriendlyName == "telecommande-profalux").Classification.TypeId);
    }

    [Fact]
    public void CatalogConflictWithExposesNeedsReview()
    {
        var entry = ParseAll(LoadFixture()).Single(e => e.FriendlyName == "conflit-modele-prise");
        Assert.Equal(DeviceTypeCatalog.Unverified, entry.Classification.TypeId);
        Assert.True(entry.Classification.NeedsReview);
        Assert.Equal("A7Z", entry.Classification.MatchedModelKey);
        Assert.Contains("Conflit", entry.Classification.Reason);
        // Même avec modèle connu : aucune commande inventée (pas d’ON/OFF wrable).
        var device = new Device(entry.IeeeAddress, entry.FriendlyName, "{}", DateTimeOffset.UtcNow,
            Capabilities: entry.Capabilities, DiscoveredTypeId: entry.Classification.TypeId, NeedsReview: true);
        Assert.Empty(DeviceProfileResolver.Resolve(device).Controls);
    }

    [Fact]
    public void ManualRoleBeatsCatalogModel()
    {
        var caps = Array.Empty<DeviceCapability>();
        var model = new ZigbeeModelIdentity("A7Z", "A7Z", "NOUS");
        var asRemote = DeviceClassifier.Classify(caps, [], manualRole: "remote", model: model);
        Assert.Equal(DeviceTypeCatalog.Remote, asRemote.TypeId);
        Assert.False(asRemote.NeedsReview);
        Assert.Null(asRemote.MatchedModelKey);
    }

    [Fact]
    public void ModelCatalogLookupFallsBackToModelIdAndManufacturer()
    {
        var byDef = DeviceModelCatalog.Find(new ZigbeeModelIdentity("SNZB-02P", null, "SONOFF"));
        Assert.NotNull(byDef);
        Assert.Equal(DeviceTypeCatalog.ClimateSensor, byDef!.TypeId);

        var byMid = DeviceModelCatalog.Find(new ZigbeeModelIdentity(null, "ZG-204ZK", "HOBEIAN"));
        Assert.NotNull(byMid);
        Assert.Equal(DeviceTypeCatalog.Presence, byMid!.TypeId);

        var byAlt = DeviceModelCatalog.Find(new ZigbeeModelIdentity("MOT-C1ZxxC_F", "MOT-C1ZxxC_F", "Profalux"));
        Assert.NotNull(byAlt);
        Assert.True(byAlt!.CoverUsesClosureScale);
    }

    [Fact]
    public void CoverWithoutPositionStillCoverWithoutPositionCapability()
    {
        var entry = ParseAll(LoadFixture()).Single(e => e.FriendlyName == "volet-sans-position");
        Assert.Equal(DeviceTypeCatalog.Cover, entry.Classification.TypeId);
        Assert.DoesNotContain(entry.Capabilities, c => c.Property == "position");
        Assert.Contains(entry.Capabilities, c => c.Property == "state" && c.CanWrite);
    }

    [Fact]
    public void DimmableLightExposesBrightnessNotReadonlyTemperatureAsControl()
    {
        var entry = ParseAll(LoadFixture()).Single(e => e.FriendlyName == "ampoule-salon");
        Assert.Equal(DeviceTypeCatalog.Light, entry.Classification.TypeId);
        Assert.True(entry.Capabilities.Single(c => c.Property == "brightness").CanWrite);
        Assert.False(entry.Capabilities.Single(c => c.Property == "temperature").CanWrite);
        var device = new Device("0xaabbccddeeff0003", "ampoule", "{\"state\":\"ON\",\"brightness\":100,\"temperature\":35}",
            DateTimeOffset.UtcNow, Capabilities: entry.Capabilities, DiscoveredTypeId: entry.Classification.TypeId);
        var profile = DeviceProfileResolver.Resolve(device);
        Assert.Contains(profile.Controls, c => c.Property == "brightness" && c.Write);
        Assert.DoesNotContain(profile.Controls, c => c.Property == "temperature");
    }

    [Fact]
    public void AmbiguousOnOffNeedsReview()
    {
        var entry = ParseAll(LoadFixture()).Single(e => e.FriendlyName == "prise-ou-interrupteur");
        Assert.Equal(DeviceTypeCatalog.Unverified, entry.Classification.TypeId);
        Assert.True(entry.Classification.NeedsReview);
    }

    [Fact]
    public void RemoteIsRemoteAndActionIsNotWritable()
    {
        var entry = ParseAll(LoadFixture()).Single(e => e.FriendlyName == "telecommande-1");
        Assert.Equal(DeviceTypeCatalog.Remote, entry.Classification.TypeId);
        Assert.Contains(entry.Capabilities, c => c.Property == "action" && !c.CanWrite);
        var device = new Device(entry.IeeeAddress, entry.FriendlyName, "{}", DateTimeOffset.UtcNow,
            Capabilities: entry.Capabilities, DiscoveredTypeId: entry.Classification.TypeId);
        var profile = DeviceProfileResolver.Resolve(device);
        Assert.Empty(profile.Controls);
        Assert.True(profile.HideFromHome);
    }

    [Fact]
    public void MultichannelKeepsSeparateStateProperties()
    {
        var entry = ParseAll(LoadFixture()).Single(e => e.FriendlyName == "double-prise");
        Assert.Contains(entry.Capabilities, c => c.Property == "state_l1" && c.CanWrite && c.Endpoint == "l1");
        Assert.Contains(entry.Capabilities, c => c.Property == "state_l2" && c.CanWrite && c.Endpoint == "l2");
        Assert.Contains(entry.Capabilities, c => c.Property == "power" && !c.CanWrite);
    }

    [Fact]
    public void ReconcilerUsesIeeeAsStableIdAndIgnoresEmptyInventory()
    {
        Assert.Empty(DeviceInventoryReconciler.Plan([], [new KnownDeviceKey("old", "0xaabb", "old")]));

        var entries = ParseAll(LoadFixture());
        var intents = DeviceInventoryReconciler.Plan(entries, []);
        Assert.All(intents, i => Assert.StartsWith("0x", i.Id));
        Assert.Contains(intents, i => i.Id == "0xaabbccddeeff0001" && i.IsNew);
        Assert.DoesNotContain(intents, i => i.MqttName == "Coordinator");
    }

    [Fact]
    public void RenameKeepsExistingIdWhenFriendlyNameWasHistoricalKey()
    {
        var entries = ParseAll(LoadFixture());
        // Appareil déjà connu sous l’ancien friendly_name ; l’IEEE arrive ensuite.
        var known = new[] { new KnownDeviceKey("volet-salon", null, "volet-salon") };
        var renamed = entries.Select(e =>
            e.FriendlyName == "volet-salon"
                ? e with { FriendlyName = "Volet Salon Renomme" }
                : e).ToList();
        // Friendly name change but we still match via ieee once stored; first pass matches by id==old friendly
        var first = DeviceInventoryReconciler.Plan(
            entries.Where(e => e.FriendlyName == "volet-salon").ToList(), known);
        Assert.Single(first);
        Assert.Equal("volet-salon", first[0].Id);
        Assert.False(first[0].IsNew);

        // Après upsert ieee connu : renommage Z2M ne crée pas de doublon
        var knownAfter = new[] { new KnownDeviceKey("volet-salon", "0xaabbccddeeff0001", "volet-salon") };
        var second = DeviceInventoryReconciler.Plan(
            renamed.Where(e => e.IeeeAddress.EndsWith("0001")).ToList(), knownAfter);
        Assert.Single(second);
        Assert.Equal("volet-salon", second[0].Id);
        Assert.Equal("Volet Salon Renomme", second[0].MqttName);
        Assert.False(second[0].IsNew);
    }

    [Fact]
    public void ManualRoleOverridesDiscoveredUnverified()
    {
        var entry = ParseAll(LoadFixture()).Single(e => e.FriendlyName == "prise-ou-interrupteur");
        var asPlug = DeviceClassifier.Classify(entry.Capabilities, entry.ExposeTypes, manualRole: "plug");
        Assert.Equal(DeviceTypeCatalog.Switch, asPlug.TypeId);
        Assert.False(asPlug.NeedsReview);

        var device = new Device(entry.IeeeAddress, entry.FriendlyName, "{\"state\":\"ON\"}", DateTimeOffset.UtcNow,
            Capabilities: entry.Capabilities, DiscoveredTypeId: DeviceTypeCatalog.Unverified, NeedsReview: true);
        var profile = DeviceProfileResolver.Resolve(device, role: "plug");
        Assert.Equal(DeviceTypeCatalog.Switch, profile.TypeId);
        Assert.False(profile.NeedsReview);
    }

    [Fact]
    public void UnverifiedWithoutCapabilitiesHasNoInventedControls()
    {
        var device = new Device("0xdead", "inconnu", "{\"state\":\"ON\"}", DateTimeOffset.UtcNow,
            Capabilities: [], DiscoveredTypeId: DeviceTypeCatalog.Unverified, NeedsReview: true);
        var profile = DeviceProfileResolver.Resolve(device);
        Assert.Equal(DeviceTypeCatalog.Unverified, profile.TypeId);
        Assert.Empty(profile.Controls);
        Assert.True(profile.NeedsReview);
        Assert.Contains("À vérifier", profile.Summary);
    }

    [Fact]
    public void CoordinatorIsSkipped()
    {
        var entries = ParseAll(LoadFixture());
        Assert.DoesNotContain(entries, e => e.FriendlyName == "Coordinator");
    }
}

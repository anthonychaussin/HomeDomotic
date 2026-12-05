namespace HomeDomotic.Domain;

/// <summary>Appareil tel que décrit par l’inventaire Zigbee2MQTT (bridge/devices), sans I/O.</summary>
public sealed record ZigbeeInventoryEntry(
    string IeeeAddress,
    string FriendlyName,
    string? ModelId,
    IReadOnlyList<DeviceCapability> Capabilities,
    IReadOnlyList<string> ExposeTypes,
    ClassificationResult Classification,
    ZigbeeModelIdentity? Model = null);

/// <summary>Appareil déjà connu localement (pour matching IEEE / mqtt).</summary>
public sealed record KnownDeviceKey(string Id, string? IeeeAddress, string? MqttName);

/// <summary>Action de réconciliation : upsert seulement — jamais de suppression ici.</summary>
public sealed record DeviceUpsertIntent(
    string Id,
    string DisplayName,
    string MqttName,
    string IeeeAddress,
    string? ModelId,
    IReadOnlyList<DeviceCapability> Capabilities,
    string DiscoveredTypeId,
    bool NeedsReview,
    bool IsNew);

/// <summary>
/// Réconciliation inventaire Z2M → intentions d’upsert.
/// Identifiant stable = IEEE. Ne propose jamais de suppression (broker down / inventaire vide).
/// </summary>
public static class DeviceInventoryReconciler
{
    public static IReadOnlyList<DeviceUpsertIntent> Plan(
        IReadOnlyList<ZigbeeInventoryEntry> inventory,
        IReadOnlyList<KnownDeviceKey> known)
    {
        // Inventaire vide ou absent → aucun changement (surtout pas de purge).
        if (inventory.Count == 0) return [];

        var byIeee = known
            .Where(k => !string.IsNullOrWhiteSpace(k.IeeeAddress))
            .GroupBy(k => NormalizeIeee(k.IeeeAddress!), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var byId = known.ToDictionary(k => k.Id, StringComparer.OrdinalIgnoreCase);
        var byMqtt = known
            .Where(k => !string.IsNullOrWhiteSpace(k.MqttName))
            .GroupBy(k => k.MqttName!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        var intents = new List<DeviceUpsertIntent>();
        foreach (var entry in inventory)
        {
            var ieee = NormalizeIeee(entry.IeeeAddress);
            if (string.IsNullOrWhiteSpace(ieee) || !Validation.ValidId(ieee)) continue;
            if (string.IsNullOrWhiteSpace(entry.FriendlyName) || !Validation.ValidId(entry.FriendlyName)) continue;

            KnownDeviceKey? match = null;
            var isNew = true;
            if (byIeee.TryGetValue(ieee, out var viaIeee))
            {
                match = viaIeee;
                isNew = false;
            }
            else if (byId.TryGetValue(ieee, out var viaIdIeee))
            {
                match = viaIdIeee;
                isNew = false;
            }
            else if (byId.TryGetValue(entry.FriendlyName, out var viaFriendlyAsId))
            {
                // Appareil historique dont l’id était le friendly_name : on conserve cet id
                // pour ne pas casser assignments / scénarios, tout en enregistrant l’IEEE.
                match = viaFriendlyAsId;
                isNew = false;
            }
            else if (byMqtt.TryGetValue(entry.FriendlyName, out var viaMqtt))
            {
                match = viaMqtt;
                isNew = false;
            }

            var id = match?.Id ?? ieee;
            intents.Add(new DeviceUpsertIntent(
                Id: id,
                DisplayName: entry.FriendlyName,
                MqttName: entry.FriendlyName,
                IeeeAddress: ieee,
                ModelId: entry.ModelId,
                Capabilities: entry.Capabilities,
                DiscoveredTypeId: entry.Classification.TypeId,
                NeedsReview: entry.Classification.NeedsReview,
                IsNew: isNew));
        }

        return intents;
    }

    public static string NormalizeIeee(string ieee)
    {
        var s = ieee.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return "0x" + s[2..].ToLowerInvariant();
        if (s.Contains(':'))
            return "0x" + string.Concat(s.Split(':')).ToLowerInvariant();
        return s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? s : "0x" + s.ToLowerInvariant();
    }
}

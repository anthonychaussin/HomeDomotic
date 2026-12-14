using MQTTnet;
using MQTTnet.Client;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
namespace HomeDomotic.Infrastructure;

public sealed class ZigbeeGateway(IConfigStore facts, IDeviceStore store, IAutomationEventBus events, IConfiguration config, ILogger<ZigbeeGateway> log) : BackgroundService, ICommandPublisher, IDeviceRemovalGateway
{
    private IMqttClient? client;
    private readonly object removalLock = new();
    private HashSet<string>? pairedDevices;
    private readonly Dictionary<string, TaskCompletionSource<string?>> pendingRemovals = [];
    /// <summary>mqtt friendly_name → id local (IEEE ou historique).</summary>
    private readonly ConcurrentDictionary<string, string> mqttToId = new(StringComparer.Ordinal);
    /// <summary>id local → mqtt friendly_name.</summary>
    private readonly ConcurrentDictionary<string, string> idToMqtt = new(StringComparer.Ordinal);
    public bool IsConnected => client?.IsConnected ?? false;
    private readonly ConcurrentDictionary<(string Device, string Tag), TaskCompletionSource<JsonElement>> reads = new();
    public async Task<JsonElement> ReadAttributeAsync(string device, string cluster, string attribute, CancellationToken token)
    {
        if (client?.IsConnected != true) throw new InvalidOperationException("MQTT indisponible.");
        var tag = "hd_read_" + Guid.NewGuid().ToString("N");
        var result = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        var mqtt = await ResolveMqttNameAsync(device);
        reads[(mqtt, tag)] = result;
        try
        {
            var read = new { cluster, attributes = new[] { attribute }, state_property = tag };
            await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic($"zigbee2mqtt/{mqtt}/set")
                .WithPayload(JsonSerializer.Serialize(new { read })).Build(), token);
            var response = await result.Task.WaitAsync(TimeSpan.FromSeconds(8), token);
            return response.GetProperty(attribute).Clone();
        }
        finally { reads.TryRemove((mqtt, tag), out _); }
    }
    public Task PublishAsync(string topic, object payload) =>
        PublishTrackedAsync(topic, payload, "automation", DateTimeOffset.UtcNow, null);

    public async Task PublishTrackedAsync(string topic, object payload, string source, DateTimeOffset issued, Guid? requestId)
    {
        topic = await RewriteSetTopicAsync(topic);
        var parts = topic.Split('/');
        var actuator = parts.Length == 3 && parts[0] == "zigbee2mqtt" && parts[2] == "set" && Validation.ValidId(parts[1]);
        var deviceKey = actuator ? await ResolveLocalIdAsync(parts[1]) : null;
        var key = actuator && source != "recovery" && deviceKey is not null ? "local:intent:" + deviceKey : null;
        var receipt = requestId.HasValue ? "local:receipt:" + requestId : null;
        if (receipt is not null && await facts.GetFactAsync(receipt) is { } old)
        {
            if (old.GetString() == "published") return;
            throw new ArgumentException("Publication antérieure incertaine ; vérifier le retour appareil.");
        }
        if (receipt is not null && key is not null && await facts.GetFactAsync(key) is { } last &&
            last.GetProperty("issued").GetDateTimeOffset() > issued)
            throw new ArgumentException("Une consigne plus récente existe pour cet appareil.");
        if (client?.IsConnected != true) throw new InvalidOperationException("MQTT indisponible.");
        if (key is not null) await facts.SetFactAsync(key, JsonSerializer.SerializeToElement(new { issued, source, requestId, payload, status = "requested" }));
        if (receipt is not null) await facts.SetFactAsync(receipt, JsonSerializer.SerializeToElement("attempting"));
        await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload(JsonSerializer.Serialize(payload)).Build());
        if (receipt is not null) await facts.SetFactAsync(receipt, JsonSerializer.SerializeToElement("published"));
        if (key is not null) await facts.SetFactAsync(key, JsonSerializer.SerializeToElement(new { issued, source, requestId, payload, status = "published" }));
        if (key is not null && JsonSerializer.SerializeToElement(payload).TryGetProperty("state", out var power) &&
            power.ValueKind == JsonValueKind.String && power.GetString() is "ON" or "OFF")
            await facts.SetFactAsync("local:power-intent:" + deviceKey,
                JsonSerializer.SerializeToElement(new { issued, source, payload, status = "published" }));
    }
    public async Task RemoveIfPairedAsync(string id, CancellationToken token = default)
    {
        if (!IsConnected) throw new InvalidOperationException("MQTT indisponible.");
        var mqttId = await ResolveMqttNameAsync(id);
        string transaction;
        TaskCompletionSource<string?> completion;
        lock (removalLock)
        {
            if (pairedDevices is null) throw new InvalidOperationException("Inventaire Zigbee indisponible.");
            if (!pairedDevices.Contains(mqttId) && !pairedDevices.Contains(id)) return;
            transaction = Guid.NewGuid().ToString("N");
            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            pendingRemovals.Add(transaction, completion);
        }
        try
        {
            await PublishAsync("zigbee2mqtt/bridge/request/device/remove", new { id = mqttId, force = true, transaction });
            var error = await completion.Task.WaitAsync(TimeSpan.FromSeconds(15), token);
            if (error is not null) throw new InvalidOperationException("Suppression Zigbee refusée : " + error);
        }
        catch (TimeoutException) { throw new InvalidOperationException("Aucune réponse de Zigbee2MQTT à la suppression."); }
        finally { lock (removalLock) pendingRemovals.Remove(transaction); }
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                client = new MqttFactory().CreateMqttClient();
                client.ApplicationMessageReceivedAsync += async e => { try { await HandleAsync(e.ApplicationMessage.Topic, Encoding.UTF8.GetString(e.ApplicationMessage.PayloadSegment), e.ApplicationMessage.Retain); } catch (Exception ex) { log.LogError(ex, "Message Zigbee ignoré"); } };
                var options = new MqttClientOptionsBuilder().WithTcpServer(config["MQTT_HOST"] ?? "localhost", int.TryParse(config["MQTT_PORT"], out var port) ? port : 1883).Build();
                await client.ConnectAsync(options, stoppingToken);
                await client.SubscribeAsync("zigbee2mqtt/#", cancellationToken: stoppingToken);
                log.LogInformation("MQTT connecté");
                // Inventaire via topic retenu zigbee2mqtt/bridge/devices uniquement —
                // pas de permit_join, pas de set/get appareil.
                while (client.IsConnected && !stoppingToken.IsCancellationRequested) await Task.Delay(1000, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogWarning(ex, "MQTT indisponible, nouvel essai dans 5 secondes"); }
            await Task.Delay(5000, stoppingToken);
        }
    }
    private async Task HandleAsync(string topic, string body, bool retained)
    {
        if (string.IsNullOrWhiteSpace(body)) return;
        if (topic == "zigbee2mqtt/bridge/response/device/remove")
        {
            using var response = JsonDocument.Parse(body);
            var root = response.RootElement;
            if (root.TryGetProperty("transaction", out var value) && value.ValueKind == JsonValueKind.String)
                lock (removalLock)
                    if (pendingRemovals.TryGetValue(value.GetString()!, out var completion))
                        completion.TrySetResult(root.TryGetProperty("status", out var status) && status.GetString() == "ok"
                            ? null : root.TryGetProperty("error", out var error) ? error.GetString() : "Erreur inconnue");
            return;
        }
        if (topic is "zigbee2mqtt/bridge/devices" or "zigbee2mqtt/bridge/response/devices")
        {
            await ReconcileInventoryAsync(body);
            return;
        }
        if (!topic.StartsWith("zigbee2mqtt/") || topic.StartsWith("zigbee2mqtt/bridge/")) return;
        if (topic.EndsWith("/availability", StringComparison.Ordinal))
        {
            var availableMqtt = topic["zigbee2mqtt/".Length..^"/availability".Length];
            if (!Validation.ValidId(availableMqtt)) return;
            var availableId = await ResolveLocalIdAsync(availableMqtt);
            if (!await store.DeviceExistsAsync(availableId)) return;
            using var report = JsonDocument.Parse(body);
            if (!report.RootElement.TryGetProperty("state", out var value)) return;
            var availability = value.GetString();
            if (availability is not ("online" or "offline")) return;
            var availabilityChange = await store.ApplyAvailabilityAsync(availableId, availability);
            if (availabilityChange is not null)
                events.Publish("device.changed", new { deviceId = availableId, previous = availabilityChange.Previous, current = availabilityChange.Current });
            return;
        }
        var mqttId = topic["zigbee2mqtt/".Length..];
        if (!Validation.ValidId(mqttId)) return;
        var id = await ResolveLocalIdAsync(mqttId);
        if (!await store.DeviceExistsAsync(id)) return;
        using var state = JsonDocument.Parse(body); if (state.RootElement.ValueKind != JsonValueKind.Object) return;
        if (!retained)
            foreach (var pending in reads)
                if (pending.Key.Device == mqttId && state.RootElement.TryGetProperty(pending.Key.Tag, out var result))
                    pending.Value.TrySetResult(result.Clone());
        if (!retained && TryOccupied(state.RootElement, out var occupied))
        {
            var now = DateTimeOffset.UtcNow;
            if (occupied) await facts.SetFactAsync("motion-seen:" + id, JsonSerializer.SerializeToElement(now));
            await facts.SetFactAsync("motion-report:" + id, JsonSerializer.SerializeToElement(new { at = now, occupied }));
        }
        var change = await store.ApplyStateAsync(id, state.RootElement, retained);
        if (!retained && state.RootElement.TryGetProperty("temperature", out var temperature) &&
            temperature.ValueKind == JsonValueKind.Number && temperature.TryGetDouble(out var indoor) && indoor is >= -40 and <= 85)
        {
            var key = "indoor-heat:" + id;
            var previous = await facts.GetFactAsync(key);
            var wasHot = previous?.TryGetProperty("hold", out var hold) == true && hold.ValueKind == JsonValueKind.True;
            await facts.SetFactAsync(key, JsonSerializer.SerializeToElement(new { at = DateTimeOffset.UtcNow,
                indoorC = indoor, hold = EastWindowHeat.Hold(indoor, wasHot) }));
        }
        if (change is null) return;
        events.Publish("device.changed", new { deviceId = id, previous = change.Previous, current = change.Current,
            liveOccupancy = !retained && TryOccupied(state.RootElement, out _) });
        if (!retained && state.RootElement.TryGetProperty("illuminance", out var lux) && lux.ValueKind == JsonValueKind.Number &&
            change.Previous.TryGetProperty("illuminance", out var previousLux) && !JsonElement.DeepEquals(lux, previousLux))
            events.Publish("sensor.lux", new { deviceId = id, lux = lux.GetDouble() });
        if (!retained && change.ReportedLightOn)
        {
            events.Publish("light.turned_on", new { deviceId = id });
            // Allumage vu côté appareil (bouton physique / power_on) : protège contre réextinction auto.
            var recent = await facts.GetFactAsync("local:power-intent:" + id);
            var ours = recent is not null &&
                       recent.Value.TryGetProperty("issued", out var iss) &&
                       iss.TryGetDateTimeOffset(out var at) &&
                       DateTimeOffset.UtcNow - at < TimeSpan.FromSeconds(8) &&
                       recent.Value.TryGetProperty("payload", out var p) &&
                       p.TryGetProperty("state", out var st) && st.ValueEquals("ON");
            if (!ours)
                await facts.SetFactAsync("local:power-intent:" + id, JsonSerializer.SerializeToElement(new
                {
                    issued = DateTimeOffset.UtcNow,
                    source = "device",
                    payload = new { state = "ON" },
                    status = "published"
                }));
        }
    }

    /// <summary>
    /// Réconciliation inventaire : upsert IEEE stables, jamais de suppression si liste vide / broker flaky.
    /// Ne publie aucune commande appareil (set/get) ni permit_join.
    /// </summary>
    private async Task ReconcileInventoryAsync(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        // bridge/response/devices enveloppe parfois { data: [...] }
        var array = root.ValueKind == JsonValueKind.Array ? root
            : root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array ? data
            : default;
        if (array.ValueKind != JsonValueKind.Array)
        {
            log.LogDebug("Inventaire Zigbee ignoré (payload non tableau)");
            return;
        }

        var entries = new List<ZigbeeInventoryEntry>();
        var knownMqtt = new HashSet<string>(StringComparer.Ordinal);
        foreach (var d in array.EnumerateArray())
        {
            var entry = ZigbeeCapabilityMapper.TryParseInventoryEntry(d);
            if (entry is null) continue;
            entries.Add(entry);
            knownMqtt.Add(entry.FriendlyName);
        }

        // Liste vide / partielle absente → ne rien toucher (conserve l’existant).
        if (entries.Count == 0)
        {
            log.LogInformation("Inventaire Zigbee vide reçu — aucune purge effectuée");
            return;
        }

        var known = await store.ListKnownDeviceKeysAsync();
        var intents = DeviceInventoryReconciler.Plan(entries, known);
        foreach (var intent in intents)
        {
            await store.UpsertDiscoveredDeviceAsync(intent);
            mqttToId[intent.MqttName] = intent.Id;
            idToMqtt[intent.Id] = intent.MqttName;
            if (intent.IsNew)
                log.LogInformation("Appareil découvert {Id} ({Type}, review={Review})", intent.Id, intent.DiscoveredTypeId, intent.NeedsReview);
        }

        lock (removalLock) pairedDevices = knownMqtt;
    }

    private async Task<string> ResolveMqttNameAsync(string idOrMqtt)
    {
        if (idToMqtt.TryGetValue(idOrMqtt, out var mqtt)) return mqtt;
        var fromDb = await store.GetMqttNameAsync(idOrMqtt);
        if (!string.IsNullOrWhiteSpace(fromDb))
        {
            idToMqtt[idOrMqtt] = fromDb;
            mqttToId[fromDb] = idOrMqtt;
            return fromDb;
        }
        return idOrMqtt;
    }

    private async Task<string> ResolveLocalIdAsync(string mqttOrId)
    {
        if (mqttToId.TryGetValue(mqttOrId, out var id)) return id;
        if (await store.DeviceExistsAsync(mqttOrId)) return mqttOrId;
        // Repli : id déjà local
        return mqttOrId;
    }

    private async Task<string> RewriteSetTopicAsync(string topic)
    {
        var parts = topic.Split('/');
        if (parts.Length == 3 && parts[0] == "zigbee2mqtt" && parts[2] == "set" && Validation.ValidId(parts[1]))
        {
            var mqtt = await ResolveMqttNameAsync(parts[1]);
            return $"zigbee2mqtt/{mqtt}/set";
        }
        return topic;
    }

    /// <summary>PIR (<c>occupancy</c>) ou radar (<c>presence</c>) — même sémantique pour motion / quiet / retour.</summary>
    internal static bool TryOccupied(JsonElement state, out bool occupied)
    {
        if (state.TryGetProperty("occupancy", out var occupancy) &&
            occupancy.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            occupied = occupancy.GetBoolean();
            return true;
        }
        if (state.TryGetProperty("presence", out var presence) &&
            presence.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            occupied = presence.GetBoolean();
            return true;
        }
        occupied = false;
        return false;
    }
}

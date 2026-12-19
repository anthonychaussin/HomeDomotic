using System.Net.Http.Json;
using System.Text.Json;
namespace HomeDomotic.Infrastructure;

public sealed class RemoteCommandWorker(IHttpClientFactory factory, IConfiguration config, IDeviceStore store, IConfigStore configs, AutomationEngine engine, CommandService commands, ICommandPublisher publisher, ILogger<RemoteCommandWorker> log) : BackgroundService
{
    private readonly DateTimeOffset boot = OperatingSystem.IsLinux()
        ? DateTimeOffset.FromUnixTimeSeconds(long.Parse(File.ReadLines("/proc/stat").First(l => l.StartsWith("btime ", StringComparison.Ordinal))[6..]))
        : DateTimeOffset.MinValue;
    private readonly Dictionary<string, DateTimeOffset> syncedDevices = [];
    private DateTimeOffset lastHistorySync = DateTimeOffset.MinValue;
    private readonly Dictionary<string, DateTimeOffset> syncedFacts = [];
    private bool presetsSynced;
    private bool manualRunsAvailable = true;
    // Copie locale de config_items distant : seules les lignes modifiées sont relues, une relecture complète
    // toutes les 30 min rattrape les horloges décalées et les suppressions physiques.
    private Dictionary<Guid, CloudConfig>? remoteConfigs;
    private DateTimeOffset configWatermark = DateTimeOffset.MinValue;
    private DateTimeOffset nextFullConfig = DateTimeOffset.MinValue;
    private DateTimeOffset nextStaleRuns = DateTimeOffset.MinValue;
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        var url = config["SUPABASE_URL"]?.TrimEnd('/'); var secret = config["SUPABASE_SECRET_KEY"]; var home = config["SUPABASE_HOME_ID"];
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(secret) || !Guid.TryParse(home, out var homeId)) { log.LogInformation("Relais Supabase désactivé"); return; }
        var http = factory.CreateClient(); http.BaseAddress = new Uri(url + "/rest/v1/"); http.DefaultRequestHeaders.Add("apikey", secret);
        http.Timeout = TimeSpan.FromSeconds(10);
        var nextHistory = DateTimeOffset.MinValue;
        var nextConfig = DateTimeOffset.MinValue;
        var nextDevices = DateTimeOffset.MinValue;
        var nextFacts = DateTimeOffset.MinValue;
        while (!token.IsCancellationRequested)
        {
            try
            {
                await TryStepAsync(() => ProcessAsync(http, homeId, token), "Commandes", token);
                await TryStepAsync(() => ProcessSimulationsAsync(http, homeId, token), "Simulations", token);
                if (!presetsSynced) await TryStepAsync(async () => { await SyncPresetsAsync(http, token); presetsSynced = true; }, "Assistants", token);
                if (DateTimeOffset.UtcNow >= nextDevices)
                    await TryStepAsync(async () => { await SyncDevicesAsync(http, homeId, token); nextDevices = DateTimeOffset.UtcNow.AddSeconds(15); }, "Appareils", token);
                if (DateTimeOffset.UtcNow >= nextConfig)
                    await TryStepAsync(async () => { await SyncConfigAsync(http, homeId, token); nextConfig = DateTimeOffset.UtcNow.AddSeconds(15); }, "Configuration", token);
                if (manualRunsAvailable)
                {
                    try { await ProcessManualRunsAsync(http, homeId, token); }
                    catch (HttpRequestException error) when (error.StatusCode == System.Net.HttpStatusCode.NotFound)
                    {
                        manualRunsAvailable = false;
                        log.LogWarning("Demandes de lancement manuel distantes indisponibles : table absente du schéma Supabase");
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch (Exception error) { log.LogWarning(error, "Synchronisation Supabase Scénarios manuels en échec"); }
                }
                if (DateTimeOffset.UtcNow >= nextFacts)
                    await TryStepAsync(async () => { await SyncFactsAsync(http, homeId, token); nextFacts = DateTimeOffset.UtcNow.AddSeconds(15); }, "Faits", token);
                if (DateTimeOffset.UtcNow >= nextHistory)
                    await TryStepAsync(async () => { await SyncHistoryAsync(http, homeId, token); nextHistory = DateTimeOffset.UtcNow.AddMinutes(5); }, "Historique", token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogWarning(ex, "Synchronisation Supabase en échec"); }
            await Task.Delay(TimeSpan.FromSeconds(4), token);
        }
    }
    private async Task TryStepAsync(Func<Task> step, string name, CancellationToken token)
    {
        try { await step(); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) { log.LogWarning(ex, "Synchronisation Supabase {Étape} en échec", name); }
    }
    private async Task SyncFactsAsync(HttpClient http, Guid home, CancellationToken token)
    {
        foreach (var fact in await configs.FactsAsync())
        {
            if (fact.Key.StartsWith("local:", StringComparison.Ordinal)) continue;
            if (syncedFacts.TryGetValue(fact.Key, out var known) && known == fact.UpdatedAt) continue;
            var payload = new { home_id = home, key = fact.Key, value = fact.Value, updated_at = fact.UpdatedAt };
            using var req = new HttpRequestMessage(HttpMethod.Post, "runtime_facts?on_conflict=home_id,key") { Content = JsonContent.Create(payload) };
            req.Headers.Add("Prefer", "resolution=merge-duplicates,return=minimal");
            using var resp = await http.SendAsync(req, token); resp.EnsureSuccessStatusCode(); syncedFacts[fact.Key] = fact.UpdatedAt;
        }
    }
    private static async Task SyncPresetsAsync(HttpClient http, CancellationToken token)
    {
        var payload = PresetCatalog.All.Select(p => new
        {
            id = p.Id,
            title = p.Title,
            description = p.Description,
            parameters = p.Parameters,
            template = p.Template,
            version = p.Version
        }).ToArray();
        using var req = new HttpRequestMessage(HttpMethod.Post, "presets?on_conflict=id") { Content = JsonContent.Create(payload) };
        req.Headers.Add("Prefer", "resolution=merge-duplicates,return=minimal");
        using var resp = await http.SendAsync(req, token); resp.EnsureSuccessStatusCode();
    }
    private async Task SyncConfigAsync(HttpClient http, Guid home, CancellationToken token)
    {
        var now = DateTimeOffset.UtcNow;
        var full = remoteConfigs is null || now >= nextFullConfig;
        var query = $"config_items?home_id=eq.{home}&select=id,kind,data,edited_at,deleted,origin";
        if (!full) query += "&edited_at=gt." + Uri.EscapeDataString(configWatermark.AddMinutes(-10).ToString("O"));
        var remote = await http.GetFromJsonAsync<List<CloudConfig>>(query, token) ?? [];
        if (full || remoteConfigs is null) { remoteConfigs = remote.ToDictionary(x => x.Id); nextFullConfig = now.AddMinutes(30); }
        else foreach (var c in remote) remoteConfigs[c.Id] = c;
        foreach (var c in remote) if (c.EditedAt > configWatermark) configWatermark = c.EditedAt;
        if (configWatermark > now) configWatermark = now;
        var local = (await configs.ListAsync(includeDeleted: true)).ToDictionary(x => x.Id);
        foreach (var c in remote)
        {
            if (!local.TryGetValue(c.Id, out var existing) || c.Deleted || c.EditedAt > existing.EditedAt ||
               c.EditedAt == existing.EditedAt && string.CompareOrdinal(c.Origin, existing.Origin) > 0)
            {
                try
                {
                    await configs.MergeAsync(new(c.Id, c.Kind, c.Data, c.EditedAt, c.Deleted, c.Origin));
                    if (c.Kind == "mode" && !c.Deleted) engine.Publish("mode.changed", c.Data);
                    await configs.SetFactAsync("config_error:" + c.Id, System.Text.Json.JsonSerializer.SerializeToElement(new { error = (string?)null }));
                }
                catch (ArgumentException ex)
                {
                    log.LogWarning(ex, "Configuration distante {Id} rejetée", c.Id);
                    await configs.SetFactAsync("config_error:" + c.Id, System.Text.Json.JsonSerializer.SerializeToElement(new { error = ex.Message }));
                }
            }
        }
        var remoteMap = remoteConfigs;
        foreach (var c in await configs.ListAsync(includeDeleted: true))
        {
            if (remoteMap.TryGetValue(c.Id, out var existing) &&
               (existing.Deleted || !c.Deleted &&
                (existing.EditedAt > c.EditedAt || existing.EditedAt == c.EditedAt && string.CompareOrdinal(existing.Origin, c.Origin) >= 0))) continue;
            var payload = new { home_id = home, id = c.Id, kind = c.Kind, data = c.Data, edited_at = c.EditedAt, deleted = c.Deleted, origin = c.Origin };
            using var req = new HttpRequestMessage(HttpMethod.Post, "config_items?on_conflict=home_id,id") { Content = JsonContent.Create(payload) };
            req.Headers.Add("Prefer", "resolution=merge-duplicates,return=minimal");
            using var resp = await http.SendAsync(req, token); resp.EnsureSuccessStatusCode();
            remoteMap[c.Id] = new CloudConfig { Id = c.Id, Kind = c.Kind, Data = c.Data, EditedAt = c.EditedAt, Deleted = c.Deleted, Origin = c.Origin };
        }
    }
    private async Task ProcessSimulationsAsync(HttpClient http, Guid home, CancellationToken token)
    {
        var pending = await http.GetFromJsonAsync<List<CloudSimulation>>($"simulation_requests?home_id=eq.{home}&status=eq.pending&order=created_at.asc&limit=10&select=id,scenario,event", token) ?? [];
        foreach (var request in pending)
        {
            object result; var status = "done";
            try { result = await engine.SimulateAsync(new(request.Scenario, request.Event)); }
            catch (Exception ex) { result = new { error = ex.Message }; status = "failed"; }
            using var patch = new HttpRequestMessage(HttpMethod.Patch, $"simulation_requests?id=eq.{request.Id}&status=eq.pending")
            {
                Content = JsonContent.Create(new { status, result, completed_at = DateTimeOffset.UtcNow })
            };
            using var resp = await http.SendAsync(patch, token); resp.EnsureSuccessStatusCode();
        }
    }
    private async Task ProcessManualRunsAsync(HttpClient http, Guid home, CancellationToken token)
    {
        if (DateTimeOffset.UtcNow >= nextStaleRuns)
        {
            var cutoff = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddSeconds(-60).ToString("O"));
            var stale = await http.GetFromJsonAsync<List<CloudManualRun>>(
                $"scenario_run_requests?home_id=eq.{home}&status=eq.processing&claimed_at=lt.{cutoff}&select=id", token) ?? [];
            foreach (var request in stale)
                await PatchAsync(http, $"scenario_run_requests?id=eq.{request.Id}&home_id=eq.{home}&status=eq.processing&claimed_at=lt.{cutoff}",
                    new { status = "uncertain", error = "Le Pi a été interrompu après la prise en charge. Vérifiez l'état des appareils avant de relancer.", completed_at = DateTimeOffset.UtcNow }, token);
            nextStaleRuns = DateTimeOffset.UtcNow.AddSeconds(60);
        }
        if (!publisher.IsConnected) return;
        var pending = await http.GetFromJsonAsync<List<CloudManualRun>>(
            $"scenario_run_requests?home_id=eq.{home}&status=eq.pending&order=created_at.asc&limit=10&select=id,scenario_id,created_at,expected_edited_at", token) ?? [];
        foreach (var request in pending)
        {
            if (request.CreatedAt < boot)
            {
                await PatchAsync(http, $"scenario_run_requests?id=eq.{request.Id}&home_id=eq.{home}&status=eq.pending",
                    new { status = "failed", error = "Scénario ponctuel antérieur au démarrage du Pi.", completed_at = DateTimeOffset.UtcNow }, token);
                continue;
            }
            await SyncConfigAsync(http, home, token);
            if (!await PatchAsync(http, $"scenario_run_requests?id=eq.{request.Id}&home_id=eq.{home}&status=eq.pending",
                new { status = "processing", claimed_at = DateTimeOffset.UtcNow }, token)) continue;
            var path = $"scenario_run_requests?id=eq.{request.Id}&home_id=eq.{home}&status=eq.processing";
            try
            {
                var status = await engine.RunManualAsync(request.ScenarioId, request.Id, request.ExpectedEditedAt, token);
                await PatchAsync(http, path, new { status = status == "published" ? "published" : "uncertain", completed_at = DateTimeOffset.UtcNow }, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                await PatchAsync(http, path, new { status = "failed", error = ShortError(ex), completed_at = DateTimeOffset.UtcNow }, token);
            }
        }
    }
    private async Task SyncDevicesAsync(HttpClient http, Guid home, CancellationToken token)
    {
        foreach (var id in await store.PendingDeviceDeletionsAsync())
        {
            using var delete = new HttpRequestMessage(HttpMethod.Delete,
                $"devices?home_id=eq.{home}&id=eq.{Uri.EscapeDataString(id)}");
            using var deleted = await http.SendAsync(delete, token); deleted.EnsureSuccessStatusCode();
            await store.MarkDeviceDeletionSyncedAsync(id);
            syncedDevices.Remove(id);
        }
        foreach (var d in await store.GetDevicesAsync())
        {
            if (syncedDevices.TryGetValue(d.Id, out var synced) && synced == d.UpdatedAt) continue;
            using var state = JsonDocument.Parse(d.State);
            var payload = new { home_id = home, id = d.Id, name = d.Name, state = state.RootElement,
                capabilities = d.Capabilities ?? [],
                availability = d.Availability, state_fresh = d.StateFresh,
                power_probably_cut = d.PowerProbablyCut, updated_at = d.UpdatedAt };
            using var req = new HttpRequestMessage(HttpMethod.Post, "devices?on_conflict=home_id,id") { Content = JsonContent.Create(payload) };
            req.Headers.Add("Prefer", "resolution=merge-duplicates,return=minimal");
            using var resp = await http.SendAsync(req, token); resp.EnsureSuccessStatusCode();
            syncedDevices[d.Id] = d.UpdatedAt;
        }
    }
    private async Task SyncHistoryAsync(HttpClient http, Guid home, CancellationToken token)
    {
        var latest = lastHistorySync;
        foreach (var batch in (await store.GetMetricHoursUpdatedSinceAsync(lastHistorySync)).Chunk(100))
        {
            var payload = batch.Where(h => h.Property is not ("temperature" or "humidity"))
                .Select(h => HourPayload(home, h)).ToArray();
            if (payload.Length > 0)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "metric_hourly?on_conflict=home_id,device_id,property,bucket_start") { Content = JsonContent.Create(payload) };
                req.Headers.Add("Prefer", "resolution=merge-duplicates,return=minimal");
                using var resp = await http.SendAsync(req, token); resp.EnsureSuccessStatusCode();
            }
            var max = batch.Max(h => h.UpdatedAt); if (max > latest) latest = max;
        }
        lastHistorySync = latest;
        await SyncEnvironmentHistoryAsync(http, home, token);
    }
    private async Task SyncEnvironmentHistoryAsync(HttpClient http, Guid home, CancellationToken token)
    {
        var hours = await store.GetClosedEnvironmentHoursPendingSyncAsync();
        if (hours.Count == 0) return;
        using var req = new HttpRequestMessage(HttpMethod.Post, "metric_hourly?on_conflict=home_id,device_id,property,bucket_start")
        {
            Content = JsonContent.Create(hours.Select(h => HourPayload(home, h)).ToArray())
        };
        req.Headers.Add("Prefer", "resolution=merge-duplicates,return=minimal");
        using var resp = await http.SendAsync(req, token); resp.EnsureSuccessStatusCode();
        await store.MarkEnvironmentHoursSyncedAsync(hours);
    }
    private static object HourPayload(Guid home, MetricHour h) => new
    {
        home_id = home,
        device_id = h.DeviceId,
        property = h.Property,
        bucket_start = h.BucketStart,
        change_count = h.ChangeCount,
        min_value = h.MinValue,
        max_value = h.MaxValue,
        last_value = h.LastValue,
        activation_count = h.ActivationCount,
        updated_at = h.UpdatedAt
    };
    private async Task ProcessAsync(HttpClient http, Guid home, CancellationToken token)
    {
        var cutoff = Uri.EscapeDataString((DateTimeOffset.UtcNow - RemoteCommandPolicy.Lease).ToString("O"));
        var select = "select=id,created_at,device_id,property,value,status,attempt_count,claim_token,claimed_at";
        // Une seule requête par tour (en attente, revendication expirée, ancienne revendication sans date).
        var due = await http.GetFromJsonAsync<List<CloudCommand>>(
            $"commands?home_id=eq.{home}&or=(status.eq.pending,and(status.eq.processing,claimed_at.lt.%22{cutoff}%22),and(status.eq.processing,claimed_at.is.null))" +
            $"&order=created_at.asc&limit=50&{select}", token) ?? [];
        foreach (var cmd in due)
        {
            var decision = RemoteCommandPolicy.Decide(cmd.Status, cmd.AttemptCount, cmd.ClaimedAt, DateTimeOffset.UtcNow);
            if (decision is ClaimDecision.Ignore or ClaimDecision.Wait) continue;
            var filter = cmd.Status == "pending" ? "status=eq.pending" :
                $"status=eq.processing&claim_token={(cmd.ClaimToken is null ? "is.null" : "eq." + cmd.ClaimToken)}&claimed_at={(cmd.ClaimedAt is null ? "is.null" : "lt." + cutoff)}";
            var path = $"commands?id=eq.{cmd.Id}&home_id=eq.{home}&{filter}";
            if (decision == ClaimDecision.Fail)
            {
                await PatchAsync(http, path, new { status = "failed", error = "Nombre maximal d'essais atteint.", completed_at = DateTimeOffset.UtcNow }, token);
                continue;
            }
            var claimToken = Guid.NewGuid();
            if (!await PatchAsync(http, path, new { status = "processing", claimed_at = DateTimeOffset.UtcNow, claim_token = claimToken }, token)) continue;
            var finishPath = $"commands?id=eq.{cmd.Id}&home_id=eq.{home}&status=eq.processing&claim_token=eq.{claimToken}";
            try
            {
                if (cmd.CreatedAt < boot && await configs.GetFactAsync("local:receipt:" + cmd.Id) is null)
                {
                    var lights = await configs.ListAsync("assignment");
                    var persistentLight = lights.Any(x => x.Data.GetProperty("role").ValueEquals("light") &&
                        x.Data.GetProperty("deviceId").ValueEquals(cmd.DeviceId));
                    if (!persistentLight || cmd.Property is not ("brightness" or "color_temp" or "state") ||
                        cmd.Property == "state" && cmd.Value.GetString() is not ("ON" or "OFF"))
                        throw new ArgumentException("Commande ponctuelle ou mouvement antérieur au démarrage du Pi.");
                    if (!(cmd.Property == "state" && cmd.Value.ValueEquals("OFF")))
                    {
                        var phones = (await configs.ListAsync("network_device")).Where(x => x.Data.TryGetProperty("bootQuietSensorId", out _)).ToArray();
                        var net = phones.Length == 1 ? await configs.GetFactAsync("network:" + phones[0].Id) : null;
                        if (net?.GetProperty("status").ValueEquals("present") != true ||
                            net.Value.GetProperty("lastSeen").GetDateTimeOffset() < boot ||
                            DateTimeOffset.UtcNow - net.Value.GetProperty("lastSeen").GetDateTimeOffset() > TimeSpan.FromSeconds(90))
                            throw new ArgumentException("Consigne antérieure au démarrage, présence actuelle non confirmée.");
                    }
                }
                await commands.ExecuteAsync(new(cmd.DeviceId, cmd.Property, cmd.Value), "android", cmd.CreatedAt, cmd.Id);
                await PatchAsync(http, finishPath, new { status = "done", error = (string?)null, completed_at = DateTimeOffset.UtcNow }, token);
            }
            catch (ArgumentException ex)
            {
                await PatchAsync(http, finishPath, new { status = "failed", error = ShortError(ex), completed_at = DateTimeOffset.UtcNow }, token);
                log.LogWarning(ex, "Commande distante {CommandId} invalide", cmd.Id);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Commande distante {CommandId} en attente d'une nouvelle tentative", cmd.Id);
                // La revendication expire après 60 s. Une publication MQTT peut donc être répétée.
            }
        }
    }
    private static string ShortError(Exception ex) => ex.Message[..Math.Min(ex.Message.Length, 300)];
    private static async Task<bool> PatchAsync(HttpClient http, string path, object payload, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Patch, path) { Content = JsonContent.Create(payload) };
        request.Headers.Add("Prefer", "return=representation");
        using var response = await http.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        return body.RootElement.GetArrayLength() != 0;
    }
    private sealed class CloudCommand
    {
        public Guid Id { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("device_id")] public string DeviceId { get; set; } = "";
        [System.Text.Json.Serialization.JsonPropertyName("created_at")] public DateTimeOffset CreatedAt { get; set; }
        public string Property { get; set; } = "";
        public JsonElement Value { get; set; }
        public string Status { get; set; } = "";
        [System.Text.Json.Serialization.JsonPropertyName("attempt_count")] public int AttemptCount { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("claim_token")] public Guid? ClaimToken { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("claimed_at")] public DateTimeOffset? ClaimedAt { get; set; }
    }
    private sealed class CloudConfig
    {
        public Guid Id { get; set; }
        public string Kind { get; set; } = "";
        public JsonElement Data { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("edited_at")] public DateTimeOffset EditedAt { get; set; }
        public bool Deleted { get; set; }
        public string Origin { get; set; } = "";
    }
    private sealed class CloudSimulation
    {
        public Guid Id { get; set; }
        public JsonElement Scenario { get; set; }
        public AutomationEvent Event { get; set; } = new("", default, "", DateTimeOffset.MinValue);
    }
    private sealed class CloudManualRun
    {
        [System.Text.Json.Serialization.JsonPropertyName("created_at")] public DateTimeOffset CreatedAt { get; set; }
        public Guid Id { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("scenario_id")] public Guid ScenarioId { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("expected_edited_at")] public DateTimeOffset ExpectedEditedAt { get; set; }
    }
}


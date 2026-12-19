using System.Text.Json;
using HomeDomotic.Server;
using ModelContextProtocol.AspNetCore;
var builder = WebApplication.CreateBuilder(args);
// Accès à distance optionnel : {"RELAY_URL":"https://…"} dans relay.json, à côté du certificat local.
builder.Configuration.AddJsonFile(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(
    builder.Configuration["LOCAL_CERT_PATH"] ?? ".local/https/local.pfx"))!, "relay.json"), optional: true, reloadOnChange: false);
var localHttpsPort = int.TryParse(builder.Configuration["LOCAL_HTTPS_PORT"], out var configuredPort) ? configuredPort : 0;
var localCertificate = localHttpsPort > 0
    ? LocalTlsCertificate.LoadOrCreate(builder.Configuration["LOCAL_CERT_PATH"] ?? ".local/https/local.pfx") : null;
if (localCertificate is not null)
    builder.WebHost.ConfigureKestrel(options =>
    {
        // HTTP API behind nginx (public :8080). Keep 8443 for Android pairing.
        var httpPort = int.TryParse(builder.Configuration["LOCAL_HTTP_PORT"], out var hp) ? hp : 8081;
        options.ListenAnyIP(httpPort);
        options.ListenAnyIP(localHttpsPort, listen => listen.UseHttps(localCertificate));
    });
builder.Services.AddSingleton<Store>();
builder.Services.AddSingleton<LinkyStatistics>();
builder.Services.AddSingleton<LocalAccessStore>();
builder.Services.AddSingleton<RelayAuthority>();
builder.Services.AddSingleton<IDeviceStore>(sp => sp.GetRequiredService<Store>());
builder.Services.AddSingleton<ConfigStore>();
builder.Services.AddSingleton<IConfigStore>(sp => sp.GetRequiredService<ConfigStore>());
builder.Services.AddSingleton<ZigbeeGateway>();
builder.Services.AddSingleton<ICommandPublisher>(sp => sp.GetRequiredService<ZigbeeGateway>());
builder.Services.AddSingleton<IDeviceRemovalGateway>(sp => sp.GetRequiredService<ZigbeeGateway>());
builder.Services.AddSingleton<CommandService>();
builder.Services.AddSingleton<DeviceRemovalService>();
builder.Services.AddSingleton<DeviceNamingService>();
builder.Services.AddSingleton<DeviceProfileService>();
builder.Services.AddSingleton<IAutomationEventBus, AutomationEventBus>();
builder.Services.AddSingleton<IApplicationLog, ApplicationLog>();
builder.Services.AddSingleton<CurrentRoomService>();
builder.Services.AddSingleton<RunProgressTracker>();
builder.Services.AddSingleton<AutomationHistoryBuffer>();
builder.Services.AddSingleton<AutomationEngine>();
builder.Services.AddSingleton<LightingLearningService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ZigbeeGateway>());
builder.Services.AddHostedService<AutomationHostedService>();
builder.Services.AddHostedService<EnvironmentWorker>();
builder.Services.AddHostedService<NetworkWorker>();
builder.Services.AddHostedService<LightRecoveryWorker>();
builder.Services.AddHostedService<RampWorker>();
builder.Services.AddHostedService<RemoteCommandWorker>();
builder.Services.AddHostedService<HistoryMaintenanceWorker>();
builder.Services.AddHostedService<LightingLearningHostedService>();
builder.Services.AddHostedService<DeviceScheduleWorker>();
// Réponses compressées : l'egress Supabase est facturé au volume transféré.
builder.Services.AddHttpClient(Microsoft.Extensions.Options.Options.DefaultName)
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All });
builder.Services.AddMcpServer()
    .WithHttpTransport(options => options.SessionMode = HttpServerSessionMode.Stateless)
    .WithTools<HomeDomoticMcpTools>();
var app = builder.Build();
var key = app.Configuration["LOCAL_API_KEY"];
if (string.IsNullOrWhiteSpace(key) || key.Length < 16) throw new InvalidOperationException("Définir LOCAL_API_KEY (16 caractères minimum).");
await app.Services.GetRequiredService<Store>().InitializeAsync();
await app.Services.GetRequiredService<ConfigStore>().InitializeAsync();
await app.Services.GetRequiredService<Store>().PrepareLightRecoveryAsync();
await app.Services.GetRequiredService<LocalAccessStore>().InitializeAsync();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        if (ctx.File.Name.Equals("energie.html", StringComparison.OrdinalIgnoreCase))
            ctx.Context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
    }
});
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/api"))
    {
        var requestKey = ctx.Request.Headers["X-Local-Key"].ToString();
        var admin = System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(requestKey), System.Text.Encoding.UTF8.GetBytes(key));
        var mobilePath = ctx.Request.Path.StartsWithSegments("/api/mobile");
        var claim = ctx.Request.Path == "/api/mobile/pair/claim";
        var administrativePath = ctx.Request.Path.StartsWithSegments("/api/mobile/pair/open") ||
            ctx.Request.Path.StartsWithSegments("/api/mobile/clients") ||
            ctx.Request.Path.StartsWithSegments("/api/mobile/relay/ca");
        if (mobilePath && !ctx.Request.IsHttps && !administrativePath)
        { ctx.Response.StatusCode = 403; return; }
        if (!admin && !(claim && ctx.Request.IsHttps) && !administrativePath &&
            !(ctx.Request.IsHttps && await ctx.RequestServices.GetRequiredService<LocalAccessStore>()
                .ValidAsync(ctx.Request.Headers["X-Local-Token"].ToString())))
        { ctx.Response.StatusCode = 401; return; }
        if (administrativePath && !admin) { ctx.Response.StatusCode = 401; return; }
    }
    await next();
});
app.MapGet("/api/mobile/home", async (LocalAccessStore access) =>
    Results.Ok(new { id = await access.HomeIdAsync(), name = "Maison" }));
app.MapPost("/api/mobile/pair/open", (LocalAccessStore access) =>
    localCertificate is null ? Results.Problem("HTTPS local désactivé.", statusCode: 503) :
    Results.Ok(new { code = access.OpenPairing(), fingerprint = LocalTlsCertificate.Fingerprint(localCertificate),
        expiresInSeconds = 300 }));
app.MapPost("/api/mobile/pair/claim", async (LocalPairClaim request, HttpContext context, LocalAccessStore access) =>
{
    var token = await access.ClaimAsync(request.Code, context.Connection.RemoteIpAddress);
    return token is null ? Results.Unauthorized() : Results.Ok(new { token });
});
app.MapPost("/api/mobile/relay/enroll", (RelayEnrollment request, RelayAuthority relay) =>
{
    if (relay.Url is null) return Results.NotFound();
    try { return Results.Ok(new { url = relay.Url, certificate = relay.Issue(request.PublicKey ?? []) }); }
    catch (ArgumentException error) { return Results.BadRequest(error.Message); }
});
app.MapGet("/api/mobile/relay/ca", (RelayAuthority relay) => Results.Text(relay.AuthorityPem(), "application/x-pem-file"));
app.MapGet("/api/mobile/clients", async (LocalAccessStore access) => Results.Ok(await access.ClientsAsync()));
app.MapDelete("/api/mobile/clients/{id:guid}", async (Guid id, LocalAccessStore access) =>
{ await access.RevokeAsync(id); return Results.NoContent(); });
app.MapGet("/api/mobile/config", async (IConfigStore store) => Results.Ok(await store.ListAsync(includeDeleted: true)));
app.MapPut("/api/mobile/config/{id:guid}", async (Guid id, ConfigItem item, IConfigStore store, AutomationEngine engine, AutomationHistoryBuffer history) =>
{
    if (id != item.Id) return Results.BadRequest();
    try { await store.MergeAsync(item); if (item.Kind == "automation") history.Forget(id); if (item.Kind == "mode" && !item.Deleted) engine.Publish("mode.changed", item.Data); return Results.NoContent(); }
    catch (ArgumentException error) { return Results.BadRequest(error.Message); }
});
app.MapGet("/api/status", (ICommandPublisher z, IConfiguration c) => Results.Ok(new { mqttConnected = z.IsConnected, cloudEnabled = !string.IsNullOrWhiteSpace(c["SUPABASE_URL"]) }));
app.MapGet("/api/device-types", () => Results.Ok(DeviceTypeCatalog.All));
app.MapGet("/api/devices/profiles", async (DeviceProfileService profiles) => Results.Ok(await profiles.ListAsync()));
app.MapGet("/api/devices/{id}/profile", async (string id, DeviceProfileService profiles) =>
    !Validation.ValidId(id) ? Results.BadRequest("Identifiant invalide.") :
    await profiles.GetAsync(id) is { } p ? Results.Ok(p) : Results.NotFound());
app.MapGet("/api/devices/{id}/stats", async (string id, DeviceProfileService profiles) =>
    !Validation.ValidId(id) ? Results.BadRequest("Identifiant invalide.") :
    await profiles.GetAsync(id) is null ? Results.NotFound() : Results.Ok(await profiles.StatsAsync(id)));
app.MapGet("/api/devices", async (IDeviceStore s) => Results.Ok(await s.GetDevicesAsync()));
app.MapDelete("/api/devices/{id}", async (string id, DeviceRemovalService removal, CancellationToken token) =>
{
    try { return await removal.RemoveAsync(id, token) ? Results.NoContent() : Results.NotFound(); }
    catch (ArgumentException error) { return Results.BadRequest(error.Message); }
    catch (InvalidOperationException error) { return Results.Problem(error.Message, statusCode: 503); }
});
app.MapPut("/api/devices/{id}/name", async (string id, RenameDeviceRequest request, DeviceNamingService names) =>
{
    if (!Validation.ValidId(id)) return Results.BadRequest("Identifiant d'appareil invalide.");
    try { return await names.RenameAsync(id, request.Name) ? Results.NoContent() : Results.NotFound(); }
    catch (ArgumentException error) { return Results.BadRequest(error.Message); }
});
app.MapGet("/api/devices/{id}/linky", async (string id, DateTimeOffset since, LinkyStatistics stats, CancellationToken token) =>
    !Validation.ValidId(id) || since < DateTimeOffset.UtcNow.AddDays(-400) || since > DateTimeOffset.UtcNow
        ? Results.BadRequest("Période invalide.") : Results.Ok(await stats.ReadAsync(id, since, token)));
app.MapGet("/api/devices/{id}/history", async (string id, int? hours, IDeviceStore s) => !Validation.ValidId(id) || hours is < 1 or > 8760 ? Results.BadRequest("Paramètres invalides.") : !await s.DeviceExistsAsync(id) ? Results.NotFound() : Results.Ok(await s.GetMetricHoursAsync(id, hours ?? 168)));
app.MapGet("/api/metrics", async (int? hours, IDeviceStore s) =>
    hours is < 1 or > 8760 ? Results.BadRequest("Paramètres invalides.") : Results.Ok(await s.GetMetricHoursAsync(null, hours ?? 168)));
app.MapGet("/api/metrics/events", async (DateTimeOffset? from, DateTimeOffset? to, string? powerDevices, IDeviceStore s) =>
{
    var end = to ?? DateTimeOffset.UtcNow;
    var start = from ?? end.AddHours(-24);
    if (start >= end) return Results.BadRequest("Fenêtre invalide.");
    // Jusqu’à 36 h pour permettre un lookback (état contact avant la fenêtre affichée ≤ 24 h).
    if (end - start > TimeSpan.FromHours(36.01)) return Results.BadRequest("Période trop longue.");
    if (start < DateTimeOffset.UtcNow.AddHours(-40)) return Results.BadRequest("Fenêtre trop ancienne.");
    // powerDevices : ids séparés par virgule. Absent = tout le power (compat) ;
    // présent (même vide) = restreindre / omettre le power (Évolution : chauffage d’appoint seulement).
    IReadOnlyList<string>? powerIds = null;
    if (powerDevices is not null)
    {
        powerIds = powerDevices
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(Validation.ValidId)
            .Distinct(StringComparer.Ordinal)
            .Take(32)
            .ToArray();
    }
    var wantsPower = powerIds is null || powerIds.Count > 0;
    string[] props = wantsPower
        ? ["temperature", "humidity", "contact", "occupancy", "presence", "state", "position", "power"]
        : ["temperature", "humidity", "contact", "occupancy", "presence", "state", "position"];
    var page = await s.GetMetricEventsInRangeAsync(start, end, props, powerDeviceIds: powerIds);
    return Results.Ok(new
    {
        events = page.Events,
        truncated = page.Truncated,
        counts = page.Counts,
        complete = page.Truncated.Count == 0,
        from = start,
        to = end,
        powerDevices = powerIds
    });
});
app.MapGet("/api/energy/plugs", async (int? hours, double? houseKwh, bool? stack, string? linkyId, DateTimeOffset? from, DateTimeOffset? to, IDeviceStore s) =>
{
    if (hours is < 1 or > 8760) return Results.BadRequest("Paramètres invalides.");
    var end = to ?? DateTimeOffset.UtcNow;
    var start = from ?? end.AddHours(-(hours ?? 48));
    if (start >= end) return Results.BadRequest("Fenêtre invalide.");
    // metric_hourly est lu « depuis maintenant » : couvrir jusqu’au début de fenêtre.
    var spanHours = (int)Math.Clamp(Math.Ceiling((DateTimeOffset.UtcNow - start).TotalHours) + 24, 1, 8760);
    var devices = await s.GetDevicesAsync();
    var plugs = devices.Where(PlugEnergyBreakdown.LooksMeasuredPlug).Select(d => (d.Id, d.Name)).ToList();
    var metrics = await s.GetMetricHoursAsync(null, spanHours);
    var house = houseKwh is >= 0 ? houseKwh.Value : 0;
    var lid = linkyId;
    if (string.IsNullOrWhiteSpace(lid))
        lid = devices.FirstOrDefault(d => d.Name.Contains("linky", StringComparison.OrdinalIgnoreCase) || d.Name.Contains("compteur", StringComparison.OrdinalIgnoreCase))?.Id;
    return Results.Ok(PlugEnergyBreakdown.Build(plugs, metrics, house, start, end, stack == true, lid));
});
app.MapGet("/api/devices/{id}/events", async (string id, int? limit, IDeviceStore s) => !Validation.ValidId(id) || limit is < 1 or > 500 ? Results.BadRequest("Paramètres invalides.") : !await s.DeviceExistsAsync(id) ? Results.NotFound() : Results.Ok(await s.GetMetricEventsAsync(id, limit ?? 100)));
app.MapPost("/api/pair", async (PairRequest r, ICommandPublisher z) => { if (r.Seconds is < 1 or > 254) return Results.BadRequest("Durée invalide."); await z.PublishAsync("zigbee2mqtt/bridge/request/permit_join", new { value = true, time = r.Seconds }); return Results.Accepted(); });
app.MapPost("/api/actions", async (ActionRequest r, CommandService c) => { try { await c.ExecuteAsync(r); return Results.Accepted(); } catch (ArgumentException e) { return Results.BadRequest(e.Message); } catch (InvalidOperationException e) { return Results.Problem(e.Message, statusCode: 503); } });
app.MapGet("/api/config", async (string? kind, IConfigStore s) => Results.Ok(await s.ListAsync(kind)));
app.MapPut("/api/config/{id:guid}", async (Guid id, ConfigInput r, IConfigStore s, AutomationEngine e, AutomationHistoryBuffer h) => { try { var saved = await s.SaveLocalAsync(id, r); if (r.Kind == "automation") h.Forget(id); if (r.Kind == "mode") e.Publish("mode.changed", r.Data); return Results.Ok(saved); } catch (ArgumentException ex) { return Results.BadRequest(ex.Message); } });
app.MapPost("/api/config", async (ConfigInput r, IConfigStore s, AutomationEngine e) => { try { var saved = await s.SaveLocalAsync(null, r); if (r.Kind == "mode") e.Publish("mode.changed", r.Data); return Results.Created("/api/config", saved); } catch (ArgumentException ex) { return Results.BadRequest(ex.Message); } });
app.MapDelete("/api/config/{id:guid}", async (Guid id, IConfigStore s) => await s.DeleteLocalAsync(id) ? Results.NoContent() : Results.NotFound());
app.MapPost("/api/simulate", async (SimulationRequest r, AutomationEngine e) => { try { return Results.Ok(await e.SimulateAsync(r)); } catch (ArgumentException ex) { return Results.BadRequest(ex.Message); } });
app.MapGet("/api/runs", async (IConfigStore s) => Results.Ok(await s.RunsAsync()));
app.MapGet("/api/decisions", async (int? limit, IConfigStore s) => Results.Ok(await s.DecisionsAsync(limit ?? 80)));
app.MapGet("/api/health/devices", async (IDeviceStore store, IConfigStore configs, CurrentRoomService currentRoom) =>
{
    var devices = await store.GetDevicesAsync();
    var offline = devices.Where(d => d.Availability == "offline")
        .Select(d => new { d.Id, name = d.Name, d.Availability, d.UpdatedAt })
        .OrderBy(d => d.name)
        .ToList();
    var rooms = (await configs.ListAsync("room"))
        .Select(c => (c.Id, Name: c.Data.TryGetProperty("name", out var n) ? n.GetString() ?? c.Id.ToString() : c.Id.ToString()))
        .ToList();
    var assignments = (await configs.ListAsync("assignment"))
        .Select(c => (
            RoomId: c.Data.GetProperty("roomId").GetString() ?? "",
            Role: c.Data.GetProperty("role").GetString() ?? "",
            DeviceId: c.Data.GetProperty("deviceId").GetString() ?? ""))
        .ToList();
    var autos = await configs.ListAsync("automation");
    var vacateIds = PresenceVacateHealth.VacateSensorIdsFromAutomations(autos.Select(a => a.Data));
    var byId = devices.ToDictionary(d => d.Id, StringComparer.Ordinal);
    var allPresence = PresenceVacateHealth.Analyze(rooms, assignments, byId, vacateIds, DateTimeOffset.UtcNow);
    var presenceIssues = allPresence
        .Select(i => new { code = i.Code, roomId = i.RoomId, roomName = i.RoomName, detail = i.Detail, severity = i.Severity })
        .ToList();
    var locationText = await currentRoom.DescribeAsync();
    var snap = await currentRoom.GetSnapshotAsync();
    return Results.Ok(new
    {
        total = devices.Count,
        offlineCount = offline.Count,
        offline,
        presenceIssueCount = allPresence.Count(i => i.Severity != "info"),
        presenceIssues,
        location = locationText,
        currentRoom = new
        {
            roomId = snap.RoomId,
            roomName = snap.RoomName,
            sensorId = snap.SensorId,
            sensorName = snap.SensorName,
            since = snap.Since,
            lastDetectionAt = snap.LastDetectionAt,
            away = snap.Away,
            nightHold = snap.NightHold
        }
    });
});
app.MapGet("/api/backup/config", async (IConfigStore s) =>
{
    var items = await s.ListAsync(includeDeleted: false);
    return Results.Ok(new
    {
        exportedAt = DateTimeOffset.UtcNow,
        schemaVersion = 1,
        items = items.Select(i => new { i.Id, i.Kind, i.Data, i.EditedAt })
    });
});
app.MapPost("/api/backup/config", async (JsonElement body, IConfigStore s) =>
{
    if (!body.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
        return Results.BadRequest("Fichier de sauvegarde invalide.");
    var restored = 0;
    foreach (var item in items.EnumerateArray())
    {
        if (!item.TryGetProperty("kind", out var kind) || !item.TryGetProperty("data", out var data)) continue;
        Guid? id = item.TryGetProperty("id", out var idNode) && idNode.TryGetGuid(out var guid) ? guid : null;
        await s.SaveLocalAsync(id, new(kind.GetString()!, data.Clone()));
        restored++;
    }
    return Results.Ok(new { restored });
});
app.MapPost("/api/automations/{id:guid}/run", async (Guid id, ManualRunRequest request, AutomationEngine engine, CancellationToken token) =>
{
    try
    {
        var eventKey = "manual:" + request.RequestId;
        var status = await engine.RunManualAsync(id, request.RequestId, request.ExpectedEditedAt, token);
        return Results.Ok(new { status, eventKey, runId = eventKey });
    }
    catch (ArgumentException error) { return Results.BadRequest(error.Message); }
});
app.MapGet("/api/runs/live", (RunProgressTracker progress) => Results.Ok(progress.List()));
app.MapGet("/api/automations/{id:guid}/history", async (Guid id, IConfigStore s, RunProgressTracker progress, AutomationHistoryBuffer history) =>
{
    var item = await s.FindAsync(id);
    if (item is null || item.Deleted || item.Kind != "automation") return Results.NotFound();
    var name = item.Data.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
    var runs = (await s.RunsAsync(30, id)).Select(r => new { r.EventKey, r.StartedAt, r.Status, r.Details });
    var live = progress.List(40).Where(p => p.AutomationId == id).OrderByDescending(p => p.UpdatedAt).Take(5);
    return Results.Ok(new
    {
        automationId = id,
        ignoredByEngine = AutomationEngine.IsLegacyPresenceLightingRule(name)
            ? "Ce scénario n’est plus exécuté : la présence par pièce est gérée par la pièce courante." : null,
        runs,
        blocked = history.Blocked(id),
        live,
    });
});
app.MapGet("/api/runs/live/{eventKey}", (string eventKey, RunProgressTracker progress) =>
{
    var item = progress.Get(Uri.UnescapeDataString(eventKey));
    return item is null ? Results.NotFound() : Results.Ok(item);
});
app.MapGet("/api/facts/{key}", async (string key, ConfigStore s) => Results.Ok(await s.GetFactAsync(key)));
app.MapGet("/api/facts", async (IConfigStore s) => Results.Ok(await s.FactsAsync()));
app.MapGet("/api/presets", () => Results.Ok(PresetCatalog.All));
app.MapGet("/api/labels", (IWebHostEnvironment env) =>
{
    var path = Path.Combine(env.WebRootPath, "labels.json");
    return File.Exists(path) ? Results.File(path, "application/json") : Results.NotFound();
});
app.MapGet("/api/scenario-steps", (IWebHostEnvironment env) =>
{
    var path = Path.Combine(env.WebRootPath, "scenario-steps.json");
    return File.Exists(path) ? Results.File(path, "application/json") : Results.NotFound();
});
app.MapGet("/api/flow-cards", async (IWebHostEnvironment env) =>
{
    var path = Path.Combine(env.WebRootPath, "labels.json");
    if (!File.Exists(path)) return Results.NotFound();
    await using var stream = File.OpenRead(path);
    using var doc = await JsonDocument.ParseAsync(stream);
    if (!doc.RootElement.TryGetProperty("flowCards", out var cards)) return Results.NotFound();
    var triggers = doc.RootElement.TryGetProperty("triggers", out var t) ? t.Clone() : default;
    var actions = doc.RootElement.TryGetProperty("actions", out var a) ? a.Clone() : default;
    var conditions = doc.RootElement.TryGetProperty("conditions", out var c) ? c.Clone() : default;
    return Results.Json(new
    {
        schemaVersion = doc.RootElement.TryGetProperty("schemaVersion", out var v) ? v.GetInt32() : 1,
        flowCards = cards.Clone(),
        triggers,
        actions,
        conditions
    });
});
app.MapMcp("/api/mcp");
app.Run();




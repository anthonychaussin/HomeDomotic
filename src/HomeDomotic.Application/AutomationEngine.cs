using System.Text.Json;

namespace HomeDomotic.Application;

public sealed class AutomationEngine(IConfigStore config, IDeviceStore store, CommandService commands,
    IApplicationLog log, IAutomationEventBus events, CurrentRoomService currentRoom, RunProgressTracker progress,
    AutomationHistoryBuffer history)
{
    private readonly SemaphoreSlim executionGate = new(1);
    private readonly EastWindowProtection eastWindow = new(config, store);
    private readonly HomeReturnService homeReturn = new(config, store);
    private readonly RoomLuxService luxControl = new(config, store, commands);
    private readonly CurrentRoomService currentRoom = currentRoom;
    private readonly RunProgressTracker progress = progress;

    private sealed class EvaluationContext(IDeviceStore store, AutomationEvent? current = null, string? matchedAwaitKind = null)
    {
        private Task<List<Device>>? devices;
        public AutomationEvent? Current => current;
        /// <summary>Kind du déclencheur <c>awaitAny</c> / <c>awaitKind</c> qui a repris l’attente (ex. <c>return.motion</c>).</summary>
        public string? MatchedAwaitKind => matchedAwaitKind;
        public Task<List<Device>> DevicesAsync() => devices ??= store.GetDevicesAsync();
    }
    public void Publish(string kind, object payload, string? key = null) => events.Publish(kind, payload, key);

    public async Task RunAsync(CancellationToken token)
    {
        await foreach (var e in events.ReadAllAsync(token))
        {
            try
            {
                await executionGate.WaitAsync(token);
                try { await HandleAsync(e, token); }
                finally { executionGate.Release(); }
            }
            catch (Exception ex) { log.EventFailed(ex, e.Kind); }
        }
    }

    private const string WaitPrefix = "wait:";

    /// <summary>Anciennes routines présence neutralisées (remplacées par la pièce courante) : jamais exécutées.</summary>
    public static bool IsLegacyPresenceLightingRule(string? name) =>
        !string.IsNullOrWhiteSpace(name) &&
        (name.Contains("pièce active", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("piece active", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("éteindre si vide", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("eteindre si vide", StringComparison.OrdinalIgnoreCase));

    private async Task HandleAsync(AutomationEvent e, CancellationToken token)
    {
        // Localisation centrale (pièce courante) avant les scénarios legacy.
        try { await currentRoom.HandleEventAsync(e); }
        catch (Exception ex) { log.EventFailed(ex, "current-room:" + e.Kind); }
        if (await IsVacationPausedAsync()) return;
        await MaybeArmDoorArrivalGraceAsync(e);
        await ResumeWaitsAsync(e, token);
        var context = new EvaluationContext(store);
        foreach (var (id, rule) in await config.RulesAsync())
        {
            if (!rule.Enabled || !rule.Triggers.Any(t => TriggerMatches(t, e))) continue;
            var blocked = await ConditionExplainer.FirstFailingAsync(rule.Conditions, p => PredicateMatchesAsync(p, e.At, context));
            if (blocked is not null)
            {
                history.RecordBlocked(id, e.At, e.Kind, blocked.Path, blocked.Kind);
                continue;
            }
            // Neutralise les anciennes routines présence (remplacées par current-room).
            if (IsLegacyPresenceLightingRule(rule.Name)) continue;
            if (e.Kind == "network.quiet_departure" && !await DepartureStillCurrentAsync(e)) continue;
            var finish = rule.Actions.FirstOrDefault(a => a.Kind == "return.finish");
            // Les scénarios chaînés (arm + wait.event + finish) démarrent sur l’arrivée par la porte (home.arrival) :
            // ComputerReady ne s’applique qu’aux règles « finish seul ».
            var chainedReturn = rule.Actions.Any(a => a.Kind is "return.arm" or "wait.event");
            if (finish is not null && !chainedReturn && !await homeReturn.ComputerReadyAsync(finish.NetworkDeviceId!, e)) continue;
            RoomLuxService.Plan? luxPlan = null;
            var regulator = rule.Actions.FirstOrDefault(a => a.Kind == "room.regulate_lux");
            if (regulator is not null)
            {
                luxPlan = await luxControl.PlanAsync(regulator, e, DateTimeOffset.UtcNow);
                if (luxPlan is null) continue;
            }
            if (!await config.BeginRunAsync(id, e.Key, e.Payload)) continue;
            try
            {
                BeginProgress(e.Key, id, rule.Name, rule.Actions);
                var outcome = await RunActionsAsync(rule.Actions, 0, id, e.Key, e.Key, e, luxPlan, null, token);
                if (outcome.Status == ActionRunStatus.Waiting)
                {
                    progress.Finish(e.Key, "waiting");
                    continue;
                }
                if (outcome.Status == ActionRunStatus.Aborted)
                {
                    progress.Finish(e.Key, "aborted");
                    await config.FinishRunAsync(id, e.Key, "aborted", outcome.Message ?? "Scénario interrompu.");
                    continue;
                }
                progress.Finish(e.Key, "done");
                await config.FinishRunIfNoRampsAsync(id, e.Key);
            }
            catch (Exception ex)
            {
                progress.Finish(e.Key, "failed");
                await config.FinishRunAsync(id, e.Key, "failed", ex.Message);
                log.RuleFailed(ex, rule.Name);
            }
        }
    }

    private enum ActionRunStatus { Completed, Waiting, Aborted }
    private readonly record struct ActionRunOutcome(ActionRunStatus Status, string? Message = null);

    private async Task<ActionRunOutcome> RunActionsAsync(IReadOnlyList<AutomationAction> actions, int startIndex, Guid automationId,
        string segmentKey, string rootEventKey, AutomationEvent? e, RoomLuxService.Plan? luxPlan, string? matchedAwaitKind, CancellationToken token)
    {
        var context = new EvaluationContext(store, e, matchedAwaitKind);
        for (var i = startIndex; i < actions.Count; i++)
        {
            var action = actions[i];
            if (action.When is not null && !await ConditionsMatchAsync(action.When, e?.At ?? DateTimeOffset.UtcNow, context))
            {
                progress.MarkSkipped(segmentKey, i, "Condition non réunie");
                await config.LogDecisionAsync("action.skip", action.Kind, "skipped", "Condition d’action non réunie.",
                    new { automationId, segmentKey, action = action.Kind, matchedAwaitKind });
                continue;
            }
            if (action.Kind == "wait.event")
            {
                var timeoutMin = Math.Clamp(action.Minutes ?? 60, 1, 1440);
                progress.MarkRunning(segmentKey, i, DateTimeOffset.UtcNow.AddMinutes(timeoutMin));
                await SuspendWaitAsync(automationId, segmentKey, rootEventKey, i + 1, action, e);
                return new(ActionRunStatus.Waiting);
            }
            if (action.Kind == "wait.delay")
            {
                // Ne pas bloquer le moteur pendant l’attente : sinon un radar SDB
                // qui se déclenche pendant le délai Entrée est traité trop tard
                // (ou après un lights_off_elsewhere qui vient d’éteindre la SDB).
                var seconds = Math.Clamp(action.Minutes ?? 3, 1, 30);
                progress.MarkRunning(segmentKey, i, DateTimeOffset.UtcNow.AddSeconds(seconds));
                executionGate.Release();
                try { await Task.Delay(TimeSpan.FromSeconds(seconds), token); }
                finally { await executionGate.WaitAsync(token); }
                progress.MarkDone(segmentKey, i);
                continue;
            }
            progress.MarkRunning(segmentKey, i);
            try
            {
                if (action.Kind == "return.arm")
                {
                    if (e is null || !await homeReturn.ArmAsync(action.NetworkDeviceId!, e))
                    {
                        progress.MarkFailed(segmentKey, i, "Retour non préparé");
                        return new(ActionRunStatus.Aborted, "Retour non préparé (arrivée invalide ou déjà traitée).");
                    }
                }
                else if (action.Kind == "return.consume")
                {
                    if (e is null || !await homeReturn.ConsumeAsync(action.NetworkDeviceId!, e))
                    {
                        progress.MarkFailed(segmentKey, i, "Passage non validé");
                        return new(ActionRunStatus.Aborted, "Passage non validé (retour inactif ou événement trop ancien).");
                    }
                }
                else if (action.Kind == "return.finish")
                {
                    if (e is null || !await homeReturn.FinishAsync(action.NetworkDeviceId!, e))
                    {
                        progress.MarkFailed(segmentKey, i, "Retour non terminé");
                        return new(ActionRunStatus.Aborted, "Retour non terminé (PC ou conditions non réunies).");
                    }
                }
                else if (action.Kind == "return.cancel")
                {
                    await homeReturn.CancelAsync(action.NetworkDeviceId!);
                    await ClearWaitsForNetworkAsync(action.NetworkDeviceId!);
                    progress.MarkDone(segmentKey, i, "Parcours annulé");
                    return new(ActionRunStatus.Aborted, "Parcours retour annulé.");
                }
                else if (action.Kind == "home.end_return")
                {
                    // Clore le parcours retour sans interrompre le scénario (ex. Bonne nuit : extinction ensuite).
                    await homeReturn.CancelAsync(action.NetworkDeviceId!);
                    await ClearWaitsForNetworkAsync(action.NetworkDeviceId!);
                }
                else if (action.Kind == "room.regulate_lux") await luxControl.ApplyAsync(luxPlan!);
                else await ExecuteActionAsync(action, automationId, segmentKey, e, token);
                progress.MarkDone(segmentKey, i);
            }
            catch (Exception ex)
            {
                progress.MarkFailed(segmentKey, i, ex.Message);
                throw;
            }
        }
        return new(ActionRunStatus.Completed);
    }

    private async Task ClearWaitsForNetworkAsync(string networkDeviceId)
    {
        foreach (var fact in await config.FactsAsync())
        {
            if (!fact.Key.StartsWith(WaitPrefix, StringComparison.Ordinal)) continue;
            var data = fact.Value;
            if (!data.TryGetProperty("automationId", out var idNode) ||
                !idNode.TryGetGuid(out var automationId))
            {
                await config.DeleteFactAsync(fact.Key);
                continue;
            }
            var item = await config.FindAsync(automationId);
            if (item is null || item.Deleted || item.Kind != "automation")
            {
                await config.DeleteFactAsync(fact.Key);
                continue;
            }
            var rule = AutomationRule.Parse(item.Data);
            var linked = rule.Actions.Any(a =>
                a.Kind.StartsWith("return.", StringComparison.Ordinal) &&
                a.NetworkDeviceId == networkDeviceId);
            if (!linked) continue;
            await config.DeleteFactAsync(fact.Key);
            var segmentKey = data.TryGetProperty("eventKey", out var ek) ? ek.GetString() : null;
            var rootEventKey = data.TryGetProperty("rootEventKey", out var rk) ? rk.GetString() : segmentKey;
            if (!string.IsNullOrWhiteSpace(segmentKey))
                await config.FinishRunAsync(automationId, segmentKey, "aborted", "Parcours retour annulé.");
            if (!string.IsNullOrWhiteSpace(rootEventKey) && rootEventKey != segmentKey)
                await config.FinishRunAsync(automationId, rootEventKey!, "aborted", "Parcours retour annulé.");
        }
    }

    private async Task SuspendWaitAsync(Guid automationId, string segmentKey, string rootEventKey, int nextIndex,
        AutomationAction wait, AutomationEvent? e)
    {
        var timeout = Math.Clamp(wait.Minutes ?? 60, 1, 1440);
        var awaits = wait.AwaitTriggers();
        var resolvedDeviceId = wait.ResolveDeviceId(e) ?? wait.DeviceId;
        var payload = JsonSerializer.SerializeToElement(new
        {
            automationId,
            eventKey = segmentKey,
            rootEventKey,
            nextIndex,
            awaitKind = wait.AwaitKind,
            deviceId = resolvedDeviceId,
            property = wait.Property,
            @operator = wait.Operator,
            value = wait.Value,
            networkDeviceId = wait.NetworkDeviceId,
            awaitAny = awaits.Select(t => new
            {
                kind = t.Kind,
                deviceId = t.DeviceId == AutomationAction.EventDeviceId
                    ? (e?.Payload.TryGetProperty("deviceId", out var id) == true ? id.GetString() : t.DeviceId)
                    : t.DeviceId,
                property = t.Property,
                @operator = t.Operator,
                value = t.Value,
                networkDeviceId = t.NetworkDeviceId
            }).ToArray(),
            onTimeout = wait.OnTimeout is "continue" ? "continue" : "abort",
            expiresAt = DateTimeOffset.UtcNow.AddMinutes(timeout)
        });
        await config.SetFactAsync(WaitPrefix + Guid.NewGuid().ToString("N"), payload);
        await config.FinishRunAsync(automationId, segmentKey, "waiting",
            awaits.Count > 1 ? $"En attente de l’un de {awaits.Count} événements." : "En attente d’un événement.");
        if (segmentKey != rootEventKey)
            await config.FinishRunAsync(automationId, rootEventKey, "waiting", "En attente d’un événement.");
    }

    private async Task ResumeWaitsAsync(AutomationEvent e, CancellationToken token)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var fact in await config.FactsAsync())
        {
            if (!fact.Key.StartsWith(WaitPrefix, StringComparison.Ordinal)) continue;
            var data = fact.Value;
            if (!data.TryGetProperty("expiresAt", out var expiresNode) ||
                !expiresNode.TryGetDateTimeOffset(out var expires))
            {
                await config.DeleteFactAsync(fact.Key);
                continue;
            }
            var automationId = data.GetProperty("automationId").GetGuid();
            var segmentKey = data.GetProperty("eventKey").GetString()!;
            var rootEventKey = data.TryGetProperty("rootEventKey", out var root) ? root.GetString()! : segmentKey;
            var nextIndex = data.GetProperty("nextIndex").GetInt32();
            var onTimeout = data.TryGetProperty("onTimeout", out var ot) ? ot.GetString() : "abort";
            if (now > expires)
            {
                await config.DeleteFactAsync(fact.Key);
                if (onTimeout == "continue")
                {
                    // Conserver le deviceId de l’attente (pas l’événement incidental qui a vu l’expiration).
                    var resume = SyntheticWaitEvent(data, e);
                    await ContinueWaitAsync(automationId, segmentKey, rootEventKey, nextIndex, resume, null, token);
                }
                else
                {
                    await config.FinishRunAsync(automationId, segmentKey, "timed_out", "Délai d’attente dépassé.");
                    if (rootEventKey != segmentKey)
                        await config.FinishRunAsync(automationId, rootEventKey, "timed_out", "Délai d’attente dépassé.");
                }
                continue;
            }
            var candidates = new List<AutomationTrigger>();
            if (data.TryGetProperty("awaitAny", out var any) && any.ValueKind == JsonValueKind.Array)
            {
                foreach (var node in any.EnumerateArray())
                    candidates.Add(AutomationTrigger.Parse(node));
            }
            else
            {
                var awaitKind = data.GetProperty("awaitKind").GetString()!;
                candidates.Add(new AutomationTrigger(
                    awaitKind,
                    data.TryGetProperty("deviceId", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null,
                    data.TryGetProperty("property", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null,
                    data.TryGetProperty("operator", out var op) && op.ValueKind == JsonValueKind.String ? op.GetString() : null,
                    data.TryGetProperty("value", out var v) && v.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined ? v.Clone() : null,
                    data.TryGetProperty("networkDeviceId", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null,
                    null, null, 0));
            }
            var matched = candidates.FirstOrDefault(t => TriggerMatches(t, e));
            if (matched is null) continue;
            await config.DeleteFactAsync(fact.Key);
            await ContinueWaitAsync(automationId, segmentKey, rootEventKey, nextIndex, e, matched.Kind, token);
        }
    }

    private async Task ContinueWaitAsync(Guid automationId, string parentSegmentKey, string rootEventKey, int nextIndex,
        AutomationEvent e, string? matchedAwaitKind, CancellationToken token)
    {
        var item = await config.FindAsync(automationId);
        if (item is null || item.Deleted || item.Kind != "automation")
        {
            await config.FinishRunAsync(automationId, parentSegmentKey, "failed", "Scénario introuvable à la reprise.");
            if (rootEventKey != parentSegmentKey)
                await config.FinishRunAsync(automationId, rootEventKey, "failed", "Scénario introuvable à la reprise.");
            return;
        }
        var rule = AutomationRule.Parse(item.Data);
        var resumeKey = rootEventKey + ":r" + nextIndex + ":" + e.Key;
        if (!await config.BeginRunAsync(automationId, resumeKey, e.Payload)) return;
        try
        {
            // Reprend l’affichage d’étapes sur la clé racine si possible.
            if (progress.Get(rootEventKey) is null)
                BeginProgress(rootEventKey, automationId, rule.Name, rule.Actions);
            if (nextIndex > 0) progress.MarkDone(rootEventKey, nextIndex - 1, "Attente terminée");
            var outcome = await RunActionsAsync(rule.Actions, nextIndex, automationId, rootEventKey, rootEventKey, e, null, matchedAwaitKind, token);
            if (outcome.Status == ActionRunStatus.Waiting)
            {
                progress.Finish(rootEventKey, "waiting");
                return;
            }
            if (outcome.Status == ActionRunStatus.Aborted)
            {
                progress.Finish(rootEventKey, "aborted");
                await config.FinishRunAsync(automationId, resumeKey, "aborted", outcome.Message ?? "Suite interrompue.");
                await config.FinishRunAsync(automationId, rootEventKey, "aborted", outcome.Message ?? "Suite interrompue.");
                return;
            }
            progress.Finish(rootEventKey, "done");
            await config.FinishRunIfNoRampsAsync(automationId, resumeKey);
            await config.FinishRunAsync(automationId, rootEventKey, "done", "Suite après attente.");
        }
        catch (Exception ex)
        {
            progress.Finish(rootEventKey, "failed");
            await config.FinishRunAsync(automationId, resumeKey, "failed", ex.Message);
            await config.FinishRunAsync(automationId, rootEventKey, "failed", ex.Message);
            log.RuleFailed(ex, rule.Name);
        }
    }

    public async Task<string> RunManualAsync(Guid scenarioId, Guid requestId, DateTimeOffset expectedEditedAt, CancellationToken token)
    {
        await executionGate.WaitAsync(token);
        try { return await RunManualCoreAsync(scenarioId, requestId, expectedEditedAt, token); }
        finally { executionGate.Release(); }
    }

    private async Task<string> RunManualCoreAsync(Guid scenarioId, Guid requestId, DateTimeOffset expectedEditedAt, CancellationToken token)
    {
        var item = await config.FindAsync(scenarioId);
        if (item is null || item.Deleted || item.Kind != "automation" || item.EditedAt != expectedEditedAt)
            throw new ArgumentException("Le scénario a changé ou a été supprimé. Actualisez-le avant de confirmer.");
        var rule = AutomationRule.Parse(item.Data);
        if (rule.Actions.Any(a => a.Kind.StartsWith("return.") || a.Kind == "cover.open_on_return"))
            throw new ArgumentException("Le retour attend l’ouverture de la porte d’entrée (maison vide) et la détection du capteur.");
        if (rule.Actions.Any(a => a.Kind == "room.regulate_lux"))
            throw new ArgumentException("La régulation attend une nouvelle mesure du capteur.");
        var eventKey = "manual:" + requestId;
        var details = JsonSerializer.SerializeToElement(new { source = "manual", requestId });
        if (rule.Actions.Any(a => a.Kind == "wait.event"))
            throw new ArgumentException("Ce scénario attend un événement : lancez-le via son déclencheur, pas manuellement.");
        if (!await config.BeginRunAsync(scenarioId, eventKey, details)) return "already_started";
        try
        {
            BeginProgress(eventKey, scenarioId, rule.Name, rule.Actions);
            var outcome = await RunActionsAsync(rule.Actions, 0, scenarioId, eventKey, eventKey, null, null, null, token);
            if (outcome.Status == ActionRunStatus.Waiting)
            {
                progress.Finish(eventKey, "waiting");
                return "waiting";
            }
            if (outcome.Status == ActionRunStatus.Aborted)
            {
                progress.Finish(eventKey, "aborted");
                await config.FinishRunAsync(scenarioId, eventKey, "aborted", outcome.Message ?? "Scénario interrompu.");
                return "aborted";
            }
            progress.Finish(eventKey, "done");
            await config.FinishRunIfNoRampsAsync(scenarioId, eventKey);
            return "published";
        }
        catch (Exception ex)
        {
            progress.Finish(eventKey, "failed");
            await config.FinishRunAsync(scenarioId, eventKey, "failed", ex.Message);
            throw;
        }
    }

    private void BeginProgress(string eventKey, Guid automationId, string name, IReadOnlyList<AutomationAction> actions) =>
        progress.Start(eventKey, automationId, name,
            actions.Select(a => (a.Kind, RunProgressTracker.LabelFor(a.Kind))).ToList());

    private async Task<bool> DepartureStillCurrentAsync(AutomationEvent e)
    {
        if (DateTimeOffset.UtcNow - e.At > TimeSpan.FromMinutes(1)) return false;
        var fact = await config.GetFactAsync("network:" + e.Payload.GetProperty("networkDeviceId").GetString());
        return fact is not null && fact.Value.GetProperty("status").ValueEquals("absent") &&
            fact.Value.GetProperty("lastSeen").GetDateTimeOffset() == e.Payload.GetProperty("lastSeen").GetDateTimeOffset();
    }

    /// <summary>
    /// Condition <c>event.kind</c> : kind de l’événement courant, ou kind du déclencheur d’attente qui a repris (ex. <c>return.motion</c>).
    /// </summary>
    public static bool EventKindMatches(string? wanted, string? eventKind, string? matchedAwaitKind) =>
        !string.IsNullOrWhiteSpace(wanted) &&
        (string.Equals(wanted, matchedAwaitKind, StringComparison.Ordinal) ||
         string.Equals(wanted, eventKind, StringComparison.Ordinal));

    public static bool TriggerMatches(AutomationTrigger trigger, AutomationEvent e)
    {
        if (trigger.Kind == "return.motion")
            return e.Kind == "device.changed" && e.Payload.TryGetProperty("liveOccupancy", out var live) &&
                live.ValueKind == JsonValueKind.True && e.Payload.GetProperty("deviceId").ValueEquals(trigger.DeviceId) &&
                OccupancyBecameTrue(e.Payload.GetProperty("previous"), e.Payload.GetProperty("current"));
        if (trigger.Kind != e.Kind) return false;
        if (trigger.Kind is "manual.only" or "solar.check") return true;
        if (trigger.Kind == "network.quiet_departure")
            return trigger.NetworkDeviceId == e.Payload.GetProperty("networkDeviceId").GetString() &&
                e.Payload.TryGetProperty("missingSince", out var since) && since.TryGetDateTimeOffset(out var started) &&
                e.At - started >= TimeSpan.FromMinutes(15);
        if (trigger.Kind is "light.turned_on" or "sensor.lux") return trigger.DeviceId == e.Payload.GetProperty("deviceId").GetString();
        if (trigger.Kind == "device.changed")
        {
            if (trigger.DeviceId != e.Payload.GetProperty("deviceId").GetString()) return false;
            var current = e.Payload.GetProperty("current");
            var previous = e.Payload.GetProperty("previous");
            return current.TryGetProperty(trigger.Property!, out var now) &&
                previous.TryGetProperty(trigger.Property!, out var before) &&
                !ScenarioEvaluator.Matches(before, trigger.Operator!, trigger.Value!.Value) &&
                ScenarioEvaluator.Matches(now, trigger.Operator!, trigger.Value!.Value);
        }
        if (trigger.Kind is "network.enter" or "network.leave")
            return trigger.NetworkDeviceId == e.Payload.GetProperty("networkDeviceId").GetString();
        if (trigger.Kind == "clock.at")
            return trigger.Time == e.Payload.GetProperty("time").GetString() &&
                (trigger.Profile == "all" || trigger.Profile == e.Payload.GetProperty("profile").GetString());
        if (trigger.Kind is "sunrise" or "sunset")
            return trigger.OffsetMinutes == e.Payload.GetProperty("offsetMinutes").GetInt32();
        return true;
    }

    public async Task<object> SimulateAsync(SimulationRequest request)
    {
        var rule = AutomationRule.Parse(request.Scenario);
        var trigger = rule.Triggers.Any(t => TriggerMatches(t, request.Event));
        var simContext = new EvaluationContext(store, request.Event);
        var blocked = trigger
            ? await ConditionExplainer.FirstFailingAsync(rule.Conditions, p => PredicateMatchesAsync(p, request.Event.At, simContext))
            : null;
        var conditions = trigger && blocked is null;
        object? thermalEstimate = null;
        if (rule.ThermalPlan is { } plan)
        {
            var sensor = (await store.GetDevicesAsync()).FirstOrDefault(d => d.Id == plan.IndoorSensorId);
            var weather = await config.GetFactAsync("weather");
            if (sensor is not null && weather is not null)
            {
                using var state = JsonDocument.Parse(sensor.State);
                if (state.RootElement.TryGetProperty("temperature", out var indoorValue) &&
                    weather.Value.TryGetProperty("temperature_2m", out var outdoorValue))
                {
                    var indoor = indoorValue.GetDouble(); var outdoor = outdoorValue.GetDouble();
                    var lead = (int)Math.Clamp(Math.Ceiling(Math.Max(0, plan.TargetC - indoor) * plan.MinutesPerDegree +
                        Math.Max(0, 20 - outdoor) * plan.OutdoorPenaltyMinutesPerDegree), 0, 480);
                    thermalEstimate = new
                    {
                        indoorC = indoor,
                        outdoorC = outdoor,
                        targetC = plan.TargetC,
                        leadMinutes = lead,
                        desiredTime = plan.DesiredTime
                    };
                }
            }
        }
        var finish = rule.Actions.FirstOrDefault(a => a.Kind == "return.finish");
        var chainedReturn = rule.Actions.Any(a => a.Kind is "return.arm" or "wait.event");
        if (conditions && finish is not null && !chainedReturn)
            conditions = await homeReturn.ComputerReadyAsync(finish.NetworkDeviceId!, request.Event);
        var previews = new List<JsonElement>();
        if (conditions)
        {
            foreach (var item in request.Scenario.GetProperty("actions").EnumerateArray())
            {
                if (item.GetProperty("kind").GetString() == "home.lights_off_except_room")
                {
                    foreach (var light in await OtherLightsAsync(item.GetProperty("roomId").GetString()!))
                        previews.Add(JsonSerializer.SerializeToElement(new { kind = "device.set", deviceId = light, property = "state", value = "OFF" }));
                    continue;
                }
                if (item.GetProperty("kind").GetString() == "wait.delay")
                {
                    previews.Add(item.Clone());
                    continue;
                }
                if (item.GetProperty("kind").GetString() == "room.lights_off_elsewhere")
                {
                    previews.Add(JsonSerializer.SerializeToElement(new
                    {
                        kind = "room.lights_off_elsewhere",
                        roomId = item.GetProperty("roomId").GetString()
                    }));
                    continue;
                }
                if (item.GetProperty("kind").GetString() == "light.fade_off")
                {
                    var light = item.GetProperty("deviceId").GetString()!;
                    if (await NeedsFadeAsync(light, request.Event.At))
                        previews.Add(JsonSerializer.SerializeToElement(new { kind = "light.fade_off", deviceId = light, state = "OFF", transition = 60 * item.GetProperty("minutes").GetInt32() }));
                    continue;
                }
                if (item.GetProperty("kind").GetString() == "room.regulate_lux")
                {
                    var preview = await luxControl.PlanAsync(AutomationAction.Parse(item), request.Event, DateTimeOffset.UtcNow);
                    if (preview is not null) previews.AddRange(preview.Steps.Select(s => JsonSerializer.SerializeToElement(
                        new { kind = "device.set", deviceId = s.DeviceId, property = "brightness_step", value = s.Amount })));
                    continue;
                }
                if (item.GetProperty("kind").GetString() == "cover.open_on_return")
                {
                    var cover = item.GetProperty("deviceId").GetString()!;
                    if (!await OpenedRecentlyAsync(cover, request.Event.At) &&
                        await homeReturn.CanOpenAsync(item.GetProperty("networkDeviceId").GetString()!, cover, request.Event.At))
                        previews.Add(JsonSerializer.SerializeToElement(new { kind = "device.set", deviceId = cover, property = "state", value = "OPEN" }));
                    continue;
                }
                if (item.GetProperty("kind").GetString() == "cover.open_for_sun")
                {
                    var cover = item.GetProperty("deviceId").GetString()!;
                    if (await SolarGainAllowedAsync(cover, item.GetProperty("networkDeviceId").GetString()!, item.GetProperty("sensorId").GetString()!,
                        item.TryGetProperty("allowSun", out var sun) && sun.ValueKind == JsonValueKind.True, request.Event.At))
                        previews.Add(JsonSerializer.SerializeToElement(new { kind = "device.set", deviceId = cover, property = "state", value = "OPEN" }));
                    continue;
                }
                if (item.GetProperty("kind").GetString() == "cover.close_unless_closed")
                {
                    var cover = item.GetProperty("deviceId").GetString()!;
                    if (await ShouldCloseAsync(cover)) previews.Add(JsonSerializer.SerializeToElement(new { kind = "device.set", deviceId = cover, property = "state", value = "CLOSE" }));
                    continue;
                }
                if (item.GetProperty("kind").GetString() != "light.default_white") { previews.Add(item); continue; }
                var deviceId = item.GetProperty("deviceId").GetString()!;
                var mired = await DefaultWhiteAsync(deviceId, request.Event.At);
                if (mired.HasValue) previews.Add(JsonSerializer.SerializeToElement(new { kind = "device.set", deviceId, property = "color_temp", value = mired.Value }));
            }
        }
        return new
        {
            triggerMatched = trigger,
            conditionsMatched = conditions,
            blockedBy = blocked?.Path,
            blockedKind = blocked?.Kind,
            actions = previews,
            thermalEstimate
        };
    }

    private async Task<bool> ConditionsMatchAsync(AutomationCondition condition, DateTimeOffset at, EvaluationContext context)
    {
        switch (condition)
        {
            case AllCondition all:
                foreach (var child in all.Children) if (!await ConditionsMatchAsync(child, at, context)) return false;
                return true;
            case AnyCondition any:
                foreach (var child in any.Children) if (await ConditionsMatchAsync(child, at, context)) return true;
                return false;
            case NotCondition no: return !await ConditionsMatchAsync(no.Inner, at, context);
            case PredicateCondition p: return await PredicateMatchesAsync(p, at, context);
            default: throw new InvalidOperationException("Condition inconnue.");
        }
    }

    private async Task<bool> PredicateMatchesAsync(PredicateCondition p, DateTimeOffset at, EvaluationContext context)
    {
        if (p.Kind == "device.value")
        {
            if ((p.Property is "temperature" or "humidity") &&
                await ClimateIgnoresAsync(p.DeviceId!, p.Property!, at))
                return false;
            var device = (await context.DevicesAsync()).FirstOrDefault(d => d.Id == p.DeviceId);
            if (device is null) return false; using var doc = JsonDocument.Parse(device.State);
            if (!doc.RootElement.TryGetProperty(p.Property!, out var value)) return false;
            // Conditions scénario : % d’ouverture (humain), pas le rouleau Z2M brut.
            if (p.Property == "position" &&
                DeviceProfileResolver.ResolveTypeId(device, null, doc.RootElement) == DeviceTypeCatalog.Cover &&
                CoverSemantics.TryReadRoller(doc.RootElement, out var roller))
            {
                value = JsonSerializer.SerializeToElement(CoverSemantics.ToOpenPercent(roller)!);
            }
            return ScenarioEvaluator.Matches(value, p.Operator!, p.Value!.Value);
        }
        if (p.Kind == "weather.value")
        {
            var weather = await config.GetFactAsync("weather");
            return weather is not null && weather.Value.TryGetProperty("updatedAt", out var updated) &&
                DateTimeOffset.TryParse(updated.GetString(), out var observed) &&
                at - observed <= TimeSpan.FromHours(2) && observed <= at.AddMinutes(5) &&
                weather.Value.TryGetProperty(p.Property!, out var value) &&
                ScenarioEvaluator.Matches(value, p.Operator!, p.Value!.Value);
        }
        if (p.Kind == "mode")
        {
            var mode = (await config.ListAsync("mode")).FirstOrDefault();
            return (mode?.Data.GetProperty("value").GetString() ?? "home") == p.Value!.Value.GetString();
        }
        if (p.Kind == "day.profile") return await DayProfileAsync(at) == p.Value!.Value.GetString();
        if (p.Kind == "session.active")
        {
            var active = await config.GetFactAsync("session:" + p.SessionId);
            return (active?.GetProperty("active").GetBoolean() ?? false) == p.Value!.Value.GetBoolean();
        }
        if (p.Kind == "network.presence")
        {
            var state = await config.GetFactAsync("network:" + p.NetworkDeviceId);
            return state is not null && state.Value.GetProperty("status").GetString() == p.Value!.Value.GetString();
        }
        if (p.Kind == "cover.sun_gain")
            return await SolarGainAllowedAsync(p.DeviceId!, p.NetworkDeviceId!, p.SensorId!, p.AllowSun, at);
        if (p.Kind == "event.kind")
            return EventKindMatches(p.Value!.Value.GetString(), context.Current?.Kind, context.MatchedAwaitKind);
        if (p.Kind == "home.quiet")
        {
            var sensors = (await context.DevicesAsync()).Where(d =>
                d.Capabilities?.Any(c => c.Property is "occupancy" or "presence") == true || HasOccupancy(d)).ToList();
            if (sensors.Count == 0) return false;
            foreach (var sensor in sensors)
            {
                using var state = JsonDocument.Parse(sensor.State);
                if (!sensor.StateFresh || sensor.Availability != "online" ||
                    !TryOccupied(state.RootElement, out var occupied) || occupied ||
                    await store.SensorChangedSinceAsync(sensor.Id, at.AddMinutes(-15))) return false;
            }
            return true;
        }
        if (p.Kind is "return.pending" or "return.protected")
            return await homeReturn.PendingAsync(p.NetworkDeviceId!, at, p.Kind == "return.protected");
        if (p.Kind == "room.presence")
        {
            var assignments = (await config.ListAsync("assignment")).Where(a =>
                a.Data.GetProperty("roomId").GetString() == p.RoomId &&
                a.Data.GetProperty("role").GetString() == "sensor");
            var since = at.AddMinutes(-30);
            if (p.SinceSunrise)
            {
                var sun = await config.GetFactAsync("sun");
                if (sun is not null && sun.Value.TryGetProperty("sunrise", out var sunrise) &&
                    DateTimeOffset.TryParse(sunrise.GetString(), out var time)) since = time;
            }
            foreach (var a in assignments)
                if (await store.WasOccupiedSinceAsync(a.Data.GetProperty("deviceId").GetString()!, since)) return true;
            return false;
        }
        if (p.Kind == "sun.after")
        {
            var sun = await config.GetFactAsync("sun");
            return sun is not null && sun.Value.TryGetProperty("sunrise", out var rise) &&
                DateTimeOffset.TryParse(rise.GetString(), out var time) && at >= time && at < time.AddDays(1);
        }
        if (p.Kind == "time.window")
        {
            var settings = (await config.ListAsync("settings")).FirstOrDefault();
            var zone = TimeZoneInfo.FindSystemTimeZoneById(settings?.Data.TryGetProperty("timeZone", out var tz) == true
                ? tz.GetString()! : "Europe/Berlin");
            var local = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);
            var start = TimeOnly.Parse(p.Start!); var end = TimeOnly.Parse(p.End!);
            return start <= end ? local >= start && local <= end : local >= start || local <= end;
        }
        return false;
    }

    private async Task<bool> OpenedRecentlyAsync(string cover, DateTimeOffset at)
    {
        var last = await config.GetFactAsync("opening:" + cover);
        return last is not null && Time(last.Value, "at", out var published) && (at - published).Duration() < TimeSpan.FromMinutes(2);
    }

    private Task MarkOpeningAsync(string cover) => config.SetFactAsync("opening:" + cover,
        JsonSerializer.SerializeToElement(new { at = DateTimeOffset.UtcNow }));

    private async Task<bool> SolarGainAllowedAsync(string coverId, string phoneId, string sensorId, bool allowSun, DateTimeOffset at)
    {
        var (ok, reason) = await EvaluateSolarGainAsync(coverId, phoneId, sensorId, allowSun, at);
        await config.LogDecisionAsync("cover.sun_gain", coverId, ok ? "open" : "block", reason,
            new { phoneId, sensorId, allowSun, at });
        return ok;
    }

    private async Task<(bool Ok, string Reason)> EvaluateSolarGainAsync(
        string coverId, string phoneId, string sensorId, bool allowSun, DateTimeOffset at)
    {
        var sun = await config.GetFactAsync("sun");
        if (sun is null || !Time(sun.Value, "sunrise", out var rise) || !Time(sun.Value, "sunset", out var set) ||
            at < rise || at >= set) return (false, "Hors jour solaire (avant lever ou après coucher).");
        var phone = await config.GetFactAsync("network:" + phoneId);
        if (phone is null || !phone.Value.TryGetProperty("status", out var status) || !status.ValueEquals("present") ||
            !Time(phone.Value, "lastSeen", out var seen) || seen > at || at - seen > TimeSpan.FromSeconds(90))
            return (false, "Téléphone absent ou présence réseau trop ancienne (> 90 s).");
        var mode = (await config.ListAsync("mode")).FirstOrDefault();
        if (mode?.Data.TryGetProperty("value", out var value) == true &&
            (value.ValueEquals("away") || value.ValueEquals("vacation")))
            return (false, value.ValueEquals("vacation") ? "Mode Vacances actif." : "Mode Absent actif.");
        if (await homeReturn.PendingAsync(phoneId, at)) return (false, "Parcours retour en cours.");
        if (await OpenedRecentlyAsync(coverId, at)) return (false, "Ouverture déjà demandée récemment.");
        if (await eastWindow.BlocksAsync(coverId, at, rise, set)) return (false, "Protection chaleur façade est.");
        if (!(allowSun && await IsSunnyAsync(at)))
        {
            if (at < rise.AddHours(1)) return (false, "Avant lever + 1 h (attente présence du matin).");
            if (!Time(phone.Value, "presentSince", out var arrival) || arrival > at)
                return (false, "Séjour Wi‑Fi du téléphone invalide.");
            var since = arrival > rise ? arrival : rise;
            if (!await store.WasOccupiedSinceAsync(sensorId, since, at))
                return (false, "Aucune présence salon depuis le lever solaire.");
            // ok via présence
        }
        else
        {
            // branche soleil
        }
        var cover = (await store.GetDevicesAsync()).FirstOrDefault(d => d.Id == coverId);
        if (cover is not { Availability: "online", StateFresh: true })
            return (false, "Volet hors ligne ou état non frais.");
        using var state = JsonDocument.Parse(cover.State);
        if (!Number(state.RootElement, "position", out var position) || position is <= 0 or > 100)
            return (false, "Volet déjà ouvert (position 0) ou position inconnue.");
        if (await store.CoverOverriddenSinceAsync(coverId, rise))
            return (false, "Commande manuelle du volet depuis le lever (journée bloquée).");
        var path = allowSun && await IsSunnyAsync(at) ? "météo ensoleillée" : "présence salon depuis le lever";
        return (true, "Ouverture autorisée (" + path + ").");
    }

    private async Task<bool> IsSunnyAsync(DateTimeOffset at)
    {
        var weather = await config.GetFactAsync("weather");
        return weather is not null && Time(weather.Value, "observedAt", out var observed) && observed <= at &&
            at - observed <= TimeSpan.FromMinutes(30) && Number(weather.Value, "cloud_cover", out var clouds) &&
            clouds is >= 0 and <= 35 && Number(weather.Value, "shortwave_radiation", out var watts) && watts >= 150;
    }

    private static bool Time(JsonElement obj, string key, out DateTimeOffset result)
    {
        result = default;
        return obj.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String && value.TryGetDateTimeOffset(out result);
    }

    private static bool Number(JsonElement obj, string key, out double result)
    {
        result = default;
        return obj.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out result);
    }

    private static bool HasOccupancy(Device device)
    {
        using var state = JsonDocument.Parse(device.State);
        return TryOccupied(state.RootElement, out _);
    }

    /// <summary>PIR (<c>occupancy</c>) ou radar (<c>presence</c>).</summary>
    public static bool TryOccupied(JsonElement state, out bool occupied)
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

    public static bool OccupancyBecameTrue(JsonElement previous, JsonElement current)
    {
        if (current.TryGetProperty("occupancy", out var nowOcc) && previous.TryGetProperty("occupancy", out var beforeOcc))
            return beforeOcc.ValueKind == JsonValueKind.False && nowOcc.ValueKind == JsonValueKind.True;
        if (current.TryGetProperty("presence", out var nowPres) && previous.TryGetProperty("presence", out var beforePres))
            return beforePres.ValueKind == JsonValueKind.False && nowPres.ValueKind == JsonValueKind.True;
        return false;
    }

    private async Task<bool> ShouldCloseAsync(string id)
    {
        var device = (await store.GetDevicesAsync()).FirstOrDefault(d => d.Id == id);
        if (device is null) return false;
        if (!device.StateFresh || device.Availability != "online") return true;
        using var state = JsonDocument.Parse(device.State);
        return !state.RootElement.TryGetProperty("position", out var position) || position.ValueKind != JsonValueKind.Number ||
            !position.TryGetDouble(out var value) || value != 100;
    }

    public async Task<string> DayProfileAsync(DateTimeOffset at)
    {
        var settings = (await config.ListAsync("settings")).FirstOrDefault();
        var zone = TimeZoneInfo.FindSystemTimeZoneById(settings?.Data.TryGetProperty("timeZone", out var tz) == true
            ? tz.GetString()! : "Europe/Berlin");
        var day = TimeZoneInfo.ConvertTime(at, zone).Date;
        var exception = (await config.ListAsync("schedule_exception")).FirstOrDefault(e =>
            e.Data.GetProperty("date").GetString() == day.ToString("yyyy-MM-dd"));
        if (exception is not null) return exception.Data.GetProperty("profile").GetString()!;
        return day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? "weekend" : "weekday";
    }

    private async Task<int?> DefaultWhiteAsync(string deviceId, DateTimeOffset at)
    {
        var device = (await store.GetDevicesAsync()).FirstOrDefault(d => d.Id == deviceId);
        var capability = device?.Capabilities?.FirstOrDefault(c => c.Property == "color_temp");
        var settings = (await config.ListAsync("settings")).FirstOrDefault();
        var zone = TimeZoneInfo.FindSystemTimeZoneById(settings?.Data.TryGetProperty("timeZone", out var tz) == true
            ? tz.GetString()! : "Europe/Berlin");
        if (settings is null || !settings.Data.TryGetProperty("latitude", out var latitude) ||
            !settings.Data.TryGetProperty("longitude", out var longitude)) return null;
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);
        var sun = SolarTimes.ForDate(date, latitude.GetDouble(), longitude.GetDouble());
        return sun is null ? null : DeviceStatePolicy.DefaultWhiteMired(at, sun.Value.Sunrise, sun.Value.Sunset, capability);
    }

    private async Task<IEnumerable<string>> OtherLightsAsync(string excludedRoom) =>
        (await config.ListAsync("assignment")).Where(x => x.Data.GetProperty("role").ValueEquals("light") &&
            !x.Data.GetProperty("roomId").ValueEquals(excludedRoom))
            .Select(x => x.Data.GetProperty("deviceId").GetString()!).Distinct();

    private static readonly TimeSpan PresenceStableFor = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan PresenceWindow = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan PresenceClearFor = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan PresenceOffCooldown = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan PresenceVacateClearFor = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan ArrivalQuietFor = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan ArrivalGraceFor = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan DoorArrivalGraceFor = TimeSpan.FromSeconds(12);

    private static AutomationEvent SyntheticWaitEvent(JsonElement waitData, AutomationEvent fallback)
    {
        if (waitData.TryGetProperty("deviceId", out var device) && device.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(device.GetString()))
        {
            return new AutomationEvent(
                "wait.timeout",
                JsonSerializer.SerializeToElement(new { deviceId = device.GetString() }),
                fallback.Key + ":timeout",
                DateTimeOffset.UtcNow);
        }
        return fallback;
    }

    /// <summary>
    /// Éteint les lumières de la pièce du capteur s’il est encore libre (hystérésis).
    /// Utilisé après une attente d’absence prolongée — ne rallume rien.
    /// </summary>
    private async Task LightsOffForSensorAsync(string? sensorId, DateTimeOffset at)
    {
        if (string.IsNullOrWhiteSpace(sensorId)) return;
        var assignments = await config.ListAsync("assignment");
        var sensorAsg = assignments.FirstOrDefault(a =>
            a.Data.GetProperty("role").ValueEquals("sensor") &&
            a.Data.GetProperty("deviceId").ValueEquals(sensorId));
        if (sensorAsg is null)
        {
            await config.LogDecisionAsync("room.lights_off_for_sensor", sensorId, "skip", "Capteur sans pièce.", null);
            return;
        }
        var roomId = sensorAsg.Data.GetProperty("roomId").GetString()!;
        var devices = await store.GetDevicesAsync();
        var byId = devices.ToDictionary(d => d.Id, StringComparer.Ordinal);
        var roomSensors = assignments.Where(a =>
                a.Data.GetProperty("role").ValueEquals("sensor") &&
                a.Data.GetProperty("roomId").ValueEquals(roomId))
            .Select(a => a.Data.GetProperty("deviceId").GetString()!).ToList();
        if (!await RoomIsClearForAsync(roomSensors, byId, at, PresenceVacateClearFor))
        {
            await config.LogDecisionAsync("room.lights_off_for_sensor", roomId, "skip",
                "Présence revenue ou trop récente — pas d’extinction.", new { sensorId });
            return;
        }
        var coolKey = "presence-vacate:" + roomId;
        var cool = await config.GetFactAsync(coolKey);
        if (cool is not null && Time(cool.Value, "until", out var until) && until > at)
        {
            await config.LogDecisionAsync("room.lights_off_for_sensor", roomId, "skip",
                "Cooldown anti-rebond vacate encore actif.", new { until });
            return;
        }
        foreach (var light in assignments.Where(a =>
                     a.Data.GetProperty("role").ValueEquals("light") &&
                     a.Data.GetProperty("roomId").ValueEquals(roomId)))
        {
            var lightId = light.Data.GetProperty("deviceId").GetString()!;
            await commands.ExecuteAsync(new(lightId, "state", JsonSerializer.SerializeToElement("OFF")), "automation");
        }
        await config.SetFactAsync(coolKey,
            JsonSerializer.SerializeToElement(new { at, until = at.Add(PresenceOffCooldown) }));
        await config.LogDecisionAsync("room.lights_off_for_sensor", roomId, "off",
            "Absence prolongée confirmée — lumières de la pièce éteintes.", new { sensorId });
    }

    /// <summary>
    /// Éteint toutes les lumières des pièces à radar <b>sans</b> présence effective,
    /// dès qu’au moins une autre pièce a une présence « globale » (tolérante au flicker).
    /// Toutes les ampoules d’une pièce sont coupées avant le cooldown (bug baignoire/toilettes).
    /// </summary>
    private async Task LightsOffElsewhereAsync(string keepRoomId)
    {
        var now = DateTimeOffset.UtcNow;
        var assignments = await config.ListAsync("assignment");
        var devices = await store.GetDevicesAsync();
        var byId = devices.ToDictionary(d => d.Id, StringComparer.Ordinal);
        var sensorsByRoom = assignments.Where(a => a.Data.GetProperty("role").ValueEquals("sensor"))
            .GroupBy(a => a.Data.GetProperty("roomId").GetString()!)
            .ToDictionary(g => g.Key, g => g.Select(a => a.Data.GetProperty("deviceId").GetString()!).ToList(),
                StringComparer.Ordinal);
        var lightsByRoom = assignments.Where(a => a.Data.GetProperty("role").ValueEquals("light"))
            .GroupBy(a => a.Data.GetProperty("roomId").GetString()!)
            .ToDictionary(g => g.Key, g => g.Select(a => a.Data.GetProperty("deviceId").GetString()!).Distinct().ToList(),
                StringComparer.Ordinal);

        var occupiedRooms = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (roomId, sensors) in sensorsByRoom)
            if (await RoomHasEffectivePresenceAsync(sensors, byId, now))
                occupiedRooms.Add(roomId);

        if (occupiedRooms.Count == 0)
        {
            await config.LogDecisionAsync("room.lights_off_elsewhere", keepRoomId, "skip",
                "Aucune pièce à présence effective — pas d’extinction croisée.", new { keepRoomId });
            return;
        }

        foreach (var (roomId, lights) in lightsByRoom)
        {
            if (occupiedRooms.Contains(roomId)) continue;
            if (!sensorsByRoom.TryGetValue(roomId, out var targetSensors)) continue; // pas de radar → ne pas toucher

            if (await ShouldProtectEntranceAsync(roomId, now))
            {
                await config.LogDecisionAsync("room.lights_off_elsewhere", roomId, "skip",
                    "Entrée protégée (retour en cours ou arrivée récente).",
                    new { keepRoomId, roomId, occupied = occupiedRooms.ToArray() });
                continue;
            }

            // Pendant l’arrivée, ne pas éteindre la SDB : le radar entrée reste
            // souvent vrai pendant qu’on passe dans la salle de bains.
            var bathId = await FindRoomIdByNameAsync("Salle de bains");
            if (bathId is not null && string.Equals(roomId, bathId, StringComparison.Ordinal))
            {
                var grace = await config.GetFactAsync("arrival-grace");
                var door = await config.GetFactAsync("arrival-door-grace");
                var arrivalActive = (grace is not null && Time(grace.Value, "until", out var gu) && gu > now)
                    || (door is not null && Time(door.Value, "until", out var du) && du > now);
                if (arrivalActive)
                {
                    await config.LogDecisionAsync("room.lights_off_elsewhere", roomId, "skip",
                        "SDB protégée pendant l’arrivée (évite d’éteindre en marchant vers la baignoire).",
                        new { keepRoomId, roomId });
                    continue;
                }
            }

            if (!await RoomIsClearForAsync(targetSensors, byId, now, PresenceClearFor))
            {
                await config.LogDecisionAsync("room.lights_off_elsewhere", roomId, "skip",
                    "Cible encore occupée ou présence trop récente (hystérésis).",
                    new { keepRoomId, roomId, occupied = occupiedRooms.ToArray() });
                continue;
            }

            var coolKey = "presence-off:" + roomId;
            var cool = await config.GetFactAsync(coolKey);
            DateTimeOffset coolUntil = default;
            var cooldownActive = cool is not null && Time(cool.Value, "until", out coolUntil) && coolUntil > now;
            var lit = new List<string>();
            foreach (var lightId in lights)
            {
                if (!byId.TryGetValue(lightId, out var lightDev)) continue;
                using var st = JsonDocument.Parse(lightDev.State);
                if (st.RootElement.TryGetProperty("state", out var s) &&
                    s.ValueKind == JsonValueKind.String &&
                    s.GetString()?.Equals("ON", StringComparison.OrdinalIgnoreCase) == true)
                    lit.Add(lightId);
            }
            if (cooldownActive && lit.Count == 0)
            {
                await config.LogDecisionAsync("room.lights_off_elsewhere", roomId, "skip",
                    "Cooldown anti-rebond encore actif.", new { keepRoomId, roomId, until = coolUntil });
                continue;
            }
            // Toutes les ampoules encore ON, puis un seul cooldown pièce
            // (évite le bug toilettes→cooldown→baignoire skip).
            var targets = lit.Count > 0 ? lit : lights;
            foreach (var lightId in targets)
                await commands.ExecuteAsync(new(lightId, "state", JsonSerializer.SerializeToElement("OFF")), "automation");
            await config.SetFactAsync(coolKey, JsonSerializer.SerializeToElement(new
            {
                at = now,
                until = now.Add(PresenceOffCooldown),
                from = keepRoomId,
                lights = targets
            }));
            await config.LogDecisionAsync("room.lights_off_elsewhere", roomId, "off",
                "Présence effective ailleurs ; pièce vide — toutes les lumières éteintes.",
                new { keepRoomId, occupied = occupiedRooms.ToArray(), lights = targets });
        }
    }

    /// <summary>
    /// Présence « globale » : état actuel vrai, ou ≥ 12 s cumulées de présence dans les 60 s
    /// (tolère les trous de flicker du radar chambre).
    /// </summary>
    private async Task<bool> RoomHasEffectivePresenceAsync(IReadOnlyList<string> sensorIds,
        IReadOnlyDictionary<string, Device> byId, DateTimeOffset now)
    {
        foreach (var sensorId in sensorIds)
        {
            if (!byId.TryGetValue(sensorId, out var device) || device.Availability != "online")
                continue;
            using var state = JsonDocument.Parse(device.State);
            if (!TryOccupied(state.RootElement, out var occupied)) continue;
            if (occupied) return true;
            var events = await store.GetMetricEventsAsync(sensorId, 80);
            var samples = PresenceSamples(events, occupied, now);
            if (OccupiedSecondsInWindow(samples, now, PresenceWindow) >= PresenceStableFor.TotalSeconds)
                return true;
        }
        return false;
    }

    /// <summary>Échantillons (at, occupied) du plus ancien au plus récent, bornés à la fenêtre.</summary>
    public static List<(DateTimeOffset At, bool Occupied)> PresenceSamples(
        IEnumerable<MetricEvent> events, bool currentOccupied, DateTimeOffset now)
    {
        var start = now - PresenceWindow - TimeSpan.FromSeconds(5);
        var points = events
            .Where(e => (e.Property is "occupancy" or "presence") &&
                        e.RecordedAt >= start &&
                        e.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            .Select(e => (At: e.RecordedAt, Occupied: e.Value.ValueKind == JsonValueKind.True))
            .OrderBy(e => e.At)
            .ToList();
        points.Add((now, currentOccupied));
        return points;
    }

    public static double OccupiedSecondsInWindow(
        IReadOnlyList<(DateTimeOffset At, bool Occupied)> samples, DateTimeOffset now, TimeSpan window)
    {
        if (samples.Count == 0) return 0;
        var start = now - window;
        var total = 0.0;
        for (var i = 0; i < samples.Count; i++)
        {
            var from = samples[i].At < start ? start : samples[i].At;
            var to = i + 1 < samples.Count ? samples[i + 1].At : now;
            if (to < start) continue;
            if (from > now) break;
            if (to > now) to = now;
            if (from < start) from = start;
            if (samples[i].Occupied && to > from)
                total += (to - from).TotalSeconds;
        }
        return total;
    }

    private async Task<bool> RoomIsClearForAsync(IReadOnlyList<string> sensorIds,
        IReadOnlyDictionary<string, Device> byId, DateTimeOffset now, TimeSpan clearFor)
    {
        // Ne juger que les capteurs occupancy/presence. Un Linky ou TH placé en role=sensor
        // ne doit pas bloquer l’extinction (sinon la pièce n’est jamais « vide »).
        var presenceSensors = 0;
        foreach (var sensorId in sensorIds)
        {
            if (!byId.TryGetValue(sensorId, out var device)) return false;
            using var state = JsonDocument.Parse(device.State);
            if (!TryOccupied(state.RootElement, out var occupied)) continue;
            presenceSensors++;
            if (occupied) return false;
            if (await store.WasOccupiedSinceAsync(sensorId, now.Add(-clearFor), now)) return false;
        }
        return presenceSensors > 0;
    }

    private async Task<bool> NeedsFadeAsync(string deviceId, DateTimeOffset now)
    {
        var previous = await config.GetFactAsync("fade-off:" + deviceId);
        if (previous is not null && Time(previous.Value, "until", out var until) && until > now &&
            (!Time(previous.Value, "start", out var start) || !await store.WasLightTurnedOnSinceAsync(deviceId, start))) return false;
        var light = (await store.GetDevicesAsync()).FirstOrDefault(d => d.Id == deviceId);
        return light is not null && RoomLuxService.OnBrightness(light).HasValue;
    }

    private async Task<bool> IsFadeOffActiveAsync(string deviceId, DateTimeOffset now)
    {
        var fade = await config.GetFactAsync("fade-off:" + deviceId);
        return fade is not null && Time(fade.Value, "until", out var until) && until > now;
    }

    /// <summary>Nettoie d’anciens faits « silence présence » résiduels (remplacés par le mode nuit).</summary>
    private async Task ClearPresenceMuteForLightAsync(string lightId)
    {
        var asg = (await config.ListAsync("assignment")).FirstOrDefault(a =>
            a.Data.GetProperty("role").ValueEquals("light") &&
            a.Data.GetProperty("deviceId").ValueEquals(lightId));
        if (asg is null) return;
        var roomId = asg.Data.GetProperty("roomId").GetString()!;
        await config.DeleteFactAsync("presence-mute:" + roomId);
        await config.LogDecisionAsync("presence.mute", roomId, "off",
            "Ancien silence présence nettoyé (mode nuit / réveil).", new { lightId });
    }

    private async Task<bool> ClimateIgnoresAsync(string deviceId, string property, DateTimeOffset at)
    {
        var item = (await config.ListAsync(ClimatePolicy.ConfigKind)).FirstOrDefault();
        if (item is null) return false;
        return ClimatePolicy.Ignores(ClimatePolicy.Parse(item.Data), deviceId, property, at);
    }

    private async Task<string?> FindRoomIdByNameAsync(string name)
    {
        foreach (var room in await config.ListAsync("room"))
            if (room.Data.TryGetProperty("name", out var n) &&
                string.Equals(n.GetString(), name, StringComparison.OrdinalIgnoreCase))
                return room.Id.ToString();
        return null;
    }

    private async Task<bool> AnyReturnPendingAsync(DateTimeOffset at)
    {
        foreach (var fact in await config.FactsAsync())
        {
            if (!fact.Key.StartsWith("return:", StringComparison.Ordinal)) continue;
            var phone = fact.Key["return:".Length..];
            if (phone.Length > 0 && await homeReturn.PendingAsync(phone, at)) return true;
        }
        return false;
    }

    private async Task<bool> ShouldProtectEntranceAsync(string roomId, DateTimeOffset now)
    {
        var entranceRoomId = await FindRoomIdByNameAsync("Entrée");
        if (entranceRoomId is null || !string.Equals(roomId, entranceRoomId, StringComparison.Ordinal)) return false;
        if (await AnyReturnPendingAsync(now)) return true;
        var grace = await config.GetFactAsync("arrival-grace");
        if (grace is not null && Time(grace.Value, "until", out var until) && until > now) return true;
        var door = await config.GetFactAsync("arrival-door-grace");
        return door is not null && Time(door.Value, "until", out var doorUntil) && doorUntil > now;
    }

    /// <summary>
    /// Ouverture porte d’entrée : fenêtre courte où la SDB ne s’allume pas
    /// (le radar SDB voit souvent le couloir / l’entrée à travers la cloison).
    /// </summary>
    private async Task MaybeArmDoorArrivalGraceAsync(AutomationEvent e)
    {
        if (e.Kind != "device.changed") return;
        if (!e.Payload.TryGetProperty("deviceId", out var idEl) || idEl.GetString() is not { } deviceId) return;
        if (!e.Payload.TryGetProperty("previous", out var previous) || !e.Payload.TryGetProperty("current", out var current)) return;
        if (!ContactBecameOpen(previous, current)) return;

        var entranceRoomId = await FindRoomIdByNameAsync("Entrée");
        if (entranceRoomId is null) return;
        var isEntranceDoor = (await config.ListAsync("assignment")).Any(a =>
            a.Data.GetProperty("deviceId").ValueEquals(deviceId) &&
            a.Data.GetProperty("roomId").ValueEquals(entranceRoomId));
        if (!isEntranceDoor) return;

        var now = DateTimeOffset.UtcNow;
        var until = now.Add(DoorArrivalGraceFor);
        await config.SetFactAsync("arrival-door-grace",
            JsonSerializer.SerializeToElement(new { at = now, until, deviceId }));
        await config.SetFactAsync("arrival-grace",
            JsonSerializer.SerializeToElement(new { at = now, until, from = "door" }));
        await config.LogDecisionAsync("arrival.door", entranceRoomId, "grace",
            "Porte d’entrée ouverte — priorité entrée, SDB en attente.", new { deviceId, until });
    }

    private static bool ContactBecameOpen(JsonElement previous, JsonElement current)
    {
        if (!current.TryGetProperty("contact", out var now) || !previous.TryGetProperty("contact", out var before))
            return false;
        // Zigbee contact: true = fermé, false = ouvert
        return before.ValueKind == JsonValueKind.True && now.ValueKind == JsonValueKind.False;
    }

    private async Task<bool> ShouldDeferBathroomLightsAsync(string roomId, DateTimeOffset now)
    {
        var bathId = await FindRoomIdByNameAsync("Salle de bains");
        if (bathId is null || !string.Equals(roomId, bathId, StringComparison.Ordinal)) return false;
        var door = await config.GetFactAsync("arrival-door-grace");
        if (door is null || !Time(door.Value, "until", out var until) || until <= now) return false;
        // Ne reporter que le bleed (porte + radar entrée encore vrai). Si seul le
        // radar SDB voit quelqu’un, allumer tout de suite.
        var entranceRoomId = await FindRoomIdByNameAsync("Entrée");
        if (entranceRoomId is null) return false;
        var entranceSensors = (await config.ListAsync("assignment"))
            .Where(a => a.Data.GetProperty("role").ValueEquals("sensor") &&
                        a.Data.GetProperty("roomId").ValueEquals(entranceRoomId))
            .Select(a => a.Data.GetProperty("deviceId").GetString()!)
            .ToList();
        if (entranceSensors.Count == 0) return false;
        var byId = (await store.GetDevicesAsync()).ToDictionary(d => d.Id, StringComparer.Ordinal);
        return await RoomHasEffectivePresenceAsync(entranceSensors, byId, now);
    }

    private async Task<bool> HomeWasQuietAsync(DateTimeOffset now, TimeSpan forAtLeast)
    {
        // Ignore la fenêtre toute récente (détection d’arrivée en cours).
        var windowEnd = now.AddSeconds(-30);
        var windowStart = windowEnd - forAtLeast;
        if (windowEnd <= windowStart) return false;
        var sensors = (await config.ListAsync("assignment"))
            .Where(a => a.Data.GetProperty("role").ValueEquals("sensor"))
            .Select(a => a.Data.GetProperty("deviceId").GetString()!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (sensors.Count == 0) return false;
        foreach (var sensorId in sensors)
            if (await store.WasOccupiedSinceAsync(sensorId, windowStart, windowEnd)) return false;
        return true;
    }

    /// <summary>
    /// Première présence après une maison calme : allume l’entrée même si le radar
    /// déclencheur est une autre pièce (ex. salle de bains qui voit le couloir).
    /// </summary>
    private async Task MaybeWelcomeEntranceAsync(string litRoomId, DateTimeOffset now)
    {
        var entranceRoomId = await FindRoomIdByNameAsync("Entrée");
        if (entranceRoomId is null || string.Equals(litRoomId, entranceRoomId, StringComparison.Ordinal)) return;

        var grace = await config.GetFactAsync("arrival-grace");
        if (grace is not null && Time(grace.Value, "until", out var existingUntil) && existingUntil > now) return;
        if (!await HomeWasQuietAsync(now, ArrivalQuietFor)) return;

        await config.SetFactAsync("arrival-grace", JsonSerializer.SerializeToElement(new
        {
            at = now,
            until = now.Add(ArrivalGraceFor),
            from = litRoomId
        }));

        foreach (var item in await config.ListAsync("assignment"))
        {
            var d = item.Data;
            if (!d.GetProperty("role").ValueEquals("light") ||
                !d.GetProperty("roomId").ValueEquals(entranceRoomId)) continue;
            var lightId = d.GetProperty("deviceId").GetString()!;
            if (await IsFadeOffActiveAsync(lightId, now)) continue;
            var snap = await currentRoom.GetSnapshotAsync();
            if (snap.NightHold || snap.Away) continue;
            await commands.ExecuteAsync(new(lightId, "state", JsonSerializer.SerializeToElement("ON")), "automation");
        }
        await config.LogDecisionAsync("arrival.welcome", entranceRoomId, "on",
            "Première présence après calme — allumage entrée.", new { litRoomId });
    }

    private async Task ExecuteActionAsync(AutomationAction action, Guid automationId, string eventKey, AutomationEvent? e, CancellationToken token)
    {
        var deviceId = action.ResolveDeviceId(e) ?? action.DeviceId;
        if (action.Kind == "home.lights_off_except_room")
        {
            foreach (var light in await OtherLightsAsync(action.RoomId!))
            {
                if (await HasRecentManualOnAsync(light))
                {
                    await config.LogDecisionAsync("home.lights_off_except_room", light, "skip",
                        "Allumage manuel/physique récent — pas d’extinction auto.", null);
                    continue;
                }
                await commands.ExecuteAsync(new(light, "state", JsonSerializer.SerializeToElement("OFF")), "automation");
            }
            // Bonne nuit : fige la localisation sur la chambre même si le fade est sauté.
            await currentRoom.BeginNightHoldAsync(action.RoomId!, DateTimeOffset.UtcNow);
            return;
        }
        if (action.Kind == "room.lights_off_elsewhere")
        {
            // Remplacé par CurrentRoomService (relais de pièce).
            await config.LogDecisionAsync("room.lights_off_elsewhere", action.RoomId ?? "", "skip",
                "Ignoré — logique pièce courante active.", null);
            return;
        }
        if (action.Kind == "room.lights_off_for_sensor")
        {
            await config.LogDecisionAsync("room.lights_off_for_sensor", action.DeviceId ?? "", "skip",
                "Ignoré — on n’éteint plus sur fin de radar (pièce courante sticky).", null);
            return;
        }
        if (action.Kind == "light.fade_off")
        {
            var light = deviceId!;
            foreach (var ramp in (await config.ActiveRampsAsync()).Where(r => r.DeviceId == light))
                await config.FailRampAsync(ramp, "Rampe remplacée par une extinction progressive.");
            var now = DateTimeOffset.UtcNow;
            if (await NeedsFadeAsync(light, now))
            {
                var minutes = action.Minutes!.Value;
                var until = now.AddMinutes(minutes);
                await commands.FadeOffAsync(light, minutes);
                // Suivi de la rampe d’extinction (pas un silence présence — le mode nuit suffit).
                await config.SetFactAsync("fade-off:" + light, JsonSerializer.SerializeToElement(new { start = now, until }));
            }
            var chambreId = await FindRoomIdByNameAsync("Chambre");
            if (chambreId is not null) await currentRoom.BeginNightHoldAsync(chambreId, now);
            return;
        }
        if (action.Kind == "cover.open_on_return")
        {
            var cover = deviceId!;
            await commands.OpenForSunAsync(cover, async () =>
                !await OpenedRecentlyAsync(cover, DateTimeOffset.UtcNow) &&
                await homeReturn.CanOpenAsync(action.NetworkDeviceId!, cover, DateTimeOffset.UtcNow),
                () => MarkOpeningAsync(cover));
            return;
        }
        if (action.Kind == "cover.open_for_sun")
        {
            var cover = deviceId!;
            await commands.OpenForSunAsync(cover, () => SolarGainAllowedAsync(cover,
                action.NetworkDeviceId!, action.SensorId!, action.AllowSun, DateTimeOffset.UtcNow), () => MarkOpeningAsync(cover));
            return;
        }
        if (action.Kind == "cover.close_unless_closed")
        {
            if (await ShouldCloseAsync(deviceId!))
                await commands.ExecuteAsync(new(deviceId!, "state", JsonSerializer.SerializeToElement("CLOSE")), "automation");
            return;
        }
        if (action.Kind == "light.start_level")
        {
            await commands.StartLightAsync(deviceId!, action.Value!.Value.GetInt32());
            return;
        }
        if (action.Kind == "light.default_white")
        {
            if (deviceId is null) return;
            var mired = await DefaultWhiteAsync(deviceId, DateTimeOffset.UtcNow);
            if (mired.HasValue) await commands.ApplyDefaultWhiteAsync(deviceId, mired.Value);
            return;
        }
        if (action.Kind == "session.set")
        {
            await config.SetFactAsync("session:" + action.SessionId, JsonSerializer.SerializeToElement(new { active = action.Value!.Value.GetBoolean() }));
            return;
        }
        if (action.Kind == "home.alert")
        {
            var message = action.Value!.Value.GetString()!.Trim();
            await config.LogDecisionAsync("home.alert", "foyer", "alert", message,
                new { automationId, eventKey });
            await config.SetFactAsync("local:home-alert", JsonSerializer.SerializeToElement(new
            {
                at = DateTimeOffset.UtcNow,
                message,
                automationId,
                eventKey
            }));
            return;
        }
        if (action.Kind == "device.set")
        {
            await commands.ExecuteAsync(new(deviceId!, action.Property!, action.Value!.Value), "automation"); return;
        }
        if (action.Kind is "room.lights" or "home.lights.off" or "room.shutters")
        {
            var room = action.Kind == "home.lights.off" ? null : action.RoomId;
            var state = action.Kind == "home.lights.off" ? "OFF" : action.State!;
            var role = action.Kind == "room.shutters" ? "shutter" : "light";
            var now = DateTimeOffset.UtcNow;
            if (state == "ON" && room is not null)
            {
                var snap = await currentRoom.GetSnapshotAsync();
                if (snap.NightHold || snap.Away)
                {
                    await config.LogDecisionAsync("room.lights", room, "skip",
                        snap.Away ? "Absent — pas d’allumage présence." : "Mode nuit — présence suspendue.",
                        new { room });
                    return;
                }
            }
            var litAny = false;
            foreach (var item in await config.ListAsync("assignment"))
            {
                var d = item.Data;
                if (d.GetProperty("role").GetString() != role ||
                    room is not null && d.GetProperty("roomId").GetString() != room) continue;
                var targetId = d.GetProperty("deviceId").GetString()!;
                if (state == "ON" && await IsFadeOffActiveAsync(targetId, now))
                {
                    await config.LogDecisionAsync("room.lights", targetId, "skip",
                        "Extinction progressive encore en cours.", new { room });
                    continue;
                }
                if (state == "OFF" && role == "light" && await HasRecentManualOnAsync(targetId))
                {
                    await config.LogDecisionAsync("room.lights", targetId, "skip",
                        "Allumage manuel/physique récent — pas d’extinction auto.", new { room });
                    continue;
                }
                await commands.ExecuteAsync(new(targetId, "state",
                    JsonSerializer.SerializeToElement(state)), "automation");
                litAny = true;
            }
            if (litAny && state == "ON" && room is not null)
                await MaybeWelcomeEntranceAsync(room, now);
            return;
        }
        if (action.Kind == "light.wake")
        {
            // Matin / lever de soleil : fin du mode nuit + reprise de la présence.
            await ClearPresenceMuteForLightAsync(deviceId!); // nettoie d’anciens silences résiduels
            await config.DeleteFactAsync("fade-off:" + deviceId!);
            await currentRoom.EndNightHoldAsync(DateTimeOffset.UtcNow);
            await config.StartRampAsync(deviceId!, action.From!.Value, action.To!.Value,
                action.Minutes!.Value, automationId, eventKey, wake: true);
            return;
        }
        if (action.Kind == "light.ramp")
        {
            await commands.ExecuteAsync(new(deviceId!, "brightness",
                JsonSerializer.SerializeToElement(action.From!.Value)), "automation");
            await config.StartRampAsync(deviceId!, action.From.Value, action.To!.Value,
                action.Minutes!.Value, automationId, eventKey);
            return;
        }
        if (action.Kind == "mode.set")
        {
            var old = (await config.ListAsync("mode")).FirstOrDefault();
            var value = action.Value!.Value.GetString()!;
            if (old?.Data.TryGetProperty("source", out var source) == true && source.GetString() == "manual" &&
               old.Data.GetProperty("value").GetString() == "away") return;
            if (old?.Data.GetProperty("value").GetString() == value) return;
            await config.SaveLocalAsync(old?.Id, new("mode", JsonSerializer.SerializeToElement(new { value, source = "auto" })));
            Publish("mode.changed", new { value });
        }
    }

    private Task<bool> IsVacationPausedAsync() => VacationPause.IsActiveAsync(config);

    private static readonly TimeSpan ManualOnGrace = TimeSpan.FromMinutes(30);
    private static readonly HashSet<string> ManualOnSources = new(StringComparer.OrdinalIgnoreCase)
    {
        "manual", "android", "device", "physical"
    };

    private async Task<bool> HasRecentManualOnAsync(string lightId)
    {
        var intent = await config.GetFactAsync("local:power-intent:" + lightId);
        if (intent is null) return false;
        if (!intent.Value.TryGetProperty("source", out var src) ||
            src.GetString() is not { } source ||
            !ManualOnSources.Contains(source))
            return false;
        if (!intent.Value.TryGetProperty("payload", out var payload) ||
            !payload.TryGetProperty("state", out var state) ||
            !state.ValueEquals("ON"))
            return false;
        if (!intent.Value.TryGetProperty("issued", out var issuedEl) ||
            !issuedEl.TryGetDateTimeOffset(out var issued))
            return false;
        return DateTimeOffset.UtcNow - issued <= ManualOnGrace;
    }
}


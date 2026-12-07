using System.Collections.Concurrent;
using System.Text.Json;

namespace HomeDomotic.Application;

/// <summary>Suivi en direct des étapes d’un scénario (manuel ou auto).</summary>
public sealed class RunProgressTracker
{
    public sealed record Step(
        int Index,
        string Kind,
        string Label,
        string Status, // pending | running | done | skipped | failed | waiting
        string? Reason,
        DateTimeOffset? StartedAt,
        DateTimeOffset? FinishedAt,
        DateTimeOffset? WaitUntil);

    public sealed record Progress(
        string EventKey,
        Guid AutomationId,
        string ScenarioName,
        string Status, // running | waiting | done | failed | aborted
        DateTimeOffset StartedAt,
        DateTimeOffset UpdatedAt,
        IReadOnlyList<Step> Steps);

    private readonly ConcurrentDictionary<string, Progress> live = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> recentKeys = new();

    public Progress Start(string eventKey, Guid automationId, string scenarioName, IReadOnlyList<(string Kind, string Label)> planned)
    {
        var now = DateTimeOffset.UtcNow;
        var steps = planned.Select((p, i) => new Step(i, p.Kind, p.Label, "pending", null, null, null, null)).ToList();
        var progress = new Progress(eventKey, automationId, scenarioName, "running", now, now, steps);
        live[eventKey] = progress;
        recentKeys.Enqueue(eventKey);
        while (recentKeys.Count > 40 && recentKeys.TryDequeue(out var old))
            if (old != eventKey) live.TryRemove(old, out _);
        return progress;
    }

    public void MarkRunning(string eventKey, int index, DateTimeOffset? waitUntil = null)
    {
        if (!live.TryGetValue(eventKey, out var p)) return;
        var steps = p.Steps.ToList();
        if (index < 0 || index >= steps.Count) return;
        var s = steps[index];
        steps[index] = s with
        {
            Status = waitUntil is null ? "running" : "waiting",
            StartedAt = s.StartedAt ?? DateTimeOffset.UtcNow,
            WaitUntil = waitUntil,
            Reason = waitUntil is null ? null : "Attente en cours"
        };
        live[eventKey] = p with { Steps = steps, UpdatedAt = DateTimeOffset.UtcNow, Status = waitUntil is null ? "running" : "waiting" };
    }

    public void MarkDone(string eventKey, int index, string? reason = null)
    {
        if (!live.TryGetValue(eventKey, out var p)) return;
        var steps = p.Steps.ToList();
        if (index < 0 || index >= steps.Count) return;
        var s = steps[index];
        steps[index] = s with
        {
            Status = "done",
            FinishedAt = DateTimeOffset.UtcNow,
            StartedAt = s.StartedAt ?? DateTimeOffset.UtcNow,
            WaitUntil = null,
            Reason = reason
        };
        live[eventKey] = p with { Steps = steps, UpdatedAt = DateTimeOffset.UtcNow };
    }

    public void MarkSkipped(string eventKey, int index, string reason)
    {
        if (!live.TryGetValue(eventKey, out var p)) return;
        var steps = p.Steps.ToList();
        if (index < 0 || index >= steps.Count) return;
        var now = DateTimeOffset.UtcNow;
        var s = steps[index];
        steps[index] = s with
        {
            Status = "skipped",
            StartedAt = s.StartedAt ?? now,
            FinishedAt = now,
            WaitUntil = null,
            Reason = reason
        };
        live[eventKey] = p with { Steps = steps, UpdatedAt = now };
    }

    public void MarkFailed(string eventKey, int index, string reason)
    {
        if (!live.TryGetValue(eventKey, out var p)) return;
        var steps = p.Steps.ToList();
        if (index >= 0 && index < steps.Count)
        {
            var s = steps[index];
            var now = DateTimeOffset.UtcNow;
            steps[index] = s with
            {
                Status = "failed",
                StartedAt = s.StartedAt ?? now,
                FinishedAt = now,
                WaitUntil = null,
                Reason = reason
            };
        }
        live[eventKey] = p with { Steps = steps, UpdatedAt = DateTimeOffset.UtcNow, Status = "failed" };
    }

    public void Finish(string eventKey, string status)
    {
        if (!live.TryGetValue(eventKey, out var p)) return;
        live[eventKey] = p with { Status = status, UpdatedAt = DateTimeOffset.UtcNow };
    }

    public Progress? Get(string eventKey) => live.TryGetValue(eventKey, out var p) ? p : null;

    public IReadOnlyList<Progress> List(int limit = 20) =>
        live.Values.OrderByDescending(p => p.UpdatedAt).Take(limit).ToList();

    public static string LabelFor(string kind) => kind switch
    {
        "wait.delay" => "Petite pause",
        "wait.event" => "Attente d’un événement",
        "home.end_return" => "Clore le parcours retour",
        "home.lights_off_except_room" => "Éteindre sauf une pièce",
        "home.lights.off" => "Éteindre la maison",
        "home.alert" => "Alerte foyer",
        "cover.close_unless_closed" => "Fermer un volet",
        "cover.open_on_return" => "Ouvrir un volet (retour)",
        "cover.open_for_sun" => "Ouvrir un volet (soleil)",
        "light.fade_off" => "Extinction progressive",
        "light.wake" => "Réveil lumineux",
        "light.default_white" => "Blanc solaire",
        "light.start_level" => "Niveau de départ",
        "light.ramp" => "Variation progressive",
        "device.set" => "Commander un appareil",
        "room.lights" => "Lumières d’une pièce",
        "room.lights_off_elsewhere" => "Éteindre les autres pièces",
        "room.lights_off_for_sensor" => "Éteindre si vide",
        "room.regulate_lux" => "Réguler la luminosité",
        "return.arm" => "Préparer le retour",
        "return.consume" => "Valider le passage",
        "return.finish" => "Terminer le retour",
        "return.cancel" => "Annuler le retour",
        "mode.set" => "Changer le mode",
        _ => "Action"
    };
}

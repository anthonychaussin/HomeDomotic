using System.Collections.Concurrent;

namespace HomeDomotic.Application;

/// <summary>
/// Mémoire courte des déclenchements bloqués par une condition, par scénario (« pourquoi ça n’a pas marché »).
/// Volontairement hors base : les déclencheurs de présence sont très fréquents.
/// Anti-bruit : au plus une entrée par scénario et par condition fautive sur <see cref="Quiet"/>.
/// </summary>
public sealed class AutomationHistoryBuffer
{
    public const int Capacity = 30;
    public static readonly TimeSpan Quiet = TimeSpan.FromMinutes(5);

    /// <summary>
    /// <paramref name="Path"/> : chemin vers la condition fautive dans <c>conditions</c>
    /// (ex. <c>["all", 1, "not"]</c>) ; <paramref name="Repeats"/> : déclenchements bloqués regroupés.
    /// </summary>
    public sealed record BlockedEntry(DateTimeOffset At, DateTimeOffset LastAt, string EventKind, IReadOnlyList<object> Path,
        string ConditionKind, int Repeats);

    private readonly ConcurrentDictionary<Guid, List<BlockedEntry>> entries = new();

    public void RecordBlocked(Guid automationId, DateTimeOffset at, string eventKind, IReadOnlyList<object> path, string conditionKind)
    {
        var list = entries.GetOrAdd(automationId, _ => []);
        lock (list)
        {
            var key = PathKey(path);
            var recent = list.FindLastIndex(e => PathKey(e.Path) == key && at - e.LastAt < Quiet);
            if (recent >= 0)
            {
                var e = list[recent];
                list[recent] = e with { LastAt = at, Repeats = e.Repeats + 1, EventKind = eventKind };
                return;
            }
            list.Add(new BlockedEntry(at, at, eventKind, path, conditionKind, 1));
            if (list.Count > Capacity) list.RemoveRange(0, list.Count - Capacity);
        }
    }

    public IReadOnlyList<BlockedEntry> Blocked(Guid automationId)
    {
        if (!entries.TryGetValue(automationId, out var list)) return [];
        lock (list) return [.. list.OrderByDescending(e => e.LastAt)];
    }

    public void Forget(Guid automationId) => entries.TryRemove(automationId, out _);

    private static string PathKey(IReadOnlyList<object> path) => string.Join('/', path);
}

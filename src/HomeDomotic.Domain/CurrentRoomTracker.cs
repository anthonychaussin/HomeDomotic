namespace HomeDomotic.Domain;

/// <summary>
/// Localisation simple et déterministe : la pièce courante est celle du
/// <b>dernier</b> capteur qui a détecté quelqu’un. On y reste même si le radar
/// devient false (immobile aux toilettes). On ne bascule que si une autre pièce
/// détecte (avec filtre anti-bleed Entrée↔SDB).
/// </summary>
public sealed class CurrentRoomTracker
{
    public sealed record RoomDef(string Id, string Name, bool IsEntrance = false, bool IsBathroom = false, bool IsOutdoor = false);

    public sealed record Snapshot(
        string? RoomId,
        string? RoomName,
        string? SensorId,
        string? SensorName,
        DateTimeOffset? Since,
        DateTimeOffset? LastDetectionAt,
        bool Away,
        bool NightHold,
        string? NightRoomId,
        DateTimeOffset? NightSince = null);

    public sealed record Detection(string SensorId, string SensorName, string RoomId, string RoomName, DateTimeOffset At);

    public sealed record Transition(
        Snapshot Before,
        Snapshot After,
        bool RoomChanged,
        string Reason,
        bool Bleed = false);

    private Snapshot state = new(null, null, null, null, null, null, false, false, null);
    private readonly Dictionary<string, RoomDef> rooms;
    private readonly HashSet<string> adjacentBleedPairs;

    /// <param name="bleedPairs">Paires de roomId adjacentes (cloison) à filtrer, format "idA|idB" trié.</param>
    public CurrentRoomTracker(IEnumerable<RoomDef> rooms, IEnumerable<string>? bleedPairs = null)
    {
        this.rooms = rooms.ToDictionary(r => r.Id, StringComparer.Ordinal);
        adjacentBleedPairs = new HashSet<string>(bleedPairs ?? [], StringComparer.Ordinal);
    }

    public Snapshot State => state;

    public static string BleedKey(string a, string b) =>
        string.CompareOrdinal(a, b) < 0 ? a + "|" + b : b + "|" + a;

    public Transition OnPresenceRising(Detection detection, bool doorRecentlyOpen, bool previousRoomStillOccupied)
    {
        var before = state;
        if (!rooms.ContainsKey(detection.RoomId))
            return NoChange(before, "pièce inconnue");

        // Présence alors que la maison était déclarée vide : on préfère rendre la
        // lumière tout de suite, quitte à ce qu’un radar se soit déclenché seul.
        if (state.Away)
        {
            state = new(
                detection.RoomId,
                detection.RoomName,
                detection.SensorId,
                detection.SensorName,
                detection.At,
                detection.At,
                Away: false,
                NightHold: false,
                NightRoomId: null);
            return new(before, state, true, "présence — fin d’absent");
        }

        if (state.NightHold)
        {
            // On mémorise la pièce pour le diagnostic, sans allumer (Bonne nuit).
            var held = state with
            {
                SensorId = detection.SensorId,
                SensorName = detection.SensorName,
                LastDetectionAt = detection.At
            };
            if (state.RoomId != detection.RoomId)
                held = held with { RoomId = detection.RoomId, RoomName = detection.RoomName, Since = detection.At };
            state = held;
            return new(before, state, before.RoomId != state.RoomId, "nuit — localisation suivie, lumières bloquées");
        }

        if (string.Equals(state.RoomId, detection.RoomId, StringComparison.Ordinal))
        {
            state = state with
            {
                SensorId = detection.SensorId,
                SensorName = detection.SensorName,
                LastDetectionAt = detection.At
            };
            return new(before, state, false, "même pièce — horodatage rafraîchi");
        }

        if (state.RoomId is not null &&
            adjacentBleedPairs.Contains(BleedKey(state.RoomId, detection.RoomId)) &&
            !doorRecentlyOpen)
        {
            // Bleed cloison : ignorer si l’ancienne pièce est encore « vue » ou
            // si la bascule arrive trop tôt après la dernière détection locale.
            if (previousRoomStillOccupied)
                return NoChange(before, "bleed — ancienne pièce encore occupée") with { Bleed = true };
            if (state.LastDetectionAt is { } last && detection.At - last < TimeSpan.FromSeconds(4))
                return NoChange(before, "bleed — bascule trop rapide sans porte") with { Bleed = true };
        }

        state = new(
            detection.RoomId,
            detection.RoomName,
            detection.SensorId,
            detection.SensorName,
            detection.At,
            detection.At,
            Away: false,
            NightHold: state.NightHold,
            NightRoomId: state.NightRoomId);
        return new(before, state, true, "relais — nouvelle pièce courante");
    }

    /// <summary>
    /// Revérifie une détection d’abord prise pour une traversée de cloison : si la pièce courante n’a pas
    /// changé entre-temps et que le capteur voit toujours quelqu’un, la personne y est vraiment entrée.
    /// On n’y bascule que pour la salle de bains ; depuis celle-ci, l’Entrée est seulement éclairée, sinon
    /// un radar de passage ferait éteindre la lumière de quelqu’un sous la douche.
    /// </summary>
    public Transition? ConfirmBleed(Detection detection, string? roomAtDetection, DateTimeOffset at)
    {
        if (state.Away || state.NightHold || state.RoomId != roomAtDetection ||
            !rooms.TryGetValue(detection.RoomId, out var room)) return null;
        var before = state;
        if (!room.IsBathroom) return NoChange(before, "cloison — passage confirmé, pièce éclairée aussi");
        state = state with
        {
            RoomId = detection.RoomId, RoomName = detection.RoomName, SensorId = detection.SensorId,
            SensorName = detection.SensorName, Since = detection.At, LastDetectionAt = at
        };
        return new(before, state, true, "cloison — présence confirmée, nouvelle pièce courante");
    }

    public Transition OnAway(DateTimeOffset at)
    {
        var before = state;
        state = new(null, null, null, null, null, at, Away: true, NightHold: false, NightRoomId: null);
        return new(before, state, before.RoomId is not null || !before.Away, "porte puis silence — foyer vide");
    }

    public Transition BeginNightHold(string roomId, string roomName, DateTimeOffset at)
    {
        var before = state;
        state = state with
        {
            NightHold = true,
            NightRoomId = roomId,
            NightSince = at,
            RoomId = roomId,
            RoomName = roomName,
            Since = at,
            LastDetectionAt = at
        };
        return new(before, state, before.RoomId != roomId, "Bonne nuit — tenue nuit");
    }

    public Transition EndNightHold(DateTimeOffset at, string reason = "fin tenue nuit (Matin)")
    {
        var before = state;
        if (!state.NightHold) return NoChange(before, "pas de tenue nuit");
        state = state with { NightHold = false, NightRoomId = null, NightSince = null, LastDetectionAt = at };
        return new(before, state, false, reason);
    }

    public void Restore(Snapshot snapshot) => state = snapshot;

    private Transition NoChange(Snapshot before, string reason) => new(before, state, false, reason);

    public string Describe(TimeZoneInfo tz)
    {
        if (state.Away) return "Absent.";
        if (state.RoomId is null) return "Pièce inconnue.";
        var local = TimeZoneInfo.ConvertTime(state.Since ?? state.LastDetectionAt ?? DateTimeOffset.UtcNow, tz);
        var since = local.ToString("HH:mm");
        var by = state.SensorName ?? state.SensorId ?? "?";
        var night = state.NightHold ? " · mode Bonne nuit" : "";
        return $"Tu es : {state.RoomName} depuis {since}, détecté par {by}{night}";
    }
}

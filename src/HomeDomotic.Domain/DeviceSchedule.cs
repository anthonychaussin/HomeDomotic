using System.Globalization;
using System.Text.Json;

namespace HomeDomotic.Domain;

/// <summary>Plage d’allumage (jours ISO 1=lun … 7=dim, heures locales Europe/Berlin).</summary>
public sealed record ScheduleWindow(IReadOnlyList<int> Days, string Start, string End, bool Enabled = true);

public sealed record DeviceScheduleData(string DeviceId, bool Enabled, IReadOnlyList<ScheduleWindow> Windows);

public static class DeviceScheduleLogic
{
    public static readonly string[] DayLabelsFr = ["Lun", "Mar", "Mer", "Jeu", "Ven", "Sam", "Dim"];

    public static DeviceScheduleData Parse(JsonElement data)
    {
        var deviceId = data.GetProperty("deviceId").GetString()
            ?? throw new ArgumentException("Appareil manquant.");
        var enabled = !data.TryGetProperty("enabled", out var en) || en.ValueKind != JsonValueKind.False;
        var windows = new List<ScheduleWindow>();
        if (data.TryGetProperty("windows", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var w in arr.EnumerateArray())
            {
                var days = w.TryGetProperty("days", out var d) && d.ValueKind == JsonValueKind.Array
                    ? d.EnumerateArray().Select(x => x.GetInt32()).ToArray()
                    : new[] { 1, 2, 3, 4, 5, 6, 7 };
                var start = w.GetProperty("start").GetString() ?? "00:00";
                var end = w.GetProperty("end").GetString() ?? "23:59";
                var winEnabled = !w.TryGetProperty("enabled", out var we) || we.ValueKind != JsonValueKind.False;
                windows.Add(new ScheduleWindow(days, start, end, winEnabled));
            }
        }
        return new DeviceScheduleData(deviceId, enabled, windows);
    }

    public static bool TryParseTime(string text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    /// <summary>Jour ISO (1=lundi … 7=dimanche) pour un instant dans un fuseau.</summary>
    public static int IsoDay(DateTimeOffset local) =>
        local.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)local.DayOfWeek;

    public static bool IsInside(DeviceScheduleData schedule, DateTimeOffset localNow)
    {
        if (!schedule.Enabled || schedule.Windows.Count == 0) return false;
        var day = IsoDay(localNow);
        var now = TimeOnly.FromTimeSpan(localNow.TimeOfDay);
        foreach (var w in schedule.Windows)
        {
            if (!w.Enabled) continue;
            if (!w.Days.Contains(day)) continue;
            if (!TryParseTime(w.Start, out var start) || !TryParseTime(w.End, out var end)) continue;
            if (start == end) continue; // plage vide
            if (start < end)
            {
                if (now >= start && now < end) return true;
            }
            else
            {
                // Chevauche minuit
                if (now >= start || now < end) return true;
            }
        }
        return false;
    }

    /// <summary>État désiré quand le planning est actif : ON dans une plage, OFF sinon. Null si planning désactivé.</summary>
    public static string? DesiredState(DeviceScheduleData schedule, DateTimeOffset localNow)
    {
        if (!schedule.Enabled || schedule.Windows.Count == 0) return null;
        return IsInside(schedule, localNow) ? "ON" : "OFF";
    }
}

namespace HomeDomotic.Domain;

/// <summary>
/// Agrège l’énergie des prises mesurées à partir de <see cref="MetricHour"/> :
/// compteur <c>energy</c> prioritaire, sinon intégration de <c>power</c>.
/// Le « reste » = total maison − somme des prises (fourni par l’appelant).
/// </summary>
public static class PlugEnergyBreakdown
{
    public sealed record Slice(string DeviceId, string Name, double Kwh, double? StandbyWatts, string Color);

    public sealed record HourStack(
        DateTimeOffset Hour,
        IReadOnlyList<KeyValuePair<string, double>> Parts,
        double RestWatts);

    public sealed record Result(
        IReadOnlyList<Slice> Plugs,
        double MeasuredKwh,
        double HouseKwh,
        double UnmeasuredKwh,
        IReadOnlyList<HourStack> StackedDay,
        string Note);

    static readonly string[] Palette =
    [
        "#E8A838", "#7ADBCB", "#C45B8C", "#6AA3E0", "#C4B8A0", "#E09090", "#9A7B8C", "#F2C27A", "#64B5ED", "#B8A0C4"
    ];

    public static bool LooksMeasuredPlug(Device device)
    {
        if (device.Capabilities?.Any(c => c.Property is "power" or "energy") == true) return true;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(string.IsNullOrWhiteSpace(device.State) ? "{}" : device.State);
            return doc.RootElement.TryGetProperty("power", out _) || doc.RootElement.TryGetProperty("energy", out _);
        }
        catch (System.Text.Json.JsonException) { return false; }
    }

    public static double EnergyDeltaKwh(IEnumerable<MetricHour> rows, string deviceId, DateTimeOffset from, DateTimeOffset to)
    {
        var energy = rows
            .Where(r => r.DeviceId == deviceId && r.Property == "energy" && r.LastValue is not null
                        && r.BucketStart >= from && r.BucketStart <= to)
            .OrderBy(r => r.BucketStart)
            .ToList();
        if (energy.Count >= 2)
        {
            var delta = energy[^1].LastValue!.Value - energy[0].LastValue!.Value;
            if (delta >= 0 && delta < 500) return delta;
        }

        var power = rows
            .Where(r => r.DeviceId == deviceId && r.Property == "power" && r.LastValue is not null
                        && r.BucketStart >= from && r.BucketStart <= to)
            .OrderBy(r => r.BucketStart)
            .ToList();
        if (power.Count == 0) return 0;
        double kwh = 0;
        for (var i = 0; i < power.Count; i++)
        {
            var t0 = power[i].BucketStart;
            var t1 = i + 1 < power.Count ? power[i + 1].BucketStart : t0.AddHours(1);
            if (t1 > to) t1 = to;
            var hours = Math.Max(0, (t1 - t0).TotalHours);
            kwh += power[i].LastValue!.Value * hours / 1000.0;
        }
        return Math.Max(0, kwh);
    }

    public static double? NightStandbyWatts(IEnumerable<MetricHour> rows, string deviceId, DateTimeOffset from, DateTimeOffset to)
    {
        var berlin = Berlin();
        var night = rows
            .Where(r => r.DeviceId == deviceId && r.Property == "power" && r.LastValue is not null
                        && r.BucketStart >= from && r.BucketStart <= to)
            .Where(r =>
            {
                var h = TimeZoneInfo.ConvertTime(r.BucketStart, berlin).Hour;
                return h is >= 0 and <= 5;
            })
            .Select(r => r.LastValue!.Value)
            .ToList();
        if (night.Count < 2) return null;
        return night.Min();
    }

    public static Result Build(
        IReadOnlyList<(string Id, string Name)> plugs,
        IReadOnlyList<MetricHour> metrics,
        double houseKwh,
        DateTimeOffset from,
        DateTimeOffset to,
        bool includeDayStack,
        string? linkyDeviceId = null)
    {
        var slices = new List<Slice>();
        for (var i = 0; i < plugs.Count; i++)
        {
            var (id, name) = plugs[i];
            var kwh = EnergyDeltaKwh(metrics, id, from, to);
            var standby = NightStandbyWatts(metrics, id, from, to);
            slices.Add(new Slice(id, name, Round3(kwh), standby is null ? null : Round1(standby.Value), Palette[i % Palette.Length]));
        }
        slices = slices.OrderByDescending(s => s.Kwh).ToList();
        var measured = slices.Sum(s => s.Kwh);
        var unmeasured = Math.Max(0, Round3(houseKwh - measured));
        var note = measured > houseKwh + 0.05
            ? "La somme des prises dépasse le compteur sur cette période (fenêtre partielle ou compteurs cumulés) — le reste est à 0."
            : "kWh prise = compteur énergie de la prise, sinon estimation via la puissance. Peu de points si l’appareil reste éteint.";

        var stacks = new List<HourStack>();
        if (includeDayStack)
        {
            var berlin = Berlin();
            var localFrom = TimeZoneInfo.ConvertTime(from, berlin);
            var dayStart = localFrom.Date;
            for (var h = 0; h < 24; h++)
            {
                var localHour = DateTime.SpecifyKind(dayStart.AddHours(h), DateTimeKind.Unspecified);
                var hourStart = TimeZoneInfo.ConvertTimeToUtc(localHour, berlin);
                var hourEnd = hourStart.AddHours(1);
                var parts = new List<KeyValuePair<string, double>>();
                double sum = 0;
                foreach (var p in plugs)
                {
                    var w = metrics
                        .Where(r => r.DeviceId == p.Id && r.Property == "power" && r.LastValue is not null
                                    && r.BucketStart >= hourStart && r.BucketStart < hourEnd)
                        .OrderByDescending(r => r.BucketStart)
                        .Select(r => r.LastValue!.Value)
                        .FirstOrDefault();
                    if (w > 0.5) parts.Add(new KeyValuePair<string, double>(p.Id, w));
                    sum += w;
                }
                double houseW = 0;
                if (!string.IsNullOrEmpty(linkyDeviceId))
                {
                    houseW = metrics
                        .Where(r => r.DeviceId == linkyDeviceId && r.Property == "apparent_power" && r.LastValue is not null
                                    && r.BucketStart >= hourStart && r.BucketStart < hourEnd)
                        .OrderByDescending(r => r.BucketStart)
                        .Select(r => r.LastValue!.Value)
                        .FirstOrDefault();
                }
                stacks.Add(new HourStack(
                    new DateTimeOffset(hourStart, TimeSpan.Zero),
                    parts,
                    Math.Max(0, houseW - sum)));
            }
        }

        return new Result(slices, Round3(measured), Round3(houseKwh), unmeasured, stacks, note);
    }

    static double Round3(double v) => Math.Round(v, 3);
    static double Round1(double v) => Math.Round(v, 1);

    static TimeZoneInfo Berlin()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time"); }
    }
}

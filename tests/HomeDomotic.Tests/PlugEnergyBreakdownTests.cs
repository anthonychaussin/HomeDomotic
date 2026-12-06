using HomeDomotic.Domain;
using Xunit;

namespace HomeDomotic.Tests;

public sealed class PlugEnergyBreakdownTests
{
    static MetricHour H(string id, string prop, DateTimeOffset t, double v) =>
        new(id, prop, t, 1, v, v, v, 0, t);

    [Fact]
    public void EnergyDelta_prefers_energy_counter()
    {
        var t0 = DateTimeOffset.Parse("2026-12-06T00:00:00Z");
        var rows = new[]
        {
            H("p1", "energy", t0, 1.0),
            H("p1", "energy", t0.AddHours(10), 1.5),
            H("p1", "power", t0, 100),
        };
        var kwh = PlugEnergyBreakdown.EnergyDeltaKwh(rows, "p1", t0, t0.AddHours(12));
        Assert.Equal(0.5, kwh, 3);
    }

    [Fact]
    public void EnergyDelta_integrates_power_when_no_energy_series()
    {
        var t0 = DateTimeOffset.Parse("2026-12-06T00:00:00Z");
        var rows = new[]
        {
            H("p1", "power", t0, 1000), // 1 kW for 2 h → 2 kWh
            H("p1", "power", t0.AddHours(2), 0),
        };
        var kwh = PlugEnergyBreakdown.EnergyDeltaKwh(rows, "p1", t0, t0.AddHours(3));
        Assert.Equal(2.0, kwh, 3);
    }

    [Fact]
    public void Build_ranks_and_computes_unmeasured_rest()
    {
        var t0 = DateTimeOffset.Parse("2026-12-06T00:00:00Z");
        var rows = new List<MetricHour>
        {
            H("a", "energy", t0, 0),
            H("a", "energy", t0.AddHours(5), 2),
            H("b", "energy", t0, 0),
            H("b", "energy", t0.AddHours(5), 1),
        };
        var result = PlugEnergyBreakdown.Build(
            [("a", "Prise PC"), ("b", "prise box")],
            rows,
            houseKwh: 10,
            from: t0,
            to: t0.AddHours(6),
            includeDayStack: false);
        Assert.Equal(2, result.Plugs[0].Kwh);
        Assert.Equal("Prise PC", result.Plugs[0].Name);
        Assert.Equal(3, result.MeasuredKwh);
        Assert.Equal(7, result.UnmeasuredKwh);
    }

    [Fact]
    public void LooksMeasuredPlug_detects_power_capability()
    {
        var d = new Device("x", "Aquarium hors éclairage", "{}", DateTimeOffset.UtcNow,
            Capabilities: [new DeviceCapability("power", "numeric", true, false)]);
        Assert.True(PlugEnergyBreakdown.LooksMeasuredPlug(d));
        var bare = new Device("y", "Interrupteur", "{\"state\":\"ON\"}", DateTimeOffset.UtcNow);
        Assert.False(PlugEnergyBreakdown.LooksMeasuredPlug(bare));
    }
}

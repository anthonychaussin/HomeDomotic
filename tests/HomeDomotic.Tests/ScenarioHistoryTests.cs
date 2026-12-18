using System.Text.Json;
using HomeDomotic.Application;
using HomeDomotic.Domain;
using Xunit;

namespace HomeDomotic.Tests;

public sealed class ScenarioHistoryTests
{
    private static AutomationCondition Parse(string json) => AutomationCondition.Parse(JsonDocument.Parse(json).RootElement);

    private static Func<PredicateCondition, Task<bool>> Truth(params string[] trueKinds) =>
        p => Task.FromResult(trueKinds.Contains(p.Kind));

    [Fact]
    public async Task AllGroupReportsFirstFalseLeafWithPath()
    {
        var c = Parse("""{"all":[{"kind":"sun.after"},{"kind":"home.quiet"},{"kind":"mode","value":"home"}]}""");
        var failure = await ConditionExplainer.FirstFailingAsync(c, Truth("sun.after"));
        Assert.NotNull(failure);
        Assert.Equal(["all", 1], failure!.Path);
        Assert.Equal("home.quiet", failure.Kind);
    }

    [Fact]
    public async Task SatisfiedConditionsReturnNull()
    {
        var c = Parse("""{"all":[{"kind":"sun.after"},{"not":{"kind":"mode","value":"away"}}]}""");
        Assert.Null(await ConditionExplainer.FirstFailingAsync(c, Truth("sun.after")));
        Assert.Null(await ConditionExplainer.FirstFailingAsync(Parse("""{"all":[]}"""), Truth()));
    }

    [Fact]
    public async Task NotAndAnyGroupsAreBlamedAsAWhole()
    {
        var not = Parse("""{"all":[{"kind":"sun.after"},{"not":{"kind":"mode","value":"away"}}]}""");
        var failure = await ConditionExplainer.FirstFailingAsync(not, Truth("sun.after", "mode"));
        Assert.Equal(["all", 1], failure!.Path);
        Assert.Equal("not", failure.Kind);

        var any = Parse("""{"any":[{"kind":"sun.after"},{"kind":"home.quiet"}]}""");
        failure = await ConditionExplainer.FirstFailingAsync(any, Truth());
        Assert.Empty(failure!.Path);
        Assert.Equal("any", failure.Kind);
        Assert.Null(await ConditionExplainer.FirstFailingAsync(any, Truth("home.quiet")));
    }

    [Fact]
    public void BufferGroupsRepeatsOfTheSameReasonWithinQuietWindow()
    {
        var buffer = new AutomationHistoryBuffer();
        var id = Guid.NewGuid();
        var at = DateTimeOffset.UnixEpoch;
        buffer.RecordBlocked(id, at, "device.changed", ["all", 0], "sun.after");
        buffer.RecordBlocked(id, at.AddMinutes(2), "device.changed", ["all", 0], "sun.after");
        buffer.RecordBlocked(id, at.AddMinutes(3), "device.changed", ["all", 1], "mode");
        var entries = buffer.Blocked(id);
        Assert.Equal(2, entries.Count);
        var sun = Assert.Single(entries, e => e.ConditionKind == "sun.after");
        Assert.Equal(2, sun.Repeats);
        Assert.Equal(at.AddMinutes(2), sun.LastAt);

        buffer.RecordBlocked(id, at.AddMinutes(2 + 6), "device.changed", ["all", 0], "sun.after");
        Assert.Equal(3, buffer.Blocked(id).Count);
        Assert.Empty(buffer.Blocked(Guid.NewGuid()));
    }

    [Fact]
    public void BufferKeepsOnlyTheMostRecentEntries()
    {
        var buffer = new AutomationHistoryBuffer();
        var id = Guid.NewGuid();
        for (var i = 0; i < AutomationHistoryBuffer.Capacity + 10; i++)
            buffer.RecordBlocked(id, DateTimeOffset.UnixEpoch.AddMinutes(10 * i), "clock.at", ["all", 0], "mode");
        var entries = buffer.Blocked(id);
        Assert.Equal(AutomationHistoryBuffer.Capacity, entries.Count);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddMinutes(10 * (AutomationHistoryBuffer.Capacity + 9)), entries[0].At);
    }
}

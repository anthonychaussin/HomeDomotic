using System.Text.Json;
using HomeDomotic.Application;
using HomeDomotic.Domain;
using Xunit;

namespace HomeDomotic.Tests;

public sealed class VacationPauseTests
{
    private static ConfigItem Mode(string value, bool deleted = false) =>
        new(Guid.NewGuid(), "mode", JsonSerializer.SerializeToElement(new { value }), DateTimeOffset.UtcNow, deleted, "local");

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    [Fact]
    public void NoFactAndHomeMode_IsNotPaused() =>
        Assert.False(VacationPause.IsActive(null, [Mode("home")]));

    [Fact]
    public void VacationMode_PausesWithoutFact() =>
        Assert.True(VacationPause.IsActive(null, [Mode("vacation")]));

    [Fact]
    public void AwayMode_DoesNotPause() =>
        Assert.False(VacationPause.IsActive(null, [Mode("away")]));

    [Fact]
    public void DeletedVacationMode_IsIgnored() =>
        Assert.False(VacationPause.IsActive(null, [Mode("vacation", deleted: true)]));

    [Fact]
    public void ActiveFact_PausesEvenWhenHome()
    {
        Assert.True(VacationPause.IsActive(Json(true), [Mode("home")]));
        Assert.True(VacationPause.IsActive(Json(new { active = true }), []));
    }

    [Fact]
    public void InactiveFact_FallsBackToMode()
    {
        Assert.False(VacationPause.IsActive(Json(new { active = false }), []));
        Assert.True(VacationPause.IsActive(Json(new { active = false }), [Mode("vacation")]));
    }
}

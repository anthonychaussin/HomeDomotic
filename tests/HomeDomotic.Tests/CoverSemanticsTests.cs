using HomeDomotic.Domain;
using Xunit;

namespace HomeDomotic.Tests;

public class CoverSemanticsTests
{
    [Fact]
    public void MapsRollerToHumanOpening()
    {
        Assert.Equal(0, CoverSemantics.ToOpenPercent(100));
        Assert.Equal(100, CoverSemantics.ToOpenPercent(0));
        Assert.Equal(35, CoverSemantics.ToOpenPercent(65));
        Assert.Equal(100, CoverSemantics.ToRollerPosition(0));
        Assert.Equal(0, CoverSemantics.ToRollerPosition(100));
        Assert.Equal("CLOSE", CoverSemantics.StateFromRoller(100));
        Assert.Equal("OPEN", CoverSemantics.StateFromRoller(0));
        Assert.Equal("PARTIAL", CoverSemantics.StateFromRoller(40));
        Assert.True(CoverSemantics.IsMostlyClosed(0, "CLOSE"));
        Assert.False(CoverSemantics.IsMostlyClosed(80, "PARTIAL"));
    }

    [Fact]
    public void ProfileSummaryUsesHumanOpeningNotZ2mState()
    {
        var device = new Device(
            "0xcover",
            "Volet Salon",
            "{\"state\":\"OPEN\",\"position\":100}",
            DateTimeOffset.UtcNow,
            "online",
            true);
        var profile = DeviceProfileResolver.Resolve(device, "shutter");
        Assert.Equal(DeviceTypeCatalog.Cover, profile.TypeId);
        Assert.Contains("Fermé", profile.Summary);
        Assert.Contains("0 %", profile.Summary);
        Assert.DoesNotContain("Ouvert ·", profile.Summary);
        var pos = profile.Controls.First(c => c.Property == "position").Value;
        Assert.NotNull(pos);
        Assert.Equal(0, pos!.Value.GetInt32());
    }
}

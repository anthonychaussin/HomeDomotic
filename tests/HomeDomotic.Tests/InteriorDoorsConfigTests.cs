using System.Text.Json;
using HomeDomotic.Domain;
using Xunit;

namespace HomeDomotic.Tests;

public sealed class InteriorDoorsConfigTests
{
    [Fact]
    public void Interior_doors_accepts_known_ids()
    {
        var data = JsonSerializer.SerializeToElement(new
        {
            doors = new object[]
            {
                new { id = "bath-entry", open = true, deviceId = (string?)null, force = false },
                new { id = "living-bed", open = true }
            }
        });
        ConfigValidator.Validate("interior_doors", data);
    }

    [Fact]
    public void Interior_doors_rejects_removed_entry_living()
    {
        var data = JsonSerializer.SerializeToElement(new
        {
            doors = new[] { new { id = "entry-living", open = true } }
        });
        Assert.Throws<ArgumentException>(() => ConfigValidator.Validate("interior_doors", data));
    }

    [Fact]
    public void Interior_doors_rejects_unknown_id()
    {
        var data = JsonSerializer.SerializeToElement(new
        {
            doors = new[] { new { id = "garage", open = true } }
        });
        Assert.Throws<ArgumentException>(() => ConfigValidator.Validate("interior_doors", data));
    }
}

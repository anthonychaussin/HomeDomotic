using System.Text.Json;
using HomeDomotic.Domain;
using Xunit;

namespace HomeDomotic.Tests;

public sealed class FavoritesConfigTests
{
    [Fact]
    public void Favorites_accepts_device_id_list()
    {
        var data = JsonSerializer.SerializeToElement(new
        {
            deviceIds = new[] { "0xa4c138ad36204a59", "0xa4c138ff1499f3fb" }
        });
        ConfigValidator.Validate("favorites", data);
    }

    [Fact]
    public void Favorites_rejects_non_array()
    {
        var data = JsonSerializer.SerializeToElement(new { deviceIds = "x" });
        Assert.Throws<ArgumentException>(() => ConfigValidator.Validate("favorites", data));
    }
}

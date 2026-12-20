using System.Text.Json;
using HomeDomotic.Domain;
using HomeDomotic.Infrastructure;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace HomeDomotic.Tests;

public sealed class LightRecoveryTests
{
    private static JsonElement Intent(string source, string issued) =>
        JsonSerializer.SerializeToElement(new { source, issued, payload = new { state = "ON" }, status = "published" });

    [Fact]
    public void BulbPoweringUpAfterTheOutageDoesNotCancelRecovery() =>
        Assert.False(LightRecoveryRule.Superseded(Intent("device", "2026-12-20T10:00:00+00:00"), "2026-12-19T21:51:16+00:00"));

    [Fact]
    public void OrderKnownBeforeTheOutageDoesNotCancelRecovery()
    {
        Assert.False(LightRecoveryRule.Superseded(null, null));
        Assert.False(LightRecoveryRule.Superseded(Intent("automation", "2026-12-19T21:51:16+00:00"), "2026-12-19T21:51:16+00:00"));
    }

    [Theory]
    [InlineData("manual")]
    [InlineData("android")]
    [InlineData("current-room")]
    public void NewOrderAfterRestartWinsOverRecovery(string source)
    {
        Assert.True(LightRecoveryRule.Superseded(Intent(source, "2026-12-20T10:00:00+00:00"), "2026-12-19T21:51:16+00:00"));
        Assert.True(LightRecoveryRule.Superseded(Intent(source, "2026-12-20T10:00:00+00:00"), null));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(10, true)]
    [InlineData(60, false)]
    public void RecoveryRunsAfterAPiRestartButNotAfterAServerUpdate(int uptimeMinutes, bool expected) =>
        Assert.Equal(expected, LightRecoveryRule.FollowsPiRestart(TimeSpan.FromMinutes(uptimeMinutes)));

    [Fact]
    public async Task StateIsCapturedOncePerBootAndSkipsBulbsCutAtTheWall()
    {
        var connection = Environment.GetEnvironmentVariable("HOMEDOMOTIC_TEST_DB");
        if (string.IsNullOrWhiteSpace(connection)) return;
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["ConnectionStrings:Local"] = connection }).Build();
        var store = new Store(settings); await store.InitializeAsync();
        var config = new ConfigStore(settings); await config.InitializeAsync();
        string lit = "lit-" + Guid.NewGuid().ToString("N"), cut = "cut-" + Guid.NewGuid().ToString("N");
        foreach (var id in new[] { lit, cut })
        {
            await store.UpsertDeviceAsync(id, id);
            await using var db = new NpgsqlConnection(connection); await db.OpenAsync();
            await using var cmd = new NpgsqlCommand("""
                insert into config_items(id,kind,data,edited_at,origin)
                values(gen_random_uuid(),'assignment',jsonb_build_object('deviceId',@id,'role','light'),now(),'pi')
                """, db);
            cmd.Parameters.AddWithValue("id", id); await cmd.ExecuteNonQueryAsync();
            await store.ApplyStateAsync(id, JsonSerializer.SerializeToElement(new { state = "ON" }));
        }
        await store.ApplyAvailabilityAsync(cut, "offline");

        var boot = Guid.NewGuid().ToString();
        await store.PrepareLightRecoveryAsync(boot);
        await store.ApplyStateAsync(lit, JsonSerializer.SerializeToElement(new { state = "OFF" }));
        await store.PrepareLightRecoveryAsync(boot); // redémarrage du serveur seul

        var target = await config.GetFactAsync("local:boot-power:" + lit);
        Assert.Equal("ON", target!.Value.GetProperty("state").GetString());
        Assert.Equal(boot, target.Value.GetProperty("boot").GetString());
        Assert.Null(await config.GetFactAsync("local:boot-power:" + cut));
    }
}

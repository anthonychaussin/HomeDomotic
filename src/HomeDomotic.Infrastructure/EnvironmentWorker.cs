using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace HomeDomotic.Infrastructure;

public sealed class EnvironmentWorker(IConfigStore config, AutomationEngine engine, IHttpClientFactory factory, ILogger<EnvironmentWorker> log) : BackgroundService
{
    private DateTimeOffset nextForecast = DateTimeOffset.MinValue;
    private DateOnly? solarDate;
    private string? solarCoordinates;
    private string? lastClockMinute;
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                var data = (await config.ListAsync("settings")).FirstOrDefault()?.Data;
                var zone = TimeZoneInfo.FindSystemTimeZoneById(data?.TryGetProperty("timeZone", out var tz) == true ? tz.GetString()! : "Europe/Berlin");
                var now = DateTimeOffset.UtcNow;
                if (data?.TryGetProperty("latitude", out var latitude) == true &&
                    data?.TryGetProperty("longitude", out var longitude) == true)
                {
                    var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).Date);
                    var coordinates = $"{latitude.GetRawText()}:{longitude.GetRawText()}";
                    if (solarDate != today || solarCoordinates != coordinates)
                    {
                        var solar = SolarTimes.ForDate(today, latitude.GetDouble(), longitude.GetDouble());
                        if (solar is not null)
                        {
                            await config.SetFactAsync("sun", JsonSerializer.SerializeToElement(new
                            { sunrise = solar.Value.Sunrise, sunset = solar.Value.Sunset }));
                            solarDate = today;
                            solarCoordinates = coordinates;
                        }
                    }
                }
                var local = TimeZoneInfo.ConvertTime(now, zone);
                var minute = local.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
                if (lastClockMinute != minute)
                {
                    engine.Publish("clock.at", new { time = local.ToString("HH:mm", CultureInfo.InvariantCulture), profile = await engine.DayProfileAsync(now) }, "clock:" + minute);
                    engine.Publish("solar.check", new { }, "solar-gain:" + local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    lastClockMinute = minute;
                }
                var sun = await config.GetFactAsync("sun");
                if (sun is not null)
                {
                    foreach (var name in new[] { "sunrise", "sunset" })
                    {
                        if (!sun.Value.TryGetProperty(name, out var value) || !DateTimeOffset.TryParse(value.GetString(), out var instant)) continue;
                        for (var offset = -180; offset <= 180; offset++)
                        {
                            var due = instant.AddMinutes(offset);
                            if (now >= due && now < due.AddSeconds(30))
                                engine.Publish(name, new { offsetMinutes = offset }, name + ":" + due.ToUnixTimeSeconds());
                        }
                    }
                }
                if (data?.TryGetProperty("latitude", out _) == true &&
                    data.Value.TryGetProperty("longitude", out _) && now >= nextForecast)
                {
                    nextForecast = now.AddMinutes(5);
                    try { await RefreshForecastAsync(data.Value, token); nextForecast = now.AddMinutes(15); }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch (Exception ex) { log.LogWarning(ex, "Prévisions météo indisponibles"); }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogWarning(ex, "Horloge indisponible"); }
            await Task.Delay(TimeSpan.FromSeconds(10), token);
        }
    }
    private async Task RefreshForecastAsync(JsonElement settings, CancellationToken token)
    {
        var lat = settings.GetProperty("latitude").GetDouble().ToString(CultureInfo.InvariantCulture);
        var lon = settings.GetProperty("longitude").GetDouble().ToString(CultureInfo.InvariantCulture);
        var url = $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&current=temperature_2m,relative_humidity_2m,cloud_cover,shortwave_radiation,direct_normal_irradiance&daily=sunrise,sunset&timezone=UTC&timeformat=unixtime&forecast_days=2";
        var client = factory.CreateClient(); client.Timeout = TimeSpan.FromSeconds(10);
        using var response = await client.GetAsync(url, token); response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        var current = doc.RootElement.GetProperty("current");
        var weather = JsonSerializer.SerializeToElement(new
        {
            temperature_2m = current.GetProperty("temperature_2m").GetDouble(),
            relative_humidity_2m = current.GetProperty("relative_humidity_2m").GetDouble(),
            cloud_cover = current.GetProperty("cloud_cover").GetDouble(),
            shortwave_radiation = current.GetProperty("shortwave_radiation").GetDouble(),
            direct_normal_irradiance = current.GetProperty("direct_normal_irradiance").GetDouble(),
            observedAt = DateTimeOffset.FromUnixTimeSeconds(current.GetProperty("time").GetInt64()),
            updatedAt = DateTimeOffset.UtcNow
        });
        await config.SetFactAsync("weather", weather);
        engine.Publish("weather.updated", weather);
    }
}


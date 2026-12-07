using System.Text.Json;
using HomeDomotic.Domain;
using HomeDomotic.Application;
using Xunit;

namespace HomeDomotic.Tests;

public sealed class DomainTests
{
    [Fact]
    public void EastWindowUsesMorningSunAndIndoorHysteresis()
    {
        var rise = DateTimeOffset.UnixEpoch.AddHours(5);
        var set = rise.AddHours(15);
        Assert.False(EastWindowHeat.FacesMorningSun(rise.AddSeconds(-1), rise, set));
        Assert.True(EastWindowHeat.FacesMorningSun(rise, rise, set));
        Assert.False(EastWindowHeat.FacesMorningSun(rise.AddHours(7.5), rise, set));
        Assert.False(EastWindowHeat.FacesAfternoonSun(rise.AddHours(1), rise, set));
        Assert.True(EastWindowHeat.FacesAfternoonSun(rise.AddHours(7.5), rise, set));
        Assert.False(EastWindowHeat.FacesAfternoonSun(set, rise, set));
        Assert.True(EastWindowHeat.Hold(29, false));
        Assert.True(EastWindowHeat.Hold(28.7, true));
        Assert.False(EastWindowHeat.Hold(28.7, false));
        Assert.False(EastWindowHeat.Hold(28.5, true));
    }

    [Fact]
    public void LuxControlWaitsForFeedbackAndRespectsTargetBand()
    {
        var at = DateTimeOffset.UnixEpoch;
        Assert.Equal(0, LuxControl.Step(195, 200, at, "lights", null));
        Assert.Equal(12, LuxControl.Step(0, 400, at, "lights", null));
        Assert.True(LuxControl.Step(250, 200, at, "lights", null) < 0);
        var last = new LuxAdjustment(at, 60, 400, 1, "lights");
        Assert.Equal(0, LuxControl.Step(68, 400, at.AddSeconds(44), "lights", last));
        Assert.Equal(0, LuxControl.Step(61, 400, at.AddMinutes(2), "lights", last));
        Assert.True(LuxControl.Step(68, 400, at.AddMinutes(2), "lights", last) > 0);
        Assert.Equal(0, LuxControl.Step(double.NaN, 400, at, "lights", null));
    }

    [Theory]
    [InlineData(899, false)]
    [InlineData(900, true)]
    public void DepartureNeedsFifteenMinutesSinceFirstMissedCheck(int seconds, bool expected)
    {
        var phone = Guid.NewGuid().ToString();
        var trigger = AutomationTrigger.Parse(JsonSerializer.SerializeToElement(new {
            kind = "network.quiet_departure", networkDeviceId = phone
        }));
        var start = DateTimeOffset.UnixEpoch;
        var sample = new AutomationEvent(trigger.Kind, JsonSerializer.SerializeToElement(new {
            networkDeviceId = phone, missingSince = start
        }), "departure", start.AddSeconds(seconds));
        Assert.Equal(expected, AutomationEngine.TriggerMatches(trigger, sample));
        Assert.False(AutomationEngine.TriggerMatches(trigger with { NetworkDeviceId = Guid.NewGuid().ToString() }, sample));
    }

    [Fact]
    public void WeekdayWakeHasFiveSecondStepsFromOrangeToWarmWhite()
    {
        var ramp = new ActiveRamp("bedroom", 1, 254, DateTimeOffset.UnixEpoch, 600, -1, null, null, Wake: true);
        Assert.Equal(120, ramp.Steps);
        Assert.Equal("#FF7830", ramp.WakeColorAt(0));
        Assert.Equal("#FFEAC7", ramp.WakeColorAt(120));
        Assert.Equal(1, ramp.BrightnessAt(0));
        Assert.Equal(254, ramp.BrightnessAt(120));
        for (var step = 1; step <= ramp.Steps; step++)
        {
            Assert.InRange(ramp.BrightnessAt(step) - ramp.BrightnessAt(step - 1), 2, 3);
            Assert.NotEqual(ramp.WakeColorAt(step - 1), ramp.WakeColorAt(step));
        }
    }

    [Theory]
    [InlineData(-31, 400)]
    [InlineData(-30, 286)]
    [InlineData(89, 286)]
    [InlineData(90, 222)]
    [InlineData(629, 222)]
    [InlineData(630, 370)]
    [InlineData(779, 370)]
    [InlineData(780, 400)]
    public void WhiteFollowsSunAndRespectsLampRange(int minutes, int expected)
    {
        var rise = DateTimeOffset.UnixEpoch.AddHours(6);
        var cap = new DeviceCapability("color_temp", "numeric", true, true, 200, 400);
        Assert.Equal(expected, DeviceStatePolicy.DefaultWhiteMired(rise.AddMinutes(minutes), rise, rise.AddHours(12), cap));
        Assert.Null(DeviceStatePolicy.DefaultWhiteMired(rise, rise, rise.AddHours(12), cap with { CanWrite = false }));
    }

    [Fact]
    public void DefaultWhiteRequiresReportedPowerEdgeWithoutNewColour()
    {
        var off = JsonSerializer.SerializeToElement(new { state = "OFF", color_temp = 200 });
        var on = JsonSerializer.SerializeToElement(new { state = "ON", color_temp = 200 });
        Assert.True(DeviceStatePolicy.ReportedPlainLightOn(off, on));
        Assert.False(DeviceStatePolicy.ReportedPlainLightOn(on, on));
        Assert.False(DeviceStatePolicy.ReportedPlainLightOn(off, JsonSerializer.SerializeToElement(new { state = "ON", color_temp = 167 })));
        Assert.False(DeviceStatePolicy.ReportedPlainLightOn(off, JsonSerializer.SerializeToElement(new { brightness = 100 })));
    }

    [Fact]
    public void DeviceNameTrimsWhitespaceAndRejectsBlankOrControlCharacters()
    {
        Assert.Equal("Lampe salon", DeviceName.Parse("  Lampe salon  ").Value);
        Assert.Throws<ArgumentException>(() => DeviceName.Parse("   "));
        Assert.Throws<ArgumentException>(() => DeviceName.Parse("Lampe\nSalon"));
    }

    [Fact]
    public void RoomOpeningRecordsEastFacingWindow()
    {
        var openingData = JsonSerializer.SerializeToElement(new
        {
            kind = "window", azimuthDegrees = 90, position = new[] { 66.0, 54.0 }
        });
        var opening = RoomOpening.Parse(openingData);
        Assert.Equal(90, opening.AzimuthDegrees);
        ConfigValidator.Validate("room", JsonSerializer.SerializeToElement(new
        {
            name = "Séjour-cuisine", openings = new[] { openingData }
        }));
        Assert.Throws<ArgumentException>(() => RoomOpening.Parse(JsonSerializer.SerializeToElement(new
        {
            kind = "window", azimuthDegrees = 360, position = new[] { 66.0, 54.0 }
        })));
    }

    [Fact]
    public void AssignmentAcceptsPositionedPlugAndRejectsOutOfPlanPosition()
    {
        var roomId = Guid.NewGuid();
        ConfigValidator.Validate("assignment", JsonSerializer.SerializeToElement(new
        {
            deviceId = "plug-1", roomId, role = "plug", position = new[] { 52.5, 38.2 }
        }));
        Assert.Throws<ArgumentException>(() => ConfigValidator.Validate("assignment", JsonSerializer.SerializeToElement(new
        {
            deviceId = "plug-1", roomId, role = "plug", position = new[] { 52.5, 90.0 }
        })));
    }

    [Fact]
    public void WaitEventActionAcceptsDeviceChangeAndRejectsBadTimeout()
    {
        ConfigValidator.Validate("automation", JsonSerializer.SerializeToElement(new
        {
            schemaVersion = 1,
            name = "Attente puis off",
            enabled = true,
            trigger = new { kind = "network.enter", networkDeviceId = Guid.NewGuid() },
            conditions = new { all = Array.Empty<object>() },
            actions = new object[]
            {
                new
                {
                    kind = "wait.event",
                    awaitKind = "device.changed",
                    deviceId = "capteur",
                    property = "occupancy",
                    @operator = "eq",
                    value = true,
                    timeoutMinutes = 90,
                    onTimeout = "abort"
                },
                new { kind = "home.lights.off" }
            }
        }));
        ConfigValidator.Validate("automation", JsonSerializer.SerializeToElement(new
        {
            schemaVersion = 1,
            name = "Attente passage retour",
            enabled = true,
            trigger = new { kind = "network.enter", networkDeviceId = Guid.NewGuid() },
            conditions = new { all = Array.Empty<object>() },
            actions = new object[]
            {
                new { kind = "wait.event", awaitKind = "return.motion", deviceId = "capteur", timeoutMinutes = 30, onTimeout = "abort" },
                new { kind = "home.lights.off" }
            }
        }));
        Assert.Throws<ArgumentException>(() => ConfigValidator.Validate("automation", JsonSerializer.SerializeToElement(new
        {
            schemaVersion = 1,
            name = "Attente invalide",
            enabled = true,
            trigger = new { kind = "manual.only" },
            conditions = new { all = Array.Empty<object>() },
            actions = new object[]
            {
                new
                {
                    kind = "wait.event",
                    awaitKind = "device.changed",
                    deviceId = "capteur",
                    property = "occupancy",
                    @operator = "eq",
                    value = true,
                    timeoutMinutes = 0,
                    onTimeout = "abort"
                }
            }
        })));
    }

    [Fact]
    public void WaitEventAcceptsAwaitAnyAndActionWhen()
    {
        var phone = Guid.NewGuid();
        var data = JsonSerializer.SerializeToElement(new
        {
            schemaVersion = 1,
            name = "Attente OU",
            enabled = true,
            trigger = new { kind = "network.enter", networkDeviceId = phone },
            conditions = new { all = Array.Empty<object>() },
            actions = new object[]
            {
                new
                {
                    kind = "wait.event",
                    timeoutMinutes = 30,
                    onTimeout = "abort",
                    awaitAny = new object[]
                    {
                        new { kind = "return.motion", deviceId = "capteur" },
                        new { kind = "network.leave", networkDeviceId = phone }
                    }
                },
                new
                {
                    kind = "return.cancel",
                    networkDeviceId = phone,
                    when = new { kind = "event.kind", value = "network.leave" }
                },
                new
                {
                    kind = "return.consume",
                    networkDeviceId = phone,
                    when = new { kind = "event.kind", value = "return.motion" }
                },
                new { kind = "light.default_white", deviceId = "$event" }
            }
        });
        ConfigValidator.Validate("automation", data);
        var rule = AutomationRule.Parse(data);
        Assert.Equal(2, rule.Actions[0].AwaitTriggers().Count);
        Assert.Equal("return.motion", rule.Actions[0].AwaitAny![0].Kind);
        Assert.IsType<PredicateCondition>(rule.Actions[1].When);
        Assert.Equal("network.leave", ((PredicateCondition)rule.Actions[1].When!).Value!.Value.GetString());
        Assert.Equal(AutomationAction.EventDeviceId, rule.Actions[3].DeviceId);
    }

    [Fact]
    public void EventDeviceIdResolvesFromPayload()
    {
        var action = AutomationAction.Parse(JsonSerializer.SerializeToElement(new
        {
            kind = "light.default_white",
            deviceId = "$event"
        }));
        Assert.Null(action.ResolveDeviceId(null));
        Assert.Null(action.ResolveDeviceId(new AutomationEvent("light.turned_on",
            JsonSerializer.SerializeToElement(new { other = 1 }), "k", DateTimeOffset.UnixEpoch)));
        Assert.Equal("0xabc", action.ResolveDeviceId(new AutomationEvent("light.turned_on",
            JsonSerializer.SerializeToElement(new { deviceId = "0xabc" }), "k", DateTimeOffset.UnixEpoch)));
        Assert.Equal("lampe", AutomationAction.Parse(JsonSerializer.SerializeToElement(new
        {
            kind = "light.default_white",
            deviceId = "lampe"
        })).ResolveDeviceId(new AutomationEvent("light.turned_on",
            JsonSerializer.SerializeToElement(new { deviceId = "0xabc" }), "k", DateTimeOffset.UnixEpoch)));
    }

    [Fact]
    public void EventKindMatchesRawOrAwaitAlias()
    {
        Assert.True(AutomationEngine.EventKindMatches("network.leave", "network.leave", null));
        Assert.True(AutomationEngine.EventKindMatches("return.motion", "device.changed", "return.motion"));
        Assert.False(AutomationEngine.EventKindMatches("return.motion", "device.changed", null));
        Assert.False(AutomationEngine.EventKindMatches("network.leave", "device.changed", "return.motion"));
        Assert.False(AutomationEngine.EventKindMatches("", "network.leave", null));
    }

    [Fact]
    public void ActionWhenAliasIfIsParsedAndInvalidDeviceRejected()
    {
        var phone = Guid.NewGuid();
        var rule = AutomationRule.Parse(JsonSerializer.SerializeToElement(new
        {
            schemaVersion = 1,
            name = "Présence fusionnée",
            enabled = true,
            trigger = new { kind = "device.changed", deviceId = "capteur", property = "occupancy", @operator = "eq", value = true },
            conditions = new { all = Array.Empty<object>() },
            actions = new object[]
            {
                new { kind = "room.lights", roomId = Guid.NewGuid(), state = "OFF" },
                new
                {
                    kind = "room.lights",
                    roomId = Guid.NewGuid(),
                    state = "OFF",
                    @if = new { not = new { kind = "return.protected", networkDeviceId = phone } }
                }
            }
        }));
        Assert.Null(rule.Actions[0].When);
        Assert.IsType<NotCondition>(rule.Actions[1].When);
        Assert.Throws<ArgumentException>(() => ConfigValidator.Validate("automation", JsonSerializer.SerializeToElement(new
        {
            schemaVersion = 1,
            name = "Bad device",
            enabled = true,
            trigger = new { kind = "manual.only" },
            conditions = new { all = Array.Empty<object>() },
            actions = new object[] { new { kind = "light.default_white", deviceId = "bad/id" } }
        })));
    }

    [Fact]
    public void AutomationAcceptsMultipleTriggersAsOr()
    {
        var phone = Guid.NewGuid();
        var sensor = "capteur";
        var data = JsonSerializer.SerializeToElement(new
        {
            schemaVersion = 1,
            name = "Thermomix démarrage",
            enabled = true,
            trigger = new { kind = "device.changed", deviceId = sensor, property = "occupancy", @operator = "eq", value = true },
            triggers = new object[]
            {
                new { kind = "device.changed", deviceId = sensor, property = "occupancy", @operator = "eq", value = true },
                new { kind = "network.enter", networkDeviceId = phone }
            },
            conditions = new { all = Array.Empty<object>() },
            actions = new object[] { new { kind = "home.lights.off" } }
        });
        ConfigValidator.Validate("automation", data);
        var rule = AutomationRule.Parse(data);
        Assert.Equal(2, rule.Triggers.Count);
        Assert.True(AutomationEngine.TriggerMatches(rule.Triggers[1], new AutomationEvent(
            "network.enter", JsonSerializer.SerializeToElement(new { networkDeviceId = phone.ToString() }), "n", DateTimeOffset.UnixEpoch)));
        Assert.False(AutomationEngine.TriggerMatches(rule.Triggers[0], new AutomationEvent(
            "network.enter", JsonSerializer.SerializeToElement(new { networkDeviceId = phone.ToString() }), "n", DateTimeOffset.UnixEpoch)));
    }

    [Fact]
    public void LightingLearningRequiresDistinctDaysAndExcludesKnownCommands()
    {
        var now = new DateTimeOffset(2026, 11, 26, 21, 0, 0, TimeSpan.Zero);
        var observations = new List<LearningObservation>();
        for (var day = 1; day <= 3; day++)
        {
            var at = now.AddDays(-day).Date.AddHours(19).AddMinutes(5);
            var time = new DateTimeOffset(at, TimeSpan.Zero);
            observations.Add(new("lamp", "state", "ON", time));
            observations.Add(new("sensor", "occupancy", "true", time.AddMinutes(-2)));
        }
        var rooms = new Dictionary<string, string> { ["lamp"] = "salon", ["sensor"] = "salon" };
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        var pattern = Assert.Single(LightingPatternDetector.Detect(observations, rooms,
            new HashSet<string> { "lamp" }, zone, now));
        Assert.Equal(3, pattern.DistinctDays);
        Assert.Equal("sensor", pattern.PresenceSensorId);

        observations.AddRange(observations.Where(x => x.Kind == "state")
            .Select(x => new LearningObservation(x.DeviceId, "command", "automation", x.At.AddSeconds(-15))).ToArray());
        Assert.Empty(LightingPatternDetector.Detect(observations, rooms,
            new HashSet<string> { "lamp" }, zone, now));
    }

    [Fact]
    public void RepeatedEventsOnOneDayDoNotBecomeHabit()
    {
        var now = new DateTimeOffset(2026, 11, 26, 21, 0, 0, TimeSpan.Zero);
        var observations = Enumerable.Range(0, 3).Select(i => new LearningObservation("lamp", "availability",
            "offline", now.AddMinutes(-i * 5))).ToArray();
        Assert.Empty(LightingPatternDetector.Detect(observations,
            new Dictionary<string, string> { ["lamp"] = "salon" },
            new HashSet<string> { "lamp" }, TimeZoneInfo.Utc, now));
    }

    [Fact]
    public void SimultaneousOfflineAcrossRoomsIsIgnored()
    {
        var now = new DateTimeOffset(2026, 11, 26, 21, 0, 0, TimeSpan.Zero);
        var rows = new List<LearningObservation>();
        for (var day = 1; day <= 3; day++)
            for (var light = 1; light <= 3; light++)
                rows.Add(new($"light{light}", "availability", "offline", now.AddDays(-day).AddSeconds(light)));
        var rooms = new Dictionary<string, string> { ["light1"] = "r1", ["light2"] = "r2", ["light3"] = "r3" };
        Assert.Empty(LightingPatternDetector.Detect(rows, rooms, rooms.Keys.ToHashSet(), TimeZoneInfo.Utc, now));
    }
    [Fact]
    public void OfflineLightIsOffButShutterKeepsPosition()
    {
        const string lamp = "{\"state\":\"ON\",\"brightness\":180}";
        const string shutter = "{\"position\":65}";
        using var effective = JsonDocument.Parse(DeviceStatePolicy.EffectiveState(lamp, "light", "offline", false));
        Assert.Equal("OFF", effective.RootElement.GetProperty("state").GetString());
        Assert.Equal(180, effective.RootElement.GetProperty("brightness").GetInt32());
        Assert.Equal(shutter, DeviceStatePolicy.EffectiveState(shutter, "shutter", "offline", false));
        Assert.NotNull(DeviceStatePolicy.Change(lamp, effective.RootElement.GetRawText()));
        Assert.Equal("OFF", JsonDocument.Parse(DeviceStatePolicy.EffectiveState(lamp, "light", "online", false)).RootElement.GetProperty("state").GetString());
        Assert.Equal(lamp, DeviceStatePolicy.EffectiveState(lamp, "light", "online", true));
    }

    [Fact]
    public void SolarTimesAreComputedWithoutInternet()
    {
        var times = SolarTimes.ForDate(new DateOnly(2026, 6, 21), 52.52, 13.405);
        Assert.NotNull(times);
        Assert.InRange(times.Value.Sunrise.Hour, 2, 4);
        Assert.InRange(times.Value.Sunset.Hour, 18, 21);
    }
    [Fact]
    public void ParsesNestedConditionsAndTypedActions()
    {
        var rule = AutomationRule.Parse(JsonSerializer.SerializeToElement(new
        {
            schemaVersion = 1,
            name = "Présence",
            enabled = true,
            trigger = new { kind = "device.changed", deviceId = "sensor", property = "occupancy", @operator = "eq", value = true },
            conditions = new
            {
                all = new object[] {
                new {kind="mode",value="home"},
                new {not=new {kind="network.presence",networkDeviceId=Guid.NewGuid(),value="absent"}}
            }
            },
            actions = new object[] { new { kind = "device.set", deviceId = "lamp", property = "state", value = "ON" } }
        }));
        Assert.IsType<AllCondition>(rule.Conditions);
        Assert.IsType<NotCondition>(((AllCondition)rule.Conditions).Children[1]);
        Assert.Equal("lamp", rule.Actions[0].DeviceId);
        Assert.Equal("device.changed", rule.Trigger.Kind);
    }

    [Fact]
    public void DeviceTriggerRequiresEnteringCondition()
    {
        var rule = AutomationRule.Parse(JsonSerializer.SerializeToElement(new
        {
            schemaVersion = 1,
            name = "Présence",
            enabled = true,
            trigger = new { kind = "device.changed", deviceId = "sensor", property = "occupancy", @operator = "eq", value = true },
            conditions = new { all = Array.Empty<object>() },
            actions = new object[] { new { kind = "device.set", deviceId = "lamp", property = "state", value = "ON" } }
        }));
        AutomationEvent Event(bool previous, bool current) => new("device.changed",
            JsonSerializer.SerializeToElement(new
            {
                deviceId = "sensor",
                previous = new { occupancy = previous },
                current = new { occupancy = current }
            }), "event", DateTimeOffset.UtcNow);
        Assert.True(AutomationEngine.TriggerMatches(rule.Trigger, Event(false, true)));
        Assert.False(AutomationEngine.TriggerMatches(rule.Trigger, Event(true, true)));
        Assert.False(AutomationEngine.TriggerMatches(rule.Trigger, Event(false, false)));
    }

    [Fact]
    public void HomeAlertActionRequiresMessage()
    {
        var ok = JsonSerializer.SerializeToElement(new
        {
            schemaVersion = 1,
            name = "Alerte test",
            enabled = true,
            trigger = new { kind = "manual.only" },
            conditions = new { all = Array.Empty<object>() },
            actions = new object[]
            {
                new { kind = "home.alert", value = "Puissance foyer élevée depuis 10 minutes." }
            }
        });
        ConfigValidator.Validate("automation", ok);
        Assert.Equal("home.alert", AutomationRule.Parse(ok).Actions[0].Kind);
        Assert.ThrowsAny<Exception>(() => ConfigValidator.Validate("automation", JsonSerializer.SerializeToElement(new
        {
            schemaVersion = 1,
            name = "Alerte vide",
            enabled = true,
            trigger = new { kind = "manual.only" },
            conditions = new { all = Array.Empty<object>() },
            actions = new object[] { new { kind = "home.alert", value = "   " } }
        })));
    }

    [Fact]
    public void ReturnMotionAcceptsPresenceRadar()
    {
        var trigger = new AutomationTrigger("return.motion", "radar", null, null, null, null, null, null, 0);
        AutomationEvent Event(bool previous, bool current, bool live = true) => new("device.changed",
            JsonSerializer.SerializeToElement(new
            {
                deviceId = "radar",
                liveOccupancy = live,
                previous = new { presence = previous },
                current = new { presence = current }
            }), "event", DateTimeOffset.UtcNow);
        Assert.True(AutomationEngine.TriggerMatches(trigger, Event(false, true)));
        Assert.False(AutomationEngine.TriggerMatches(trigger, Event(true, true)));
        Assert.False(AutomationEngine.TriggerMatches(trigger, Event(false, false)));
        Assert.True(AutomationEngine.OccupancyBecameTrue(
            JsonSerializer.SerializeToElement(new { presence = false }),
            JsonSerializer.SerializeToElement(new { presence = true })));
        Assert.True(AutomationEngine.TryOccupied(
            JsonSerializer.SerializeToElement(new { presence = true }), out var occupied) && occupied);
        // Linky / TH sans occupancy|presence : ne doivent pas compter comme « pièce occupée ».
        Assert.False(AutomationEngine.TryOccupied(
            JsonSerializer.SerializeToElement(new { temperature = 19.4, humidity = 31.2 }), out _));
        Assert.False(AutomationEngine.TryOccupied(
            JsonSerializer.SerializeToElement(new { apparent_power = 350, current_tarif = "BBR(" }), out _));
    }

    [Fact]
    public void PresenceVacateHealth_flags_room_without_vacate_sensor()
    {
        var roomId = Guid.NewGuid();
        var devices = new Dictionary<string, Device>
        {
            ["radar"] = new("radar", "Capteur Salon", """{"occupancy":false}""", DateTimeOffset.UtcNow, "online"),
            ["light"] = new("light", "Lumière Salon", """{"state":"OFF"}""", DateTimeOffset.UtcNow, "online"),
            ["th"] = new("th", "TH Salon", """{"temperature":20}""", DateTimeOffset.UtcNow, "online"),
        };
        var issues = PresenceVacateHealth.Analyze(
            [(roomId, "Séjour-cuisine")],
            [
                (roomId.ToString(), "light", "light"),
                (roomId.ToString(), "sensor", "radar"),
                (roomId.ToString(), "sensor", "th"),
            ],
            devices,
            vacateSensorIds: new HashSet<string>(), // pas dans éteindre si vide
            DateTimeOffset.UtcNow);
        Assert.Contains(issues, i => i.Code == "not_in_vacate_automation");
        Assert.Contains(issues, i => i.Code == "non_presence_sensor_role");
    }

    [Fact]
    public void PresenceVacateHealth_vacate_ids_from_automation_json()
    {
        var data = JsonSerializer.SerializeToElement(new
        {
            name = "Présence – éteindre si vide",
            enabled = true,
            triggers = new[]
            {
                new { kind = "device.changed", deviceId = "a", property = "presence", value = false },
                new { kind = "device.changed", deviceId = "b", property = "occupancy", value = false },
            }
        });
        var ids = PresenceVacateHealth.VacateSensorIdsFromAutomations([data]);
        Assert.Equal(2, ids.Count);
        Assert.Contains("a", ids);
        Assert.Contains("b", ids);
    }

    [Fact]
    public void PresenceFocusActionsParseCleanly()
    {
        var room = Guid.NewGuid();
        var rule = AutomationRule.Parse(JsonSerializer.SerializeToElement(new
        {
            schemaVersion = 1,
            name = "Présence – pièce active",
            enabled = true,
            trigger = new { kind = "device.changed", deviceId = "radar", property = "presence", @operator = "eq", value = true },
            conditions = new { all = Array.Empty<object>() },
            actions = new object[]
            {
                new { kind = "wait.delay", seconds = 3 },
                new { kind = "room.lights", roomId = room, state = "ON" },
                new { kind = "wait.delay", seconds = 12 },
                new { kind = "room.lights_off_elsewhere", roomId = room }
            }
        }));
        Assert.Equal("wait.delay", rule.Actions[0].Kind);
        Assert.Equal(3, rule.Actions[0].Minutes);
        Assert.Equal(12, rule.Actions[2].Minutes);
        Assert.Equal("room.lights_off_elsewhere", rule.Actions[3].Kind);
        Assert.Equal(room.ToString(), rule.Actions[3].RoomId);
    }

    [Fact]
    public void OccupiedSecondsToleratesChambreFlickerPattern()
    {
        // Rejeu compressé 19:12→19:26 Berlin : présence chambre avec trous courts,
        // SDB vide après 19:19 — la chambre reste « effective » (≥12 s / 60 s).
        var now = DateTimeOffset.Parse("2026-12-04T18:26:14+00:00");
        var samples = new List<(DateTimeOffset At, bool Occupied)>
        {
            (DateTimeOffset.Parse("2026-12-04T18:12:12+00:00"), true),
            (DateTimeOffset.Parse("2026-12-04T18:15:32+00:00"), false),
            (DateTimeOffset.Parse("2026-12-04T18:20:18+00:00"), true),
            (DateTimeOffset.Parse("2026-12-04T18:21:39+00:00"), false),
            (DateTimeOffset.Parse("2026-12-04T18:25:58+00:00"), true),
            (now, true)
        };
        var seconds = AutomationEngine.OccupiedSecondsInWindow(samples, now, TimeSpan.FromSeconds(60));
        Assert.True(seconds >= 12, $"expected ≥12s occupied in window, got {seconds}");
    }

    [Fact]
    public void OccupiedSecondsEmptyAfterLeave()
    {
        var now = DateTimeOffset.Parse("2026-12-04T18:26:14+00:00");
        var samples = new List<(DateTimeOffset At, bool Occupied)>
        {
            (DateTimeOffset.Parse("2026-12-04T18:08:55+00:00"), true),
            (DateTimeOffset.Parse("2026-12-04T18:19:37+00:00"), false),
            (now, false)
        };
        var seconds = AutomationEngine.OccupiedSecondsInWindow(samples, now, TimeSpan.FromSeconds(60));
        Assert.True(seconds < 12, $"SDB should not look occupied, got {seconds}");
    }

    [Fact]
    public void VacateLightsAutomationParsesWithEventDevice()
    {
        var rule = AutomationRule.Parse(JsonSerializer.SerializeToElement(new
        {
            schemaVersion = 1,
            name = "Présence – éteindre si vide",
            enabled = true,
            trigger = new { kind = "device.changed", deviceId = "radar", property = "presence", @operator = "eq", value = false },
            conditions = new { all = Array.Empty<object>() },
            actions = new object[]
            {
                new
                {
                    kind = "wait.event",
                    awaitKind = "device.changed",
                    deviceId = "$event",
                    property = "presence",
                    @operator = "eq",
                    value = true,
                    timeoutMinutes = 3,
                    onTimeout = "continue"
                },
                new { kind = "room.lights_off_for_sensor", deviceId = "$event" }
            }
        }));
        Assert.Equal("$event", rule.Actions[0].DeviceId);
        Assert.Equal("continue", rule.Actions[0].OnTimeout);
        Assert.Equal(3, rule.Actions[0].Minutes);
        Assert.Equal("room.lights_off_for_sensor", rule.Actions[1].Kind);
        var e = new AutomationEvent("device.changed",
            JsonSerializer.SerializeToElement(new { deviceId = "radar-sdb" }), "k", DateTimeOffset.UtcNow);
        Assert.Equal("radar-sdb", rule.Actions[1].ResolveDeviceId(e));
    }

    [Fact]
    public void ActionValidationPreservesColorContract()
    {
        Assert.True(Validation.ValidActionValue("color", JsonSerializer.SerializeToElement(new { hex = "#A1B2C3" })));
        Assert.False(Validation.ValidActionValue("color", JsonSerializer.SerializeToElement(new { hex = "#A1B2C3", extra = 1 })));
        Assert.False(Validation.ValidActionValue("state", JsonSerializer.SerializeToElement(new { value = "ON" })));
    }

    [Fact]
    public void RemoteClaimPolicyBoundsRetriesAndWaitsForLease()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Equal(ClaimDecision.Claim, RemoteCommandPolicy.Decide("pending", 0, null, now));
        Assert.Equal(ClaimDecision.Wait, RemoteCommandPolicy.Decide("processing", 1, now.AddSeconds(-59), now));
        Assert.Equal(ClaimDecision.Claim, RemoteCommandPolicy.Decide("processing", 2, now.AddSeconds(-60), now));
        Assert.Equal(ClaimDecision.Fail, RemoteCommandPolicy.Decide("processing", 3, now.AddSeconds(-60), now));
    }

    [Theory]
    [InlineData("HPJW", "Blanc")]
    [InlineData("HCJB", "Bleu")]
    [InlineData("HPJR", "Rouge")]
    [InlineData("BLAN", "Blanc")]
    [InlineData("----", null)]
    public void TempoColorCodesMapToFrenchLabels(string code, string? expected) =>
        Assert.Equal(expected, TempoTariff.ColorFromCode(code));

    [Fact]
    public void TempoRegistersMatchStandardModeOrder()
    {
        Assert.Equal((1, TempoTariff.Bleu, TempoTariff.Creuses, "bleuHc"), TempoTariff.Registers[0]);
        Assert.Equal((4, TempoTariff.Blanc, TempoTariff.Pleines, "blancHp"), TempoTariff.Registers[3]);
        Assert.Equal((6, TempoTariff.Rouge, TempoTariff.Pleines, "rougeHp"), TempoTariff.Registers[5]);
        Assert.Equal("Blanc · Pleines", TempoTariff.Label(4));
    }

    [Fact]
    public void TempoCostUsesConfiguredOrDefaultPrices()
    {
        var defaults = TempoTariff.ResolvePrices(null);
        Assert.Equal(0.1921, defaults["blancHp"]);
        Assert.Equal(1.921, TempoTariff.CostEuros(4, 10, defaults)!.Value, 3);
        var custom = TempoTariff.ResolvePrices(new Dictionary<string, double> { ["blancHp"] = 0.2 });
        Assert.Equal(2.0, TempoTariff.CostEuros(4, 10, custom)!.Value, 3);
    }

    [Fact]
    public void SettingsAcceptTempoPricesAndRejectOutOfRange()
    {
        var ok = JsonSerializer.SerializeToElement(new
        {
            latitude = 48.8,
            longitude = 2.3,
            timeZone = "Europe/Berlin",
            tempoPrices = new { bleuHc = 0.1, rougeHp = 0.7 },
            tempoSubscriptionMonthly = 15.80
        });
        ConfigValidator.Validate("settings", ok);
        var bad = JsonSerializer.SerializeToElement(new { tempoPrices = new { rougeHp = 11 } });
        Assert.Throws<ArgumentException>(() => ConfigValidator.Validate("settings", bad));
        var badAbo = JsonSerializer.SerializeToElement(new { tempoSubscriptionMonthly = 250 });
        Assert.Throws<ArgumentException>(() => ConfigValidator.Validate("settings", badAbo));
    }

    [Fact]
    public void TempoSubscriptionProrataUsesAverageMonth()
    {
        Assert.Equal(15.80, TempoTariff.DefaultSubscriptionMonthly);
        Assert.Equal(15.80, TempoTariff.SubscriptionProrata(15.80, 30.436875), 4);
        Assert.Equal(15.80 * 7 / 30.436875, TempoTariff.SubscriptionProrata(15.80, 7), 6);
    }

    [Fact]
    public void DeviceScheduleInsideWindowUsesBerlinLocalTime()
    {
        var data = JsonSerializer.SerializeToElement(new
        {
            deviceId = "plug1",
            enabled = true,
            windows = new[] { new { days = new[] { 1, 2, 3, 4, 5, 6, 7 }, start = "14:00", end = "22:00", enabled = true } }
        });
        ConfigValidator.Validate("device_schedule", data);
        var schedule = DeviceScheduleLogic.Parse(data);
        var fridayInside = new DateTimeOffset(2026, 12, 4, 15, 30, 0, TimeSpan.FromHours(1)); // CET
        var fridayOutside = new DateTimeOffset(2026, 12, 4, 22, 0, 0, TimeSpan.FromHours(1));
        Assert.Equal("ON", DeviceScheduleLogic.DesiredState(schedule, fridayInside));
        Assert.Equal("OFF", DeviceScheduleLogic.DesiredState(schedule, fridayOutside));
    }

    [Fact]
    public void DeviceProfileResolverClassifiesPlugAndLight()
    {
        var plug = new Device("p1", "Aquarium", """{"state":"ON","power":12}""", DateTimeOffset.UtcNow, "online");
        var light = new Device("l1", "Salon", """{"state":"OFF","brightness":100,"color_temp":250}""", DateTimeOffset.UtcNow, "online");
        var meter = new Device("m1", "Linky", """{"current_tier1_summ_delivered":1,"current_summ_delivered":1,"active_register_tier_delivered":"HPJW"}""", DateTimeOffset.UtcNow, "online");
        Assert.Equal(DeviceTypeCatalog.Switch, DeviceProfileResolver.Resolve(plug, "plug").TypeId);
        Assert.Equal(DeviceTypeCatalog.Light, DeviceProfileResolver.Resolve(light, "light").TypeId);
        Assert.Equal(DeviceTypeCatalog.Meter, DeviceProfileResolver.Resolve(meter, null).TypeId);
        Assert.Contains(DeviceProfileResolver.Resolve(plug, "plug").Settings, s => s.Ui == "schedule");
    }
}

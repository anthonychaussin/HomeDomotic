using HomeDomotic.Domain;
using Xunit;

namespace HomeDomotic.Tests;

/// <summary>
/// Rejoue les séquences réelles du 18/12 où l’utilisateur s’est retrouvé dans le noir.
/// </summary>
public sealed class PresenceReliabilityTests
{
    private static DateTimeOffset Berlin(string hhmmss) =>
        DateTimeOffset.Parse($"2026-12-18T{hhmmss}+01:00");

    // ---- Absent : la porte d’entrée + la présence font foi, pas le téléphone ni le PC ----

    [Fact]
    public void Away_refused_when_entry_door_never_opened()
    {
        var d = HomeAwayRule.Evaluate(Berlin("16:00:00"), new(null, Berlin("15:00:00"), PresenceLive: false));
        Assert.False(d.Allowed);
    }

    [Fact]
    public void Away_refused_when_presence_seen_after_door_closed_behind_user()
    {
        // 15:18:11 porte ouverte (retour), 15:53:15 présence Salle de bains,
        // 15:53:21 quiet_departure du téléphone → ne doit PAS repasser absent.
        var d = HomeAwayRule.Evaluate(Berlin("15:53:21"), new(Berlin("15:18:11"), Berlin("15:53:15"), PresenceLive: false));
        Assert.False(d.Allowed);
    }

    [Fact]
    public void Away_refused_while_a_presence_sensor_is_live()
    {
        var d = HomeAwayRule.Evaluate(Berlin("08:00:00"), new(Berlin("07:29:14"), Berlin("07:29:13"), PresenceLive: true));
        Assert.False(d.Allowed);
    }

    [Fact]
    public void Away_refused_too_soon_after_door()
    {
        var d = HomeAwayRule.Evaluate(Berlin("07:32:00"), new(Berlin("07:29:14"), Berlin("07:29:13"), PresenceLive: false));
        Assert.False(d.Allowed);
    }

    [Fact]
    public void Away_allowed_after_real_departure()
    {
        // Départ réel du matin : présence Entrée 07:29:13, porte 07:29:14,
        // plus rien ensuite → absent légitime à 07:44.
        var d = HomeAwayRule.Evaluate(Berlin("07:44:17"), new(Berlin("07:29:14"), Berlin("07:29:13"), PresenceLive: false));
        Assert.True(d.Allowed);
    }

    [Fact]
    public void Away_allowed_when_entree_radar_still_sees_user_leaving()
    {
        // Le radar de l’Entrée peut redéclencher pendant qu’on referme la porte.
        var d = HomeAwayRule.Evaluate(Berlin("07:45:00"), new(Berlin("07:29:14"), Berlin("07:29:50"), PresenceLive: false));
        Assert.True(d.Allowed);
    }

    [Fact]
    public void Replay_afternoon_loop_never_goes_away_again()
    {
        // Séquence réelle 15:18 → 16:26 : retour, puis quiet_departure toutes les 30 s.
        var door = Berlin("15:18:11");
        var presences = new[] { "15:18:12", "15:19:04", "15:20:34", "15:50:22", "15:53:15", "15:54:27", "16:20:21", "16:26:15" }
            .Select(Berlin).ToArray();
        for (var now = Berlin("15:18:30"); now <= Berlin("16:30:00"); now = now.AddSeconds(30))
        {
            var last = presences.Where(p => p <= now).DefaultIfEmpty().Max();
            var d = HomeAwayRule.Evaluate(now, new(door, last == default ? null : last));
            Assert.False(d.Allowed, $"absent déclaré à tort à {now:HH:mm:ss} : {d.Reason}");
        }
    }

    [Fact]
    public void Away_refused_when_a_radar_stayed_occupied_after_the_door()
    {
        // Livreur : la porte s’ouvre, mais quelqu’un reste immobile dans la Chambre vingt minutes.
        var d = HomeAwayRule.Evaluate(Berlin("18:30:00"), new(Berlin("18:00:00"), Berlin("17:50:00"), Berlin("18:20:00")));
        Assert.False(d.Allowed);
    }

    [Fact]
    public void Away_refused_when_no_indoor_sensor_answers()
    {
        var d = HomeAwayRule.Evaluate(Berlin("08:00:00"), new(Berlin("07:29:14"), Berlin("07:29:13"), SensorsAvailable: false));
        Assert.False(d.Allowed);
    }

    [Fact]
    public void Ghost_radar_in_the_sealed_house_only_suspends_away()
    {
        // 15/12 : départ 07:20:05, puis le radar de l’Entrée se déclenche seul de 08:10 à 11:03.
        var f = new HomeAwayRule.Facts(Berlin("07:20:05"), Berlin("11:02:12"), Berlin("11:03:28"),
            LastMotionAt: Berlin("07:15:22"), AwayAt: Berlin("07:36:00"));
        Assert.False(HomeAwayRule.Evaluate(Berlin("11:10:00"), f).Allowed);
        Assert.True(HomeAwayRule.Evaluate(Berlin("11:19:00"), f).Allowed);
        // Un détecteur de mouvement prouve au contraire que quelqu’un est là.
        Assert.False(HomeAwayRule.Evaluate(Berlin("11:19:00"), f with { LastMotionAt = Berlin("08:12:00") }).Allowed);
    }

    // ---- Relais de pièce : ne pas éteindre une pièce dont le capteur voit encore quelqu’un ----

    [Fact]
    public void Vacate_waits_while_previous_room_sensor_still_live()
    {
        // 07:25:22 Séjour éteint 2 s après la bascule vers l’Entrée alors que son capteur était true.
        var v = RoomVacateRule.Decide(isCurrentRoom: false, presenceLive: true,
            clearSince: null, now: Berlin("07:25:22"));
        Assert.Equal(RoomVacateRule.Action.Wait, v.Action);
        Assert.Null(v.ClearSince);
    }

    [Fact]
    public void Vacate_aborts_when_room_becomes_current_again()
    {
        var v = RoomVacateRule.Decide(isCurrentRoom: true, presenceLive: false,
            clearSince: Berlin("07:27:00"), now: Berlin("07:27:52"));
        Assert.Equal(RoomVacateRule.Action.Abort, v.Action);
    }

    [Fact]
    public void Vacate_needs_continuous_clear_period_before_off()
    {
        var t0 = Berlin("07:30:00");
        var first = RoomVacateRule.Decide(false, presenceLive: false, clearSince: null, now: t0);
        Assert.Equal(RoomVacateRule.Action.Wait, first.Action);
        Assert.Equal(t0, first.ClearSince);

        var early = RoomVacateRule.Decide(false, false, first.ClearSince, t0.AddSeconds(10));
        Assert.Equal(RoomVacateRule.Action.Wait, early.Action);

        var off = RoomVacateRule.Decide(false, false, first.ClearSince, t0 + RoomVacateRule.ClearHold);
        Assert.Equal(RoomVacateRule.Action.TurnOff, off.Action);
    }

    // ---- Retour : la porte d’entrée suffit, sans téléphone ----

    [Fact]
    public void Door_opening_while_away_is_an_arrival()
    {
        Assert.True(HomeArrivalRule.DoorOpeningIsArrival(homeAway: true));
        Assert.False(HomeArrivalRule.DoorOpeningIsArrival(homeAway: false));
    }

    [Fact]
    public void Arrival_stays_current_for_the_return_window_only()
    {
        // 18/12 : porte 15:18:11, téléphone jamais revenu sur le Wi‑Fi.
        var door = Berlin("15:18:11");
        Assert.Equal(door, HomeArrivalRule.Current(door, Berlin("15:18:12")));
        Assert.Equal(door, HomeArrivalRule.Current(door, door + HomeArrivalRule.Window));
        Assert.Null(HomeArrivalRule.Current(door, door + HomeArrivalRule.Window + TimeSpan.FromSeconds(1)));
        Assert.Null(HomeArrivalRule.Current(door, Berlin("15:18:00")));
        Assert.Null(HomeArrivalRule.Current(null, Berlin("15:18:12")));
    }

    [Fact]
    public void Return_scenario_can_be_triggered_by_home_arrival()
    {
        System.Text.Json.JsonElement Json(object o) => System.Text.Json.JsonSerializer.SerializeToElement(o);
        ConfigValidator.Validate("automation", Json(new
        {
            schemaVersion = 1,
            name = "Retour",
            enabled = true,
            trigger = new { kind = "home.arrival" },
            conditions = new { all = Array.Empty<object>() },
            actions = new object[] { new { kind = "return.arm", networkDeviceId = Guid.NewGuid() } }
        }));
        var trigger = AutomationRule.Parse(Json(new
        {
            schemaVersion = 1, name = "Retour", enabled = true,
            trigger = new { kind = "home.arrival" },
            conditions = new { all = Array.Empty<object>() },
            actions = new object[] { new { kind = "home.lights.off" } }
        })).Triggers.Single();
        var arrival = new AutomationEvent("home.arrival", Json(new { deviceId = "porte" }), "k", Berlin("15:18:11"));
        var phone = new AutomationEvent("network.enter", Json(new { networkDeviceId = Guid.NewGuid().ToString() }), "k2", Berlin("15:18:11"));
        Assert.True(HomeDomotic.Application.AutomationEngine.TriggerMatches(trigger, arrival));
        Assert.False(HomeDomotic.Application.AutomationEngine.TriggerMatches(trigger, phone));
    }

    [Fact]
    public void Vacate_resets_clear_period_when_presence_comes_back()
    {
        var t0 = Berlin("07:30:00");
        var again = RoomVacateRule.Decide(false, presenceLive: true, clearSince: t0, now: t0.AddSeconds(20));
        Assert.Equal(RoomVacateRule.Action.Wait, again.Action);
        Assert.Null(again.ClearSince);
    }

    // ---- Cloison Entrée / Salle de bains ----

    private static CurrentRoomTracker Flat()
    {
        var t = new CurrentRoomTracker([new("e", "Entrée", IsEntrance: true), new("b", "Salle de bains", IsBathroom: true), new("c", "Chambre")],
            [CurrentRoomTracker.BleedKey("e", "b")]);
        return t;
    }

    private static CurrentRoomTracker.Detection Seen(string room, string at) => new("s-" + room, room, room, room, Berlin(at));

    [Fact]
    public void Bathroom_is_confirmed_when_its_radar_still_sees_someone()
    {
        // 18/12 22:12 : Entrée 22:11:58, Salle de bains 22:12:00 ignorée, puis 95 s dans le noir.
        var t = Flat();
        t.OnPresenceRising(Seen("e", "22:11:58"), false, false);
        var first = t.OnPresenceRising(Seen("b", "22:12:00"), false, previousRoomStillOccupied: true);
        Assert.True(first.Bleed);
        Assert.Equal("e", t.State.RoomId);
        Assert.True(t.ConfirmBleed(Seen("b", "22:12:00"), "e", Berlin("22:12:03"))!.RoomChanged);
        Assert.Equal("b", t.State.RoomId);
    }

    [Fact]
    public void Passing_through_the_entrance_does_not_light_the_bathroom()
    {
        var t = Flat();
        t.OnPresenceRising(Seen("e", "18:12:49"), false, false);
        t.OnPresenceRising(Seen("b", "18:12:53"), false, true);
        t.OnPresenceRising(Seen("c", "18:12:55"), false, true);
        Assert.Null(t.ConfirmBleed(Seen("b", "18:12:53"), "e", Berlin("18:12:56")));
    }

    [Fact]
    public void Entrance_radar_never_takes_the_room_from_someone_in_the_bathroom()
    {
        var t = Flat();
        t.OnPresenceRising(Seen("b", "07:00:00"), false, false);
        Assert.True(t.OnPresenceRising(Seen("e", "07:05:00"), false, true).Bleed);
        Assert.False(t.ConfirmBleed(Seen("e", "07:05:00"), "b", Berlin("07:05:03"))!.RoomChanged);
        Assert.Equal("b", t.State.RoomId);
    }
}

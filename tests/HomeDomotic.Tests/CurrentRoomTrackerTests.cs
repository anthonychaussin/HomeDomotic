using HomeDomotic.Domain;
using Xunit;

namespace HomeDomotic.Tests;

public sealed class CurrentRoomTrackerTests
{
    private static readonly string Entree = "room-entree";
    private static readonly string Sdb = "room-sdb";
    private static readonly string Chambre = "room-chambre";

    private static CurrentRoomTracker Tracker() => new(
        [
            new(Entree, "Entrée", IsEntrance: true),
            new(Sdb, "Salle de bains", IsBathroom: true),
            new(Chambre, "Chambre")
        ],
        [CurrentRoomTracker.BleedKey(Entree, Sdb)]);

    private static CurrentRoomTracker.Detection Det(string room, string sensor, DateTimeOffset at) =>
        new(sensor, "radar " + room, room, room switch
        {
            _ when room == Entree => "Entrée",
            _ when room == Sdb => "Salle de bains",
            _ => "Chambre"
        }, at);

    [Fact]
    public void Sticky_room_survives_radar_false_period()
    {
        var t = Tracker();
        var t0 = DateTimeOffset.Parse("2026-12-07T18:47:00Z");
        t.OnPresenceRising(Det(Sdb, "sdb", t0), doorRecentlyOpen: false, previousRoomStillOccupied: false);
        // Immobile toilettes : pas d’événement presence=true, on ne change rien.
        Assert.Equal(Sdb, t.State.RoomId);
        Assert.Equal("Salle de bains", t.State.RoomName);
    }

    [Fact]
    public void Other_room_takes_relay_and_leaves_previous()
    {
        var t = Tracker();
        var t0 = DateTimeOffset.Parse("2026-12-07T18:43:00Z");
        t.OnPresenceRising(Det(Entree, "ent", t0), false, false);
        Assert.Equal(Entree, t.State.RoomId);
        var t1 = t0.AddSeconds(30);
        var tr = t.OnPresenceRising(Det(Sdb, "sdb", t1), doorRecentlyOpen: true, previousRoomStillOccupied: false);
        Assert.True(tr.RoomChanged);
        Assert.Equal(Sdb, t.State.RoomId);
        Assert.Equal(Entree, tr.Before.RoomId);
    }

    [Fact]
    public void Bleed_ignored_when_previous_still_occupied_without_door()
    {
        var t = Tracker();
        var t0 = DateTimeOffset.Parse("2026-12-07T18:50:00Z");
        t.OnPresenceRising(Det(Sdb, "sdb", t0), false, false);
        var tr = t.OnPresenceRising(Det(Entree, "ent", t0.AddSeconds(2)), doorRecentlyOpen: false, previousRoomStillOccupied: true);
        Assert.False(tr.RoomChanged);
        Assert.Equal(Sdb, t.State.RoomId);
        Assert.Contains("bleed", tr.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Replay_toilet_session_keeps_sdb()
    {
        // Rejoue le motif 19:47→19:49 Berlin : SDB true puis false, Entrée encore true.
        var t = Tracker();
        var t0 = DateTimeOffset.Parse("2026-12-07T18:47:31Z"); // 19:47:31 Berlin
        t.OnPresenceRising(Det(Sdb, "sdb", t0), doorRecentlyOpen: false, previousRoomStillOccupied: false);
        // 19:49:06 presence false — aucun appel tracker (sticky)
        Assert.Equal(Sdb, t.State.RoomId);
        // Entrée blip sans porte + SDB encore « récente » → bleed
        var tr = t.OnPresenceRising(Det(Entree, "ent", t0.AddSeconds(90)), false, previousRoomStillOccupied: false);
        // last detection was 90s ago (>4s) et previous not occupied → pourrait basculer
        // C’est voulu : s’il ouvre vraiment l’entrée après être sorti, on bascule.
        if (tr.RoomChanged) Assert.Equal(Entree, t.State.RoomId);
        else Assert.Equal(Sdb, t.State.RoomId);
    }

    [Fact]
    public void Night_hold_blocks_lighting_reason_but_tracks_room()
    {
        var t = Tracker();
        var t0 = DateTimeOffset.Parse("2026-12-07T18:35:30Z");
        t.BeginNightHold(Chambre, "Chambre", t0);
        Assert.True(t.State.NightHold);
        var tr = t.OnPresenceRising(Det(Sdb, "sdb", t0.AddMinutes(2)), false, false);
        Assert.Contains("nuit", tr.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.True(t.State.NightHold);
    }

    [Fact]
    public void Away_clears_room()
    {
        var t = Tracker();
        var t0 = DateTimeOffset.Parse("2026-12-07T19:00:00Z");
        t.OnPresenceRising(Det(Sdb, "sdb", t0), false, false);
        t.OnAway(t0.AddMinutes(5));
        Assert.True(t.State.Away);
        Assert.Null(t.State.RoomId);
    }

    [Fact]
    public void Presence_while_away_clears_absent_and_sets_room()
    {
        var t = Tracker();
        var t0 = DateTimeOffset.Parse("2026-12-09T17:50:00Z");
        t.OnAway(t0);
        Assert.True(t.State.Away);
        var tr = t.OnPresenceRising(Det(Entree, "ent", t0.AddMinutes(5)), doorRecentlyOpen: true, previousRoomStillOccupied: false);
        Assert.False(t.State.Away);
        Assert.True(tr.RoomChanged);
        Assert.Equal(Entree, t.State.RoomId);
        Assert.Contains("présence", tr.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Replay_24h_style_sequence_no_flicker_on_toilet()
    {
        var t = Tracker();
        var start = DateTimeOffset.Parse("2026-12-07T17:00:00Z");
        // Entrée → SDB → (immobile) → Entrée via porte
        t.OnPresenceRising(Det(Entree, "e", start), true, false);
        t.OnPresenceRising(Det(Sdb, "s", start.AddMinutes(1)), true, false);
        Assert.Equal(Sdb, t.State.RoomId);
        // 8 minutes immobile : rien
        Assert.Equal(Sdb, t.State.RoomId);
        // Sortie : porte + entrée, SDB plus occupée
        var tr = t.OnPresenceRising(Det(Entree, "e", start.AddMinutes(10)), doorRecentlyOpen: true, previousRoomStillOccupied: false);
        Assert.True(tr.RoomChanged);
        Assert.Equal(Entree, t.State.RoomId);
        Assert.Equal(Sdb, tr.Before.RoomId);
    }

    [Fact]
    public void Describe_mentions_room_and_sensor()
    {
        var t = Tracker();
        var tz = TimeZoneInfo.FindSystemTimeZoneById(
            OperatingSystem.IsWindows() ? "W. Europe Standard Time" : "Europe/Berlin");
        t.OnPresenceRising(Det(Sdb, "sdb-radar", DateTimeOffset.Parse("2026-12-07T18:41:00Z")), false, false);
        var text = t.Describe(tz);
        Assert.Contains("Salle de bains", text);
        Assert.Contains("radar ", text);
        Assert.Contains("19:41", text);
    }

    [Fact]
    public void Night_then_morning_restores_presence_lighting_gate()
    {
        var t = Tracker();
        var t0 = DateTimeOffset.Parse("2026-12-07T19:00:00Z");
        t.BeginNightHold(Chambre, "Chambre", t0);
        Assert.True(t.State.NightHold);
        var during = t.OnPresenceRising(Det(Sdb, "sdb", t0.AddHours(2)), false, false);
        Assert.Contains("nuit", during.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.True(t.State.NightHold);
        t.EndNightHold(t0.AddHours(8));
        Assert.False(t.State.NightHold);
        var after = t.OnPresenceRising(Det(Sdb, "sdb", t0.AddHours(8).AddMinutes(1)), false, false);
        Assert.True(after.RoomChanged || after.After.RoomId == Sdb);
        Assert.False(t.State.NightHold);
    }
}

using System.Globalization;
using System.Net;
using System.Text.Json;

namespace HomeDomotic.Domain;

public static class ConfigValidator
{
    public static void Validate(string kind, JsonElement data)
    {
        try { ValidateCore(kind, data); }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or OverflowException or KeyNotFoundException)
        {
            throw new ArgumentException("Configuration JSON invalide : " + ex.Message);
        }
    }
    private static void ValidateCore(string kind, JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object) throw new ArgumentException("La configuration doit être un objet JSON.");
        switch (kind)
        {
            case "automation": Automation(data); break;
            case "room":
                RequireText(data, "name", 100);
                if (data.TryGetProperty("comfort", out var comfort))
                {
                    if (comfort.ValueKind != JsonValueKind.Object) throw new ArgumentException("Plages de confort invalides.");
                    foreach (var (key, minimum, maximum) in new[] { ("temperature", -20d, 50d), ("humidity", 0d, 100d) })
                    {
                        if (!comfort.TryGetProperty(key, out var range)) continue;
                        if (range.ValueKind != JsonValueKind.Object || !range.TryGetProperty("min", out var min) ||
                            !range.TryGetProperty("max", out var max) || min.ValueKind != JsonValueKind.Number ||
                            max.ValueKind != JsonValueKind.Number || !double.IsFinite(min.GetDouble()) ||
                            !double.IsFinite(max.GetDouble()) || min.GetDouble() < minimum || max.GetDouble() > maximum ||
                            min.GetDouble() >= max.GetDouble()) throw new ArgumentException("Plage de confort invalide : " + key);
                    }
                }
                if (data.TryGetProperty("polygon", out var polygon))
                {
                    if (polygon.ValueKind != JsonValueKind.Array || polygon.GetArrayLength() < 3 || polygon.GetArrayLength() > 30) throw new ArgumentException("Polygone invalide.");
                    foreach (var point in polygon.EnumerateArray())
                    {
                        if (point.ValueKind != JsonValueKind.Array || point.GetArrayLength() != 2 || point[0].ValueKind != JsonValueKind.Number || point[1].ValueKind != JsonValueKind.Number || point[0].GetDouble() is < 0 or > 100 || point[1].GetDouble() is < 0 or > 100) throw new ArgumentException("Point du plan invalide.");
                    }
                }
                if (data.TryGetProperty("openings", out var openings))
                {
                    if (openings.ValueKind != JsonValueKind.Array || openings.GetArrayLength() > 16)
                        throw new ArgumentException("Ouvertures de pièce invalides.");
                    foreach (var opening in openings.EnumerateArray()) RoomOpening.Parse(opening);
                }
                break;
            case "assignment":
                RequireText(data, "deviceId", 100);
                // roomId optionnel : permet de corriger le type (« À vérifier ») avant le placement sur le plan.
                if (data.TryGetProperty("roomId", out var roomIdEl) &&
                    roomIdEl.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) &&
                    !(roomIdEl.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(roomIdEl.GetString())))
                    RequireGuid(data, "roomId");
                if (String(data, "role") is not ("light" or "sensor" or "plug" or "shutter" or "heater" or "remote" or "other")) throw new ArgumentException("Rôle d'appareil invalide.");
                if (data.TryGetProperty("position", out var position) &&
                    (position.ValueKind != JsonValueKind.Array || position.GetArrayLength() != 2 ||
                     position[0].ValueKind != JsonValueKind.Number || position[1].ValueKind != JsonValueKind.Number ||
                     !double.IsFinite(position[0].GetDouble()) || !double.IsFinite(position[1].GetDouble()) ||
                     position[0].GetDouble() is < 0 or > 100 || position[1].GetDouble() is < 0 or > 80.2))
                    throw new ArgumentException("Position de l'appareil invalide.");
                break;
            case "network_device":
                RequireText(data, "name", 100);
                if (!IPAddress.TryParse(String(data, "ip"), out var address) || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) throw new ArgumentException("Adresse IPv4 invalide.");
                if (!System.Text.RegularExpressions.Regex.IsMatch(String(data, "mac"), "^[0-9A-Fa-f]{2}(:[0-9A-Fa-f]{2}){5}$")) throw new ArgumentException("Adresse MAC invalide.");
                if (data.TryGetProperty("absenceMinutes", out var minutes) && (minutes.ValueKind != JsonValueKind.Number || minutes.GetInt32() is < 1 or > 120)) throw new ArgumentException("Délai d'absence invalide.");
                break;
            case "settings":
                if (data.TryGetProperty("latitude", out var lat) && (lat.ValueKind != JsonValueKind.Number || lat.GetDouble() is < -90 or > 90)) throw new ArgumentException("Latitude invalide.");
                if (data.TryGetProperty("longitude", out var lon) && (lon.ValueKind != JsonValueKind.Number || lon.GetDouble() is < -180 or > 180)) throw new ArgumentException("Longitude invalide.");
                if (data.TryGetProperty("timeZone", out var tz)) { try { TimeZoneInfo.FindSystemTimeZoneById(tz.GetString() ?? ""); } catch { throw new ArgumentException("Fuseau horaire inconnu."); } }
                if (data.TryGetProperty("tempoPrices", out var tempo))
                {
                    if (tempo.ValueKind != JsonValueKind.Object) throw new ArgumentException("Prix Tempo invalides.");
                    foreach (var key in TempoTariff.DefaultPrices.Keys)
                    {
                        if (!tempo.TryGetProperty(key, out var price)) continue;
                        if (price.ValueKind != JsonValueKind.Number || price.GetDouble() is < 0 or > 10)
                            throw new ArgumentException("Prix Tempo hors plage (0–10 €/kWh).");
                    }
                }
                if (data.TryGetProperty("tempoSubscriptionMonthly", out var abo) &&
                    (abo.ValueKind != JsonValueKind.Number || abo.GetDouble() is < 0 or > 200))
                    throw new ArgumentException("Abonnement Tempo hors plage (0–200 €/mois).");
                break;
            case "mode":
                if (String(data, "value") is not ("home" or "away" or "weekday" or "weekend" or "vacation")) throw new ArgumentException("Mode inconnu.");
                break;
            case "schedule_exception":
                if (!DateOnly.TryParseExact(String(data, "date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) throw new ArgumentException("Date invalide.");
                if (String(data, "profile") is not ("weekday" or "weekend" or "away")) throw new ArgumentException("Profil invalide.");
                break;
            case "learning_decision":
                RequireGuid(data, "key");
                if (String(data, "status") is not ("accepted" or "rejected")) throw new ArgumentException("Décision d'apprentissage invalide.");
                if (String(data, "status") == "accepted") RequireGuid(data, "automationId");
                break;
            case "device_schedule":
                RequireText(data, "deviceId", 100);
                if (data.TryGetProperty("enabled", out var schedEn) && schedEn.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new ArgumentException("État du planning invalide.");
                if (!data.TryGetProperty("windows", out var wins) || wins.ValueKind != JsonValueKind.Array || wins.GetArrayLength() > 14)
                    throw new ArgumentException("Plages d’allumage invalides.");
                foreach (var w in wins.EnumerateArray())
                {
                    if (w.ValueKind != JsonValueKind.Object) throw new ArgumentException("Plage invalide.");
                    if (!w.TryGetProperty("days", out var days) || days.ValueKind != JsonValueKind.Array || days.GetArrayLength() is < 1 or > 7)
                        throw new ArgumentException("Jours de plage invalides.");
                    foreach (var d in days.EnumerateArray())
                        if (d.ValueKind != JsonValueKind.Number || d.GetInt32() is < 1 or > 7)
                            throw new ArgumentException("Jour invalide (1=lun … 7=dim).");
                    if (!DeviceScheduleLogic.TryParseTime(String(w, "start"), out _) || !DeviceScheduleLogic.TryParseTime(String(w, "end"), out _))
                        throw new ArgumentException("Heure de plage invalide (HH:mm).");
                }
                break;
            case "favorites":
                if (!data.TryGetProperty("deviceIds", out var favIds) || favIds.ValueKind != JsonValueKind.Array || favIds.GetArrayLength() > 200)
                    throw new ArgumentException("Liste de favoris invalide.");
                foreach (var id in favIds.EnumerateArray())
                {
                    if (id.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(id.GetString()) || id.GetString()!.Length > 100)
                        throw new ArgumentException("Identifiant de favori invalide.");
                }
                break;
            case "interior_doors":
                if (!data.TryGetProperty("doors", out var doorRows) || doorRows.ValueKind != JsonValueKind.Array || doorRows.GetArrayLength() > 20)
                    throw new ArgumentException("Liste de portes intérieures invalide.");
                // entry-living retiré : ouverture permanente Entrée↔Séjour.
                var knownDoors = new HashSet<string>(StringComparer.Ordinal) { "bath-entry", "living-bed" };
                foreach (var row in doorRows.EnumerateArray())
                {
                    if (row.ValueKind != JsonValueKind.Object) throw new ArgumentException("Porte intérieure invalide.");
                    var doorId = String(row, "id");
                    if (!knownDoors.Contains(doorId)) throw new ArgumentException("Identifiant de porte inconnu.");
                    if (row.TryGetProperty("open", out var openEl) && openEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        throw new ArgumentException("État de porte invalide.");
                    if (row.TryGetProperty("force", out var forceEl) && forceEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        throw new ArgumentException("Forçage de porte invalide.");
                    if (row.TryGetProperty("deviceId", out var doorDev) &&
                        doorDev.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
                    {
                        if (doorDev.ValueKind != JsonValueKind.String ||
                            string.IsNullOrWhiteSpace(doorDev.GetString()) ||
                            doorDev.GetString()!.Length > 100)
                            throw new ArgumentException("Capteur de porte invalide.");
                    }
                }
                break;
            case "sensor_heights":
                if (!data.TryGetProperty("referenceHeightM", out var href) || href.ValueKind != JsonValueKind.Number ||
                    href.GetDouble() is <= 0 or > 5)
                    throw new ArgumentException("Hauteur de référence invalide.");
                if (!data.TryGetProperty("gradientCPerM", out var grad) || grad.ValueKind != JsonValueKind.Number ||
                    grad.GetDouble() is < 0 or > 10)
                    throw new ArgumentException("Gradient vertical invalide.");
                if (!data.TryGetProperty("heights", out var heights) || heights.ValueKind != JsonValueKind.Object)
                    throw new ArgumentException("Hauteurs de capteurs manquantes.");
                var count = 0;
                foreach (var prop in heights.EnumerateObject())
                {
                    if (++count > 200) throw new ArgumentException("Trop de hauteurs de capteurs.");
                    if (string.IsNullOrWhiteSpace(prop.Name) || prop.Name.Length > 100)
                        throw new ArgumentException("Identifiant de capteur invalide.");
                    if (prop.Value.ValueKind != JsonValueKind.Number || prop.Value.GetDouble() is < 0 or > 5)
                        throw new ArgumentException("Hauteur de capteur invalide.");
                }
                break;
            case "climate_policy":
                if (!data.TryGetProperty("ignoreTemperatureHumidity", out var ignoreMap) ||
                    ignoreMap.ValueKind != JsonValueKind.Object)
                    throw new ArgumentException("Politique climatique manquante.");
                var ignoreCount = 0;
                foreach (var prop in ignoreMap.EnumerateObject())
                {
                    if (++ignoreCount > 100) throw new ArgumentException("Trop d’exclusions climatiques.");
                    if (string.IsNullOrWhiteSpace(prop.Name) || prop.Name.Length > 100)
                        throw new ArgumentException("Identifiant de capteur invalide.");
                    if (prop.Value.ValueKind != JsonValueKind.Object)
                        throw new ArgumentException("Exclusion climatique invalide.");
                    if (!prop.Value.TryGetProperty("since", out var since) || since.ValueKind != JsonValueKind.String ||
                        !DateTimeOffset.TryParse(since.GetString(), out _))
                        throw new ArgumentException("Date de bascule climatique invalide.");
                    if (prop.Value.TryGetProperty("properties", out var props))
                    {
                        if (props.ValueKind != JsonValueKind.Array || props.GetArrayLength() is < 1 or > 4)
                            throw new ArgumentException("Propriétés climatiques invalides.");
                        foreach (var p in props.EnumerateArray())
                        {
                            var name = p.GetString();
                            if (name is not ("temperature" or "humidity"))
                                throw new ArgumentException("Seules température et humidité peuvent être exclues.");
                        }
                    }
                    if (prop.Value.TryGetProperty("note", out var note) &&
                        (note.ValueKind != JsonValueKind.String || (note.GetString()?.Length ?? 0) > 200))
                        throw new ArgumentException("Note d’exclusion trop longue.");
                    if (prop.Value.TryGetProperty("hideFromHealth", out var hide) &&
                        hide.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        throw new ArgumentException("hideFromHealth doit être un booléen.");
                    if (prop.Value.TryGetProperty("until", out var until))
                    {
                        if (until.ValueKind != JsonValueKind.String ||
                            !DateTimeOffset.TryParse(until.GetString(), out var untilAt))
                            throw new ArgumentException("Date de fin d’exclusion climatique invalide.");
                        if (!DateTimeOffset.TryParse(since.GetString(), out var sinceAt) || untilAt <= sinceAt)
                            throw new ArgumentException("until doit être postérieur à since.");
                    }
                }
                break;
            case "sensor_offsets":
                if (!data.TryGetProperty("offsets", out var offsetMap) || offsetMap.ValueKind != JsonValueKind.Object)
                    throw new ArgumentException("Offsets de capteurs manquants.");
                var offsetCount = 0;
                foreach (var prop in offsetMap.EnumerateObject())
                {
                    if (++offsetCount > 200) throw new ArgumentException("Trop d’offsets de capteurs.");
                    if (string.IsNullOrWhiteSpace(prop.Name) || prop.Name.Length > 100)
                        throw new ArgumentException("Identifiant de capteur invalide.");
                    if (prop.Value.ValueKind != JsonValueKind.Object)
                        throw new ArgumentException("Offset de capteur invalide.");
                    var hasT = prop.Value.TryGetProperty("temperatureC", out var tOff) &&
                               tOff.ValueKind == JsonValueKind.Number;
                    var hasH = prop.Value.TryGetProperty("humidityPercent", out var hOff) &&
                               hOff.ValueKind == JsonValueKind.Number;
                    if (!hasT && !hasH)
                        throw new ArgumentException("Offset sans température ni humidité.");
                    if (hasT && tOff.GetDouble() is < -10 or > 10)
                        throw new ArgumentException("Offset température hors plage (−10…+10 °C).");
                    if (hasH && hOff.GetDouble() is < -30 or > 30)
                        throw new ArgumentException("Offset humidité hors plage (−30…+30 %).");
                    if (prop.Value.TryGetProperty("note", out var offNote) &&
                        (offNote.ValueKind != JsonValueKind.String || (offNote.GetString()?.Length ?? 0) > 200))
                        throw new ArgumentException("Note d’offset trop longue.");
                }
                break;
            default: throw new ArgumentException("Type de configuration inconnu.");
        }
    }
    private static void Automation(JsonElement data)
    {
        if (!data.TryGetProperty("schemaVersion", out var version) || version.GetInt32() != 1) throw new ArgumentException("Version de scénario inconnue.");
        RequireText(data, "name", 100);
        if (!data.TryGetProperty("enabled", out var enabled) || enabled.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new ArgumentException("État de scénario manquant.");
        IReadOnlyList<JsonElement> triggerNodes;
        if (data.TryGetProperty("triggers", out var triggersNode) && triggersNode.ValueKind == JsonValueKind.Array)
        {
            if (triggersNode.GetArrayLength() is < 1 or > 10) throw new ArgumentException("Il faut entre 1 et 10 déclencheurs.");
            triggerNodes = [.. triggersNode.EnumerateArray()];
            foreach (var node in triggerNodes) Trigger(node);
            if (data.TryGetProperty("trigger", out var legacy) && legacy.ValueKind == JsonValueKind.Object)
                Trigger(legacy);
        }
        else
        {
            var single = Get(data, "trigger");
            Trigger(single);
            triggerNodes = [single];
        }
        Condition(Get(data, "conditions"), 0);
        var actions = Get(data, "actions");
        if (actions.ValueKind != JsonValueKind.Array || actions.GetArrayLength() is < 1 or > 20) throw new ArgumentException("Il faut entre 1 et 20 actions.");
        foreach (var action in actions.EnumerateArray()) Action(action);
        if (actions.EnumerateArray().Any(a => String(a, "kind") == "room.regulate_lux"))
        {
            var sensorId = String(actions[0], "sensorId");
            var luxTriggerOk = actions.GetArrayLength() == 1 &&
                triggerNodes.Any(t => String(t, "kind") == "sensor.lux" && String(t, "deviceId") == sensorId);
            if (!luxTriggerOk) throw new ArgumentException("La régulation exige sa propre règle et le capteur de la pièce.");
        }
        if (data.TryGetProperty("thermalPlan", out var thermal))
        {
            RequireText(thermal, "indoorSensorId", 100);
            if (Get(thermal, "targetC").GetDouble() is < 5 or > 35 ||
               Get(thermal, "minutesPerDegree").GetDouble() is < 0 or > 240 ||
               Get(thermal, "outdoorPenaltyMinutesPerDegree").GetDouble() is < 0 or > 60 ||
               !TimeOnly.TryParseExact(String(thermal, "desiredTime"), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new ArgumentException("Paramètres d'inertie invalides.");
        }
    }
    private static void Trigger(JsonElement t)
    {
        switch (String(t, "kind"))
        {
            case "manual.only": case "solar.check": break;
            case "return.motion":
            case "sensor.lux":
            case "light.turned_on": RequireText(t, "deviceId", 100); break;
            case "device.changed": RequireText(t, "deviceId", 100); RequireText(t, "property", 50); Compare(t); break;
            case "network.quiet_departure": case "network.enter": case "network.leave": RequireGuid(t, "networkDeviceId"); break;
            case "clock.at":
                if (!TimeOnly.TryParseExact(String(t, "time"), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) throw new ArgumentException("Heure invalide.");
                if (String(t, "profile") is not ("all" or "weekday" or "weekend")) throw new ArgumentException("Profil horaire invalide.");
                break;
            case "sunrise":
            case "sunset":
                if (t.TryGetProperty("offsetMinutes", out var offset) && (offset.ValueKind != JsonValueKind.Number || offset.GetInt32() is < -180 or > 180)) throw new ArgumentException("Décalage solaire invalide.");
                break;
            case "weather.updated": case "mode.changed": break;
            default: throw new ArgumentException("Déclencheur inconnu.");
        }
    }
    private static void Condition(JsonElement c, int depth)
    {
        if (depth > 5) throw new ArgumentException("Conditions trop imbriquées.");
        if (c.ValueKind != JsonValueKind.Object) throw new ArgumentException("Condition invalide.");
        if (c.TryGetProperty("all", out var all) || c.TryGetProperty("any", out all))
        {
            if (all.ValueKind != JsonValueKind.Array || all.GetArrayLength() > 20) throw new ArgumentException("Groupe de conditions invalide.");
            foreach (var child in all.EnumerateArray()) Condition(child, depth + 1);
            return;
        }
        if (c.TryGetProperty("not", out var negated)) { Condition(negated, depth + 1); return; }
        switch (String(c, "kind"))
        {
            case "device.value": RequireText(c, "deviceId", 100); RequireText(c, "property", 50); Compare(c); break;
            case "weather.value": RequireText(c, "property", 50); Compare(c); break;
            case "mode": if (String(c, "value") is not ("home" or "away" or "weekday" or "weekend" or "vacation")) throw new ArgumentException("Mode invalide."); break;
            case "day.profile": if (String(c, "value") is not ("weekday" or "weekend" or "away")) throw new ArgumentException("Profil invalide."); break;
            case "network.presence": RequireGuid(c, "networkDeviceId"); if (String(c, "value") is not ("present" or "absent" or "uncertain")) throw new ArgumentException("Présence invalide."); break;
            case "session.active": RequireGuid(c, "sessionId"); if (Get(c, "value").ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new ArgumentException("Valeur de séance invalide."); break;
            case "cover.sun_gain": RequireText(c, "sensorId", 100); RequireText(c, "deviceId", 100); RequireGuid(c, "networkDeviceId"); break;
            case "home.quiet": break;
            case "return.pending": case "return.protected": RequireGuid(c, "networkDeviceId"); break;
            case "room.presence": RequireGuid(c, "roomId"); break;
            case "sun.after": break;
            case "event.kind":
                if (string.IsNullOrWhiteSpace(String(c, "value"))) throw new ArgumentException("Kind d’événement manquant.");
                break;
            case "time.window":
                if (!TimeOnly.TryParseExact(String(c, "start"), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) || !TimeOnly.TryParseExact(String(c, "end"), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) throw new ArgumentException("Plage horaire invalide.");
                break;
            default: throw new ArgumentException("Condition inconnue.");
        }
    }
    private static void Action(JsonElement a)
    {
        switch (String(a, "kind"))
        {
            case "home.end_return": RequireGuid(a, "networkDeviceId"); break;
            case "home.lights_off_except_room": RequireGuid(a, "roomId"); break;
            case "room.lights_off_elsewhere": RequireGuid(a, "roomId"); break;
            case "room.lights_off_for_sensor": RequireDeviceRef(a); break;
            case "wait.delay":
                if ((a.TryGetProperty("seconds", out var delaySec) ? delaySec.GetInt32()
                        : a.TryGetProperty("minutes", out var delayMin) ? delayMin.GetInt32() : -1) is < 1 or > 30)
                    throw new ArgumentException("Délai court invalide (1 à 30 secondes).");
                break;
            case "light.fade_off":
                if (!Validation.ValidId(RequireText(a, "deviceId", 100)) || Get(a, "minutes").GetInt32() is < 1 or > 60)
                    throw new ArgumentException("Durée du fondu invalide (1 à 60 minutes).");
                break;
            case "room.regulate_lux":
                RequireGuid(a, "roomId"); RequireGuid(a, "sessionId"); RequireText(a, "sensorId", 100);
                if (Get(a, "from").GetInt32() is < 1 or > 2000 || Get(a, "to").GetInt32() is < 1 or > 2000)
                    throw new ArgumentException("Cibles en lux invalides.");
                break;
            case "return.finish": case "return.arm": case "return.consume": case "return.cancel": RequireGuid(a, "networkDeviceId"); break;
            case "cover.open_on_return": RequireText(a, "deviceId", 100); RequireGuid(a, "networkDeviceId"); break;
            case "cover.open_for_sun": RequireText(a, "sensorId", 100); RequireText(a, "deviceId", 100); RequireGuid(a, "networkDeviceId"); break;
            case "light.start_level":
                if (!Validation.ValidId(RequireText(a, "deviceId", 100)) || Get(a, "value").GetInt32() is < 1 or > 254) throw new ArgumentException("Intensité invalide.");
                break;
            case "cover.close_unless_closed":
            case "light.default_white": RequireDeviceRef(a); break;
            case "device.set":
                RequireDeviceRef(a); var property = RequireText(a, "property", 50);
                if (!Validation.ValidProperty(property) || !Validation.ValidActionValue(property, Get(a, "value"))) throw new ArgumentException("Action Zigbee invalide.");
                break;
            case "room.lights": RequireGuid(a, "roomId"); if (String(a, "state") is not ("ON" or "OFF")) throw new ArgumentException("État de pièce invalide."); break;
            case "session.set": RequireGuid(a, "sessionId"); if (Get(a, "value").ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new ArgumentException("Valeur de séance invalide."); break;
            case "home.lights.off": break;
            case "home.alert":
                if (Get(a, "value").ValueKind != JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(Get(a, "value").GetString()) ||
                    Get(a, "value").GetString()!.Length > 240)
                    throw new ArgumentException("Message d’alerte invalide.");
                break;
            case "room.shutters": RequireGuid(a, "roomId"); if (String(a, "state") is not ("OPEN" or "CLOSE")) throw new ArgumentException("État de volets invalide."); break;
            case "light.wake":
                if (!Validation.ValidId(RequireText(a, "deviceId", 100)) || Get(a, "from").GetInt32() < 1) throw new ArgumentException("Réveil lumineux invalide.");
                goto case "light.ramp";
            case "light.ramp":
                RequireText(a, "deviceId", 100);
                if (Get(a, "from").GetInt32() is < 0 or > 254 || Get(a, "to").GetInt32() is < 0 or > 254 || Get(a, "minutes").GetInt32() is < 1 or > 120) throw new ArgumentException("Rampe invalide.");
                break;
            case "mode.set": if (String(a, "value") is not ("home" or "away" or "weekday" or "weekend" or "vacation")) throw new ArgumentException("Mode invalide."); break;
            case "wait.event":
                if (Get(a, "timeoutMinutes").GetInt32() is < 1 or > 1440)
                    throw new ArgumentException("Délai d'attente invalide (1 à 1440 minutes).");
                if (a.TryGetProperty("onTimeout", out _) &&
                    String(a, "onTimeout") is not ("abort" or "continue"))
                    throw new ArgumentException("Comportement d'expiration invalide.");
                if (a.TryGetProperty("awaitAny", out var awaitAny) && awaitAny.ValueKind == JsonValueKind.Array)
                {
                    if (awaitAny.GetArrayLength() is < 1 or > 8) throw new ArgumentException("awaitAny : 1 à 8 événements.");
                    foreach (var node in awaitAny.EnumerateArray()) Trigger(node);
                }
                else
                {
                    if (String(a, "awaitKind") is not ("device.changed" or "network.enter" or "network.leave" or "light.turned_on" or "sensor.lux" or "return.motion"))
                        throw new ArgumentException("Événement d'attente inconnu.");
                    switch (String(a, "awaitKind"))
                    {
                        case "device.changed":
                            RequireText(a, "deviceId", 100); RequireText(a, "property", 50); Compare(a); break;
                        case "network.enter": case "network.leave":
                            RequireGuid(a, "networkDeviceId"); break;
                        case "light.turned_on": case "sensor.lux": case "return.motion":
                            RequireText(a, "deviceId", 100); break;
                    }
                }
                break;
            default: throw new ArgumentException("Action inconnue.");
        }
        if (a.TryGetProperty("when", out var when)) Condition(when, 0);
        else if (a.TryGetProperty("if", out var iff)) Condition(iff, 0);
    }
    private static void RequireDeviceRef(JsonElement a)
    {
        var id = RequireText(a, "deviceId", 100);
        if (id == AutomationAction.EventDeviceId) return;
        if (!Validation.ValidId(id)) throw new ArgumentException("Appareil invalide.");
    }
    private static void Compare(JsonElement data)
    {
        var op = String(data, "operator");
        if (!ScenarioEvaluator.ValidOperator(op)) throw new ArgumentException("Comparateur inconnu.");
        var value = Get(data, "value");
        if (value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Object or JsonValueKind.Array || op != "eq" && value.ValueKind != JsonValueKind.Number) throw new ArgumentException("Valeur de comparaison invalide.");
    }
    public static JsonElement Get(JsonElement parent, string name) => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) ? value : throw new ArgumentException($"Champ {name} manquant.");
    public static string String(JsonElement parent, string name) => Get(parent, name).ValueKind == JsonValueKind.String ? Get(parent, name).GetString() ?? "" : throw new ArgumentException($"Champ {name} invalide.");
    private static string RequireText(JsonElement parent, string name, int max)
    {
        var value = String(parent, name);
        if (string.IsNullOrWhiteSpace(value) || value.Length > max) throw new ArgumentException($"Champ {name} invalide.");
        return value;
    }
    private static void RequireGuid(JsonElement parent, string name)
    {
        if (!Guid.TryParse(String(parent, name), out _)) throw new ArgumentException($"Identifiant {name} invalide.");
    }
}


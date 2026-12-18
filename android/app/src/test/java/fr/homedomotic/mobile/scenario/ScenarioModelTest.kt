package fr.homedomotic.mobile.scenario

import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

class ScenarioModelTest {
    private val catalog: ScenarioCatalog = run {
        val file = listOf("src/main/assets/scenario-steps.json", "app/src/main/assets/scenario-steps.json").map(::File).first { it.exists() }
        ScenarioCatalog.parse(JSONObject(file.readText()))
    }
    private val uuid = "11111111-2222-3333-4444-555555555555"
    private val names = Names(device = { "Radar Salon" }, room = { "Salon" }, network = { "Téléphone" })

    /** Remplit les références vides comme le ferait l’utilisateur. */
    private fun filled(section: Section, kind: String): JSONObject {
        val step = catalog.newStep(section, kind, deviceId = "0xabc", roomId = uuid, networkDeviceId = uuid)
        catalog.def(section, kind)!!.fields.forEach { f ->
            if (f.type == "session") step.put(f.key, uuid)
            if (f.type == "text" && step.optString(f.key).isBlank()) step.put(f.key, "Test")
            if (f.type == "device" && step.optString(f.key).isBlank()) step.put(f.key, "0xabc")
            if (f.type == "compare") step.put("property", "occupancy")
        }
        ScenarioModel.awaitTriggers(step).takeIf { it.isNotEmpty() }?.let { list ->
            val t = list[0]; if (t.optString("property").isBlank()) t.put("property", "occupancy")
        }
        return step
    }

    @Test fun everyKindHasASentenceAndValidDefaults() {
        for (section in Section.entries) for (kind in catalog.defs(section).keys) {
            val step = filled(section, kind)
            val text = ScenarioSentence.step(catalog, section, step, names)
            assertFalse("$kind: $text", text.contains("{") || text.startsWith("Étape avancée"))
            assertEquals("$kind: ${ScenarioModel.validateStep(catalog, section, step)}", emptyList<String>(), ScenarioModel.validateStep(catalog, section, step))
        }
    }

    @Test fun normalizeKeepsUnknownKeysAndConvertsLegacyConditions() {
        val legacy = JSONObject("""{"name":" Volets ","enabled":true,"custom":42,
            "trigger":{"kind":"sunset","offsetMinutes":-10},
            "conditions":[{"kind":"mode","value":"home"}],
            "actions":[{"kind":"room.shutters","roomId":"$uuid","state":"CLOSE","extra":"x"}]}""")
        val n = ScenarioModel.normalize(legacy)
        assertEquals(1, n.getInt("schemaVersion"))
        assertEquals("Volets", n.getString("name"))
        assertEquals(42, n.getInt("custom"))
        assertEquals("x", n.getJSONArray("actions").getJSONObject(0).getString("extra"))
        assertEquals("mode", n.getJSONObject("conditions").getJSONArray("all").getJSONObject(0).getString("kind"))
        assertEquals("sunset", n.getJSONArray("triggers").getJSONObject(0).getString("kind"))
        assertEquals(n.toString(), ScenarioModel.normalize(n).toString())
    }

    @Test fun awaitSwitchesBetweenSimpleAndAnyForms() {
        val wait = JSONObject().put("kind", "wait.event").put("timeoutMinutes", 30)
        val a = JSONObject().put("kind", "network.enter").put("networkDeviceId", uuid)
        val b = JSONObject().put("kind", "light.turned_on").put("deviceId", "0xabc")
        val one = ScenarioModel.withAwaitTriggers(wait, listOf(a))
        assertEquals("network.enter", one.getString("awaitKind"))
        val two = ScenarioModel.withAwaitTriggers(one, listOf(a, b))
        assertFalse(two.has("awaitKind")); assertFalse(two.has("networkDeviceId"))
        assertEquals(2, two.getJSONArray("awaitAny").length())
        assertEquals(30, two.getInt("timeoutMinutes"))
        assertEquals(2, ScenarioModel.awaitTriggers(two).size)
    }

    @Test fun summaryReadsNaturally() {
        val s = JSONObject().put("name", "Nuit").put("enabled", true)
            .put("triggers", JSONArray().put(JSONObject("""{"kind":"device.changed","deviceId":"0xabc","property":"occupancy","operator":"eq","value":true}""")))
            .put("conditions", JSONObject().put("all", JSONArray().put(JSONObject().put("not", JSONObject("""{"kind":"mode","value":"away"}""")))))
            .put("actions", JSONArray().put(JSONObject("""{"kind":"room.lights","roomId":"$uuid","state":"ON"}""")))
        val text = ScenarioSentence.summary(catalog, s, names)
        assertTrue(text, text.startsWith("Quand Radar Salon : présence détectée, si pas : mode "))
        assertTrue(text, text.contains(", alors allumer les lumières de Salon."))
    }

    @Test fun waitDelayAcceptsMinutesAlias() {
        val legacy = JSONObject().put("kind", "wait.delay").put("minutes", 5)
        assertEquals(emptyList<String>(), ScenarioModel.validateStep(catalog, Section.ACTIONS, legacy))
        val field = catalog.def(Section.ACTIONS, "wait.delay")!!.fields[0]
        val written = legacy.withField(field, 7)
        assertFalse(written.has("minutes")); assertEquals(7, written.getInt("seconds"))
    }

    @Test fun conditionAtFollowsHistoryPaths() {
        val root = JSONObject("""{"all":[{"kind":"sun.after"},{"not":{"kind":"mode","value":"away"}}]}""")
        assertEquals("mode", ScenarioModel.conditionAt(root, listOf("all", 1, "not"))!!.getString("kind"))
    }

    @Test fun simulationCrossesNumericThresholds() {
        val (before, after) = ScenarioSimulation.crossing("lt", 50)
        assertTrue((before as Double) >= 50 && (after as Double) < 50)
        val ev = ScenarioSimulation.event(JSONObject().put("kind", "return.motion").put("deviceId", "0xabc"))
        assertEquals("device.changed", ev.getString("kind"))
    }
}

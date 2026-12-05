package fr.homedomotic.mobile

import android.content.Context
import org.json.JSONObject

/**
 * Table kind → label/icon partagée avec le web (`shared/labels.json` → assets).
 * Les détails d’étapes restent dans [ScenarioLabels].
 */
internal object SharedLabels {
    private var triggers: Map<String, Entry> = emptyMap()
    private var actions: Map<String, Entry> = emptyMap()
    private var loaded = false

    data class Entry(val label: String, val icon: String)

    fun ensureLoaded(context: Context) {
        if (loaded) return
        loaded = true
        try {
            context.assets.open("labels.json").bufferedReader().use { reader ->
                val root = JSONObject(reader.readText())
                triggers = parseTable(root.optJSONObject("triggers"))
                actions = parseTable(root.optJSONObject("actions"))
            }
        } catch (_: Exception) {
            triggers = emptyMap()
            actions = emptyMap()
        }
    }

    fun triggerLabel(kind: String?, fallback: String = "Scénario"): String =
        triggers[kind.orEmpty()]?.label ?: fallback

    fun actionLabel(kind: String?, fallback: String = "Action"): String =
        actions[kind.orEmpty()]?.label ?: fallback

    fun actionIcon(kind: String?, fallback: String = "device"): String =
        actions[kind.orEmpty()]?.icon ?: fallback

    private fun parseTable(obj: JSONObject?): Map<String, Entry> {
        if (obj == null) return emptyMap()
        val out = mutableMapOf<String, Entry>()
        val keys = obj.keys()
        while (keys.hasNext()) {
            val key = keys.next()
            val entry = obj.optJSONObject(key) ?: continue
            val label = entry.optString("label")
            if (label.isBlank()) continue
            out[key] = Entry(label, entry.optString("icon").ifBlank { "device" })
        }
        return out
    }
}

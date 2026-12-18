package fr.homedomotic.mobile

import fr.homedomotic.mobile.scenario.ScenarioCatalog
import fr.homedomotic.mobile.scenario.ScenarioModel
import fr.homedomotic.mobile.scenario.Section
import org.json.JSONObject

/**
 * Vérification immédiate avant enregistrement, pilotée par le catalogue partagé (`scenario-steps.json`,
 * mêmes bornes que `ConfigValidator`). Le Pi garde la validation faisant autorité.
 */
internal object ScenarioDraftValidator {
    fun validate(data: JSONObject) {
        require(data.optInt("schemaVersion") == 1) { "Version de scénario inconnue." }
        require(data.has("enabled")) { "État automatique manquant." }
        val catalog = ScenarioCatalog.get() ?: return
        val problems = ScenarioModel.validate(catalog, data) + unknownKinds(catalog, data)
        require(problems.isEmpty()) { problems.take(3).joinToString("\n") }
    }

    /** Étapes que le Pi refusera (type absent du catalogue). */
    fun unknownKinds(catalog: ScenarioCatalog, data: JSONObject): List<ScenarioModel.Problem> {
        val out = mutableListOf<ScenarioModel.Problem>()
        ScenarioModel.triggers(data).filter { catalog.def(Section.TRIGGERS, it.optString("kind")) == null }
            .forEach { out += ScenarioModel.Problem("Quand", "type « ${it.optString("kind")} » inconnu du Pi") }
        ScenarioModel.actions(data).forEachIndexed { i, a ->
            if (catalog.def(Section.ACTIONS, a.optString("kind")) == null)
                out += ScenarioModel.Problem("Action ${i + 1}", "type « ${a.optString("kind")} » inconnu du Pi")
        }
        fun walk(c: JSONObject) {
            when (ScenarioModel.groupKind(c)) {
                "all", "any" -> ScenarioModel.children(c).forEach(::walk)
                "not" -> walk(c.getJSONObject("not"))
                else -> if (catalog.def(Section.CONDITIONS, c.optString("kind")) == null)
                    out += ScenarioModel.Problem("Si", "condition « ${c.optString("kind")} » inconnue du Pi")
            }
        }
        walk(ScenarioModel.conditions(data))
        ScenarioModel.actions(data).forEach { a -> a.optJSONObject(ScenarioModel.whenKey(a))?.let(::walk) }
        return out
    }
}

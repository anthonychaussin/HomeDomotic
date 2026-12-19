package fr.homedomotic.mobile

import android.content.Context
import android.content.Intent
import androidx.core.content.pm.ShortcutInfoCompat
import androidx.core.content.pm.ShortcutManagerCompat
import androidx.core.graphics.drawable.IconCompat
import fr.homedomotic.mobile.device.DeviceProfile
import fr.homedomotic.mobile.widget.SceneWidgetProvider
import org.json.JSONObject
import java.util.UUID

/**
 * Actions rapides hors UI (widget, tuile Réglages rapides, raccourcis d'app).
 * Format d'action : `lights-off`, `open-mode`, `mode:<home|away|vacation>`, `run:<scenarioId>`.
 * Aucun secret n'est exposé : on réutilise l'appairage local ou la session Supabase si elle est configurée.
 */
object QuickActions {
    const val EXTRA_ACTION = "fr.homedomotic.mobile.extra.ACTION"
    private const val EXTRA_TOKEN = "fr.homedomotic.mobile.extra.TOKEN"
    const val ACTION_LIGHTS_OFF = "lights-off"
    const val ACTION_OPEN_MODE = "open-mode"
    fun mode(value: String) = "mode:$value"
    fun run(scenarioId: String) = "run:$scenarioId"

    /** Depuis l'app déjà ouverte : passer par le controller pour garder l'UI à jour. */
    fun runInApp(controller: MobileController, action: String) {
        when {
            action.startsWith("mode:") -> controller.setMode(action.removePrefix("mode:"))
            action.startsWith("run:") -> controller.runScenarioById(action.removePrefix("run:"))
            action == ACTION_LIGHTS_OFF -> Thread {
                val message = runCatching { execute(controller.appContext, action) }
                    .getOrElse { it.message ?: "Action impossible." }
                controller.showMessage(message)
                controller.refreshDevices()
            }.start()
        }
    }

    /** Exécution bloquante (thread d'arrière-plan). Renvoie un message court pour l'utilisateur. */
    fun execute(context: Context, action: String): String {
        val app = context.applicationContext
        val local = LocalApi(app)
        val remote = SupabaseApi.shared(app)
        val cache = ConfigCache(app)
        val (api, home) = when {
            local.reachable() -> local to local.home()
            remote.hasSession() || remote.restoreSession() -> remote to remote.firstHome()
            else -> error("Ouvrez HomeDomotic pour vous connecter.")
        }
        return when {
            action == ACTION_LIGHTS_OFF -> {
                val assignments = cache.list(home.id, "assignment").filter { !it.deleted }
                    .associateBy { it.data.optString("deviceId") }
                val lights = api.devices(home.id).filter { it.availability != "offline" }.mapNotNull { device ->
                    val a = assignments[device.id]?.data
                    DeviceProfile.resolve(device, a?.optString("role")?.ifBlank { null }) as? DeviceProfile.Light
                }.filter { it.canPower && it.powerOn == true }
                lights.forEach { api.send(home.id, it.device.id, "state", "OFF") }
                if (lights.isEmpty()) "Aucune lumière allumée." else "${lights.size} lumière(s) éteinte(s)."
            }
            action.startsWith("mode:") -> {
                val value = action.removePrefix("mode:")
                require(value in HomeModes.values) { "Mode inconnu." }
                val previous = cache.list(home.id, "mode").firstOrNull { !it.deleted }
                cache.saveLocal(home.id, "mode", JSONObject().put("value", value).put("source", "manual"), previous?.id)
                cache.sync(api, home.id)
                SceneWidgetProvider.updateAll(app)
                "Mode ${HomeModes.label(value)} activé."
            }
            action.startsWith("run:") -> {
                val id = action.removePrefix("run:")
                val item = cache.list(home.id, "automation").firstOrNull { it.id == id && !it.deleted }
                    ?: error("Scénario introuvable.")
                if (api === local) local.runScenario(item, UUID.randomUUID().toString())
                else remote.runScenario(home.id, item, UUID.randomUUID().toString())
                "« ${item.data.optString("name", "Scénario")} » lancé."
            }
            else -> error("Action inconnue.")
        }
    }

    /**
     * MainActivity est exportée : une autre app pourrait lui envoyer une action.
     * Les raccourcis et le widget portent un jeton aléatoire propre à l'installation.
     */
    private fun token(context: Context): String {
        val prefs = context.applicationContext.getSharedPreferences("quick-actions", Context.MODE_PRIVATE)
        return prefs.getString("token", null) ?: UUID.randomUUID().toString().also {
            prefs.edit().putString("token", it).apply()
        }
    }

    /** Action fiable seulement si elle vient de nos raccourcis / widget. */
    fun trustedAction(context: Context, intent: Intent?): String? {
        val action = intent?.getStringExtra(EXTRA_ACTION) ?: return null
        return action.takeIf { intent.getStringExtra(EXTRA_TOKEN) == token(context) }
    }

    fun launchIntent(context: Context, action: String): Intent =
        Intent(context, MainActivity::class.java)
            .setAction(Intent.ACTION_VIEW)
            .putExtra(EXTRA_ACTION, action)
            .putExtra(EXTRA_TOKEN, token(context))
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP)

    /** Appui long sur l'icône : scénarios épinglés + modes. */
    fun publishShortcuts(context: Context, pinned: List<ConfigDocument>, mode: String) {
        val app = context.applicationContext
        val icon = IconCompat.createWithResource(app, R.mipmap.ic_launcher)
        val shortcuts = buildList {
            val target = if (mode == "home") "away" else "home"
            add(
                ShortcutInfoCompat.Builder(app, "mode")
                    .setShortLabel("Mode ${HomeModes.label(target)}")
                    .setLongLabel("Passer en mode ${HomeModes.label(target)}")
                    .setIcon(icon)
                    .setIntent(launchIntent(app, mode(target)))
                    .build()
            )
            add(
                ShortcutInfoCompat.Builder(app, "lights-off")
                    .setShortLabel("Tout éteindre")
                    .setLongLabel("Éteindre toutes les lumières")
                    .setIcon(icon)
                    .setIntent(launchIntent(app, ACTION_LIGHTS_OFF))
                    .build()
            )
            pinned.take(2).forEach { scenario ->
                val name = scenario.data.optString("name", "Scénario").ifBlank { "Scénario" }
                add(
                    ShortcutInfoCompat.Builder(app, "run-${scenario.id}")
                        .setShortLabel(name.take(24))
                        .setLongLabel("Lancer « ${name.take(40)} »")
                        .setIcon(icon)
                        .setIntent(launchIntent(app, run(scenario.id)))
                        .build()
                )
            }
        }
        runCatching {
            val max = ShortcutManagerCompat.getMaxShortcutCountPerActivity(app).coerceAtLeast(1)
            ShortcutManagerCompat.setDynamicShortcuts(app, shortcuts.take(max))
        }
    }
}

package fr.homedomotic.mobile.widget

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.graphics.Color
import android.view.View
import android.widget.RemoteViews
import fr.homedomotic.mobile.ConfigCache
import fr.homedomotic.mobile.HomeModes
import fr.homedomotic.mobile.QuickActions
import fr.homedomotic.mobile.R
import fr.homedomotic.mobile.ScenarioLabels

/**
 * Widget Accueil : mode courant (ouvre le choix du mode), « Tout éteindre »
 * et jusqu’à 4 scénarios épinglés lancés sans ouvrir l’app.
 * Contenu lu depuis le cache local ; rafraîchi par l’app à chaque actualisation.
 */
class SceneWidgetProvider : AppWidgetProvider() {
    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) {
        render(context, manager, ids)
    }

    companion object {
        private val sceneIds = intArrayOf(R.id.widget_scene_1, R.id.widget_scene_2, R.id.widget_scene_3, R.id.widget_scene_4)

        fun updateAll(context: Context) {
            val manager = AppWidgetManager.getInstance(context)
            val ids = manager.getAppWidgetIds(ComponentName(context, SceneWidgetProvider::class.java))
            if (ids.isNotEmpty()) render(context, manager, ids)
        }

        private fun render(context: Context, manager: AppWidgetManager, ids: IntArray) {
            val app = context.applicationContext
            val cache = ConfigCache(app)
            val home = cache.home()
            val config = home?.let { cache.list(it.id) }.orEmpty()
            val mode = HomeModes.current(config)
            val pinnedIds = home?.let {
                app.getSharedPreferences("mobile-pinned-scenarios", Context.MODE_PRIVATE).getStringSet(it.id, emptySet())
            }.orEmpty()
            val pinned = config.filter {
                it.kind == "automation" && !it.deleted && it.id in pinnedIds && !ScenarioLabels.isArchived(it)
            }.take(sceneIds.size)

            for (id in ids) {
                val views = RemoteViews(app.packageName, R.layout.widget_home)
                views.setTextViewText(R.id.widget_mode, "Mode ${HomeModes.label(mode)}")
                views.setTextColor(R.id.widget_mode, when (mode) {
                    "away" -> Color.parseColor("#F2C27A")
                    "vacation" -> Color.parseColor("#9DB7FF")
                    else -> Color.parseColor("#7ADBCB")
                })
                views.setOnClickPendingIntent(R.id.widget_mode, activity(app, QuickActions.ACTION_OPEN_MODE, 1))
                views.setOnClickPendingIntent(R.id.widget_lights_off, broadcast(app, QuickActions.ACTION_LIGHTS_OFF, 2))
                views.setOnClickPendingIntent(R.id.widget_root, PendingIntent.getActivity(
                    app, 0, app.packageManager.getLaunchIntentForPackage(app.packageName),
                    PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE))
                sceneIds.forEachIndexed { index, viewId ->
                    val scenario = pinned.getOrNull(index)
                    if (scenario == null) views.setViewVisibility(viewId, View.GONE)
                    else {
                        views.setViewVisibility(viewId, View.VISIBLE)
                        views.setTextViewText(viewId, "▶  " + scenario.data.optString("name", "Scénario"))
                        views.setOnClickPendingIntent(viewId, broadcast(app, QuickActions.run(scenario.id), 10 + index))
                    }
                }
                views.setViewVisibility(R.id.widget_hint, if (pinned.isEmpty()) View.VISIBLE else View.GONE)
                manager.updateAppWidget(id, views)
            }
        }

        private fun broadcast(context: Context, action: String, requestCode: Int): PendingIntent =
            PendingIntent.getBroadcast(
                context, requestCode,
                Intent(context, QuickActionReceiver::class.java).putExtra(QuickActions.EXTRA_ACTION, action),
                PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
            )

        private fun activity(context: Context, action: String, requestCode: Int): PendingIntent =
            PendingIntent.getActivity(
                context, requestCode, QuickActions.launchIntent(context, action),
                PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
            )
    }
}

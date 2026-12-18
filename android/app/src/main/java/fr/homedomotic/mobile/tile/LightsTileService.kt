package fr.homedomotic.mobile.tile

import android.graphics.drawable.Icon
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.service.quicksettings.Tile
import android.service.quicksettings.TileService
import fr.homedomotic.mobile.QuickActions
import fr.homedomotic.mobile.R

/** Tuile Réglages rapides « Lumières maison » : un tap éteint toutes les lumières allumées. */
class LightsTileService : TileService() {
    private val main = Handler(Looper.getMainLooper())

    override fun onStartListening() {
        super.onStartListening()
        show(Tile.STATE_INACTIVE, "Tout éteindre")
    }

    override fun onClick() {
        super.onClick()
        show(Tile.STATE_ACTIVE, "Envoi…")
        val app = applicationContext
        Thread {
            val message = runCatching { QuickActions.execute(app, QuickActions.ACTION_LIGHTS_OFF) }
                .getOrElse { it.message ?: "Échec" }
            main.post {
                show(Tile.STATE_INACTIVE, message)
                main.postDelayed({ show(Tile.STATE_INACTIVE, "Tout éteindre") }, 4_000)
            }
        }.start()
    }

    private fun show(state: Int, subtitle: String) {
        val tile = qsTile ?: return
        tile.state = state
        tile.label = getString(R.string.tile_lights_label)
        tile.icon = Icon.createWithResource(this, R.drawable.ic_tile_lights)
        if (Build.VERSION.SDK_INT >= 29) tile.subtitle = subtitle
        tile.updateTile()
    }
}

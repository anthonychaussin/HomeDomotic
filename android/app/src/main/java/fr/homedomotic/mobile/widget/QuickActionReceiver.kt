package fr.homedomotic.mobile.widget

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.os.Handler
import android.os.Looper
import android.widget.Toast
import fr.homedomotic.mobile.QuickActions

/** Exécute une action rapide (widget) en arrière-plan, puis affiche le résultat en toast. */
class QuickActionReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val action = intent.getStringExtra(QuickActions.EXTRA_ACTION) ?: return
        val app = context.applicationContext
        val pending = goAsync()
        val main = Handler(Looper.getMainLooper())
        main.post { Toast.makeText(app, "Envoi…", Toast.LENGTH_SHORT).show() }
        Thread {
            val message = runCatching { QuickActions.execute(app, action) }
                .getOrElse { it.message ?: "Action impossible." }
            main.post {
                Toast.makeText(app, message, Toast.LENGTH_SHORT).show()
                SceneWidgetProvider.updateAll(app)
                pending.finish()
            }
        }.start()
    }
}

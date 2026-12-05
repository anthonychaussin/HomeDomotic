package fr.homedomotic.mobile

import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.content.ContextCompat

/** Notifications locales (LAN) : panne Zigbee, scénario échoué — pas de FCM. */
object HomeAlerts {
    private const val ChannelId = "homedomotic_alerts"
    private const val Prefs = "homedomotic-alerts"
    private const val KeyOffline = "lastOfflineKey"
    private const val KeyFailed = "lastFailedKey"
    private const val KeyHomeAlert = "lastHomeAlertKey"

    fun ensureChannel(context: Context) {
        if (Build.VERSION.SDK_INT < 26) return
        val manager = context.getSystemService(NotificationManager::class.java) ?: return
        if (manager.getNotificationChannel(ChannelId) != null) return
        manager.createNotificationChannel(
            NotificationChannel(ChannelId, "Alertes foyer", NotificationManager.IMPORTANCE_DEFAULT).apply {
                description = "Appareils hors ligne et scénarios en échec"
            }
        )
    }

    fun canPost(context: Context): Boolean {
        if (Build.VERSION.SDK_INT < 33) return true
        return ContextCompat.checkSelfPermission(
            context, android.Manifest.permission.POST_NOTIFICATIONS
        ) == PackageManager.PERMISSION_GRANTED
    }

    fun notifyOffline(context: Context, names: List<String>) {
        if (names.isEmpty()) return
        val key = names.sorted().joinToString("|")
        val prefs = context.getSharedPreferences(Prefs, Context.MODE_PRIVATE)
        if (prefs.getString(KeyOffline, null) == key) return
        prefs.edit().putString(KeyOffline, key).apply()
        post(
            context, 1001,
            "Zigbee hors ligne",
            if (names.size == 1) "${names[0]} ne répond plus."
            else "${names.size} appareils hors ligne : ${names.take(3).joinToString()}"
        )
    }

    fun notifyFailedRun(context: Context, label: String, eventKey: String) {
        val key = "$eventKey|$label"
        val prefs = context.getSharedPreferences(Prefs, Context.MODE_PRIVATE)
        if (prefs.getString(KeyFailed, null) == key) return
        prefs.edit().putString(KeyFailed, key).apply()
        post(context, 1002, "Scénario échoué", label)
    }

    fun notifyHomeAlert(context: Context, message: String, fingerprint: String) {
        val prefs = context.getSharedPreferences(Prefs, Context.MODE_PRIVATE)
        if (prefs.getString(KeyHomeAlert, null) == fingerprint) return
        prefs.edit().putString(KeyHomeAlert, fingerprint).apply()
        post(context, 1003, "Alerte foyer", message)
    }

    fun clearOfflineFingerprints(context: Context) {
        context.getSharedPreferences(Prefs, Context.MODE_PRIVATE).edit().remove(KeyOffline).apply()
    }

    private fun post(context: Context, id: Int, title: String, text: String) {
        ensureChannel(context)
        if (!canPost(context)) return
        val open = PendingIntent.getActivity(
            context, id,
            Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )
        val notification = NotificationCompat.Builder(context, ChannelId)
            .setSmallIcon(android.R.drawable.ic_dialog_info)
            .setContentTitle(title)
            .setContentText(text)
            .setStyle(NotificationCompat.BigTextStyle().bigText(text))
            .setContentIntent(open)
            .setAutoCancel(true)
            .setPriority(NotificationCompat.PRIORITY_DEFAULT)
            .build()
        runCatching { NotificationManagerCompat.from(context).notify(id, notification) }
    }
}

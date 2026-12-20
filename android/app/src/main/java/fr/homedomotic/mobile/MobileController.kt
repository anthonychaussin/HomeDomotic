package fr.homedomotic.mobile

import android.content.ContentValues
import android.content.Context
import android.net.Uri
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.provider.MediaStore
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import fr.homedomotic.mobile.device.stateJson
import org.json.JSONArray
import org.json.JSONObject
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.concurrent.Executors

data class MobileState(
    val home: Home? = null,
    val devices: List<Device> = emptyList(),
    val favorites: Set<String> = emptySet(),
    val pinnedScenarios: Set<String> = emptySet(),
    val config: List<ConfigDocument> = emptyList(),
    val commands: List<String> = emptyList(),
    val source: String = "Hors ligne",
    val busy: Boolean = false,
    val message: String? = null,
    val joinRemaining: Int = 0,
    val joinedDevice: String? = null,
    val metricDevice: String? = null,
    val metricHours: List<MetricHour> = emptyList(),
    val metricRange: Int = 24,
    val scenarioRuns: List<JSONObject> = emptyList(),
    val liveRun: JSONObject? = null,
    val activityLines: List<String> = emptyList(),
    val healthSummary: String? = null,
    val healthOffline: List<String> = emptyList(),
    val healthLocation: String? = null,
    val backupStatus: String? = null,
    val energyDeviceId: String? = null,
    val energyPoints: List<LinkyPoint> = emptyList(),
    val energyRangeLabel: String = "Aujourd’hui",
    val energyBusy: Boolean = false,
    /** Appareils avec une commande envoyée mais pas encore confirmée par leur état. */
    val pending: Set<String> = emptySet(),
    /** Historique « que s'est-il passé ? » du scénario ouvert (API locale uniquement). */
    val scenarioHistory: JSONObject? = null,
    val scenarioHistoryId: String? = null,
    val scenarioHistoryError: String? = null,
    /** Résultat de « Tester maintenant » (`POST /api/simulate`). */
    val scenarioSimulation: JSONObject? = null
)

/** Modes de présence pilotables depuis l'app (config `mode`). */
object HomeModes {
    val values = listOf("home", "away", "vacation")
    fun label(value: String) = when (value) {
        "away" -> "Absent"
        "vacation" -> "Vacances"
        else -> "Présent"
    }
    fun current(config: List<ConfigDocument>): String =
        config.firstOrNull { it.kind == "mode" && !it.deleted }?.data?.optString("value")
            ?.takeIf { it in values } ?: "home"
}

/** Owns network and cache work. Compose only reads immutable snapshots. */
class MobileController(context: Context) {
    private val context = context.applicationContext
    private val cache = ConfigCache(this.context)
    private val preferences = this.context.getSharedPreferences("mobile-favorites", Context.MODE_PRIVATE)
    private val pinPreferences = this.context.getSharedPreferences("mobile-pinned-scenarios", Context.MODE_PRIVATE)
    private val local = LocalApi(this.context)
    private val remote = SupabaseApi.shared(this.context)
    private val worker = Executors.newSingleThreadExecutor()
    /** Commandes et relectures d'état légères : ne pas attendre derrière une synchro complète. */
    private val commandWorker = Executors.newSingleThreadExecutor()
    private data class PendingCommand(val property: String, val value: Any?, val until: Long)
    private val pendingCommands = java.util.concurrent.ConcurrentHashMap<String, PendingCommand>()
    /** Mis à jour par l'activité : le polling s'arrête en arrière-plan. */
    @Volatile var foreground = true
    private val joinWorker = Executors.newSingleThreadExecutor()
    private val main = Handler(Looper.getMainLooper())
    @Volatile private var joinGeneration = 0
    private var active: MobileApi? = null
    var state by mutableStateOf(MobileState())
        private set

    init {
        HomeAlerts.ensureChannel(this.context)
        worker.execute {
            cache.home()?.let { home ->
                val devices = cache.devices(home.id)
                val config = cache.list(home.id)
                update {
                    it.copy(
                        home = home, devices = devices, config = config,
                        favorites = favorites(home.id), pinnedScenarios = pinned(home.id)
                    )
                }
            }
        }
        refresh()
    }

    val appContext: Context get() = context
    fun showMessage(message: String) = update { it.copy(message = message) }
    fun hasRemoteSession() = remote.canRestoreSession()
    fun isLocallyPaired() = local.isPaired()
    private fun favorites(homeId: String) = preferences.getStringSet(homeId, emptySet())?.toSet() ?: emptySet()
    private fun pinned(homeId: String) = pinPreferences.getStringSet(homeId, emptySet())?.toSet() ?: emptySet()
    fun toggleFavorite(deviceId: String) {
        val homeId = state.home?.id ?: return
        val next = state.favorites.toMutableSet().apply { if (!add(deviceId)) remove(deviceId) }
        preferences.edit().putStringSet(homeId, next).apply()
        update { it.copy(favorites = next) }
        task("Favoris…") {
            val previous = cache.list(homeId, "favorites").firstOrNull { !it.deleted }
            val data = JSONObject().put("deviceIds", JSONArray(next.toList()))
            cache.saveLocal(homeId, "favorites", data, previous?.id)
            runCatching { active?.let { cache.sync(it, homeId) } }
            update { it.copy(config = cache.list(homeId), favorites = next, message = null) }
        }
    }

    fun seedFavoritesIfNeeded() {
        val home = state.home ?: return
        if (cache.list(home.id, "favorites").any { !it.deleted }) {
            val doc = cache.list(home.id, "favorites").first { !it.deleted }
            val ids = doc.data.optJSONArray("deviceIds")
            val set = buildSet {
                if (ids != null) for (i in 0 until ids.length()) add(ids.getString(i))
            }
            preferences.edit().putStringSet(home.id, set).apply()
            update { it.copy(favorites = set) }
            return
        }
        task("Favoris…") {
            val local = favorites(home.id)
            val devices = state.devices
            val config = cache.list(home.id)
            val seeded = if (local.isNotEmpty()) local else devices.filter { d ->
                val role = config.firstOrNull {
                    it.kind == "assignment" && !it.deleted && it.data.optString("deviceId") == d.id
                }?.data?.optString("role").orEmpty()
                if (role == "remote") return@filter false
                val s = d.stateJson()
                role == "light" || role == "shutter" || s.has("brightness") || s.has("position") ||
                    s.has("power") || s.has("energy")
            }.map { it.id }.toSet()
            val data = JSONObject().put("deviceIds", JSONArray(seeded.toList()))
            cache.saveLocal(home.id, "favorites", data, null)
            runCatching { active?.let { cache.sync(it, home.id) } }
            preferences.edit().putStringSet(home.id, seeded).apply()
            update { it.copy(config = cache.list(home.id), favorites = seeded, message = null) }
        }
    }
    fun togglePinnedScenario(scenarioId: String) {
        val homeId = state.home?.id ?: return
        val next = state.pinnedScenarios.toMutableSet().apply { if (!add(scenarioId)) remove(scenarioId) }
        pinPreferences.edit().putStringSet(homeId, next).apply()
        update { it.copy(pinnedScenarios = next) }
        publishShortcutsAndWidgets(cache.list(homeId), next)
    }
    private fun update(change: (MobileState) -> MobileState) { main.post { state = change(state) } }
    private fun task(label: String, action: () -> Unit) {
        update { it.copy(busy = true) }
        worker.execute {
            try { action() }
            catch (error: Exception) { update { it.copy(message = error.message ?: "Une erreur est survenue.") } }
            finally { update { it.copy(busy = false) } }
        }
    }

    private fun backend(): Pair<MobileApi, Home> {
        if (local.reachable()) return local to local.home()
        if (remote.hasSession() || remote.restoreSession()) return remote to remote.firstHome()
        error(if (local.isPaired()) "Pi injoignable, sur le Wi-Fi du foyer comme à distance." else "Associez le Pi sur le Wi-Fi du foyer.")
    }

    fun refresh() = task("Actualisation…") { refreshNow() }

    /** Actualisation sans bandeau « busy » (polling arrière-plan). */
    fun refreshQuiet() {
        worker.execute {
            runCatching { refreshNow(quiet = true) }
        }
    }

    private fun refreshNow(quiet: Boolean = false) {
        try {
            val (api, home) = backend()
            active = api
            cache.saveHome(home)
            cache.sync(api, home.id)
            val devices = api.devices(home.id)
            cache.saveDevices(home.id, devices)
            val config = cache.list(home.id)
            val favFromConfig = config.firstOrNull { it.kind == "favorites" && !it.deleted }?.data?.optJSONArray("deviceIds")
            val favSet = if (favFromConfig != null) {
                buildSet { for (i in 0 until favFromConfig.length()) add(favFromConfig.getString(i)) }
                    .also { preferences.edit().putStringSet(home.id, it).apply() }
            } else favorites(home.id)
            val commands = api.recentCommands(home.id)
            val runs = if (api === remote) runCatching { remote.scenarioRuns(home.id) }.getOrDefault(emptyList()) else emptyList()
            update {
                it.copy(
                    home = home, devices = overlay(devices), pending = pendingCommands.keys.toSet(), favorites = favSet,
                    pinnedScenarios = pinned(home.id), config = config, commands = commands,
                    source = if (api === local) "Pi local" else "Supabase", scenarioRuns = runs, message = null
                )
            }
            publishShortcutsAndWidgets(config, pinned(home.id))
            if (api === local) runCatching { scanLocalAlerts(config) }
        } catch (error: Exception) {
            active = null
            val home = cache.home()
            val message = if (home == null && !local.isPaired() && !remote.canRestoreSession()) null
                else if (home != null && !local.isPaired() && !remote.canRestoreSession())
                    "Mode hors ligne · reconnectez-vous pour actualiser."
                else error.message ?: "Connexion indisponible"
            update {
                it.copy(
                    home = home,
                    devices = home?.let { cached -> cache.devices(cached.id) } ?: emptyList(),
                    favorites = home?.let { cached -> favorites(cached.id) } ?: emptySet(),
                    pinnedScenarios = home?.let { cached -> pinned(cached.id) } ?: emptySet(),
                    config = home?.let { cached -> cache.list(cached.id) } ?: emptyList(),
                    source = "Hors ligne", message = if (quiet) it.message else message
                )
            }
        }
    }

    fun signIn(email: String, password: String) = task("Connexion…") {
        remote.signIn(email.trim(), password)
        val home = remote.firstHome()
        cache.saveHome(home)
        refreshNow()
    }

    fun resetPassword(email: String) = task("Envoi du lien…") {
        remote.requestPasswordReset(email)
        update { it.copy(message = "Ouvrez le lien reçu par e-mail sur ce téléphone.") }
    }

    fun pairPi(code: String, fingerprint: String) = task("Recherche du Pi…") {
        val home = local.pair(code.trim(), fingerprint.trim())
        cache.saveHome(home)
        refreshNow()
    }

    fun signOut() {
        remote.signOut()
        cache.clearHome()
        active = null
        update { MobileState(message = "Session Supabase fermée.") }
        refresh()
    }

    /** Raccourcis d'app (appui long) + widget, à partir de la config en cache. */
    @Volatile private var lastShortcutSignature: String? = null

    private fun publishShortcutsAndWidgets(config: List<ConfigDocument>, pinnedIds: Set<String>) {
        runCatching {
            val pinnedDocs = config.filter {
                it.kind == "automation" && !it.deleted && it.id in pinnedIds && !ScenarioLabels.isArchived(it)
            }
            val mode = HomeModes.current(config)
            val signature = mode + "|" + pinnedDocs.joinToString(",") { it.id + "=" + it.data.optString("name") }
            if (signature == lastShortcutSignature) return@runCatching
            lastShortcutSignature = signature
            QuickActions.publishShortcuts(context, pinnedDocs, mode)
            fr.homedomotic.mobile.widget.SceneWidgetProvider.updateAll(context)
        }
    }

    fun clearMessage() = update { it.copy(message = null) }

    /**
     * Commande optimiste : la carte change tout de suite (marquée « en attente »),
     * puis on relit seulement les appareils jusqu'à confirmation (≈ 10 s max).
     */
    fun send(device: Device, property: String, value: Any) = sendMany(listOf(Triple(device, property, value)))

    private fun sendMany(commands: List<Triple<Device, String, Any>>, done: String? = null) {
        if (commands.isEmpty()) { update { it.copy(message = done ?: "Aucun appareil concerné.") }; return }
        val until = SystemClock.elapsedRealtime() + 10_000
        commands.forEach { (device, property, value) ->
            val shown = if (property in overlayProperties && (value is String || value is Number)) value else null
            pendingCommands[device.id] = PendingCommand(property, shown, if (shown == null) until - 6_000 else until)
        }
        update { it.copy(devices = overlay(it.devices), pending = pendingCommands.keys.toSet()) }
        commandWorker.execute {
            val failures = mutableListOf<String>()
            var target = runCatching { fastBackend() }
            var retried = false
            commands.forEach { (device, property, value) ->
                var result = target.mapCatching { (api, home) -> api.send(home.id, device.id, property, value) }
                if (result.isFailure && !retried) {
                    // Le transport mémorisé a pu changer (sortie du Wi-Fi) : redétecter une fois.
                    retried = true
                    active = null
                    target = runCatching { backend().also { active = it.first } }
                    result = target.mapCatching { (api, home) -> api.send(home.id, device.id, property, value) }
                }
                if (result.isFailure) {
                    pendingCommands.remove(device.id)
                    failures += device.name + " : " + (result.exceptionOrNull()?.message ?: "erreur")
                }
            }
            if (failures.isNotEmpty()) {
                active = null
                update { it.copy(message = "Commande non envoyée — " + failures.first() +
                    if (failures.size > 1) " (+${failures.size - 1})" else "") }
            } else if (done != null) update { it.copy(message = done) }
            listOf(1_200L, 3_000L, 6_000L, 10_500L).forEach { main.postDelayed({ refreshDevices() }, it) }
        }
    }

    /** Relit uniquement l'état des appareils (polling et suivi de commande). */
    fun refreshDevices() {
        commandWorker.execute {
            runCatching {
                val (api, home) = fastBackend()
                val devices = api.devices(home.id)
                cache.saveDevices(home.id, devices)
                update { it.copy(devices = overlay(devices), pending = pendingCommands.keys.toSet(),
                    source = if (api === local) "Pi local" else "Supabase") }
            }.onFailure { active = null }
        }
    }

    private fun fastBackend(): Pair<MobileApi, Home> {
        val api = active
        val home = state.home
        if (api != null && home != null) return api to home
        return backend().also { active = it.first }
    }

    /** Applique les valeurs attendues tant qu'elles ne sont ni confirmées ni expirées. */
    private fun overlay(devices: List<Device>): List<Device> {
        val now = SystemClock.elapsedRealtime()
        val unconfirmed = mutableListOf<String>()
        val result = devices.map { device ->
            val pending = pendingCommands[device.id] ?: return@map device
            val actual = device.stateJson().opt(pending.property)
            when {
                pending.value != null && sameValue(actual, pending.value) -> { pendingCommands.remove(device.id); device }
                now > pending.until -> {
                    pendingCommands.remove(device.id)
                    if (pending.property == "state" && pending.value in setOf("ON", "OFF")) unconfirmed += device.name
                    device
                }
                pending.value == null -> device
                else -> device.copy(state = device.stateJson().put(pending.property, pending.value).toString())
            }
        }
        if (unconfirmed.isNotEmpty()) main.post {
            state = state.copy(message = unconfirmed.joinToString(", ") + " n’a pas confirmé la commande.")
        }
        return result
    }

    private fun sameValue(actual: Any?, expected: Any): Boolean = when {
        actual == null || actual == JSONObject.NULL -> false
        actual is Number && expected is Number -> kotlin.math.abs(actual.toDouble() - expected.toDouble()) <= 2.0
        else -> actual.toString().equals(expected.toString(), ignoreCase = true)
    }

    // Pas « position » : l’UI envoie un % d’ouverture, l’état remonte la position rouleau Z2M.
    private val overlayProperties = setOf("state", "brightness", "color_temp")

    private fun roomProfiles(roomId: String?): List<fr.homedomotic.mobile.device.DeviceProfile> {
        val assignments = state.config.filter { it.kind == "assignment" && !it.deleted }
            .associateBy { it.data.optString("deviceId") }
        return state.devices.mapNotNull { device ->
            val assignment = assignments[device.id]?.data
            if (roomId != null && assignment?.optString("roomId") != roomId) return@mapNotNull null
            if (device.availability == "offline") return@mapNotNull null
            fr.homedomotic.mobile.device.DeviceProfile.resolve(
                device, assignment?.optString("role")?.ifBlank { null },
                assignment?.optString("coverPositionScale") == "closure"
            )
        }
    }

    /** Lumières d'une pièce (roomId) ou de toute la maison (null). */
    fun setRoomLights(roomId: String?, power: String) {
        val lights = roomProfiles(roomId).filterIsInstance<fr.homedomotic.mobile.device.DeviceProfile.Light>()
            .filter { it.canPower && it.powerOn != (power == "ON") }
        sendMany(lights.map { Triple(it.device, "state", power) },
            if (lights.isEmpty()) if (power == "ON") "Lumières déjà allumées." else "Lumières déjà éteintes." else null)
    }

    /** Volets d'une pièce (roomId) ou de toute la maison (null) : OPEN / CLOSE / STOP. */
    fun setRoomCovers(roomId: String?, command: String) {
        val covers = roomProfiles(roomId).filterIsInstance<fr.homedomotic.mobile.device.DeviceProfile.Cover>()
            .filter { it.canState && (it.stateValues.isEmpty() || command in it.stateValues) }
        sendMany(covers.map { Triple(it.device, "state", command) }, if (covers.isEmpty()) "Aucun volet pilotable." else null)
    }

    fun setMode(value: String) = task("Changement de mode…") {
        require(value in HomeModes.values) { "Mode inconnu." }
        val home = state.home ?: cache.home() ?: error("Foyer indisponible.")
        val previous = cache.list(home.id, "mode").firstOrNull { !it.deleted }
        cache.saveLocal(home.id, "mode", JSONObject().put("value", value).put("source", "manual"), previous?.id)
        val synced = runCatching { (active ?: backend().first).let { cache.sync(it, home.id) } }.isSuccess
        publishShortcutsAndWidgets(cache.list(home.id), pinned(home.id))
        update {
            it.copy(config = cache.list(home.id), message = "Mode ${HomeModes.label(value)} " +
                if (synced) "activé." else "enregistré ; il sera envoyé au Pi à la prochaine connexion.")
        }
    }

    fun addScheduleException(date: String, profile: String) = task("Exception…") {
        require(Regex("""\d{4}-\d{2}-\d{2}""").matches(date)) { "Date invalide (AAAA-MM-JJ)." }
        require(profile in setOf("weekday", "weekend", "away")) { "Profil invalide." }
        val home = state.home ?: error("Foyer indisponible.")
        cache.saveLocal(home.id, "schedule_exception", JSONObject().put("date", date).put("profile", profile))
        runCatching { active?.let { cache.sync(it, home.id) } }
        update { it.copy(config = cache.list(home.id), message = "Exception du $date enregistrée.") }
    }

    fun deleteConfig(item: ConfigDocument) = task("Suppression…") {
        val home = state.home ?: error("Foyer indisponible.")
        cache.deleteLocal(home.id, item)
        runCatching { active?.let { cache.sync(it, home.id) } }
        update { it.copy(config = cache.list(home.id), message = null) }
    }

    fun rename(device: Device, name: String) = task("Renommage…") {
        require(name.trim().length in 1..80) { "Le nom doit contenir de 1 à 80 caractères." }
        require(state.source == "Pi local" && local.reachable()) { "Le renommage exige le Pi sur le Wi-Fi du foyer." }
        local.renameDevice(device.id, name.trim())
        refreshNow()
    }

    fun removeDevice(device: Device, onRemoved: (() -> Unit)? = null) = task("Suppression…") {
        require(state.source == "Pi local" && local.reachable()) {
            "La suppression exige le Pi sur le Wi-Fi du foyer (oubli Zigbee)."
        }
        local.deleteDevice(device.id)
        val homeId = state.home?.id
        if (homeId != null) {
            val nextFavorites = state.favorites - device.id
            preferences.edit().putStringSet(homeId, nextFavorites).apply()
            cache.list(homeId, "assignment")
                .filter { !it.deleted && it.data.optString("deviceId") == device.id }
                .forEach { cache.deleteLocal(homeId, it) }
            runCatching { cache.sync(local, homeId) }
            update { it.copy(favorites = nextFavorites) }
        }
        refreshNow()
        update { it.copy(message = "${device.name} a été retiré du réseau Zigbee et de la maison.") }
        onRemoved?.let { callback -> main.post(callback) }
    }

    fun saveScenario(id: String?, data: JSONObject, onSaved: ((String) -> Unit)? = null) = task("Enregistrement du scénario…") {
        val home = state.home ?: error("Foyer indisponible.")
        ScenarioDraftValidator.validate(data)
        val saved = cache.saveLocal(home.id, "automation", data, id)
        active?.let { cache.sync(it, home.id) }
        update { it.copy(config = cache.list(home.id), message = "Scénario enregistré.") }
        onSaved?.let { callback -> main.post { callback(saved.id) } }
    }

    fun saveDeviceSchedule(id: String?, data: JSONObject) = task("Enregistrement du planning…") {
        val home = state.home ?: error("Foyer indisponible.")
        require(data.optString("deviceId").isNotBlank()) { "Appareil manquant." }
        require(data.has("windows")) { "Plages manquantes." }
        cache.saveLocal(home.id, "device_schedule", data, id)
        active?.let { cache.sync(it, home.id) }
        update { it.copy(config = cache.list(home.id), message = "Période d’allumage enregistrée.") }
    }

    fun deleteScenario(item: ConfigDocument) = task("Suppression du scénario…") {
        val home = state.home ?: error("Foyer indisponible.")
        cache.deleteLocal(home.id, item)
        active?.let { cache.sync(it, home.id) }
        update { it.copy(config = cache.list(home.id), message = "Scénario supprimé.") }
    }

    fun runScenario(item: ConfigDocument) = task("Lancement du scénario…") { runScenarioNow(item) }

    /** Raccourcis / widget : l'état n'est peut-être pas encore chargé, on lit le cache. */
    fun runScenarioById(id: String) = task("Lancement du scénario…") {
        val home = state.home ?: cache.home() ?: error("Foyer indisponible.")
        val item = cache.list(home.id, "automation").firstOrNull { it.id == id && !it.deleted }
            ?: error("Scénario introuvable.")
        runScenarioNow(item)
    }

    private fun runScenarioNow(item: ConfigDocument) {
        val (api, home) = backend()
        val requestId = java.util.UUID.randomUUID().toString()
        if (api === local) {
            val result = local.runScenario(item, requestId)
            val status = result.optString("status")
            val eventKey = result.optString("eventKey").ifBlank {
                result.optString("runId").ifBlank { "manual:$requestId" }
            }
            refreshNow()
            update {
                it.copy(
                    liveRun = local.liveRun(eventKey),
                    message = when (status) {
                        "published", "done" -> "Scénario lancé — suivi des étapes ci-dessous."
                        "aborted" -> "Scénario interrompu : conditions non réunies."
                        "waiting" -> "Scénario en attente d’un événement."
                        else -> "Demande déjà prise en charge."
                    }
                )
            }
            pollLiveRun(eventKey)
        } else {
            runCatching { remote.runScenario(home.id, item, requestId) }
                .onFailure { error ->
                    val hint = error.message.orEmpty()
                    val wifi = if (!local.isWifi()) " Connectez-vous au Wi‑Fi du foyer pour lancer depuis le Pi."
                    else if (local.isPaired()) " Le Pi local est appairé : tirez pour actualiser, puis relancez."
                    else ""
                    error("Lancement distant indisponible.$wifi (${hint.take(120)})")
                }
            update { it.copy(scenarioRuns = remote.scenarioRuns(home.id), message = "Scénario en attente du Pi.") }
        }
    }

    private fun pollLiveRun(eventKey: String) {
        worker.execute {
            repeat(90) {
                Thread.sleep(1000)
                val progress = runCatching { local.liveRun(eventKey) }.getOrNull()
                    ?: runCatching { local.liveRuns().optJSONObject(0) }.getOrNull()
                if (progress != null) {
                    main.post { update { it.copy(liveRun = progress) } }
                    val status = progress.optString("status")
                    if (status in setOf("done", "failed", "aborted")) return@execute
                }
            }
        }
    }

    /** Historique d'un scénario : silencieux (pas de bandeau busy), rafraîchi par l'écran. */
    fun loadScenarioHistory(id: String) {
        worker.execute {
            val onLan = runCatching { local.reachable() }.getOrDefault(false)
            if (!onLan) {
                update { it.copy(scenarioHistoryId = id, scenarioHistory = null,
                    scenarioHistoryError = "Historique disponible sur le réseau local (Wi‑Fi du foyer).") }
                return@execute
            }
            runCatching { local.automationHistory(id) }
                .onSuccess { h -> update { it.copy(scenarioHistoryId = id, scenarioHistory = h, scenarioHistoryError = null) } }
                .onFailure { e -> update { it.copy(scenarioHistoryId = id, scenarioHistory = null,
                    scenarioHistoryError = "Historique indisponible : ${e.message.orEmpty().take(120)}") } }
        }
    }

    fun clearScenarioSimulation() = update { it.copy(scenarioSimulation = null) }

    /** Rejoue le scénario (brouillon) contre un événement synthétique, sans exécuter d'action. */
    fun simulateScenario(scenario: JSONObject, event: JSONObject) = task("Test du scénario…") {
        val (api, home) = backend()
        val id = api.requestSimulation(home.id, scenario, event)
        var answer: JSONObject? = null
        for (i in 0 until 15) {
            val current = api.simulationResult(id)
            if (current != null && current.optString("status") !in setOf("pending", "")) { answer = current; break }
            Thread.sleep(1000)
        }
        val result = answer?.optJSONObject("result")
            ?: error("Simulation en attente : le Pi est peut-être hors ligne.")
        update { it.copy(scenarioSimulation = result, message = null) }
    }

    fun clearLiveRun() = update { it.copy(liveRun = null) }

    fun cancelScenarioRun(id: String) = task("Annulation…") {
        remote.cancelScenarioRun(id)
        refreshNow()
    }

    fun loadActivity() = task("Chargement de l’activité…") {
        require(active === local || state.source == "Pi local") { "Activité disponible en local sur le Pi." }
        val names = automationNames(state.config.ifEmpty { cache.list(state.home?.id ?: local.home().id) })
        val runs = local.runs()
        val decisions = local.decisions()
        val lines = buildList {
            add("— Exécutions —")
            for (i in 0 until minOf(runs.length(), 20)) {
                val r = runs.getJSONObject(i)
                val id = r.optString("automationId")
                val name = names[id] ?: "Scénario"
                val details = r.optString("details").trim('"')
                val whenLabel = formatRelativeBerlin(r.optString("startedAt"))
                val status = statusLabel(r.optString("status"))
                add("$whenLabel — $name · $status" + if (details.isNotBlank()) " · $details" else "")
            }
            add("— Pourquoi —")
            for (i in 0 until minOf(decisions.length(), 16)) {
                val d = decisions.getJSONObject(i)
                val whenLabel = formatRelativeBerlin(d.optString("at"))
                add("$whenLabel — ${d.optString("outcome")} · ${d.optString("subject")} — ${d.optString("reason")}")
            }
        }
        update { it.copy(activityLines = lines, message = null) }
    }

    fun loadHealth() = task("Vérification santé…") {
        require(active === local || state.source == "Pi local") { "Santé Zigbee disponible en local sur le Pi." }
        val health = local.healthDevices()
        val offline = health.optJSONArray("offline") ?: JSONArray()
        val offlineNames = (0 until offline.length()).map {
            offline.getJSONObject(it).optString("name").ifBlank {
                offline.getJSONObject(it).optString("id")
            }
        }
        val summary = if (health.optInt("offlineCount") == 0)
            "Tous les appareils joignables (${health.optInt("total")})."
        else "${health.optInt("offlineCount")} hors ligne sur ${health.optInt("total")}."
        val location = health.optString("location").ifBlank { null }
        if (offlineNames.isEmpty()) HomeAlerts.clearOfflineFingerprints(context)
        else HomeAlerts.notifyOffline(context, offlineNames)
        update {
            it.copy(
                healthSummary = summary,
                healthOffline = offlineNames,
                healthLocation = location,
                message = null
            )
        }
    }

    fun exportBackup() = task("Export de la config…") {
        require(active === local || state.source == "Pi local") { "Sauvegarde disponible en local sur le Pi." }
        val payload = local.backupExport()
        val fileName = "homedomotic-backup-" +
            LocalDate.now(ZoneId.of("Europe/Berlin")).toString() + ".json"
        val resolver = context.contentResolver
        val uri = if (Build.VERSION.SDK_INT >= 29) {
            val values = ContentValues().apply {
                put(MediaStore.Downloads.DISPLAY_NAME, fileName)
                put(MediaStore.Downloads.MIME_TYPE, "application/json")
                put(MediaStore.Downloads.IS_PENDING, 1)
            }
            val created = resolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, values)
                ?: error("Impossible d’écrire dans Téléchargements.")
            resolver.openOutputStream(created)?.use { it.write(payload.toString(2).toByteArray()) }
                ?: error("Écriture du fichier impossible.")
            values.clear()
            values.put(MediaStore.Downloads.IS_PENDING, 0)
            resolver.update(created, values, null, null)
            created
        } else {
            val dir = context.getExternalFilesDir(null) ?: context.filesDir
            val file = java.io.File(dir, fileName)
            file.writeText(payload.toString(2))
            Uri.fromFile(file)
        }
        update {
            it.copy(
                backupStatus = "Export enregistré : $fileName",
                message = "Sauvegarde enregistrée dans Téléchargements."
            )
        }
    }

    fun restoreBackup(uri: Uri) = task("Restauration…") {
        require(active === local || state.source == "Pi local") { "Restauration disponible en local sur le Pi." }
        val text = context.contentResolver.openInputStream(uri)?.bufferedReader()?.use { it.readText() }
            ?: error("Fichier illisible.")
        val body = JSONObject(text)
        require(body.has("items")) { "Fichier de sauvegarde invalide." }
        val result = local.backupRestore(body)
        refreshNow()
        update {
            it.copy(
                backupStatus = "${result.optInt("restored")} élément(s) restaurés.",
                message = "Configuration restaurée."
            )
        }
    }

    private fun scanLocalAlerts(config: List<ConfigDocument>) {
        val names = automationNames(config)
        val health = local.healthDevices()
        val offline = health.optJSONArray("offline") ?: JSONArray()
        val offlineNames = (0 until offline.length()).map {
            offline.getJSONObject(it).optString("name").ifBlank {
                offline.getJSONObject(it).optString("id")
            }
        }
        if (offlineNames.isEmpty()) HomeAlerts.clearOfflineFingerprints(context)
        else HomeAlerts.notifyOffline(context, offlineNames)
        val runs = local.runs()
        for (i in 0 until minOf(runs.length(), 8)) {
            val r = runs.getJSONObject(i)
            if (r.optString("status") != "failed") continue
            val id = r.optString("automationId")
            val label = (names[id] ?: "Scénario") + " · " + formatRelativeBerlin(r.optString("startedAt"))
            HomeAlerts.notifyFailedRun(context, label, r.optString("eventKey"))
            break
        }
        val alertFact = local.facts("").entries.firstOrNull { it.key == "local:home-alert" }?.value
        if (alertFact is JSONObject) {
            val message = alertFact.optString("message").ifBlank { "Alerte foyer" }
            val fingerprint = alertFact.optString("eventKey").ifBlank {
                alertFact.optString("at")
            } + "|" + message
            HomeAlerts.notifyHomeAlert(context, message, fingerprint)
        }
    }

    private fun automationNames(config: List<ConfigDocument>): Map<String, String> =
        config.filter { it.kind == "automation" && !it.deleted }
            .associate { it.id to it.data.optString("name", "Scénario") }

    private fun statusLabel(status: String) = when (status) {
        "done" -> "terminé"
        "started" -> "en cours"
        "failed" -> "échoué"
        else -> status.ifBlank { "?" }
    }

    private fun formatRelativeBerlin(iso: String): String {
        if (iso.isBlank()) return ""
        return runCatching {
            val zone = ZoneId.of("Europe/Berlin")
            val instant = Instant.parse(iso)
            val local = instant.atZone(zone)
            val today = LocalDate.now(zone)
            val day = local.toLocalDate()
            val time = local.format(DateTimeFormatter.ofPattern("H:mm"))
            when (day) {
                today -> "aujourd’hui $time"
                today.minusDays(1) -> "hier $time"
                else -> local.format(DateTimeFormatter.ofPattern("dd/MM/yyyy H:mm"))
            }
        }.getOrDefault(iso)
    }

    fun saveComfort(room: ConfigDocument, property: String, min: Double, max: Double) = task("Enregistrement de la plage…") {
        require(min < max) { "La valeur basse doit être inférieure à la valeur haute." }
        val home = state.home ?: error("Foyer indisponible.")
        val data = JSONObject(room.data.toString())
        val comfort = data.optJSONObject("comfort") ?: JSONObject()
        comfort.put(property, JSONObject().put("min", min).put("max", max))
        data.put("comfort", comfort)
        cache.saveLocal(home.id, "room", data, room.id)
        active?.let { cache.sync(it, home.id) }
        update { it.copy(config = cache.list(home.id), message = "Plage de confort enregistrée.") }
    }

    fun openJoin() {
        val generation = ++joinGeneration
        update { it.copy(joinRemaining = 60, joinedDevice = null, message = "Ouverture de l’association…") }
        joinWorker.execute {
            try {
                require(local.reachable()) { "L’association nécessite le Pi sur le Wi-Fi du foyer." }
                val before = local.devices(local.home().id).mapTo(mutableSetOf()) { it.id }
                local.openDeviceJoin()
                val deadline = android.os.SystemClock.elapsedRealtime() + 60_000L
                var nextPoll = 0L
                while (true) {
                    if (generation != joinGeneration) return@execute
                    val now = android.os.SystemClock.elapsedRealtime()
                    val remaining = ((deadline - now + 999) / 1000).toInt().coerceAtLeast(0)
                    if (remaining == 0) break
                    update { it.copy(joinRemaining = remaining, message = null) }
                    if (now >= nextPoll) {
                        val current = local.devices(local.home().id)
                        val added = current.firstOrNull { it.id !in before }
                        if (added != null) {
                            update { it.copy(joinRemaining = 0, joinedDevice = added.name,
                                message = "${added.name} a rejoint le réseau Zigbee.") }
                            refresh()
                            return@execute
                        }
                        nextPoll = android.os.SystemClock.elapsedRealtime() + 3_000L
                    }
                    Thread.sleep(500)
                }
                update { it.copy(joinRemaining = 0, message = "Aucun nouvel appareil détecté. Réessayez après sa remise à zéro.") }
            } catch (error: Exception) {
                update { it.copy(joinRemaining = 0, message = error.message ?: "Association impossible.") }
            }
        }
    }

    fun dismissJoin() {
        joinGeneration++
        update { it.copy(joinRemaining = 0, message = "La fenêtre Zigbee se refermera automatiquement après 60 secondes.") }
    }

    fun importRooms() = task("Création des pièces…") {
        val home = state.home ?: error("Foyer indisponible.")
        val existing = cache.list(home.id, "room").map { it.data.optString("name") }.toSet()
        val templates = listOf(
            "Salle de bains" to listOf(19 to 6, 46 to 6, 46 to 25, 19 to 25),
            "Chambre" to listOf(48 to 6, 77 to 6, 77 to 39, 41 to 39, 41 to 27, 48 to 27),
            "Entrée" to listOf(19 to 27, 39 to 27, 39 to 39, 19 to 39),
            "Séjour-cuisine" to listOf(19 to 41, 65 to 41, 65 to 69, 19 to 69),
            "Terrasse" to listOf(67 to 41, 91 to 41, 91 to 69, 67 to 69)
        )
        templates.filter { it.first !in existing }.forEach { (name, points) ->
            val polygon = JSONArray().apply { points.forEach { (x, y) -> put(JSONArray().put(x).put(y)) } }
            cache.saveLocal(home.id, "room", JSONObject().put("name", name).put("polygon", polygon))
        }
        runCatching { active?.let { cache.sync(it, home.id) } }
        update { it.copy(config = cache.list(home.id), message = "Les pièces du plan sont prêtes.") }
    }

    fun placeDevice(device: Device, role: String, roomId: String, x: Double, y: Double) = task("Placement…") {
        val home = state.home ?: error("Foyer indisponible.")
        val previous = cache.list(home.id, "assignment").firstOrNull { it.data.optString("deviceId") == device.id }
        val data = JSONObject(previous?.data?.toString() ?: "{}")
            .put("deviceId", device.id).put("roomId", roomId).put("role", role)
            // Même format que le web (PlanPage) : x / y dans le repère 100 × 80,2.
            .put("x", x).put("y", y)
        data.remove("position")
        cache.saveLocal(home.id, "assignment", data, previous?.id)
        runCatching { active?.let { cache.sync(it, home.id) } }
        update { it.copy(config = cache.list(home.id), message = "${device.name} placé sur le plan.") }
    }

    /** Met à jour le rôle d’affectation (création minimale si aucune pièce n’est encore liée). */
    fun setDeviceRole(deviceId: String, role: String) = task("Mise à jour du type…") {
        val home = state.home ?: error("Foyer indisponible.")
        require(role in fr.homedomotic.mobile.device.DeviceRoles.options) { "Rôle d'appareil invalide." }
        val previous = cache.list(home.id, "assignment").firstOrNull {
            !it.deleted && it.data.optString("deviceId") == deviceId
        }
        val rooms = cache.list(home.id, "room").filter { !it.deleted }
        val data = if (previous != null) {
            JSONObject(previous.data.toString()).put("role", role)
        } else {
            val roomId = rooms.firstOrNull()?.id
                ?: error("Créez d’abord une pièce sur le plan pour classer cet appareil.")
            JSONObject().put("deviceId", deviceId).put("roomId", roomId).put("role", role)
        }
        cache.saveLocal(home.id, "assignment", data, previous?.id)
        runCatching { active?.let { cache.sync(it, home.id) } }
        val message = if (role == "remote") "Appareil masqué de l’accueil." else "Type d’appareil mis à jour."
        update { it.copy(config = cache.list(home.id), message = message) }
    }

    fun duplicateScenario(item: ConfigDocument) = task("Duplication du scénario…") {
        val home = state.home ?: error("Foyer indisponible.")
        val copy = JSONObject(item.data.toString())
        val name = copy.optString("name", "Scénario").trim().ifBlank { "Scénario" }
        copy.put("name", "$name (copie)")
        copy.put("enabled", false)
        ScenarioDraftValidator.validate(copy)
        cache.saveLocal(home.id, "automation", copy, null)
        active?.let { cache.sync(it, home.id) }
        update { it.copy(config = cache.list(home.id), message = "Scénario dupliqué.") }
    }

    fun loadMetrics(device: Device, hours: Int) = task("Chargement des mesures…") {
        val (api, home) = backend()
        val rows = api.metricHours(home.id, device.id, hours)
        update { it.copy(metricDevice = device.id, metricRange = hours, metricHours = rows, message = null) }
    }

    /** Historique puissance prise + Linky (fond), sans toucher à l’écran Mesures. */
    fun fetchPlugConsumption(
        plugId: String,
        linkyId: String?,
        hours: Int,
        onResult: (List<MetricHour>, List<MetricHour>) -> Unit,
    ) {
        worker.execute {
            try {
                val (api, home) = backend()
                val plug = api.metricHours(home.id, plugId, hours)
                val house = if (!linkyId.isNullOrBlank()) api.metricHours(home.id, linkyId, hours) else emptyList()
                main.post { onResult(plug, house) }
            } catch (_: Exception) {
                main.post { onResult(emptyList(), emptyList()) }
            }
        }
    }

    fun fetchEnergyPlugs(
        hours: Int,
        houseKwh: Double,
        linkyId: String?,
        onResult: (JSONObject?) -> Unit,
    ) {
        worker.execute {
            try {
                require(local.reachable()) { "Répartition prises : Wi‑Fi du foyer requis." }
                val body = local.energyPlugs(hours, houseKwh, linkyId)
                main.post { onResult(body) }
            } catch (_: Exception) {
                main.post { onResult(null) }
            }
        }
    }

    fun loadEnergy(deviceId: String, days: Int?, last24h: Boolean, label: String) = task("Chargement énergie…") {
        try {
            require(local.reachable()) { "L’énergie Linky nécessite le Pi sur le Wi-Fi du foyer." }
            update { it.copy(energyBusy = true) }
            val zone = ZoneId.of("Europe/Berlin")
            val since = if (last24h) Instant.now().minusSeconds(24 * 3600)
            else LocalDate.now(zone).minusDays((days ?: 1).toLong() - 1L).atStartOfDay(zone).toInstant()
            val points = local.linky(deviceId, since.toString())
            update {
                it.copy(
                    energyDeviceId = deviceId,
                    energyPoints = points,
                    energyRangeLabel = label,
                    message = null
                )
            }
        } finally {
            update { it.copy(energyBusy = false) }
        }
    }

    fun saveTempoPrices(prices: Map<String, Double>, subscriptionMonthly: Double) = task("Enregistrement des prix Tempo…") {
        require(prices.values.all { it in 0.0..10.0 }) { "Prix Tempo hors plage (0–10 €/kWh)." }
        require(subscriptionMonthly in 0.0..200.0) { "Abonnement Tempo hors plage (0–200 €/mois)." }
        val home = state.home ?: error("Foyer indisponible.")
        val previous = state.config.firstOrNull { it.kind == "settings" && !it.deleted }
        val data = JSONObject(previous?.data?.toString() ?: "{}")
        val tempo = JSONObject()
        TempoTariff.defaultPrices.keys.forEach { key ->
            tempo.put(key, prices[key] ?: TempoTariff.defaultPrices.getValue(key))
        }
        data.put("tempoPrices", tempo)
        data.put("tempoSubscriptionMonthly", subscriptionMonthly)
        cache.saveLocal(home.id, "settings", data, previous?.id)
        active?.let { cache.sync(it, home.id) }
        update { it.copy(config = cache.list(home.id), message = "Prix et abonnement Tempo enregistrés.") }
    }

    fun saveWakeUp(settings: WakeUpSettings) = task("Enregistrement du mode nuit…") {
        settings.error()?.let { error(it) }
        val home = state.home ?: error("Foyer indisponible.")
        val previous = state.config.firstOrNull { it.kind == "settings" && !it.deleted }
        val data = JSONObject(previous?.data?.toString() ?: "{}").put("wakeUp", settings.toJson())
        cache.saveLocal(home.id, "settings", data, previous?.id)
        active?.let { cache.sync(it, home.id) }
        update { it.copy(config = cache.list(home.id), message = "Réglages du mode nuit enregistrés.") }
    }

    fun close() { joinGeneration++; worker.shutdownNow(); joinWorker.shutdownNow(); commandWorker.shutdownNow() }
}

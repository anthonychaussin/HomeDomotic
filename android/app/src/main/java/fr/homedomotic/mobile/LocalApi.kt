package fr.homedomotic.mobile

import android.content.Context
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import org.json.JSONArray
import org.json.JSONObject
import java.net.URL
import java.net.URLEncoder
import java.security.KeyStore
import java.security.MessageDigest
import java.security.cert.X509Certificate
import java.util.UUID
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec
import javax.net.ssl.HttpsURLConnection
import javax.net.ssl.SSLContext
import javax.net.ssl.TrustManager
import javax.net.ssl.X509TrustManager

class LocalApi(private val context: Context) : MobileApi {
    private val prefs = context.getSharedPreferences("local-pairing", Context.MODE_PRIVATE)
    private val relay = RelayAccess(prefs)
    private var endpoint: String? = null
    private var endpointNetwork: android.net.Network? = null
    // Wi-Fi sur lequel le Pi n'a pas répondu : le relais est utilisé pendant LAN_RETRY_MS avant un nouvel essai.
    private var lanMissOn: android.net.Network? = null
    private var lanMissAt = 0L
    private var relayEnrollTried = false
    private var fingerprint: String? = prefs.getString("fingerprint", null)
    private var token: String? = loadToken()
    private val commands = ArrayDeque<String>()
    private var simulation: JSONObject? = null

    fun isPaired() = token != null && fingerprint != null
    private fun wifiNetwork(): android.net.Network? {
        val manager = context.getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager
        return manager.allNetworks.firstOrNull { network ->
            manager.getNetworkCapabilities(network)?.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) == true
        }
    }
    fun isWifi(): Boolean = wifiNetwork() != null

    /** Réseau local d'abord ; relais si le téléphone est hors du Wi-Fi du foyer et que l'accès à distance est prêt. */
    private fun useRelay(): Boolean {
        if (!relay.isReady()) return false
        val wifi = wifiNetwork() ?: return true
        if (wifi == lanMissOn && android.os.SystemClock.elapsedRealtime() - lanMissAt < LAN_RETRY_MS) return true
        return runCatching { discover() }.isFailure.also { if (it) markLanMiss(wifi) }
    }
    private fun markLanMiss(wifi: android.net.Network?) {
        lanMissOn = wifi
        lanMissAt = android.os.SystemClock.elapsedRealtime()
    }

    /** Demande au Pi, sur le réseau local, le certificat d'accès à distance. Sans effet si le Pi n'a pas de relais. */
    private fun enrollRelay() {
        if (relay.isReady() || relayEnrollTried) return
        relayEnrollTried = true
        runCatching {
            relay.save(JSONObject(call("POST", "/api/mobile/relay/enroll", JSONObject().put("publicKey", relay.newPublicKey()))))
        }
    }

    fun discover(): String {
        val wifi = requireNotNull(wifiNetwork()) { "Connexion Wi-Fi requise pour joindre le Pi." }
        if (endpointNetwork != wifi) { endpoint = null; endpointNetwork = wifi }
        endpoint?.let { return it }
        return PiDiscovery.find(wifi)?.also { endpoint = it } ?: error("Pi HomeDomotic introuvable sur ce Wi-Fi.")
    }

    fun pair(code: String, displayedFingerprint: String): Home {
        require(Regex("[0-9]{8}").matches(code)) { "Code à 8 chiffres requis." }
        val expected = displayedFingerprint.replace(":", "").uppercase()
        require(Regex("[0-9A-F]{64}").matches(expected)) { "Empreinte SHA-256 invalide." }
        relay.clear(); relayEnrollTried = false
        discover()
        fingerprint = expected
        try {
            val answer = JSONObject(call("POST", "/api/mobile/pair/claim", JSONObject().put("code", code), false))
            token = answer.getString("token")
            saveToken(requireNotNull(token))
            prefs.edit().putString("fingerprint", expected).apply()
            return home()
        } catch (error: Exception) { fingerprint = prefs.getString("fingerprint", null); throw error }
    }

    fun home(): Home {
        val json = JSONObject(call("GET", "/api/mobile/home"))
        return Home(json.getString("id"), json.getString("name"))
    }

    /** Pi joignable, directement sur le Wi-Fi du foyer ou par le relais. */
    fun reachable(): Boolean {
        if (!isPaired() || (!isWifi() && !relay.isReady())) return false
        // Second essai : un échec sur le Wi-Fi fait passer l'appel suivant par le relais.
        val found = runCatching { home() }.recoverCatching { if (relay.isReady()) home() else throw it }.isSuccess
        if (found) enrollRelay()
        return found
    }

    override fun devices(homeId: String): List<Device> = JSONArray(call("GET", "/api/devices")).let { rows ->
        (0 until rows.length()).map { i -> rows.getJSONObject(i).let {
            val stateText = when (val raw = it.opt("state")) {
                is JSONObject -> raw.toString()
                is String -> raw
                else -> "{}"
            }
            Device(it.getString("id"), it.getString("name"), stateText, it.optString("availability", "unknown"),
                it.optBoolean("powerProbablyCut"), it.optBoolean("stateFresh", true), it.optJSONArray("capabilities") ?: JSONArray(),
                it.optString("discoveredTypeId").ifBlank { null },
                it.optBoolean("needsReview"))
        } }
    }
    override fun send(homeId: String, deviceId: String, property: String, value: Any) {
        call("POST", "/api/actions", JSONObject().put("deviceId", deviceId).put("property", property).put("value", value))
        commands.addFirst("$deviceId.$property : publié vers MQTT")
        while (commands.size > 5) commands.removeLast()
    }
    fun renameDevice(deviceId: String, name: String) {
        call("PUT", "/api/devices/${URLEncoder.encode(deviceId, "UTF-8")}/name", JSONObject().put("name", name))
    }
    fun deleteDevice(deviceId: String) {
        call("DELETE", "/api/devices/${URLEncoder.encode(deviceId, "UTF-8")}")
    }
    fun runScenario(scenario: ConfigDocument, requestId: String): JSONObject = JSONObject(call("POST",
        "/api/automations/${scenario.id}/run", JSONObject().put("requestId", requestId)
            .put("expectedEditedAt", scenario.editedAt)))
    fun liveRun(eventKey: String): JSONObject? = runCatching {
        JSONObject(call("GET", "/api/runs/live/${java.net.URLEncoder.encode(eventKey, "UTF-8")}"))
    }.getOrNull()
    fun automationHistory(id: String): JSONObject =
        JSONObject(call("GET", "/api/automations/${URLEncoder.encode(id, "UTF-8")}/history"))
    fun liveRuns(): JSONArray = runCatching { JSONArray(call("GET", "/api/runs/live")) }.getOrElse { JSONArray() }
    fun decisions(limit: Int = 40): JSONArray = JSONArray(call("GET", "/api/decisions?limit=$limit"))
    fun runs(limit: Int = 40): JSONArray = JSONArray(call("GET", "/api/runs")).also { /* server returns full list; client slices */ }
    fun healthDevices(): JSONObject = JSONObject(call("GET", "/api/health/devices"))
    fun backupExport(): JSONObject = JSONObject(call("GET", "/api/backup/config"))
    fun backupRestore(body: JSONObject): JSONObject = JSONObject(call("POST", "/api/backup/config", body))

    override fun recentCommands(homeId: String): List<String> = commands.toList()
    override fun history(homeId: String, deviceId: String): List<String> {
        val id = URLEncoder.encode(deviceId, "UTF-8")
        val rows = JSONArray(call("GET", "/api/devices/$id/history?hours=168"))
        val formatter = java.time.format.DateTimeFormatter.ofPattern("dd/MM HH:mm")
            .withZone(java.time.ZoneId.of("Europe/Berlin"))
        return (0 until rows.length()).map { i -> rows.getJSONObject(i).let {
            val whenLabel = runCatching { formatter.format(java.time.Instant.parse(it.getString("bucketStart"))) }
                .getOrElse { _ -> it.getString("bucketStart") }
            "$whenLabel · ${it.getString("property")} : ${it.optString("lastValue")} · min : ${it.optString("minValue")} · max : ${it.optString("maxValue")}"
        } }
    }
    override fun metricHours(homeId: String, deviceId: String, hours: Int): List<MetricHour> {
        require(hours in 1..720)
        val id = URLEncoder.encode(deviceId, "UTF-8")
        val rows = JSONArray(call("GET", "/api/devices/$id/history?hours=$hours"))
        return (0 until rows.length()).map { i -> rows.getJSONObject(i).let {
            MetricHour(it.getString("property"), java.time.Instant.parse(it.getString("bucketStart")),
                it.optDoubleOrNull("minValue"), it.optDoubleOrNull("maxValue"), it.optDoubleOrNull("lastValue"))
        } }
    }
    fun energyPlugs(hours: Int, houseKwh: Double, linkyId: String?): JSONObject {
        require(hours in 1..8760)
        val q = StringBuilder("/api/energy/plugs?hours=$hours&houseKwh=$houseKwh&stack=false")
        if (!linkyId.isNullOrBlank()) q.append("&linkyId=").append(URLEncoder.encode(linkyId, "UTF-8"))
        return JSONObject(call("GET", q.toString()))
    }

    fun linky(deviceId: String, sinceIso: String): List<LinkyPoint> {
        val id = URLEncoder.encode(deviceId, "UTF-8")
        val since = URLEncoder.encode(sinceIso, "UTF-8")
        val rows = JSONArray(call("GET", "/api/devices/$id/linky?since=$since"))
        return (0 until rows.length()).map { i -> rows.getJSONObject(i).let {
            LinkyPoint(
                java.time.Instant.parse(it.getString("hour")),
                it.getString("property"),
                java.time.Instant.parse(it.getString("start")),
                java.time.Instant.parse(it.getString("end")),
                it.getDouble("first"), it.getDouble("last"),
                it.getDouble("minimum"), it.getDouble("maximum"),
                it.getDouble("average"), it.getLong("samples")
            )
        } }
    }
    fun openDeviceJoin() {
        val status = JSONObject(call("GET", "/api/status"))
        require(status.optBoolean("mqttConnected")) { "Le réseau Zigbee du Pi est indisponible." }
        call("POST", "/api/pair", JSONObject().put("seconds", 60))
    }
    override fun configItems(homeId: String): List<ConfigDocument> = JSONArray(call("GET", "/api/mobile/config")).let { rows ->
        (0 until rows.length()).map { i -> rows.getJSONObject(i).let {
            ConfigDocument(it.getString("id"), it.getString("kind"), it.getJSONObject("data"),
                it.getString("editedAt"), it.getBoolean("deleted"), it.getString("origin"))
        } }
    }
    override fun upsertConfig(homeId: String, item: ConfigDocument) {
        val body = JSONObject().put("id", item.id).put("kind", item.kind).put("data", item.data)
            .put("editedAt", item.editedAt).put("deleted", item.deleted).put("origin", item.origin)
        call("PUT", "/api/mobile/config/${item.id}", body)
    }
    override fun presets(): List<PresetDocument> = JSONArray(call("GET", "/api/presets")).let { rows ->
        (0 until rows.length()).map { i -> rows.getJSONObject(i).let {
            PresetDocument(it.getString("id"), it.getString("title"), it.getString("description"),
                it.getJSONArray("parameters"), it.getJSONObject("template"))
        } }
    }
    override fun facts(homeId: String): Map<String, Any> = JSONArray(call("GET", "/api/facts")).let { rows ->
        (0 until rows.length()).associate { i -> rows.getJSONObject(i).let { it.getString("key") to it.get("value") } }
    }
    override fun requestSimulation(homeId: String, scenario: JSONObject, event: JSONObject): String {
        val result = JSONObject(call("POST", "/api/simulate", JSONObject().put("scenario", scenario).put("event", event)))
        simulation = JSONObject().put("status", "done").put("result", result)
        return UUID.randomUUID().toString()
    }
    override fun simulationResult(id: String): JSONObject? = simulation

    private fun call(method: String, path: String, body: JSONObject? = null, authenticated: Boolean = true): String {
        val viaRelay = authenticated && useRelay() // L'association initiale reste réservée au réseau local.
        val connection = if (viaRelay) relay.open(path) else {
            val base = discover()
            val network = wifiNetwork() ?: error("Wi-Fi indisponible.")
            (network.openConnection(URL(base + path)) as HttpsURLConnection).apply {
                sslSocketFactory = pinnedTls()
                hostnameVerifier = javax.net.ssl.HostnameVerifier { _, _ -> true } // The certificate is pinned below.
            }
        }
        try {
            connection.requestMethod = method
            connection.connectTimeout = if (viaRelay) 8000 else 3000
            connection.readTimeout = if (viaRelay) 15000 else 5000
            connection.setRequestProperty("Accept", "application/json")
            if (authenticated) connection.setRequestProperty("X-Local-Token", token ?: error("Association locale requise."))
            if (body != null) {
                connection.doOutput = true
                connection.setRequestProperty("Content-Type", "application/json")
                connection.outputStream.use { it.write(body.toString().toByteArray()) }
            }
            val status = connection.responseCode
            val content = (if (status in 200..299) connection.inputStream else connection.errorStream)
                ?.bufferedReader()?.use { it.readText() } ?: ""
            if (status !in 200..299) {
                val detail = content.trim().take(160).ifBlank { "sans détail" }
                error("Erreur du Pi : HTTP $status — $detail")
            }
            return content
        } catch (error: Exception) {
            if (!viaRelay) { endpoint = null; if (error is java.io.IOException) markLanMiss(wifiNetwork()) }
            throw error
        }
        finally { connection.disconnect() }
    }

    private fun pinnedTls(): javax.net.ssl.SSLSocketFactory {
        val expected = requireNotNull(fingerprint) { "Empreinte du Pi requise." }
        val trust = object : X509TrustManager {
            override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
            override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String) {}
            override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String) {
                val actual = MessageDigest.getInstance("SHA-256").digest(chain.first().encoded)
                    .joinToString("") { "%02X".format(it.toInt() and 0xff) }
                require(actual == expected) { "Empreinte du certificat du Pi différente." }
            }
        }
        return SSLContext.getInstance("TLS").apply { init(null, arrayOf<TrustManager>(trust), null) }.socketFactory
    }

    private companion object { const val LAN_RETRY_MS = 60_000L }

    private fun secretKey(): SecretKey {
        val store = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (store.getKey("homedomotic-local", null) as? SecretKey)?.let { return it }
        return KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore").apply {
            init(KeyGenParameterSpec.Builder("homedomotic-local", KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM).setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE).build())
        }.generateKey()
    }
    private fun saveToken(value: String) {
        val cipher = Cipher.getInstance("AES/GCM/NoPadding").apply { init(Cipher.ENCRYPT_MODE, secretKey()) }
        val bytes = cipher.iv + cipher.doFinal(value.toByteArray())
        prefs.edit().putString("token", Base64.encodeToString(bytes, Base64.NO_WRAP)).apply()
    }
    private fun loadToken(): String? = runCatching {
        val bytes = Base64.decode(prefs.getString("token", null) ?: return null, Base64.NO_WRAP)
        val cipher = Cipher.getInstance("AES/GCM/NoPadding").apply {
            init(Cipher.DECRYPT_MODE, secretKey(), GCMParameterSpec(128, bytes.copyOfRange(0, 12)))
        }
        String(cipher.doFinal(bytes.copyOfRange(12, bytes.size)))
    }.getOrNull()
}

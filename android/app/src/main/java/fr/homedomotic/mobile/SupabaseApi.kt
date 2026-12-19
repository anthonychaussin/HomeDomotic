package fr.homedomotic.mobile

import android.content.Context
import org.json.JSONArray
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder

data class Home(val id: String, val name: String)
data class Device(val id: String, val name: String, val state: String,
    val availability: String = "unknown", val powerProbablyCut: Boolean = false, val stateFresh: Boolean = true,
    val capabilities: JSONArray = JSONArray(),
    val discoveredTypeId: String? = null,
    val needsReview: Boolean = false)
data class ConfigDocument(val id: String,val kind: String,val data: JSONObject,val editedAt: String,val deleted: Boolean,val origin: String)
data class PresetDocument(val id: String,val title: String,val description: String,val parameters: JSONArray,val template: JSONObject)

/** La clé publique identifie l'app ; l'accès aux lignes est limité par Auth + RLS. */
class SupabaseApi(context: Context) : MobileApi {
    companion object {
        /** Relais Supabase optionnel : sans adresse dans mobile-config.properties, l'app ne s'y connecte jamais. */
        val configured = BuildConfig.SUPABASE_URL.startsWith("https://") && !BuildConfig.SUPABASE_URL.contains("YOUR_PROJECT")
        const val AUTH_REDIRECT = "fr.homedomotic.mobile://auth"
        @Volatile private var shared: SupabaseApi? = null
        /** Instance unique du process : app, widget et tuile partagent la même session (jetons tournants). */
        fun shared(context: Context): SupabaseApi =
            shared ?: synchronized(this) { shared ?: SupabaseApi(context.applicationContext).also { shared = it } }
    }
    private val base = BuildConfig.SUPABASE_URL.trimEnd('/')
    private val key = BuildConfig.SUPABASE_PUBLISHABLE_KEY
    private var accessToken: String? = null
    private var refreshToken: String? = null
    private val sessionStore = SessionStore(context)
    init { if (configured) refreshToken = sessionStore.load() else sessionStore.clear() }
    fun hasSession(): Boolean = accessToken != null
    fun canRestoreSession(): Boolean = refreshToken != null
    fun signOut() { accessToken = null; refreshToken = null; sessionStore.clear() }

    fun restoreSession(): Boolean {
        if (!configured) return false
        if (accessToken != null) return true
        // Une autre instance (outils avancés) a pu faire tourner le jeton : relire le stockage.
        refreshToken = sessionStore.load() ?: refreshToken
        val refresh = refreshToken ?: return false
        val result = raw("POST", "auth/v1/token?grant_type=refresh_token",
            JSONObject().put("refresh_token", refresh), false, null)
        if (result.first in 200..299) { saveSession(JSONObject(result.second)); return true }
        if (result.first == 400 || result.first == 401) signOut()
        else error("Service Supabase indisponible : HTTP ${result.first}")
        return false
    }

    fun signIn(email: String, password: String) {
        require(!base.contains("YOUR_PROJECT") && !key.contains("REPLACE_ME")) {
            "Configurer android/mobile-config.properties avant la compilation."
        }
        val payload = JSONObject().put("email", email).put("password", password)
        saveSession(JSONObject(call("POST", "auth/v1/token?grant_type=password", payload, false)))
    }

    fun requestPasswordReset(email: String) {
        require(email.isNotBlank()) { "Saisir votre adresse e-mail." }
        call("POST", "auth/v1/recover?redirect_to=${URLEncoder.encode(AUTH_REDIRECT, "UTF-8")}",
            JSONObject().put("email", email.trim()), false)
    }

    fun acceptEmailSession(access: String, refresh: String) {
        require(configured) { "Relais Supabase non configuré." }
        require(access.isNotBlank() && refresh.isNotBlank()) { "Lien de connexion incomplet." }
        saveSession(JSONObject().put("access_token", access).put("refresh_token", refresh))
    }

    fun setPassword(password: String) {
        require(password.length >= 8) { "Le mot de passe doit contenir au moins 8 caractères." }
        call("PUT", "auth/v1/user", JSONObject().put("password", password))
    }

    fun firstHome(): Home {
        val rows = JSONArray(call("GET", "rest/v1/homes?select=id,name&limit=1"))
        require(rows.length() > 0) { "Aucun foyer associé à cet utilisateur." }
        return rows.getJSONObject(0).let { Home(it.getString("id"), it.getString("name")) }
    }

    override fun devices(homeId: String): List<Device> {
        val basePath = "rest/v1/devices?home_id=eq.$homeId&select=id,name,state,availability,power_probably_cut,state_fresh"
        val rows = JSONArray(runCatching { call("GET", "$basePath,capabilities&order=name") }
            .getOrElse { error -> if (error.message?.contains("capabilities") == true) call("GET", "$basePath&order=name") else throw error })
        return (0 until rows.length()).map { index ->
            rows.getJSONObject(index).let { Device(it.getString("id"), it.getString("name"), it.getJSONObject("state").toString(2),
                it.optString("availability", "unknown"), it.optBoolean("power_probably_cut"), it.optBoolean("state_fresh", true), it.optJSONArray("capabilities") ?: JSONArray()) }
        }
    }

    override fun send(homeId: String, deviceId: String, property: String, value: Any) {
        val payload = JSONObject().put("home_id", homeId).put("device_id", deviceId)
            .put("property", property).put("value", value)
        call("POST", "rest/v1/commands", payload)
    }

    override fun recentCommands(homeId: String): List<String> {
        val rows = JSONArray(call("GET", "rest/v1/commands?home_id=eq.$homeId&select=device_id,property,status,error&order=created_at.desc&limit=5"))
        return (0 until rows.length()).map { index ->
            rows.getJSONObject(index).let {
                "${it.getString("device_id")}.${it.getString("property")} : ${it.getString("status")}" +
                    (if (it.isNull("error")) "" else " — ${it.getString("error")}")
            }
        }
    }

    override fun history(homeId: String, deviceId: String): List<String> {
        val encoded = URLEncoder.encode(deviceId, "UTF-8")
        val rows = JSONArray(call("GET", "rest/v1/metric_hourly?home_id=eq.$homeId&device_id=eq.$encoded&select=property,bucket_start,min_value,max_value,last_value,activation_count&order=bucket_start.desc&limit=100"))
        val formatter = java.time.format.DateTimeFormatter.ofPattern("dd/MM HH:mm")
            .withZone(java.time.ZoneId.of("Europe/Berlin"))
        return (0 until rows.length()).map { index ->
            rows.getJSONObject(index).let {
                val property = it.getString("property")
                val last = if (property in listOf("occupancy", "tamper", "battery_low")) {
                    if (it.optDouble("last_value") > 0) "oui" else "non"
                } else it.optString("last_value")
                val extra = if (property == "occupancy") " · détections : ${it.optLong("activation_count")}" else
                    " · min : ${it.optString("min_value")} · max : ${it.optString("max_value")}"
                val whenLabel = runCatching { formatter.format(java.time.Instant.parse(it.getString("bucket_start"))) }
                    .getOrElse { _ -> it.getString("bucket_start") }
                "$whenLabel · $property : $last$extra"
            }
        }
    }

    override fun metricHours(homeId: String, deviceId: String, hours: Int): List<MetricHour> {
        require(hours in 1..720)
        val from = java.time.Instant.now().minusSeconds(hours * 3600L)
        val encoded = URLEncoder.encode(deviceId, "UTF-8")
        return listOf("temperature", "humidity", "illuminance").flatMap { property ->
            val rows = JSONArray(call("GET", "rest/v1/metric_hourly?home_id=eq.$homeId&device_id=eq.$encoded" +
                "&property=eq.$property&bucket_start=gte.${URLEncoder.encode(from.toString(), "UTF-8")}" +
                "&select=property,bucket_start,min_value,max_value,last_value&order=bucket_start.asc&limit=720"))
            (0 until rows.length()).map { i -> rows.getJSONObject(i).let {
                MetricHour(it.getString("property"), java.time.Instant.parse(it.getString("bucket_start")),
                    it.optDoubleOrNull("min_value"), it.optDoubleOrNull("max_value"), it.optDoubleOrNull("last_value"))
            } }
        }
    }

    override fun configItems(homeId: String): List<ConfigDocument> {
        val rows=JSONArray(call("GET","rest/v1/config_items?home_id=eq.$homeId&select=id,kind,data,edited_at,deleted,origin"))
        return (0 until rows.length()).map { i -> rows.getJSONObject(i).let {
            ConfigDocument(it.getString("id"),it.getString("kind"),it.getJSONObject("data"),
                it.getString("edited_at"),it.getBoolean("deleted"),it.getString("origin"))
        }}
    }

    override fun upsertConfig(homeId: String, item: ConfigDocument) {
        val body=JSONObject().put("home_id",homeId).put("id",item.id).put("kind",item.kind)
            .put("data",item.data).put("edited_at",item.editedAt).put("deleted",item.deleted).put("origin",item.origin)
        call("POST","rest/v1/config_items?on_conflict=home_id,id",body,true,"resolution=merge-duplicates,return=minimal")
    }
    fun runScenario(homeId: String, scenario: ConfigDocument, requestId: String) {
        val body = JSONObject().put("id", requestId).put("home_id", homeId)
            .put("scenario_id", scenario.id).put("expected_edited_at", scenario.editedAt)
        call("POST", "rest/v1/scenario_run_requests", body)
    }
    fun scenarioRuns(homeId: String): List<JSONObject> {
        val rows = JSONArray(call("GET", "rest/v1/scenario_run_requests?home_id=eq.$homeId&select=id,scenario_id,status,error,created_at&order=created_at.desc&limit=30"))
        return (0 until rows.length()).map { rows.getJSONObject(it) }
    }
    fun cancelScenarioRun(id: String) {
        call("PATCH", "rest/v1/scenario_run_requests?id=eq.$id&status=eq.pending",
            JSONObject().put("status", "cancelled"))
    }

    override fun presets(): List<PresetDocument> {
        val rows=JSONArray(call("GET","rest/v1/presets?select=id,title,description,parameters,template&order=title"))
        return (0 until rows.length()).map { i -> rows.getJSONObject(i).let {
            PresetDocument(it.getString("id"),it.getString("title"),it.getString("description"),
                it.getJSONArray("parameters"),it.getJSONObject("template"))
        }}
    }

    override fun facts(homeId: String): Map<String,Any> {
        val rows=JSONArray(call("GET","rest/v1/runtime_facts?home_id=eq.$homeId&select=key,value"))
        return (0 until rows.length()).associate { i -> rows.getJSONObject(i).let { it.getString("key") to it.get("value") } }
    }

    override fun requestSimulation(homeId: String, scenario: JSONObject, event: JSONObject): String {
        val body=JSONObject().put("home_id",homeId).put("scenario",scenario).put("event",event)
        val response=call("POST","rest/v1/simulation_requests?select=id",body,true,"return=representation")
        return JSONArray(response).getJSONObject(0).getString("id")
    }

    override fun simulationResult(id: String): JSONObject? {
        val response=JSONArray(call("GET","rest/v1/simulation_requests?id=eq.$id&select=status,result"))
        return if(response.length()>0)response.getJSONObject(0) else null
    }

    private fun saveSession(response: JSONObject) {
        accessToken = response.getString("access_token")
        refreshToken = response.optString("refresh_token").takeIf { it.isNotBlank() }
        refreshToken?.let(sessionStore::save)
    }

    private fun call(method: String, path: String, body: JSONObject? = null, authenticated: Boolean = true, prefer: String? = null): String {
        var response = raw(method, path, body, authenticated,prefer)
        if (response.first == 401 && authenticated && refreshToken != null) {
            val refreshed = raw("POST", "auth/v1/token?grant_type=refresh_token", JSONObject().put("refresh_token", refreshToken), false,null)
            if (refreshed.first in 200..299) {
                saveSession(JSONObject(refreshed.second))
                response = raw(method, path, body, true,prefer)
            } else if (refreshed.first == 400 || refreshed.first == 401) signOut()
        }
        if (response.first !in 200..299) {
            val message = runCatching { JSONObject(response.second).optString("message") }.getOrNull()
            throw IllegalStateException(message?.takeIf { it.isNotBlank() } ?: "Erreur HTTP ${response.first}")
        }
        return response.second
    }

    private fun raw(method: String, path: String, body: JSONObject?, authenticated: Boolean, prefer: String?): Pair<Int, String> {
        val connection = URL("$base/$path").openConnection() as HttpURLConnection
        try {
            connection.requestMethod = method
            connection.connectTimeout = 10_000
            connection.readTimeout = 10_000
            connection.setRequestProperty("apikey", key)
            connection.setRequestProperty("Accept", "application/json")
            if(prefer!=null)connection.setRequestProperty("Prefer",prefer)
            if (authenticated) connection.setRequestProperty("Authorization", "Bearer ${accessToken ?: error("Connexion requise")}")
            if (body != null) {
                connection.doOutput = true
                connection.setRequestProperty("Content-Type", "application/json")
                connection.outputStream.use { it.write(body.toString().toByteArray(Charsets.UTF_8)) }
            }
            val code = connection.responseCode
            val stream = if (code in 200..299) connection.inputStream else connection.errorStream
            return code to (stream?.bufferedReader()?.use { it.readText() } ?: "")
        } finally {
            connection.disconnect()
        }
    }
}

internal fun JSONObject.optDoubleOrNull(key: String): Double? =
    if (isNull(key) || !has(key)) null else optDouble(key).takeUnless { it.isNaN() }

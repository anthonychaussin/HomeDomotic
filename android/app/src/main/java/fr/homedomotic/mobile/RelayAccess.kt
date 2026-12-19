package fr.homedomotic.mobile

import android.content.SharedPreferences
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import org.json.JSONObject
import java.net.Socket
import java.net.URL
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.Principal
import java.security.PrivateKey
import java.security.cert.CertificateFactory
import java.security.cert.X509Certificate
import java.security.spec.ECGenParameterSpec
import javax.net.ssl.HttpsURLConnection
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLEngine
import javax.net.ssl.SSLSocketFactory
import javax.net.ssl.X509ExtendedKeyManager

/**
 * Accès au Pi hors du Wi-Fi du foyer, par le relais. La clé privée est créée dans l'Android Keystore et n'en sort
 * jamais ; le Pi signe la clé publique pendant que le téléphone est sur le réseau local.
 */
internal class RelayAccess(private val prefs: SharedPreferences) {
    private var factory: Pair<String, SSLSocketFactory>? = null

    fun isReady() = prefs.contains(URL_KEY) && prefs.contains(CERTIFICATE_KEY)

    /** Clé publique (SubjectPublicKeyInfo) à faire signer par le Pi. */
    fun newPublicKey(): String {
        val pair = KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_EC, "AndroidKeyStore").apply {
            initialize(KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_SIGN)
                .setAlgorithmParameterSpec(ECGenParameterSpec("secp256r1"))
                .setDigests(KeyProperties.DIGEST_NONE, KeyProperties.DIGEST_SHA256,
                    KeyProperties.DIGEST_SHA384, KeyProperties.DIGEST_SHA512)
                .build())
        }.generateKeyPair()
        return Base64.encodeToString(pair.public.encoded, Base64.NO_WRAP)
    }

    fun save(answer: JSONObject) {
        val url = answer.getString("url")
        require(url.startsWith("https://")) { "Adresse du relais invalide." }
        prefs.edit().putString(URL_KEY, url).putString(CERTIFICATE_KEY, answer.getString("certificate")).apply()
    }

    fun clear() { prefs.edit().remove(URL_KEY).remove(CERTIFICATE_KEY).apply() }

    /** Le certificat du relais est vérifié normalement (autorités publiques et nom de domaine). */
    fun open(path: String): HttpsURLConnection {
        val url = requireNotNull(prefs.getString(URL_KEY, null)) { "Accès à distance non configuré." }
        return (URL(url + path).openConnection() as HttpsURLConnection).apply { sslSocketFactory = socketFactory() }
    }

    private fun socketFactory(): SSLSocketFactory {
        val encoded = requireNotNull(prefs.getString(CERTIFICATE_KEY, null)) { "Accès à distance non configuré." }
        factory?.let { (known, value) -> if (known == encoded) return value }
        val certificate = CertificateFactory.getInstance("X.509")
            .generateCertificate(Base64.decode(encoded, Base64.NO_WRAP).inputStream()) as X509Certificate
        val key = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }.getKey(ALIAS, null) as? PrivateKey
            ?: error("Clé d'accès à distance absente.")
        val context = SSLContext.getInstance("TLS")
        context.init(arrayOf(ClientKey(key, certificate)), null, null)
        return context.socketFactory.also { factory = encoded to it }
    }

    private class ClientKey(private val key: PrivateKey, private val certificate: X509Certificate) : X509ExtendedKeyManager() {
        override fun chooseClientAlias(keyType: Array<String>?, issuers: Array<Principal>?, socket: Socket?) = ALIAS
        override fun chooseEngineClientAlias(keyType: Array<String>?, issuers: Array<Principal>?, engine: SSLEngine?) = ALIAS
        override fun getClientAliases(keyType: String?, issuers: Array<Principal>?) = arrayOf(ALIAS)
        override fun getCertificateChain(alias: String?) = arrayOf(certificate)
        override fun getPrivateKey(alias: String?) = key
        override fun getServerAliases(keyType: String?, issuers: Array<Principal>?): Array<String>? = null
        override fun chooseServerAlias(keyType: String?, issuers: Array<Principal>?, socket: Socket?): String? = null
    }

    private companion object {
        const val ALIAS = "homedomotic-relay"
        const val URL_KEY = "relay-url"
        const val CERTIFICATE_KEY = "relay-certificate"
    }
}

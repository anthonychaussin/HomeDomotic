package fr.homedomotic.mobile

import android.net.Network
import java.io.ByteArrayOutputStream
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.SocketTimeoutException
import java.nio.ByteBuffer

/**
 * Recherche du Pi par mDNS depuis un port éphémère : le Pi répond alors directement au téléphone (RFC 6762 §6.7).
 * NsdManager attend une réponse multicast, que certaines box n'acheminent pas vers les clients Wi-Fi.
 */
internal object PiDiscovery {
    private const val SERVICE = "_homedomotic._tcp.local"
    private const val ATTEMPTS = 4

    /** Adresse HTTPS du Pi, ou null. Son certificat est vérifié ensuite par empreinte. */
    fun find(network: Network): String? = DatagramSocket().use { socket ->
        network.bindSocket(socket)
        socket.soTimeout = 1000
        val query = query()
        val buffer = ByteArray(9000)
        repeat(ATTEMPTS) {
            socket.send(DatagramPacket(query, query.size, InetAddress.getByName("224.0.0.251"), 5353))
            try {
                val answer = DatagramPacket(buffer, buffer.size)
                socket.receive(answer)
                servicePort(buffer.copyOf(answer.length))?.let { return "https://${answer.address.hostAddress}:$it" }
            } catch (_: SocketTimeoutException) { }
        }
        null
    }

    internal fun query(): ByteArray = ByteArrayOutputStream().apply {
        write(byteArrayOf(0, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0))
        SERVICE.split('.').forEach { write(it.length); write(it.toByteArray()) }
        write(byteArrayOf(0, 0, 12, 0, 1)) // Fin du nom, PTR, IN.
    }.toByteArray()

    /** Port du premier enregistrement SRV d'une réponse DNS, ou null si elle est absente ou mal formée. */
    internal fun servicePort(packet: ByteArray): Int? = runCatching {
        val data = ByteBuffer.wrap(packet)
        fun u16() = data.short.toInt() and 0xffff
        fun skip(count: Int) { data.position(data.position() + count) }
        fun skipName() {
            while (true) {
                val length = data.get().toInt() and 0xff
                if (length == 0) return
                if (length and 0xc0 == 0xc0) { skip(1); return }
                skip(length)
            }
        }
        skip(4)
        val questions = u16()
        val records = u16() + u16() + u16()
        repeat(questions) { skipName(); skip(4) }
        repeat(records) {
            skipName()
            val type = u16(); skip(6)
            val length = u16()
            if (type == 33) { skip(4); return@runCatching u16() }
            skip(length)
        }
        null
    }.getOrNull()
}

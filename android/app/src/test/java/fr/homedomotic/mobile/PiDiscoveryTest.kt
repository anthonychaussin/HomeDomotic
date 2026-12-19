package fr.homedomotic.mobile

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class PiDiscoveryTest {
    private fun bytes(vararg values: Int) = ByteArray(values.size) { values[it].toByte() }

    @Test fun readsPortFromAnswerWithCompressedNames() {
        val question = PiDiscovery.query().drop(12).toByteArray()
        val header = bytes(0, 1, 0x84, 0, 0, 1, 0, 1, 0, 0, 0, 1)
        val ptr = bytes(0xc0, 12, 0, 12, 0, 1, 0, 0, 0, 10, 0, 4, 1, 'H'.code, 0xc0, 12)
        val srv = bytes(1, 'H'.code, 0xc0, 12, 0, 33, 0, 1, 0, 0, 0, 10, 0, 7, 0, 0, 0, 0, 0x20, 0xfb, 0)
        assertEquals(8443, PiDiscovery.servicePort(header + question + ptr + srv))
        assertNull(PiDiscovery.servicePort(header + question + ptr))
    }

    @Test fun ignoresGarbage() {
        assertNull(PiDiscovery.servicePort(ByteArray(0)))
        assertNull(PiDiscovery.servicePort(ByteArray(40) { -1 }))
    }
}

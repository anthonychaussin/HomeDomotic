package fr.homedomotic.mobile

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Test

class WakeUpSettingsTest {
    @Test fun defaultsAreValid() {
        assertEquals(WakeUpSettings("05:00", "18:00", 120), WakeUpSettings.of(emptyList()))
        assertNull(WakeUpSettings().error())
    }

    @Test fun invalidRangesAreRejected() {
        assertNotNull(WakeUpSettings(from = "5h").error())
        assertNotNull(WakeUpSettings(from = "24:00").error())
        assertNotNull(WakeUpSettings(from = "19:00").error())
        assertNotNull(WakeUpSettings(minNightMinutes = 721).error())
    }

    @Test fun delaysAreReadable() =
        assertEquals(listOf("Aucun", "30 min", "1 h 30", "2 h"), listOf(0, 30, 90, 120).map(WakeUpSettings::delayLabel))
}

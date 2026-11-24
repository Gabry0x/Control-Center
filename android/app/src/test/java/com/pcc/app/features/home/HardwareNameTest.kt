package com.pcc.app.features.home

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class HardwareNameTest {
    @Test fun `vendor prefixes and marketing suffixes are removed`() {
        assertEquals("GeForce RTX 2060", shortHardwareName("NVIDIA GeForce RTX 2060"))
        assertEquals("Ryzen 5 5600G", shortHardwareName("AMD Ryzen 5 5600G with Radeon Graphics         "))
        assertEquals("Radeon Graphics", shortHardwareName("AMD Radeon(TM) Graphics"))
        assertEquals("Ryzen 9 7950X", shortHardwareName("AMD Ryzen 9 7950X 16-Core Processor"))
        assertEquals("Core i7-12700K", shortHardwareName("Intel(R) Core(TM) i7-12700K"))
        assertNull(shortHardwareName("   "))
        assertNull(shortHardwareName(null))
    }
}

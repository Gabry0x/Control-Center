package com.pcc.core

import com.pcc.core.smarthome.ExpectedState
import com.pcc.core.smarthome.SmartDeviceState
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class ExpectedStateTest {
    private val off = SmartDeviceState(online = true, on = false, brightness = 40)

    @Test fun `a late answer does not turn the switch back off`() {
        val asked = ExpectedState(on = true)
        assertFalse(asked.confirmedBy(off))
        assertEquals(true, asked.applyTo(off)?.on)
        assertEquals(40, asked.applyTo(off)?.brightness)
        assertTrue(asked.confirmedBy(off.copy(on = true)))
    }

    @Test fun `a failed read keeps showing what was asked`() {
        val lost = SmartDeviceState(online = false, error = "Non risponde")
        val asked = ExpectedState(on = true)
        assertFalse(asked.confirmedBy(lost))
        assertEquals(true, asked.applyTo(lost)?.online)
    }

    @Test fun `commands add up and rounding counts as confirmed`() {
        val asked = ExpectedState(on = true).then(ExpectedState(brightness = 70)).then(ExpectedState(color = "#FF7A00", mode = "color"))
        assertEquals(true, asked.on)
        assertTrue(asked.confirmedBy(SmartDeviceState(online = true, on = true, brightness = 69, color = "#FF7802", mode = "color")))
        assertFalse(asked.confirmedBy(SmartDeviceState(online = true, on = true, brightness = 40, color = "#FF7A00", mode = "color")))
    }
}

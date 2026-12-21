package com.pcc.app

import android.os.Handler
import android.os.Looper
import android.view.MotionEvent
import android.view.Window
import android.view.WindowManager

/**
 * "Schermo sempre acceso" (4.2.1): while the app is open the phone never goes to stand-by. After [dimAfterMs] without
 * touches the screen drops to the lowest brightness; the next touch brings it back to full brightness. That first
 * touch only wakes the screen and does not press what is under the finger, so a button can't be hit in the dark.
 * Off: the flag is cleared and the system brightness and timeout apply again.
 */
class ScreenAwake(private val window: Window) {
    private val handler = Handler(Looper.getMainLooper())
    private val dim = Runnable { setBrightness(DIM); dimmed = true }
    private var enabled = false
    private var dimAfterMs = 60_000L
    private var visible = false
    private var dimmed = false
    /** The gesture that woke the screen is swallowed until the finger lifts. */
    private var swallowing = false

    fun configure(on: Boolean, dimAfterSeconds: Int) {
        val changed = on != enabled || dimAfterSeconds * 1000L != dimAfterMs
        enabled = on
        dimAfterMs = dimAfterSeconds.coerceAtLeast(5) * 1000L
        if (on) window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        else window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        if (changed) wake()
    }

    fun onVisible(isVisible: Boolean) {
        visible = isVisible
        if (isVisible) wake() else handler.removeCallbacks(dim)
    }

    /** True when the event must not reach the app (the touch that only woke the screen). */
    fun onTouch(ev: MotionEvent): Boolean {
        if (!enabled) return false
        if (ev.actionMasked == MotionEvent.ACTION_DOWN && dimmed) swallowing = true
        val swallow = swallowing
        if (ev.actionMasked == MotionEvent.ACTION_UP || ev.actionMasked == MotionEvent.ACTION_CANCEL) swallowing = false
        wake()
        return swallow
    }

    /** A key (volume…) or Aurora's wake phrase: full brightness again, the event goes on as usual. */
    fun wake() {
        handler.removeCallbacks(dim)
        dimmed = false
        if (!enabled) { setBrightness(WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE); return }
        setBrightness(WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_FULL)
        if (visible) handler.postDelayed(dim, dimAfterMs)
    }

    private fun setBrightness(value: Float) {
        val attrs = window.attributes
        if (attrs.screenBrightness == value) return
        attrs.screenBrightness = value
        window.attributes = attrs
    }

    companion object {
        /** Lowest level that every phone still shows (0 turns the panel off on some models). */
        private const val DIM = 0.01f
        /** Choices offered in Settings → Aspetto, in seconds; the default is one minute. */
        val DIM_CHOICES = listOf(15, 30, 60, 120, 300, 600)
        const val DEFAULT_DIM_SECONDS = 60
        fun label(seconds: Int) = if (seconds < 60) "$seconds s" else "${seconds / 60} min"
    }
}

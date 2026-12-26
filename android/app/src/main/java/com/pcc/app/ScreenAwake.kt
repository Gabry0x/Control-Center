package com.pcc.app

import android.annotation.SuppressLint
import android.app.Dialog
import android.os.Handler
import android.os.Looper
import android.view.MotionEvent
import android.view.View
import android.view.Window
import android.view.WindowManager

/**
 * "Schermo sempre acceso" (4.2.1): while the app is open the phone never goes to stand-by. After [dimAfterMs] without
 * touches the screen drops to the lowest brightness; the next touch brings it back to full brightness. While dim, a
 * clear window lies over everything, dialogs included (a dialog is a window of its own: its touches never reach the
 * activity). So that first touch only wakes the screen and does not press what is under the finger.
 * Off: the flag is cleared and the system brightness and timeout apply again.
 */
class ScreenAwake(private val window: Window) {
    private val handler = Handler(Looper.getMainLooper())
    private val dim = Runnable { setBrightness(DIM); cover() }
    private var enabled = false
    private var dimAfterMs = 60_000L
    private var visible = false
    private var veil: Dialog? = null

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
        if (isVisible) wake() else { handler.removeCallbacks(dim); uncover() }
    }

    /** A touch on the app: the time to dim starts again. */
    fun onTouch() { if (enabled) wake() }

    @SuppressLint("ClickableViewAccessibility")
    private fun cover() {
        if (veil != null) return
        val dialog = Dialog(window.context, android.R.style.Theme_Translucent_NoTitleBar)
        val view = View(window.context)
        // Wakes when the finger lifts, so the whole gesture stays here.
        view.setOnTouchListener { _, ev ->
            if (ev.actionMasked == MotionEvent.ACTION_UP || ev.actionMasked == MotionEvent.ACTION_CANCEL) wake()
            true
        }
        dialog.setContentView(view)
        dialog.window?.apply {
            setLayout(WindowManager.LayoutParams.MATCH_PARENT, WindowManager.LayoutParams.MATCH_PARENT)
            clearFlags(WindowManager.LayoutParams.FLAG_DIM_BEHIND)
            // Not focusable: keys still reach the app and the hidden navigation bar stays hidden.
            addFlags(WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
            attributes = attributes.also { it.screenBrightness = DIM }
        }
        dialog.show()
        veil = dialog
    }

    private fun uncover() {
        veil?.dismiss()
        veil = null
    }

    /** A key (volume…) or Aurora's wake phrase: full brightness again, the event goes on as usual. */
    fun wake() {
        handler.removeCallbacks(dim)
        uncover()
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

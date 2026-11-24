package com.pcc.app.ui.theme

import androidx.compose.material3.ColorScheme
import androidx.compose.ui.graphics.Color
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Guards the theme against the "black text in dark mode" class of bugs: every text role must contrast with every
 * surface it is drawn on (WCAG 4.5:1 for text, 3:1 for large text / UI marks).
 */
class ThemeContrastTest {
    private fun check(name: String, fg: Color, bg: Color, min: Float) {
        val ratio = contrast(fg, bg)
        assertTrue("$name: contrast %.2f < %.1f".format(ratio, min), ratio >= min)
    }

    private fun textOnSurfaces(label: String, s: ColorScheme) {
        val surfaces = mapOf("background" to s.background, "surface" to s.surface, "card" to s.surfaceContainer,
            "cardHigh" to s.surfaceContainerHigh, "cardHighest" to s.surfaceContainerHighest, "variant" to s.surfaceVariant)
        surfaces.forEach { (n, bg) ->
            check("$label onSurface on $n", s.onSurface, bg, 4.5f)
            check("$label onBackground on $n", s.onBackground, bg, 4.5f)
            check("$label onSurfaceVariant on $n", s.onSurfaceVariant, bg, 4.5f)
        }
        check("$label onPrimary on primary", s.onPrimary, s.primary, 4.5f)
        check("$label primary on card", s.primary, s.surfaceContainer, 3f)
        check("$label secondary on card", s.secondary, s.surfaceContainer, 3f)
        check("$label error on card", s.error, s.surfaceContainer, 3f)
        check("$label snackbar text", s.onSurface, s.surfaceContainerHighest, 4.5f)
    }

    @Test fun `dark theme text is light and readable on every surface`() {
        val s = pccDarkScheme()
        textOnSurfaces("dark", s)
        assertTrue("dark text must be light", s.onSurface.luminanceSafe() > 0.8f)
        assertTrue("dark background must be near black", s.background.luminanceSafe() < 0.01f)
    }

    @Test fun `light theme text is dark and readable on every surface`() {
        val s = pccLightScheme()
        textOnSurfaces("light", s)
        assertTrue("light text must be dark", s.onSurface.luminanceSafe() < 0.05f)
    }

    @Test fun `accents stay readable as marks on dark cards`() {
        listOf(Palette.Violet, Palette.VioletLight, Palette.Cyan, Palette.CyanLight, Palette.Success, Palette.Warning, Palette.Error, Tokens.muted)
            .forEach { check("accent $it on card", it, Palette.Card, 3f) }
    }

    @Test fun `muted grey is readable on both themes`() {
        check("muted on dark", Tokens.muted, Palette.Background, 4.5f)
        check("muted on light", Tokens.muted, Palette.LightBackground, 3f)
    }
}

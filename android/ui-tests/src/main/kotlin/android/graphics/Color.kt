package android.graphics

/** Stand-in for android.graphics.Color, used by the theme's parseColor. */
object Color { fun parseColor(s: String): Int = (s.removePrefix("#").toLong(16) or 0xFF000000).toInt() }

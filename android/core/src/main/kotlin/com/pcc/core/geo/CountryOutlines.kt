package com.pcc.core.geo

import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.max
import kotlin.math.min

/** A longitude/latitude rectangle, in degrees. */
data class GeoBox(val minLon: Float, val minLat: Float, val maxLon: Float, val maxLat: Float) {
    val width get() = maxLon - minLon
    val height get() = maxLat - minLat
    fun contains(lat: Double, lon: Double) = lon >= minLon && lon <= maxLon && lat >= minLat && lat <= maxLat
    fun intersects(o: GeoBox) = minLon <= o.maxLon && o.minLon <= maxLon && minLat <= o.maxLat && o.minLat <= maxLat

    /** This box grown by [fraction] of its size on every side. */
    fun expanded(fraction: Float): GeoBox {
        val dx = width * fraction; val dy = height * fraction
        return GeoBox(minLon - dx, minLat - dy, maxLon + dx, maxLat + dy)
    }
}

/**
 * Outline of one country: its outer rings (islands included, lakes and enclaves left out) as
 * `lon0, lat0, lon1, lat1, …`, plus the [focus] box that frames the main territory (France without
 * French Guiana, the USA without Alaska), which is what the map shows.
 */
class CountryShape(val iso: String, val focus: GeoBox, val rings: List<FloatArray>) {
    val ringBounds: List<GeoBox> = rings.map { r ->
        var minX = Float.MAX_VALUE; var minY = Float.MAX_VALUE; var maxX = -Float.MAX_VALUE; var maxY = -Float.MAX_VALUE
        for (i in r.indices step 2) { minX = min(minX, r[i]); maxX = max(maxX, r[i]); minY = min(minY, r[i + 1]); maxY = max(maxY, r[i + 1]) }
        GeoBox(minX, minY, maxX, maxY)
    }

    /** Area (in square degrees) of the smallest ring that contains the point, or null when none does. */
    fun containingArea(lat: Double, lon: Double): Double? {
        var best: Double? = null
        rings.forEachIndexed { i, r ->
            if (ringBounds[i].contains(lat, lon) && pointInRing(r, lon, lat)) {
                val a = abs(ringArea(r))
                if (best == null || a < best!!) best = a
            }
        }
        return best
    }

    fun contains(lat: Double, lon: Double) = containingArea(lat, lon) != null

    /** Rings worth drawing for a view of [view] (others are entirely outside it). */
    fun ringsIn(view: GeoBox): List<FloatArray> = rings.filterIndexed { i, _ -> ringBounds[i].intersects(view) }

    companion object {
        /** Even–odd ray casting on a ring of lon/lat pairs. */
        fun pointInRing(r: FloatArray, x: Double, y: Double): Boolean {
            var inside = false
            val n = r.size / 2
            var j = n - 1
            for (i in 0 until n) {
                val xi = r[2 * i]; val yi = r[2 * i + 1]; val xj = r[2 * j]; val yj = r[2 * j + 1]
                if ((yi > y) != (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi) inside = !inside
                j = i
            }
            return inside
        }

        /** Signed shoelace area of a ring, in square degrees. */
        fun ringArea(r: FloatArray): Double {
            var a = 0.0
            val n = r.size / 2
            var j = n - 1
            for (i in 0 until n) { a += (r[2 * j].toDouble() + r[2 * i]) * (r[2 * j + 1].toDouble() - r[2 * i + 1]); j = i }
            return a / 2
        }
    }
}

/**
 * Bundled country outlines (Natural Earth 1:50m, public domain), one line per country:
 * `ISO|minLon,minLat,maxLon,maxLat|ring;ring…` where coordinates are in hundredths of a degree and every point
 * after the first of a ring is the difference from the previous one. Lines starting with `#` are comments.
 *
 * Parsing is lazy and per line: showing one country decodes only that line, so the whole file is never kept in
 * memory.
 */
object CountryOutlines {
    private const val SCALE = 100f

    fun isoOf(line: String): String? = line.takeIf { it.isNotBlank() && !it.startsWith("#") }?.substringBefore('|')?.takeIf { it.length == 2 }

    fun parse(line: String): CountryShape? = runCatching {
        val parts = line.split('|')
        if (parts.size != 3) return null
        val b = parts[1].split(',').map { it.trim().toInt() / SCALE }
        val rings = parts[2].split(';').mapNotNull { ring ->
            val pts = ring.trim().split(' ')
            if (pts.size < 3) return@mapNotNull null
            val out = FloatArray(pts.size * 2)
            var x = 0; var y = 0
            pts.forEachIndexed { i, p ->
                val comma = p.indexOf(',')
                x += p.substring(0, comma).toInt(); y += p.substring(comma + 1).toInt()
                out[2 * i] = x / SCALE; out[2 * i + 1] = y / SCALE
            }
            out
        }
        CountryShape(parts[0], GeoBox(b[0], b[1], b[2], b[3]), rings)
    }.getOrNull()

    /** The shape of [iso] (case-insensitive), or null when the file has no such country. */
    fun find(lines: Sequence<String>, iso: String): CountryShape? {
        val code = iso.uppercase()
        return lines.firstOrNull { isoOf(it) == code }?.let(::parse)
    }

    /** All ISO codes in the file. */
    fun codes(lines: Sequence<String>): List<String> = lines.mapNotNull(::isoOf).toList()

    /**
     * The country containing the point, offline. Where outer rings overlap (an enclave such as San Marino inside
     * Italy) the one with the smallest containing ring wins. A point just off a simplified coastline (a harbour
     * town) goes to the country with the nearest outline point, up to [coastToleranceDeg] away.
     */
    fun locate(lines: Sequence<String>, lat: Double, lon: Double, coastToleranceDeg: Double = 0.3): String? {
        var best: Pair<String, Double>? = null
        var nearest: Pair<String, Double>? = null
        val near = GeoBox((lon - coastToleranceDeg).toFloat(), (lat - coastToleranceDeg).toFloat(), (lon + coastToleranceDeg).toFloat(), (lat + coastToleranceDeg).toFloat())
        lines.forEach { line ->
            val shape = isoOf(line)?.let { parse(line) } ?: return@forEach
            val area = shape.containingArea(lat, lon)
            if (area != null) { if (best == null || area < best!!.second) best = shape.iso to area; return@forEach }
            if (best != null) return@forEach
            shape.rings.forEachIndexed { i, r ->
                if (!shape.ringBounds[i].intersects(near)) return@forEachIndexed
                for (k in r.indices step 2) {
                    val dx = (r[k] - lon) * cos(lat * PI / 180); val dy = r[k + 1] - lat
                    val d = dx * dx + dy * dy
                    if (d <= coastToleranceDeg * coastToleranceDeg && (nearest == null || d < nearest!!.second)) nearest = shape.iso to d
                }
            }
        }
        return best?.first ?: nearest?.first
    }
}

/**
 * Equirectangular projection of [view] into a [width]×[height] area, longitudes shrunk by the cosine of the middle
 * latitude so shapes keep their proportions, centered, with [padding] pixels on every side.
 */
class MapProjection(view: GeoBox, width: Float, height: Float, padding: Float) {
    private val kx = cos((view.minLat + view.maxLat) / 2.0 * PI / 180).toFloat().coerceAtLeast(0.2f)
    val scale: Float
    private val ox: Float
    private val oy: Float
    private val minLon = view.minLon
    private val maxLat = view.maxLat

    init {
        val w = (view.width * kx).coerceAtLeast(0.01f)
        val h = view.height.coerceAtLeast(0.01f)
        scale = min((width - 2 * padding) / w, (height - 2 * padding) / h).coerceAtLeast(0.0001f)
        ox = (width - w * scale) / 2
        oy = (height - h * scale) / 2
    }

    fun x(lon: Float) = ox + (lon - minLon) * kx * scale
    fun y(lat: Float) = oy + (maxLat - lat) * scale
}

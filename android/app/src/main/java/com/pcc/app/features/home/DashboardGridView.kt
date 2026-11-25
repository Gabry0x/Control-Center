package com.pcc.app.features.home

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.VectorConverter
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.scaleOut
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.detectDragGestures
import androidx.compose.foundation.gestures.detectDragGesturesAfterLongPress
import androidx.compose.foundation.gestures.scrollBy
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.ScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.DragIndicator
import androidx.compose.material.icons.rounded.Tune
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.Stable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.runtime.snapshotFlow
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.flow.first
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.PathEffect
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.LayoutCoordinates
import androidx.compose.ui.layout.layout
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInRoot
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.semantics.CustomAccessibilityAction
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.customActions
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.zIndex
import com.pcc.app.ui.components.LocalFillRowHeight
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.dashboard.DashboardGrid
import com.pcc.core.dashboard.GridItem
import com.pcc.core.dashboard.WidgetCatalog
import kotlinx.coroutines.launch
import kotlin.math.roundToInt

/** Height of one grid row. Fixed in dp, so text keeps its size on every screen and DPI scale. */
internal val RowHeight = 80.dp

/** Pixel geometry of the grid for the current width. */
internal data class GridMetrics(val columns: Int, val cellW: Float, val rowH: Float, val gap: Float) {
    fun x(col: Int) = col * (cellW + gap)
    fun y(row: Int) = row * (rowH + gap)
    fun width(w: Int) = w * cellW + (w - 1) * gap
    fun height(h: Int) = h * rowH + (h - 1) * gap
    fun offsetOf(i: GridItem) = IntOffset(x(i.x).roundToInt(), y(i.y).roundToInt())
    fun sizeOf(i: GridItem) = IntSize(width(i.w).roundToInt(), height(i.h).roundToInt())
    fun colAt(px: Float) = (px / (cellW + gap)).roundToInt()
    fun rowAt(px: Float) = (px / (rowH + gap)).roundToInt()
    /** Number of cells a span of [px] covers, rounded to the nearest cell. */
    fun cellsW(px: Float) = ((px + gap) / (cellW + gap)).roundToInt()
    fun cellsH(px: Float) = ((px + gap) / (rowH + gap)).roundToInt()
}

private enum class Handle { MOVE, RIGHT, BOTTOM, CORNER }

/** One drag in progress. [delta] is the finger movement in content coordinates (autoscroll included). */
@Stable
private class DragSession(val id: String, val handle: Handle, val start: GridItem, val base: List<GridItem>, val pointerInItem: Offset) {
    var delta by mutableStateOf(Offset.Zero)
    var lastTarget: Any? = null
}

/** The scrolling area that shows the dashboard, for autoscroll while dragging. Set by the screen. */
internal class ViewportRef { var coords: LayoutCoordinates? = null }

/** Animated position and size of a widget; read only in the layout phase, so animations never recompose content. */
private class ItemAnim(offset: IntOffset, size: IntSize) {
    val offset = Animatable(offset, IntOffset.VectorConverter)
    val size = Animatable(size, IntSize.VectorConverter)
    val appear = Animatable(0f)
}

private val moveSpring = spring<IntOffset>(dampingRatio = 0.82f, stiffness = Spring.StiffnessMediumLow)
private val sizeSpring = spring<IntSize>(dampingRatio = 0.85f, stiffness = Spring.StiffnessMediumLow)

/**
 * Launcher-style grid. Widgets keep their own cell positions; while one is dragged or resized the others move to
 * the preview layout computed by [DashboardGrid] (only when the target cell changes, not on every pixel), and the
 * result is committed once on release through [onCommit].
 */
@Composable
internal fun DashboardGridView(
    items: List<GridItem>,
    columns: Int,
    editing: Boolean,
    scroll: ScrollState,
    viewport: ViewportRef,
    focusId: String?,
    onFocusDone: () -> Unit,
    onEnterEdit: () -> Unit,
    onCommit: (List<GridItem>) -> Unit,
    onRemove: (String) -> Unit,
    onSettings: (String) -> Unit,
    modifier: Modifier = Modifier,
    content: @Composable (GridItem) -> Unit,
) {
    val density = LocalDensity.current
    val haptics = LocalHapticFeedback.current
    var session by remember { mutableStateOf<DragSession?>(null) }
    var preview by remember { mutableStateOf<List<GridItem>?>(null) }
    // Committed but not yet echoed back by the settings store: shown meanwhile so nothing jumps back.
    var pending by remember { mutableStateOf<List<GridItem>?>(null) }
    LaunchedEffect(items) { pending = null }
    LaunchedEffect(editing) { if (!editing) { session = null; preview = null } }
    val shown = preview ?: pending ?: items
    val anims = remember { HashMap<String, ItemAnim>() }
    val gridCoords = remember { arrayOfNulls<LayoutCoordinates>(1) }
    // Where a dropped widget was released, so it settles from there into its cell.
    val dropFrom = remember { HashMap<String, IntOffset>() }

    androidx.compose.foundation.layout.BoxWithConstraints(modifier.fillMaxWidth()) {
        val m = with(density) {
            val gap = Tokens.gap.toPx()
            GridMetrics(columns, (constraints.maxWidth - gap * (columns - 1)) / columns, RowHeight.toPx(), gap)
        }
        val rows = DashboardGrid.bottom(shown) + if (editing) 2 else 0
        val gridHeight by animateDpAsState(with(density) { m.y(rows).toDp() - if (rows > 0) Tokens.gap else 0.dp }, tween(220), label = "gridHeight")

        fun commit(result: List<GridItem>) { if (result != items) { pending = result; onCommit(result) } }

        fun updatePreview(s: DragSession) {
            val start = s.start
            if (s.handle == Handle.MOVE) {
                val x = (m.x(start.x) + s.delta.x).coerceIn(0f, (m.x(columns - start.w)).coerceAtLeast(0f))
                val y = (m.y(start.y) + s.delta.y).coerceAtLeast(0f)
                val target = m.colAt(x) to m.rowAt(y)
                if (target == s.lastTarget) return
                s.lastTarget = target
                preview = DashboardGrid.move(s.base, s.id, target.first, target.second, columns)
            } else {
                val rules = WidgetCatalog.rulesOrDefault(s.id)
                val w = if (s.handle == Handle.BOTTOM) start.w else m.cellsW(m.width(start.w) + s.delta.x)
                val h = if (s.handle == Handle.RIGHT) start.h else m.cellsH(m.height(start.h) + s.delta.y)
                val span = rules.clamp(w, h, columns)
                if (span == s.lastTarget) return
                s.lastTarget = span
                preview = DashboardGrid.resize(s.base, s.id, span.w, span.h, rules, columns)
            }
            haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
        }

        fun begin(item: GridItem, handle: Handle, pointer: Offset) {
            if (session != null) return
            haptics.performHapticFeedback(HapticFeedbackType.LongPress)
            val s = DragSession(item.id, handle, item, shown, pointer)
            s.lastTarget = if (handle == Handle.MOVE) item.x to item.y else com.pcc.core.dashboard.Span(item.w, item.h)
            session = s
        }

        fun end(cancel: Boolean) {
            val s = session ?: return
            val result = preview
            if (s.handle == Handle.MOVE) dropFrom[s.id] = m.offsetOf(s.start) + IntOffset(s.delta.x.roundToInt(), s.delta.y.roundToInt())
            session = null
            preview = null
            if (!cancel && result != null) commit(result)
        }

        // Autoscroll while a widget is dragged near the top or bottom of the visible area.
        val s = session
        if (s != null) LaunchedEffect(s) {
            val edge = with(density) { 72.dp.toPx() }
            val maxSpeed = with(density) { 18.dp.toPx() }
            fun speed(): Float {
                val grid = gridCoords[0] ?: return 0f
                val view = viewport.coords ?: return 0f
                val top = view.positionInRoot().y
                val bottom = top + view.size.height
                val pointerY = grid.positionInRoot().y + m.y(s.start.y) + s.pointerInItem.y + s.delta.y
                return when {
                    pointerY < top + edge -> -maxSpeed * ((top + edge - pointerY) / edge).coerceIn(0f, 1f)
                    pointerY > bottom - edge -> maxSpeed * ((pointerY - bottom + edge) / edge).coerceIn(0f, 1f)
                    else -> 0f
                }
            }
            while (true) {
                // Frames are requested only while the finger is near an edge; otherwise wait for it to move.
                if (speed() == 0f) { snapshotFlow { s.delta }.drop(1).first(); continue }
                withFrameNanos { }
                val v = speed()
                if (v == 0f) continue
                val used = scroll.scrollBy(v)
                if (used != 0f) { s.delta += Offset(0f, used); updatePreview(s) }
                else snapshotFlow { s.delta }.drop(1).first() // at the top/bottom: nothing to scroll until the finger moves
            }
        }

        // Scroll to a widget just added from the library and let it pop in.
        LaunchedEffect(focusId, shown) {
            val id = focusId ?: return@LaunchedEffect
            val item = shown.firstOrNull { it.id == id } ?: return@LaunchedEffect
            val grid = gridCoords[0]; val viewport = viewport.coords
            if (grid != null && viewport != null) {
                val inViewport = grid.positionInRoot().y - viewport.positionInRoot().y + m.y(item.y)
                val target = scroll.value + inViewport - viewport.size.height / 3f
                scroll.animateScrollTo(target.roundToInt().coerceIn(0, scroll.maxValue))
            }
            onFocusDone()
        }

        Box(
            Modifier.fillMaxWidth().height(gridHeight)
                .onGloballyPositioned { gridCoords[0] = it }
                .semantics { contentDescription = if (editing) "Dashboard in modifica" else "Dashboard" },
        ) {
            if (editing) GridBackdrop(m, rows)

            // Drop target: where the dragged widget will land.
            val dragged = s?.let { d -> shown.firstOrNull { it.id == d.id } }
            if (s != null && dragged != null) DropGhost(m.offsetOf(dragged), m.sizeOf(dragged))

            shown.forEach { item ->
                key(item.id) {
                    val target = m.offsetOf(item)
                    val targetSize = m.sizeOf(item)
                    val anim = anims.getOrPut(item.id) { ItemAnim(target, targetSize) }
                    val moving = s?.id == item.id && s.handle == Handle.MOVE
                    LaunchedEffect(target, targetSize, moving) {
                        if (moving) return@LaunchedEffect
                        dropFrom.remove(item.id)?.let { anim.offset.snapTo(it) }
                        launch { anim.offset.animateTo(target, moveSpring) }
                        launch { anim.size.animateTo(targetSize, sizeSpring) }
                    }
                    LaunchedEffect(Unit) { anim.appear.animateTo(1f, tween(260)) }
                    val lift by animateFloatAsState(if (moving) 1f else 0f, tween(160), label = "lift")

                    Box(
                        Modifier
                            .zIndex(if (s?.id == item.id) 2f else 0f)
                            .offset {
                                if (moving) m.offsetOf(s!!.start) + IntOffset(s.delta.x.roundToInt(), s.delta.y.roundToInt()) else anim.offset.value
                            }
                            .layout { measurable, _ ->
                                val size = anim.size.value
                                val p = measurable.measure(Constraints.fixed(size.width.coerceAtLeast(1), size.height.coerceAtLeast(1)))
                                layout(size.width, size.height) { p.place(0, 0) }
                            }
                            .graphicsLayer {
                                val appear = anim.appear.value
                                alpha = appear
                                val scale = (0.92f + 0.08f * appear) * (1f + 0.035f * lift)
                                scaleX = scale; scaleY = scale
                                shadowElevation = 24f * lift
                                shape = RoundedCornerShape(Tokens.radiusM)
                                clip = false
                            }
                            .then(if (editing) Modifier.semantics { customActions = editActions(item, columns, shown, ::commit, onRemove, onSettings) } else Modifier),
                    ) {
                        WidgetFrame(editing, onLongPress = onEnterEdit) { content(item) }
                        AnimatedVisibility(editing, Modifier.matchParentSize(), enter = fadeIn(tween(180)) + scaleIn(initialScale = 0.96f), exit = fadeOut(tween(120)) + scaleOut(targetScale = 0.96f)) {
                            EditChrome(
                                resizing = s?.id == item.id && s.handle != Handle.MOVE,
                                sizeLabel = "${item.w}×${item.h}",
                                onDragStart = { handle, p -> begin(item, handle, p) },
                                onDrag = { d -> session?.let { cur -> cur.delta += d; updatePreview(cur) } },
                                onDragEnd = { cancel -> end(cancel) },
                                onRemove = { onRemove(item.id) },
                                onSettings = { onSettings(item.id) },
                                rawSize = { val cur = session; if (cur != null && cur.id == item.id && cur.handle != Handle.MOVE) cur.delta else null },
                                handle = { session?.takeIf { it.id == item.id }?.handle },
                            )
                        }
                    }
                }
            }
            // Forget animations of removed widgets.
            SideEffect { val ids = shown.mapTo(HashSet()) { it.id }; anims.keys.retainAll(ids) }
        }
    }
}

/**
 * The widget itself. Its card fills the cell and never scrolls: when the content needs more height than the cell
 * (a small size, a long list) the whole widget is laid out wider and scaled down until it fits, so it keeps its
 * proportions and nothing is cut (down to [MIN_FIT_SCALE]; below that the bottom is clipped). In edit mode the
 * content does not receive touches, so a drag never presses a button by mistake.
 */
@Composable
private fun WidgetFrame(editing: Boolean, onLongPress: () -> Unit, content: @Composable () -> Unit) {
    val longPress by rememberUpdatedState(onLongPress)
    Box(
        Modifier.fillMaxSize().clip(RoundedCornerShape(Tokens.radiusM))
            .then(if (!editing) Modifier.longPressToEdit { longPress() } else Modifier),
        propagateMinConstraints = true,
    ) {
        FitToCell { CompositionLocalProvider(LocalFillRowHeight provides true) { content() } }
    }
}

private const val MIN_FIT_SCALE = 0.55f

/**
 * Lays [content] out at the cell's size and, if it is taller, scales it to fit. The content is measured with the
 * cell height as its minimum and no maximum (as inside a scrolling column), so a widget that fits fills the cell
 * exactly and one that does not reports how much it needs. The scale is found in one or two extra layout passes
 * (a narrower scale means a wider layout, which is usually shorter) and starts again from 1 when the cell changes.
 */
@Composable
internal fun FitToCell(content: @Composable () -> Unit) {
    val scale = remember { androidx.compose.runtime.mutableFloatStateOf(1f) }
    val cell = remember { IntArray(2) }
    androidx.compose.ui.layout.Layout(content, Modifier.clipToBounds()) { measurables, c ->
        val w = c.maxWidth; val h = c.maxHeight
        if (!c.hasBoundedWidth || !c.hasBoundedHeight) {
            val p = measurables.first().measure(c)
            return@Layout layout(p.width, p.height) { p.place(0, 0) }
        }
        if (cell[0] != w || cell[1] != h) { cell[0] = w; cell[1] = h; if (scale.floatValue != 1f) scale.floatValue = 1f }
        val s = scale.floatValue
        val innerW = (w / s).roundToInt()
        val p = measurables.first().measure(Constraints(innerW, innerW, (h / s).roundToInt(), Constraints.Infinity))
        val shown = p.height * s
        if (shown > h + 1f && s > MIN_FIT_SCALE) {
            val next = (h / p.height.toFloat()).coerceIn(MIN_FIT_SCALE, s - 0.01f)
            scale.floatValue = next // remeasured on the next pass at the new width
        }
        layout(w, h) {
            p.placeWithLayer(0, 0) {
                scaleX = s; scaleY = s
                transformOrigin = androidx.compose.ui.graphics.TransformOrigin(0f, 0f)
            }
        }
    }
}

/**
 * Long press anywhere on a widget enters edit mode (like a phone's home screen) without stealing taps from the
 * widget's buttons: it only observes, and consumes the rest of the gesture once the long press fired.
 */
private fun Modifier.longPressToEdit(onLongPress: () -> Unit) = pointerInput(Unit) {
    awaitEachGesture {
        val down = awaitFirstDown(requireUnconsumed = false, pass = PointerEventPass.Initial)
        val slop = viewConfiguration.touchSlop
        val released = withTimeoutOrNull(viewConfiguration.longPressTimeoutMillis) {
            while (true) {
                val change = awaitPointerEvent(PointerEventPass.Initial).changes.firstOrNull { it.id == down.id } ?: break
                if (!change.pressed || change.isConsumed || (change.position - down.position).getDistance() > slop) break
            }
            true
        }
        if (released == null) {
            onLongPress()
            while (true) {
                val event = awaitPointerEvent(PointerEventPass.Initial)
                event.changes.forEach { it.consume() }
                if (event.changes.none { it.pressed }) break
            }
        }
    }
}

/** Faint cells behind the widgets while editing, so the grid is visible. */
@Composable
private fun GridBackdrop(m: GridMetrics, rows: Int) {
    val color = Tokens.violet.copy(alpha = 0.07f)
    val radius = with(LocalDensity.current) { Tokens.radiusS.toPx() }
    Canvas(Modifier.fillMaxSize()) {
        for (r in 0 until rows) for (c in 0 until m.columns) {
            drawRoundRect(color, Offset(m.x(c), m.y(r)), Size(m.cellW, m.rowH), CornerRadius(radius))
        }
    }
}

/** Where the dragged widget will be dropped: a cyan dashed outline that slides between cells. */
@Composable
private fun DropGhost(target: IntOffset, size: IntSize) {
    val offset = remember { Animatable(target, IntOffset.VectorConverter) }
    val sz = remember { Animatable(size, IntSize.VectorConverter) }
    LaunchedEffect(target, size) {
        launch { offset.animateTo(target, spring(stiffness = Spring.StiffnessMedium)) }
        launch { sz.animateTo(size, spring(stiffness = Spring.StiffnessMedium)) }
    }
    val radius = with(LocalDensity.current) { Tokens.radiusM.toPx() }
    val stroke = with(LocalDensity.current) { 2.dp.toPx() }
    Canvas(
        Modifier.offset { offset.value }
            .layout { measurable, _ ->
                val s = sz.value
                val p = measurable.measure(Constraints.fixed(s.width.coerceAtLeast(1), s.height.coerceAtLeast(1)))
                layout(s.width, s.height) { p.place(0, 0) }
            },
    ) {
        drawRoundRect(Tokens.cyan.copy(alpha = 0.10f), cornerRadius = CornerRadius(radius))
        drawRoundRect(Tokens.cyan.copy(alpha = 0.85f), cornerRadius = CornerRadius(radius),
            style = Stroke(stroke, pathEffect = PathEffect.dashPathEffect(floatArrayOf(stroke * 5, stroke * 3))))
    }
}

/**
 * Edit-mode controls over a widget: move handle (top left), settings and remove (top right), and resize handles on
 * the right edge, the bottom edge and the corner. Long press anywhere on the widget also moves it.
 */
@Composable
private fun EditChrome(
    resizing: Boolean,
    sizeLabel: String,
    onDragStart: (Handle, Offset) -> Unit,
    onDrag: (Offset) -> Unit,
    onDragEnd: (cancel: Boolean) -> Unit,
    onRemove: () -> Unit,
    onSettings: () -> Unit,
    rawSize: () -> Offset?,
    handle: () -> Handle?,
) {
    // Gesture detectors live across recompositions: always call the latest callbacks.
    val startCb by rememberUpdatedState(onDragStart)
    val dragCb by rememberUpdatedState(onDrag)
    val endCb by rememberUpdatedState(onDragEnd)
    val onStart: (Handle, Offset) -> Unit = { h, p -> startCb(h, p) }
    val onMove: (Offset) -> Unit = { d -> dragCb(d) }
    val onEnd: (Boolean) -> Unit = { c -> endCb(c) }
    val shape = RoundedCornerShape(Tokens.radiusM)
    val active = handle() != null
    val borderAlpha by animateFloatAsState(if (active) 1f else 0.55f, tween(150), label = "border")
    val radius = with(LocalDensity.current) { Tokens.radiusM.toPx() }
    val stroke = with(LocalDensity.current) { 1.5.dp.toPx() }
    Box(
        Modifier.fillMaxSize()
            .clip(shape)
            .background(Color.Black.copy(alpha = 0.18f))
            .border(1.5.dp, androidx.compose.ui.graphics.Brush.linearGradient(listOf(Tokens.violet.copy(alpha = borderAlpha), Tokens.cyan.copy(alpha = borderAlpha))), shape)
            .dragHandle(Handle.MOVE, longPress = true, onStart, onMove, onEnd),
    ) {
        // Live outline of the raw (unsnapped) size while resizing; drawn in the draw phase only.
        Canvas(Modifier.fillMaxSize()) {
            val d = rawSize() ?: return@Canvas
            val h = handle()
            val w = if (h == Handle.BOTTOM) size.width else (size.width + d.x).coerceAtLeast(radius * 2)
            val ht = if (h == Handle.RIGHT) size.height else (size.height + d.y).coerceAtLeast(radius * 2)
            drawRoundRect(Tokens.cyan, size = Size(w, ht), cornerRadius = CornerRadius(radius), style = Stroke(stroke))
        }
        ChromeButton(Icons.Rounded.DragIndicator, "Sposta", Tokens.violet, Modifier.align(Alignment.TopStart).padding(6.dp)
            .dragHandle(Handle.MOVE, longPress = false, onStart, onMove, onEnd), onClick = null)
        androidx.compose.foundation.layout.Row(Modifier.align(Alignment.TopEnd).padding(6.dp)) {
            ChromeButton(Icons.Rounded.Tune, "Impostazioni del widget", Tokens.cyan, Modifier, onSettings)
            androidx.compose.foundation.layout.Spacer(Modifier.size(6.dp))
            ChromeButton(Icons.Rounded.Close, "Rimuovi dalla dashboard", Tokens.danger, Modifier, onRemove)
        }
        if (resizing) Text(sizeLabel, style = MaterialTheme.typography.titleMedium, color = Color.White,
            modifier = Modifier.align(Alignment.Center).clip(RoundedCornerShape(10.dp)).background(Color.Black.copy(alpha = 0.6f)).padding(horizontal = 10.dp, vertical = 4.dp))
        // Edge handles: a slim pill centered on each edge, with a larger invisible touch area.
        EdgeHandle(Modifier.align(Alignment.CenterEnd), vertical = true, "Ridimensiona larghezza") { it.dragHandle(Handle.RIGHT, false, onStart, onMove, onEnd) }
        EdgeHandle(Modifier.align(Alignment.BottomCenter), vertical = false, "Ridimensiona altezza") { it.dragHandle(Handle.BOTTOM, false, onStart, onMove, onEnd) }
        CornerHandle(Modifier.align(Alignment.BottomEnd).dragHandle(Handle.CORNER, false, onStart, onMove, onEnd))
    }
}

private fun Modifier.dragHandle(handle: Handle, longPress: Boolean, onStart: (Handle, Offset) -> Unit, onDrag: (Offset) -> Unit, onEnd: (Boolean) -> Unit) =
    pointerInput(handle, longPress) {
        // Positions are converted with the current layout, so drag amounts stay in screen terms even though the
        // widget moves under the finger.
        val start: (Offset) -> Unit = { p -> onStart(handle, p) }
        val drag: (androidx.compose.ui.input.pointer.PointerInputChange, Offset) -> Unit = { change, amount -> change.consume(); onDrag(amount) }
        if (longPress) detectDragGesturesAfterLongPress(onDragStart = start, onDragEnd = { onEnd(false) }, onDragCancel = { onEnd(true) }, onDrag = drag)
        else detectDragGestures(onDragStart = start, onDragEnd = { onEnd(false) }, onDragCancel = { onEnd(true) }, onDrag = drag)
    }

@Composable
private fun ChromeButton(icon: androidx.compose.ui.graphics.vector.ImageVector, label: String, color: Color, modifier: Modifier, onClick: (() -> Unit)?) {
    Box(
        modifier.size(32.dp).clip(CircleShape).background(MaterialTheme.colorScheme.surfaceContainerHighest.copy(alpha = 0.95f))
            .border(1.dp, color.copy(alpha = 0.6f), CircleShape)
            .then(if (onClick != null) Modifier.clickable(onClick = onClick) else Modifier)
            .semantics { contentDescription = label },
        contentAlignment = Alignment.Center,
    ) { Icon(icon, null, tint = color, modifier = Modifier.size(18.dp)) }
}

@Composable
private fun EdgeHandle(modifier: Modifier, vertical: Boolean, label: String, input: (Modifier) -> Modifier) {
    Box(input(modifier.size(if (vertical) 28.dp else 56.dp, if (vertical) 56.dp else 28.dp)).semantics { contentDescription = label }, contentAlignment = Alignment.Center) {
        Box(Modifier.size(if (vertical) 5.dp else 32.dp, if (vertical) 32.dp else 5.dp).clip(CircleShape).background(Tokens.cyan))
    }
}

@Composable
private fun CornerHandle(modifier: Modifier) {
    val stroke = with(LocalDensity.current) { 3.dp.toPx() }
    Canvas(modifier.size(36.dp).semantics { contentDescription = "Ridimensiona" }) {
        val inset = 9.dp.toPx(); val len = 12.dp.toPx()
        val corner = Offset(size.width - inset, size.height - inset)
        drawLine(Tokens.cyan, corner, corner - Offset(len, 0f), stroke, androidx.compose.ui.graphics.StrokeCap.Round)
        drawLine(Tokens.cyan, corner, corner - Offset(0f, len), stroke, androidx.compose.ui.graphics.StrokeCap.Round)
    }
}

/** Keyboard / screen reader alternative to drag and resize. */
private fun editActions(
    item: GridItem, columns: Int, layout: List<GridItem>, commit: (List<GridItem>) -> Unit,
    onRemove: (String) -> Unit, onSettings: (String) -> Unit,
): List<CustomAccessibilityAction> {
    val rules = WidgetCatalog.rulesOrDefault(item.id)
    fun move(dx: Int, dy: Int) = CustomAccessibilityAction(when {
        dx < 0 -> "Sposta a sinistra"; dx > 0 -> "Sposta a destra"; dy < 0 -> "Sposta su"; else -> "Sposta giù"
    }) { commit(DashboardGrid.move(layout, item.id, item.x + dx, (item.y + dy).coerceAtLeast(0), columns)); true }
    fun size(label: String, dw: Int, dh: Int) = CustomAccessibilityAction(label) {
        commit(DashboardGrid.resize(layout, item.id, item.w + dw, item.h + dh, rules, columns)); true
    }
    return listOf(
        move(-1, 0), move(1, 0), move(0, -1), move(0, 1),
        size("Allarga", 1, 0), size("Restringi", -1, 0), size("Aumenta altezza", 0, 1), size("Riduci altezza", 0, -1),
        CustomAccessibilityAction("Impostazioni del widget") { onSettings(item.id); true },
        CustomAccessibilityAction("Rimuovi dalla dashboard") { onRemove(item.id); true },
    )
}

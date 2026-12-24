package com.pcc.core.commands

import kotlin.coroutines.cancellation.CancellationException

/**
 * [runCatching] for a request to the PC: a request given up because its screen was left (or a newer one replaced it)
 * is not an error to show. [onCancel] tidies up («busy»), then the cancellation goes on.
 */
internal inline fun <T> request(onCancel: () -> Unit, block: () -> T): Result<T> =
    runCatching(block).onFailure { if (it is CancellationException) { onCancel(); throw it } }

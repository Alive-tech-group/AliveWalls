package com.alivewall.app.ui.components

import android.graphics.BitmapFactory
import android.util.LruCache
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.File
import kotlin.math.max

/**
 * Lightweight in-memory LRU cache with async IO downsampled decoding.
 * Eliminates all main-thread BitmapFactory.decodeFile stalls during scrolling & tab swipes.
 */
object ThumbnailCache {
    private val cache = object : LruCache<String, ImageBitmap>(48) {}

    fun get(key: String): ImageBitmap? = cache.get(key)

    fun evict(path: String) {
        val prefix = "$path@"
        val snapshot = cache.snapshot()
        for (k in snapshot.keys) {
            if (k == path || k.startsWith(prefix)) {
                cache.remove(k)
            }
        }
    }

    suspend fun load(path: String, maxSidePx: Int = 560): ImageBitmap? {
        val key = "$path@$maxSidePx"
        cache.get(key)?.let { return it }

        val decoded = withContext(Dispatchers.IO) {
            val file = File(path)
            if (!file.exists() || !file.isFile) return@withContext null
            runCatching {
                val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
                BitmapFactory.decodeFile(file.absolutePath, bounds)
                val maxDim = max(bounds.outWidth, bounds.outHeight).coerceAtLeast(1)
                var sample = 1
                while (maxDim / (sample * 2) >= maxSidePx) {
                    sample *= 2
                }
                val opts = BitmapFactory.Options().apply {
                    inSampleSize = sample
                }
                BitmapFactory.decodeFile(file.absolutePath, opts)?.asImageBitmap()
            }.getOrNull()
        }
        if (decoded != null) {
            cache.put(key, decoded)
        }
        return decoded
    }
}

@Composable
fun rememberCachedThumbnail(path: String?, maxSidePx: Int = 560): ImageBitmap? {
    val key = path?.let { "$it@$maxSidePx" }
    val initial = key?.let { ThumbnailCache.get(it) }
    val state by produceState(initialValue = initial, key1 = path, key2 = maxSidePx) {
        if (path.isNullOrBlank()) {
            value = null
            return@produceState
        }
        val cached = ThumbnailCache.get("$path@$maxSidePx")
        if (cached != null) {
            value = cached
        } else {
            value = ThumbnailCache.load(path, maxSidePx)
        }
    }
    return state
}

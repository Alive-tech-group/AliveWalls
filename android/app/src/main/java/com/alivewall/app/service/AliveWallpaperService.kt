package com.alivewall.app.service

import android.app.KeyguardManager
import android.app.Presentation
import android.app.WallpaperColors
import android.content.BroadcastReceiver
import android.content.ComponentCallbacks2
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.ImageDecoder
import android.graphics.Rect
import android.graphics.RectF
import android.graphics.RenderEffect
import android.graphics.Shader
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import android.hardware.display.DisplayManager
import android.hardware.display.VirtualDisplay
import android.media.MediaPlayer
import android.os.BatteryManager
import android.os.Bundle
import android.os.PowerManager
import android.os.SystemClock
import android.service.wallpaper.WallpaperService
import android.util.Log
import android.view.Display
import android.view.MotionEvent
import android.view.Surface
import android.view.SurfaceHolder
import android.view.View
import android.view.ViewGroup
import android.view.WindowManager
import android.webkit.WebView
import android.widget.FrameLayout
import com.alivewall.app.AliveWallApp
import com.alivewall.app.data.EngineSettings
import com.alivewall.app.data.LivelyPropertiesParser
import com.alivewall.app.data.LivelyProperty
import com.alivewall.app.data.WallpaperCommand
import com.alivewall.app.data.WallpaperItem
import com.alivewall.app.data.WallpaperStateBus
import com.alivewall.app.data.WallpaperType
import com.alivewall.app.data.WallpaperVisualEffects
import com.alivewall.app.engine.WebWallpaperRuntime
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.lang.ref.WeakReference
import java.util.concurrent.CopyOnWriteArrayList
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.roundToInt

class AliveWallpaperService : WallpaperService() {

    private val activeEngines = CopyOnWriteArrayList<WeakReference<AliveEngine>>()

    override fun onCreateEngine(): Engine {
        val engine = AliveEngine()
        activeEngines.add(WeakReference(engine))
        return engine
    }

    override fun onTrimMemory(level: Int) {
        super.onTrimMemory(level)
        if (level >= ComponentCallbacks2.TRIM_MEMORY_UI_HIDDEN) {
            val iterator = activeEngines.iterator()
            while (iterator.hasNext()) {
                val ref = iterator.next()
                val engine = ref.get()
                if (engine == null) {
                    activeEngines.remove(ref)
                } else {
                    engine.onMemoryPressure()
                }
            }
        }
    }

    private inner class WebWallpaperPresentation(
        outerContext: Context,
        display: Display,
        private val webView: WebView
    ) : Presentation(outerContext, display) {
        private val dimOverlay = View(outerContext).apply {
            setBackgroundColor(Color.TRANSPARENT)
            isClickable = false
            isFocusable = false
        }

        override fun onCreate(savedInstanceState: Bundle?) {
            super.onCreate(savedInstanceState)
            window?.addFlags(
                WindowManager.LayoutParams.FLAG_HARDWARE_ACCELERATED or
                    WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or
                    WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL or
                    WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS or
                    WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN
            )
            window?.setLayout(
                WindowManager.LayoutParams.MATCH_PARENT,
                WindowManager.LayoutParams.MATCH_PARENT
            )
            val root = FrameLayout(context).apply {
                setBackgroundColor(Color.BLACK)
                addView(
                    webView,
                    FrameLayout.LayoutParams(
                        FrameLayout.LayoutParams.MATCH_PARENT,
                        FrameLayout.LayoutParams.MATCH_PARENT
                    )
                )
                addView(
                    dimOverlay,
                    FrameLayout.LayoutParams(
                        FrameLayout.LayoutParams.MATCH_PARENT,
                        FrameLayout.LayoutParams.MATCH_PARENT
                    )
                )
            }
            setContentView(root)
        }

        fun applyVisualEffects(blurPx: Float, dimPercent: Int) {
            runCatching {
                webView.setRenderEffect(
                    if (blurPx > 0.5f) RenderEffect.createBlurEffect(blurPx, blurPx, Shader.TileMode.CLAMP)
                    else null
                )
                val alpha = (dimPercent.coerceIn(0, 80) * 255) / 100
                dimOverlay.setBackgroundColor(Color.argb(alpha, 0, 0, 0))
            }
        }
    }

    private inner class AliveEngine : Engine(), SensorEventListener {

        private val tag = "AliveEngine"
        private val app by lazy { applicationContext as AliveWallApp }
        private val displayManager by lazy { getSystemService(Context.DISPLAY_SERVICE) as DisplayManager }
        private val powerManager by lazy { getSystemService(Context.POWER_SERVICE) as PowerManager }
        private val keyguardManager by lazy { getSystemService(Context.KEYGUARD_SERVICE) as KeyguardManager }
        private val sensorManager by lazy { getSystemService(Context.SENSOR_SERVICE) as SensorManager }

        private val scope = CoroutineScope(Dispatchers.Main.immediate + SupervisorJob())
        private var hibernateJob: Job? = null
        private var recoveryJob: Job? = null
        private var delayedPauseJob: Job? = null
        private var liveColorCaptureJob: Job? = null

        private var initialized: Boolean = false
        private var settings: EngineSettings = EngineSettings()
        private var currentItem: WallpaperItem? = null
        private var currentProperties: List<LivelyProperty> = emptyList()
        private var currentEffects: WallpaperVisualEffects = WallpaperVisualEffects()
        private var cachedWallpaperColors: WallpaperColors? = null
        private var lastSyncedMonetKey: String? = null

        private var surfaceWidth: Int = 0
        private var surfaceHeight: Int = 0
        private var scaledWidth: Int = 0
        private var scaledHeight: Int = 0
        private var isSurfaceReady: Boolean = false
        private var engineVisible: Boolean = false
        private var screenOff: Boolean = false
        private var isAnimating: Boolean = false
        private var webPageLoaded: Boolean = false
        private var consecutiveCrashCount: Int = 0
        private var lastCrashMs: Long = 0L

        private var isLowBatteryUnplugged: Boolean = false
        private var receiversRegistered: Boolean = false
        private var gyroRegistered: Boolean = false
        private var lastGyroDispatchMs: Long = 0L
        private var lastGyroPitch: Float = 0f
        private var lastGyroRoll: Float = 0f
        private var lastParallaxMs: Long = 0L
        private var lastParallaxX: Float = -1f
        private val rotationMatrix = FloatArray(9)
        private val orientation = FloatArray(3)

        // Renderer state guards to avoid redundant VirtualDisplay/WebView recreation
        private var renderedItemId: String? = null
        private var renderedScale: Float = -1f
        private var renderedSurface: Surface? = null

        // Web mode objects
        private var virtualDisplay: VirtualDisplay? = null
        private var presentation: WebWallpaperPresentation? = null
        private var webView: WebView? = null

        // Video mode object
        private var mediaPlayer: MediaPlayer? = null

        // Static image mode objects (0% idle CPU/GPU)
        private var imageBitmap: Bitmap? = null
        private var imageParallaxOffset: Float = 0.5f

        // Cached placeholder bitmap used whenever WebView/Video is hibernated or recovering
        private var placeholderBitmap: Bitmap? = null
        private var placeholderItemId: String? = null

        private val systemStateReceiver = object : BroadcastReceiver() {
            override fun onReceive(context: Context?, intent: Intent?) {
                when (intent?.action) {
                    Intent.ACTION_BATTERY_CHANGED -> {
                        val level = intent.getIntExtra(BatteryManager.EXTRA_LEVEL, -1)
                        val scale = intent.getIntExtra(BatteryManager.EXTRA_SCALE, 100).coerceAtLeast(1)
                        val status = intent.getIntExtra(BatteryManager.EXTRA_STATUS, -1)
                        val charging = status == BatteryManager.BATTERY_STATUS_CHARGING ||
                            status == BatteryManager.BATTERY_STATUS_FULL
                        val pct = (level * 100f) / scale
                        isLowBatteryUnplugged = !charging && level >= 0 && pct < 15f
                        updatePlaybackState()
                    }
                    Intent.ACTION_SCREEN_OFF -> {
                        screenOff = true
                        updatePlaybackState()
                        updateSensorState()
                    }
                    Intent.ACTION_SCREEN_ON -> {
                        screenOff = false
                        updatePlaybackState()
                        updateSensorState()
                    }
                    PowerManager.ACTION_POWER_SAVE_MODE_CHANGED,
                    Intent.ACTION_USER_PRESENT -> {
                        screenOff = !powerManager.isInteractive
                        updatePlaybackState()
                        updateSensorState()
                    }
                }
            }
        }

        override fun onCreate(surfaceHolder: SurfaceHolder) {
            super.onCreate(surfaceHolder)
            setTouchEventsEnabled(true)
            setOffsetNotificationsEnabled(true)
            screenOff = !powerManager.isInteractive
            registerReceivers()

            scope.launch {
                settings = app.settingsRepository.getCurrent()
                app.wallpaperRepository.loadLibrary()
                loadActiveWallpaperState()
                initialized = true
                syncRendererIfNeeded(surfaceHolder)
                updatePlaybackState()
                updateSensorState()

                app.settingsRepository.settingsFlow.drop(1).collectLatest { newSettings ->
                    applyNewSettings(newSettings)
                }
            }

            scope.launch {
                WallpaperStateBus.commands.collect { cmd ->
                    if (!initialized) return@collect
                    when (cmd) {
                        is WallpaperCommand.ReloadActiveWallpaper -> {
                            settings = app.settingsRepository.getCurrent()
                            app.wallpaperRepository.loadLibrary()
                            loadActiveWallpaperState()
                            renderedItemId = null
                            consecutiveCrashCount = 0
                            syncRendererIfNeeded(getSurfaceHolder())
                            updatePlaybackState()
                            updateSensorState()
                        }
                        is WallpaperCommand.UpdateProperty -> {
                            if (cmd.wallpaperId == currentItem?.id) {
                                val js = LivelyPropertiesParser.buildPropertyUpdateJs(cmd.key, cmd.jsValueLiteral)
                                webView?.evaluateJavascript(js, null)
                                currentItem?.let { item ->
                                    currentProperties = app.wallpaperRepository.loadPropertiesFor(item)
                                    // Re-extract Monet colors from the customized wallpaper after repaint
                                    webView?.let { wv ->
                                        scheduleLiveWebColorExtraction(item, wv, forceOverwriteThumbnail = true)
                                    }
                                }
                            }
                        }
                        is WallpaperCommand.EffectsChanged -> {
                            if (cmd.wallpaperId == currentItem?.id) {
                                currentEffects = cmd.effects
                                applyLiveEffects()
                                currentItem?.let { item ->
                                    webView?.let { wv ->
                                        scheduleLiveWebColorExtraction(item, wv, forceOverwriteThumbnail = true)
                                    }
                                }
                            }
                        }
                        is WallpaperCommand.SettingsChanged -> {
                            applyNewSettings(cmd.settings)
                        }
                    }
                }
            }
        }

        override fun onComputeColors(): WallpaperColors? = cachedWallpaperColors

        private fun refreshWallpaperColorsAsync(item: WallpaperItem?) {
            if (item == null) {
                cachedWallpaperColors = null
                runCatching { notifyColorsChanged() }
                return
            }
            scope.launch {
                val colors = withContext(Dispatchers.IO) {
                    val path = item.thumbnailPath ?: if (item.type == WallpaperType.LOCAL_IMAGE) {
                        app.wallpaperRepository.resolveLocalImageFile(item)?.absolutePath
                    } else null
                    if (path.isNullOrBlank()) return@withContext null
                    val file = File(path)
                    if (!file.exists()) return@withContext null
                    runCatching {
                        val opts = BitmapFactory.Options().apply { inSampleSize = 4 }
                        val bmp = BitmapFactory.decodeFile(file.absolutePath, opts) ?: return@runCatching null
                        val scaled = Bitmap.createScaledBitmap(bmp, 96, 96, true)
                        val result = WallpaperColors.fromBitmap(scaled)
                        if (scaled !== bmp) scaled.recycle()
                        bmp.recycle()
                        result
                    }.getOrNull()
                }
                if (colors != null) {
                    cachedWallpaperColors = colors
                    runCatching { notifyColorsChanged() }
                }

                // Sync system Monet colors via Shizuku/Root when enabled and active wallpaper changed
                if (settings.systemColorSyncEnabled && !isPreview) {
                    val syncKey = "${item.id}:${settings.monetColorSpec.name}:${settings.monetStyle.name}:${settings.monetChromaScale}:${settings.monetLightnessBias}:${settings.monetUseCustomSeed}:${settings.monetCustomSeedHex}"
                    if (syncKey != lastSyncedMonetKey) {
                        lastSyncedMonetKey = syncKey
                        app.systemColorThemer.syncWallpaperColors(item, settings)
                    }
                }
            }
        }

        private fun effectiveEffects(): Pair<Float, Int> {
            return if (settings.focusModeEnabled) {
                max(currentEffects.blurRadius, 16f) to max(currentEffects.dimPercent, 45)
            } else {
                currentEffects.blurRadius to currentEffects.dimPercent
            }
        }

        private fun applyLiveEffects() {
            val (blur, dim) = effectiveEffects()
            presentation?.applyVisualEffects(blur, dim)
            if (currentItem?.type == WallpaperType.LOCAL_IMAGE && imageBitmap != null) {
                drawImageFrame(getSurfaceHolder())
            }
        }

        private suspend fun applyNewSettings(newSettings: EngineSettings) {
            val prev = settings
            settings = newSettings
            if (prev.focusModeEnabled != newSettings.focusModeEnabled) {
                applyLiveEffects()
            }
            if (prev.activeWallpaperId != newSettings.activeWallpaperId) {
                loadActiveWallpaperState()
                renderedItemId = null
                consecutiveCrashCount = 0
                syncRendererIfNeeded(getSurfaceHolder())
            } else if (prev.renderScale != newSettings.renderScale && webView != null) {
                syncRendererIfNeeded(getSurfaceHolder())
            } else {
                webView?.evaluateJavascript(WebWallpaperRuntime.applyRuntimeSettingsJs(newSettings), null)
                val vol = if (newSettings.muteAudio) 0f else 1f
                runCatching { mediaPlayer?.setVolume(vol, vol) }
            }
            updateSensorState()
            updatePlaybackState()
        }

        private suspend fun loadActiveWallpaperState() {
            val item = app.wallpaperRepository.getWallpaperById(settings.activeWallpaperId)
            currentItem = item
            currentProperties = if (item != null) {
                app.wallpaperRepository.loadPropertiesFor(item)
            } else {
                emptyList()
            }
            currentEffects = if (item != null) {
                app.wallpaperRepository.loadEffectsFor(item.id)
            } else {
                WallpaperVisualEffects()
            }
            if (item?.id != placeholderItemId) {
                runCatching { placeholderBitmap?.recycle() }
                placeholderBitmap = null
                placeholderItemId = null
            }
            refreshWallpaperColorsAsync(item)
        }

        override fun onSurfaceChanged(holder: SurfaceHolder, format: Int, width: Int, height: Int) {
            super.onSurfaceChanged(holder, format, width, height)
            surfaceWidth = width
            surfaceHeight = height
            isSurfaceReady = holder.surface?.isValid == true && width > 0 && height > 0
            if (!isSurfaceReady || !initialized) return

            val vd = virtualDisplay
            val item = currentItem
            if (item != null && item.type == WallpaperType.LOCAL_IMAGE && imageBitmap != null &&
                renderedItemId == item.id && renderedSurface == holder.surface
            ) {
                drawImageFrame(holder)
                updatePlaybackState()
            } else if (vd != null && item != null && item.type != WallpaperType.LOCAL_VIDEO &&
                item.type != WallpaperType.LOCAL_IMAGE &&
                renderedItemId == item.id && renderedScale == settings.renderScale &&
                renderedSurface == holder.surface
            ) {
                computeScaledSize(width, height)
                runCatching {
                    vd.resize(scaledWidth, scaledHeight, scaledDpi())
                }.onFailure {
                    renderedItemId = null
                    syncRendererIfNeeded(holder)
                }
                updatePlaybackState()
            } else {
                syncRendererIfNeeded(holder)
            }
        }

        override fun onSurfaceDestroyed(holder: SurfaceHolder) {
            isSurfaceReady = false
            hibernateJob?.cancel()
            hibernateJob = null
            recoveryJob?.cancel()
            recoveryJob = null
            delayedPauseJob?.cancel()
            delayedPauseJob = null
            liveColorCaptureJob?.cancel()
            liveColorCaptureJob = null
            releaseAllRenderers()
            unregisterGyro()
            super.onSurfaceDestroyed(holder)
        }

        override fun onVisibilityChanged(visible: Boolean) {
            super.onVisibilityChanged(visible)
            engineVisible = visible
            if (visible) {
                screenOff = !powerManager.isInteractive
            }
            updatePlaybackState()
            updateSensorState()
        }

        override fun onTouchEvent(event: MotionEvent) {
            if (settings.touchEnabled && isAnimating) {
                val wv = webView
                if (wv != null && surfaceWidth > 0 && surfaceHeight > 0 && scaledWidth > 0 && scaledHeight > 0) {
                    val scaleX = scaledWidth.toFloat() / surfaceWidth.toFloat()
                    val scaleY = scaledHeight.toFloat() / surfaceHeight.toFloat()
                    val transformed = MotionEvent.obtain(event)
                    try {
                        transformed.setLocation(event.x * scaleX, event.y * scaleY)
                        wv.dispatchTouchEvent(transformed)
                    } finally {
                        transformed.recycle()
                    }
                }
            }
            super.onTouchEvent(event)
        }

        override fun onOffsetsChanged(
            xOffset: Float,
            yOffset: Float,
            xOffsetStep: Float,
            yOffsetStep: Float,
            xPixelOffset: Int,
            yPixelOffset: Int
        ) {
            super.onOffsetsChanged(xOffset, yOffset, xOffsetStep, yOffsetStep, xPixelOffset, yPixelOffset)
            if (!settings.parallaxEnabled || !isAnimating) return
            val item = currentItem ?: return
            val now = SystemClock.elapsedRealtime()
            if (now - lastParallaxMs < 33L) return
            if (abs(xOffset - lastParallaxX) < 0.005f) return
            lastParallaxMs = now
            lastParallaxX = xOffset
            if (item.type == WallpaperType.LOCAL_IMAGE) {
                imageParallaxOffset = xOffset.coerceIn(0f, 1f)
                drawImageFrame(getSurfaceHolder())
                return
            }
            val wv = webView ?: return
            val js = "if(window.__ALIVE_DISPATCH_PARALLAX__){window.__ALIVE_DISPATCH_PARALLAX__($xOffset,$yOffset,$xOffsetStep,$yOffsetStep);}"
            wv.evaluateJavascript(js, null)
        }

        fun onMemoryPressure() {
            scope.launch {
                // Only unload under memory pressure when truly hidden (never while visible on screen!)
                if (!engineVisible && (webView != null || mediaPlayer != null)) {
                    Log.i(tag, "Unloading hidden wallpaper renderer due to memory pressure")
                    releaseAllRenderers()
                    drawPlaceholderIfAvailable(getSurfaceHolder())
                }
            }
        }

        override fun onDestroy() {
            hibernateJob?.cancel()
            hibernateJob = null
            recoveryJob?.cancel()
            recoveryJob = null
            delayedPauseJob?.cancel()
            delayedPauseJob = null
            liveColorCaptureJob?.cancel()
            liveColorCaptureJob = null
            unregisterGyro()
            unregisterReceivers()
            releaseAllRenderers()
            runCatching { placeholderBitmap?.recycle() }
            placeholderBitmap = null
            activeEngines.removeIf { it.get() == null || it.get() === this }
            scope.cancel()
            super.onDestroy()
        }

        private fun syncRendererIfNeeded(holder: SurfaceHolder) {
            val surface = holder.surface
            if (surface == null || !surface.isValid || surfaceWidth <= 0 || surfaceHeight <= 0) return

            val item = currentItem
            if (item == null) {
                if (webView != null || mediaPlayer != null || virtualDisplay != null) {
                    releaseAllRenderers()
                }
                drawFallbackFrame(holder, Color.parseColor("#141519"))
                return
            }

            // Only defer creating heavy Web/Video renderers when completely invisible behind another app
            if (item.type != WallpaperType.LOCAL_IMAGE && !engineVisible && !isPreview) {
                return
            }

            val alreadyCurrent = renderedItemId == item.id &&
                (item.type == WallpaperType.LOCAL_IMAGE || renderedScale == settings.renderScale) &&
                renderedSurface == surface &&
                when (item.type) {
                    WallpaperType.LOCAL_IMAGE -> imageBitmap != null
                    WallpaperType.LOCAL_VIDEO -> mediaPlayer != null
                    else -> webView != null && virtualDisplay != null && presentation?.isShowing == true
                }

            if (alreadyCurrent) return

            releaseAllRenderers()
            when (item.type) {
                WallpaperType.LOCAL_IMAGE -> startImageRenderer(holder, item)
                WallpaperType.LOCAL_VIDEO -> startVideoRenderer(holder, item)
                else -> startWebRenderer(holder, item)
            }
            renderedItemId = item.id
            renderedScale = settings.renderScale
            renderedSurface = surface
        }

        private fun startImageRenderer(holder: SurfaceHolder, item: WallpaperItem) {
            val file = app.wallpaperRepository.resolveLocalImageFile(item)
            if (file == null) {
                drawFallbackFrame(holder, Color.parseColor("#141519"))
                return
            }
            try {
                val targetW = if (settings.parallaxEnabled) (surfaceWidth * 1.08f).roundToInt() else surfaceWidth
                val targetH = surfaceHeight
                val source = ImageDecoder.createSource(file)
                val decoded = ImageDecoder.decodeBitmap(source) { decoder, info, _ ->
                    decoder.allocator = ImageDecoder.ALLOCATOR_SOFTWARE
                    val srcW = info.size.width.coerceAtLeast(1)
                    val srcH = info.size.height.coerceAtLeast(1)
                    val scale = max(targetW.toFloat() / srcW, targetH.toFloat() / srcH)
                    val outW = max(1, (srcW * scale).roundToInt())
                    val outH = max(1, (srcH * scale).roundToInt())
                    decoder.setTargetSize(outW, outH)
                }
                imageBitmap = decoded
                drawImageFrame(holder)
            } catch (t: Throwable) {
                Log.e(tag, "Failed to decode static photo wallpaper", t)
                drawFallbackFrame(holder, Color.parseColor("#141519"))
            }
        }

        private fun drawImageFrame(holder: SurfaceHolder) {
            val bmp = imageBitmap ?: return
            drawBitmapCenterCrop(holder, bmp, useParallax = true)
        }

        private fun drawBitmapCenterCrop(holder: SurfaceHolder, bmp: Bitmap, useParallax: Boolean) {
            if (bmp.isRecycled) return
            val surface = holder.surface
            if (surface == null || !surface.isValid || surfaceWidth <= 0 || surfaceHeight <= 0) return

            runCatching {
                val canvas: Canvas = holder.lockHardwareCanvas()
                try {
                    val bmpW = bmp.width.toFloat()
                    val bmpH = bmp.height.toFloat()
                    val viewW = surfaceWidth.toFloat()
                    val viewH = surfaceHeight.toFloat()

                    val scale = max(viewW / bmpW, viewH / bmpH)
                    val visibleSrcW = (viewW / scale).coerceAtMost(bmpW)
                    val visibleSrcH = (viewH / scale).coerceAtMost(bmpH)
                    val extraW = (bmpW - visibleSrcW).coerceAtLeast(0f)
                    val left = if (useParallax && settings.parallaxEnabled && extraW > 1f) {
                        extraW * imageParallaxOffset.coerceIn(0f, 1f)
                    } else {
                        extraW / 2f
                    }
                    val top = ((bmpH - visibleSrcH).coerceAtLeast(0f)) / 2f
                    val srcRect = Rect(
                        left.roundToInt(),
                        top.roundToInt(),
                        (left + visibleSrcW).roundToInt().coerceAtMost(bmp.width),
                        (top + visibleSrcH).roundToInt().coerceAtMost(bmp.height)
                    )
                    val dstRect = RectF(0f, 0f, viewW, viewH)
                    canvas.drawColor(Color.BLACK)
                    canvas.drawBitmap(bmp, srcRect, dstRect, null)
                    val (_, dimPct) = effectiveEffects()
                    if (dimPct > 0) {
                        canvas.drawColor(Color.argb((dimPct.coerceIn(0, 80) * 255) / 100, 0, 0, 0))
                    }
                } finally {
                    holder.unlockCanvasAndPost(canvas)
                }
            }
        }

        /**
         * Draws the wallpaper's cached thumbnail onto the Surface whenever the VirtualDisplay/MediaPlayer
         * is torn down (e.g. after hibernation or a WebView renderer crash), preventing black voids.
         */
        private fun drawPlaceholderIfAvailable(holder: SurfaceHolder) {
            if (virtualDisplay != null || mediaPlayer != null) return
            val item = currentItem ?: return
            val existing = placeholderBitmap
            if (existing != null && !existing.isRecycled && placeholderItemId == item.id) {
                drawBitmapCenterCrop(holder, existing, useParallax = false)
                return
            }
            val thumbPath = item.thumbnailPath ?: return
            val file = File(thumbPath)
            if (!file.exists()) return
            scope.launch {
                val bmp = withContext(Dispatchers.IO) {
                    runCatching { BitmapFactory.decodeFile(file.absolutePath) }.getOrNull()
                }
                if (bmp != null) {
                    if (currentItem?.id == item.id && virtualDisplay == null && mediaPlayer == null) {
                        runCatching { placeholderBitmap?.recycle() }
                        placeholderBitmap = bmp
                        placeholderItemId = item.id
                        drawBitmapCenterCrop(getSurfaceHolder(), bmp, useParallax = false)
                    } else {
                        bmp.recycle()
                    }
                }
            }
        }

        private fun startVideoRenderer(holder: SurfaceHolder, item: WallpaperItem) {
            val file = app.wallpaperRepository.resolveLocalVideoFile(item)
            if (file == null) {
                drawFallbackFrame(holder, Color.parseColor("#141519"))
                return
            }
            try {
                val mp = MediaPlayer().apply {
                    setSurface(holder.surface)
                    setDataSource(file.absolutePath)
                    isLooping = true
                    setVideoScalingMode(MediaPlayer.VIDEO_SCALING_MODE_SCALE_TO_FIT_WITH_CROPPING)
                    val vol = if (settings.muteAudio) 0f else 1f
                    setVolume(vol, vol)
                    setOnPreparedListener { player ->
                        if (shouldAnimate()) {
                            runCatching { player.start() }
                        } else {
                            // Seek to frame 0 so the first video frame renders instead of a black screen
                            runCatching { player.seekTo(1) }
                        }
                    }
                    setOnErrorListener { _, what, extra ->
                        Log.e(tag, "MediaPlayer error: what=$what extra=$extra")
                        true
                    }
                    prepareAsync()
                }
                mediaPlayer = mp
            } catch (t: Throwable) {
                Log.e(tag, "Failed to start video wallpaper", t)
                drawPlaceholderIfAvailable(holder)
            }
        }

        private fun startWebRenderer(holder: SurfaceHolder, item: WallpaperItem) {
            val url = WebWallpaperRuntime.resolveUrl(item)
            if (url.isBlank()) {
                drawFallbackFrame(holder, Color.parseColor("#141519"))
                return
            }
            computeScaledSize(surfaceWidth, surfaceHeight)
            webPageLoaded = false

            try {
                val flags = DisplayManager.VIRTUAL_DISPLAY_FLAG_PRESENTATION or
                    DisplayManager.VIRTUAL_DISPLAY_FLAG_OWN_CONTENT_ONLY
                val vd = displayManager.createVirtualDisplay(
                    "AliveWallDisplay",
                    scaledWidth,
                    scaledHeight,
                    scaledDpi(),
                    holder.surface,
                    flags
                )
                if (vd == null) {
                    drawPlaceholderIfAvailable(holder)
                    return
                }
                virtualDisplay = vd

                val displayCtx = createDisplayContext(vd.display)
                val wv = WebView(displayCtx)
                WebWallpaperRuntime.configureWebView(
                    webView = wv,
                    context = applicationContext,
                    settingsProvider = { settings },
                    propertiesProvider = { currentProperties },
                    onPageReady = {
                        webPageLoaded = true
                        consecutiveCrashCount = 0
                        // Always extract from the rendered page AFTER customized LivelyProperties are injected!
                        scheduleLiveWebColorExtraction(
                            item = item,
                            targetWebView = wv,
                            forceOverwriteThumbnail = currentProperties.isNotEmpty()
                        )
                        // If we started on lock screen or Focus Mode, let the page paint 1–2 frames
                        // before pausing so the surface shows the actual wallpaper instead of black!
                        if (!shouldAnimate()) {
                            delayedPauseJob?.cancel()
                            delayedPauseJob = scope.launch {
                                delay(450L)
                                if (!shouldAnimate()) {
                                    pauseWebViewInPlace()
                                }
                            }
                        }
                    },
                    onRenderProcessGone = { didCrash ->
                        handleWebRenderProcessGone(didCrash)
                    }
                )
                webView = wv

                val pres = WebWallpaperPresentation(displayCtx, vd.display, wv)
                pres.show()
                presentation = pres
                val (blur, dim) = effectiveEffects()
                pres.applyVisualEffects(blur, dim)

                wv.loadUrl(url)
            } catch (t: Throwable) {
                Log.e(tag, "VirtualDisplay + Presentation failed; using fallback", t)
                releaseAllRenderers()
                drawPlaceholderIfAvailable(holder)
            }
        }

        /**
         * Captures a live frame from the running WebView AFTER customized LivelyProperties & effects paint
         * so both stock Android WallpaperColors and Shizuku/Root Monet sync extract the REAL customized
         * wallpaper colors instead of the default uncustomized base image.
         */
        private fun scheduleLiveWebColorExtraction(
            item: WallpaperItem,
            targetWebView: WebView,
            forceOverwriteThumbnail: Boolean = false
        ) {
            liveColorCaptureJob?.cancel()
            liveColorCaptureJob = scope.launch {
                delay(950L)
                if (webView !== targetWebView || currentItem?.id != item.id) return@launch
                if (targetWebView.width < 32 || targetWebView.height < 32) return@launch

                val (_, dimPct) = effectiveEffects()
                val captured = runCatching {
                    val bmp = Bitmap.createBitmap(160, 160, Bitmap.Config.ARGB_8888)
                    val canvas = Canvas(bmp)
                    val sx = 160f / targetWebView.width.toFloat()
                    val sy = 160f / targetWebView.height.toFloat()
                    canvas.scale(sx, sy)
                    targetWebView.draw(canvas)
                    if (dimPct > 0) {
                        canvas.drawColor(Color.argb((dimPct.coerceIn(0, 80) * 255) / 100, 0, 0, 0))
                    }
                    bmp
                }.getOrNull() ?: return@launch

                try {
                    val colors = withContext(Dispatchers.IO) {
                        runCatching { WallpaperColors.fromBitmap(captured) }.getOrNull()
                    }
                    if (colors != null) {
                        cachedWallpaperColors = colors
                        runCatching { notifyColorsChanged() }
                    }

                    // Save/update thumbnail when missing OR after customization so Monet UI reflects the customized look
                    if (item.thumbnailPath.isNullOrBlank() || forceOverwriteThumbnail) {
                        val savedPath = withContext(Dispatchers.IO) {
                            val dir = File(app.filesDir, "captured_thumbs").apply { mkdirs() }
                            val outFile = File(dir, "${app.wallpaperRepository.safeId(item.id)}.jpg")
                            runCatching {
                                outFile.outputStream().use { fos ->
                                    captured.compress(Bitmap.CompressFormat.JPEG, 86, fos)
                                }
                                outFile.absolutePath
                            }.getOrNull()
                        }
                        if (savedPath != null) {
                            app.wallpaperRepository.updateThumbnail(item.id, savedPath)
                            currentItem = currentItem?.copy(thumbnailPath = savedPath)
                        }
                    }

                    if (settings.systemColorSyncEnabled && !isPreview) {
                        val syncKey = if (forceOverwriteThumbnail) {
                            "custom:${item.id}:${System.currentTimeMillis()}"
                        } else {
                            "live:${item.id}:${settings.monetColorSpec.name}:${settings.monetStyle.name}:${settings.monetChromaScale}:${settings.monetLightnessBias}:${settings.monetUseCustomSeed}:${settings.monetCustomSeedHex}"
                        }
                        if (syncKey != lastSyncedMonetKey) {
                            lastSyncedMonetKey = syncKey
                            app.systemColorThemer.syncWallpaperColors(item, settings, fallbackBitmap = captured)
                        }
                    }
                } finally {
                    if (!captured.isRecycled) captured.recycle()
                }
            }
        }

        /**
         * Recovers automatically when Android's Low Memory Killer (LMK) or GPU driver
         * terminates the Chromium WebView renderer process — the #1 cause of sudden black screens.
         */
        private fun handleWebRenderProcessGone(didCrash: Boolean) {
            Log.w(tag, "WebView render process gone (didCrash=$didCrash); recovering cleanly")
            val now = SystemClock.elapsedRealtime()
            if (now - lastCrashMs > 60_000L) {
                consecutiveCrashCount = 0
            }
            lastCrashMs = now
            consecutiveCrashCount++

            // Detach and release dead WebView safely
            releaseAllRenderers()
            drawPlaceholderIfAvailable(getSurfaceHolder())

            if (consecutiveCrashCount > 4) {
                Log.e(tag, "Too many consecutive WebView crashes; holding placeholder thumbnail")
                return
            }

            recoveryJob?.cancel()
            recoveryJob = scope.launch {
                val backoff = (350L * consecutiveCrashCount).coerceAtMost(2500L)
                delay(backoff)
                if (engineVisible && isSurfaceReady && currentItem != null) {
                    syncRendererIfNeeded(getSurfaceHolder())
                    updatePlaybackState()
                }
            }
        }

        private fun drawFallbackFrame(holder: SurfaceHolder, color: Int) {
            runCatching {
                val canvas: Canvas = holder.lockHardwareCanvas()
                try {
                    canvas.drawColor(color)
                } finally {
                    holder.unlockCanvasAndPost(canvas)
                }
            }
        }

        private fun computeScaledSize(w: Int, h: Int) {
            // IMPORTANT: VirtualDisplay MUST match the full WallpaperService surface 1:1.
            // Scaling VirtualDisplay dimensions below surfaceWidth/surfaceHeight causes Samsung One UI
            // and SurfaceFlinger to crop into the top-left corner with black right/bottom bars!
            // `settings.renderScale` is applied safely inside WebView via `window.devicePixelRatio`.
            scaledWidth = max(160, w)
            scaledHeight = max(160, h)
        }

        private fun scaledDpi(): Int {
            return resources.displayMetrics.densityDpi.coerceAtLeast(160)
        }

        private fun shouldAnimate(): Boolean {
            if (!engineVisible || !isSurfaceReady) return false
            if (screenOff || !powerManager.isInteractive) return false
            if (settings.focusModeEnabled) return false
            if (settings.pauseOnBatterySaver && powerManager.isPowerSaveMode) return false
            if (settings.pauseOnLowBattery && isLowBatteryUnplugged) return false
            if (settings.pauseOnLockScreen && keyguardManager.isKeyguardLocked) return false
            return true
        }

        private fun pauseWebViewInPlace() {
            // IMPORTANT: Keep webView VISIBLE and keep virtualDisplay.surface attached!
            // Detaching virtualDisplay.surface or hiding webView causes black screens on Android 12–16 GPUs.
            // Pausing JS/RAF + onPause() + pauseTimers() drops CPU/GPU to ~0% while freezing the last frame cleanly.
            webView?.apply {
                evaluateJavascript(WebWallpaperRuntime.applyPausedJs(true), null)
                onPause()
                pauseTimers()
            }
        }

        private fun resumeWebViewInPlace() {
            presentation?.let { pres ->
                if (!pres.isShowing) {
                    runCatching { pres.show() }
                }
            }
            webView?.apply {
                if (visibility != View.VISIBLE) visibility = View.VISIBLE
                onResume()
                resumeTimers()
                evaluateJavascript(WebWallpaperRuntime.applyPausedJs(false), null)
                invalidate()
            }
        }

        private fun updatePlaybackState() {
            val animate = shouldAnimate()
            if (animate) {
                hibernateJob?.cancel()
                hibernateJob = null
                delayedPauseJob?.cancel()
                delayedPauseJob = null

                // Recreate renderer if it was hibernated, deferred, or lost
                if (initialized && currentItem != null &&
                    (webView == null && mediaPlayer == null && imageBitmap == null ||
                        (currentItem?.type != WallpaperType.LOCAL_IMAGE &&
                            currentItem?.type != WallpaperType.LOCAL_VIDEO &&
                            presentation?.isShowing != true))
                ) {
                    syncRendererIfNeeded(getSurfaceHolder())
                }

                val wasAnimating = isAnimating
                isAnimating = true

                if (currentItem?.type == WallpaperType.LOCAL_IMAGE && imageBitmap != null) {
                    drawImageFrame(getSurfaceHolder())
                    return
                }

                if (!wasAnimating || webView != null) {
                    resumeWebViewInPlace()
                }

                mediaPlayer?.let { mp ->
                    runCatching {
                        if (!mp.isPlaying) mp.start()
                    }
                }
            } else {
                if (isAnimating) {
                    isAnimating = false
                }
                unregisterGyro()

                // If visible on lock screen or Focus Mode and no renderer exists yet, create it so it paints a frame
                if (engineVisible && isSurfaceReady && initialized && currentItem != null &&
                    webView == null && mediaPlayer == null && imageBitmap == null
                ) {
                    syncRendererIfNeeded(getSurfaceHolder())
                }

                // Only pause WebView immediately if it has already painted its page (avoid freezing on initial black frame)
                if (webPageLoaded || !engineVisible) {
                    pauseWebViewInPlace()
                }

                mediaPlayer?.let { mp ->
                    runCatching {
                        if (mp.isPlaying) mp.pause()
                    }
                }

                // Auto-hibernate ONLY when truly hidden behind another app (never while visible on lock screen/Focus Mode!)
                // 45s timeout prevents black flashes on quick app switches while still freeing RAM during long sessions.
                if (settings.hibernateWhenHidden && !engineVisible &&
                    (webView != null || mediaPlayer != null) && hibernateJob == null
                ) {
                    hibernateJob = scope.launch {
                        delay(45_000L)
                        hibernateJob = null
                        if (!engineVisible && !shouldAnimate()) {
                            releaseAllRenderers()
                            drawPlaceholderIfAvailable(getSurfaceHolder())
                        }
                    }
                }
            }
        }

        private fun updateSensorState() {
            val wantGyro = shouldAnimate() && settings.gyroEnabled &&
                currentItem?.type != WallpaperType.LOCAL_VIDEO &&
                currentItem?.type != WallpaperType.LOCAL_IMAGE
            if (wantGyro && !gyroRegistered) {
                val sensor = sensorManager.getDefaultSensor(Sensor.TYPE_GAME_ROTATION_VECTOR)
                    ?: sensorManager.getDefaultSensor(Sensor.TYPE_ACCELEROMETER)
                if (sensor != null) {
                    gyroRegistered = sensorManager.registerListener(this, sensor, SensorManager.SENSOR_DELAY_UI)
                }
            } else if (!wantGyro && gyroRegistered) {
                unregisterGyro()
            }
        }

        private fun unregisterGyro() {
            if (gyroRegistered) {
                runCatching { sensorManager.unregisterListener(this) }
                gyroRegistered = false
            }
        }

        override fun onSensorChanged(event: SensorEvent?) {
            if (event == null || !isAnimating || !settings.gyroEnabled) return
            val wv = webView ?: return
            val now = SystemClock.elapsedRealtime()
            if (now - lastGyroDispatchMs < 60L) return

            val sens = settings.gyroSensitivity
            var pitch = 0f
            var roll = 0f
            var x = 0f
            var y = 0f
            var z = 0f

            if (event.sensor.type == Sensor.TYPE_GAME_ROTATION_VECTOR) {
                SensorManager.getRotationMatrixFromVector(rotationMatrix, event.values)
                SensorManager.getOrientation(rotationMatrix, orientation)
                pitch = (orientation[1] * sens).coerceIn(-1.5f, 1.5f)
                roll = (orientation[2] * sens).coerceIn(-1.5f, 1.5f)
                x = event.values.getOrElse(0) { 0f } * sens
                y = event.values.getOrElse(1) { 0f } * sens
                z = event.values.getOrElse(2) { 0f } * sens
            } else {
                x = (event.values.getOrElse(0) { 0f } / 9.81f) * sens
                y = (event.values.getOrElse(1) { 0f } / 9.81f) * sens
                z = (event.values.getOrElse(2) { 0f } / 9.81f) * sens
                roll = -x.coerceIn(-1f, 1f)
                pitch = (y - 0.5f).coerceIn(-1f, 1f)
            }

            if (abs(pitch - lastGyroPitch) < 0.02f && abs(roll - lastGyroRoll) < 0.02f) return
            lastGyroDispatchMs = now
            lastGyroPitch = pitch
            lastGyroRoll = roll

            wv.evaluateJavascript(
                "if(window.__ALIVE_DISPATCH_GYRO__){window.__ALIVE_DISPATCH_GYRO__($pitch,$roll,$x,$y,$z);}",
                null
            )
        }

        override fun onAccuracyChanged(sensor: Sensor?, accuracy: Int) = Unit

        private fun releaseAllRenderers() {
            isAnimating = false
            webPageLoaded = false
            renderedItemId = null
            renderedScale = -1f
            renderedSurface = null

            runCatching {
                virtualDisplay?.surface = null
            }
            runCatching {
                presentation?.dismiss()
            }
            presentation = null

            runCatching {
                webView?.apply {
                    (parent as? ViewGroup)?.removeView(this)
                    stopLoading()
                    onPause()
                    pauseTimers()
                    removeAllViews()
                    destroy()
                }
            }
            webView = null

            runCatching {
                virtualDisplay?.release()
            }
            virtualDisplay = null

            runCatching {
                mediaPlayer?.apply {
                    if (isPlaying) stop()
                    reset()
                    release()
                }
            }
            mediaPlayer = null

            runCatching {
                imageBitmap?.recycle()
            }
            imageBitmap = null
        }

        private fun registerReceivers() {
            if (receiversRegistered) return
            val filter = IntentFilter().apply {
                addAction(PowerManager.ACTION_POWER_SAVE_MODE_CHANGED)
                addAction(Intent.ACTION_BATTERY_CHANGED)
                addAction(Intent.ACTION_USER_PRESENT)
                addAction(Intent.ACTION_SCREEN_ON)
                addAction(Intent.ACTION_SCREEN_OFF)
            }
            registerReceiver(systemStateReceiver, filter)
            receiversRegistered = true
        }

        private fun unregisterReceivers() {
            if (!receiversRegistered) return
            runCatching { unregisterReceiver(systemStateReceiver) }
            receiversRegistered = false
        }
    }
}

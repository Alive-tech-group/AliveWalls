package com.alivewall.app.ui.screens

import android.annotation.SuppressLint
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.ImageDecoder
import android.graphics.RenderEffect
import android.graphics.Shader
import android.media.MediaPlayer
import android.view.SurfaceHolder
import android.view.SurfaceView
import android.view.ViewGroup
import android.webkit.WebView
import androidx.activity.compose.PredictiveBackHandler
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.BookmarkAdd
import androidx.compose.material.icons.rounded.Check
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.Fullscreen
import androidx.compose.material.icons.rounded.Palette
import androidx.compose.material.icons.rounded.RestartAlt
import androidx.compose.material3.Button
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ExposedDropdownMenuAnchorType
import androidx.compose.material3.ExposedDropdownMenuBox
import androidx.compose.material3.ExposedDropdownMenuDefaults
import androidx.compose.material3.FilledTonalIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.InputChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asComposeRenderEffect
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.alivewall.app.data.EngineSettings
import com.alivewall.app.data.LivelyPropertiesParser
import com.alivewall.app.data.LivelyProperty
import com.alivewall.app.data.WallpaperItem
import com.alivewall.app.data.WallpaperPreset
import com.alivewall.app.data.WallpaperType
import com.alivewall.app.data.WallpaperVisualEffects
import com.alivewall.app.engine.WebWallpaperRuntime
import com.alivewall.app.ui.components.ColorSwatchPicker
import com.alivewall.app.ui.components.ExpressiveHapticSlider
import com.alivewall.app.ui.components.RoundedCardContainer
import com.alivewall.app.ui.components.SectionHeader
import com.alivewall.app.ui.components.rememberCachedThumbnail
import com.alivewall.app.ui.haptics.LocalAliveHaptics
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext
import java.io.File
import java.util.Locale
import kotlin.math.max
import kotlin.math.roundToInt

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun StudioScreen(
    selectedWallpaper: WallpaperItem?,
    properties: List<LivelyProperty>,
    effects: WallpaperVisualEffects,
    presets: List<WallpaperPreset>,
    settings: EngineSettings,
    isActive: Boolean,
    isSystemWallpaperActive: Boolean,
    isPageSettled: Boolean,
    videoFileResolver: (WallpaperItem) -> File?,
    imageFileResolver: (WallpaperItem) -> File?,
    onApplyWallpaper: (WallpaperItem) -> Unit,
    onUpdateProperty: (LivelyProperty, String) -> Unit,
    onUpdateEffects: (WallpaperVisualEffects) -> Unit,
    onSavePreset: (String) -> Unit,
    onApplyPreset: (WallpaperPreset) -> Unit,
    onDeletePreset: (String) -> Unit,
    onThumbnailCaptured: (String, Bitmap, Boolean) -> Unit,
    onResetProperties: () -> Unit,
    onOpenImportSheet: () -> Unit,
    modifier: Modifier = Modifier
) {
    val haptics = LocalAliveHaptics.current
    val lifecycleOwner = LocalLifecycleOwner.current
    var previewWebView by remember { mutableStateOf<WebView?>(null) }
    var fullscreenOpen by remember { mutableStateOf(false) }
    var presetNameInput by remember { mutableStateOf("") }
    var customizationVersion by remember(selectedWallpaper?.id) { mutableIntStateOf(0) }

    val effectiveBlur = if (settings.focusModeEnabled) max(effects.blurRadius, 16f) else effects.blurRadius
    val effectiveDim = if (settings.focusModeEnabled) max(effects.dimPercent, 45) else effects.dimPercent

    fun captureCurrentCustomizedLook(forceSync: Boolean) {
        val item = selectedWallpaper ?: return
        val wv = previewWebView ?: return
        if (wv.width <= 64 || wv.height <= 64) return
        runCatching {
            val targetW = 420
            val targetH = max(1, (wv.height.toFloat() / wv.width.toFloat() * targetW).roundToInt())
            val bmp = Bitmap.createBitmap(targetW, targetH, Bitmap.Config.ARGB_8888)
            val canvas = Canvas(bmp)
            val scale = targetW.toFloat() / wv.width.toFloat()
            canvas.scale(scale, scale)
            wv.draw(canvas)
            if (effectiveDim > 0) {
                canvas.drawColor(android.graphics.Color.argb((effectiveDim.coerceIn(0, 80) * 255) / 100, 0, 0, 0))
            }
            onThumbnailCaptured(item.id, bmp, forceSync)
        }
    }

    DisposableEffect(lifecycleOwner, previewWebView) {
        val observer = LifecycleEventObserver { _, event ->
            val wv = previewWebView ?: return@LifecycleEventObserver
            when (event) {
                Lifecycle.Event.ON_PAUSE -> {
                    wv.evaluateJavascript(WebWallpaperRuntime.applyPausedJs(true), null)
                    wv.onPause()
                    wv.pauseTimers()
                }
                Lifecycle.Event.ON_RESUME -> {
                    wv.onResume()
                    wv.resumeTimers()
                    wv.evaluateJavascript(WebWallpaperRuntime.applyPausedJs(false), null)
                }
                else -> Unit
            }
        }
        lifecycleOwner.lifecycle.addObserver(observer)
        onDispose {
            lifecycleOwner.lifecycle.removeObserver(observer)
        }
    }

    // Auto-capture real thumbnail once for web/URL wallpapers lacking a thumbnail
    LaunchedEffect(selectedWallpaper?.id, selectedWallpaper?.thumbnailPath, previewWebView) {
        val item = selectedWallpaper ?: return@LaunchedEffect
        if (previewWebView == null) return@LaunchedEffect
        if ((item.type == WallpaperType.LOCAL_WEB || item.type == WallpaperType.WEB_URL) &&
            item.thumbnailPath.isNullOrBlank()
        ) {
            delay(1400L)
            captureCurrentCustomizedLook(forceSync = false)
        }
    }

    // Re-capture customized look & re-compute Monet colors after finishing any customization change!
    LaunchedEffect(selectedWallpaper?.id, customizationVersion, previewWebView) {
        if (customizationVersion <= 0 || previewWebView == null) return@LaunchedEffect
        delay(850L)
        captureCurrentCustomizedLook(forceSync = isActive)
    }

    fun dispatchPropUpdate(updated: LivelyProperty, jsLiteral: String) {
        val js = LivelyPropertiesParser.buildPropertyUpdateJs(updated.key, jsLiteral)
        previewWebView?.evaluateJavascript(js, null)
        onUpdateProperty(updated, jsLiteral)
        customizationVersion++
    }

    Scaffold(
        modifier = modifier.fillMaxSize(),
        containerColor = MaterialTheme.colorScheme.surfaceContainer,
        topBar = {
            TopAppBar(
                title = {
                    Column {
                        Text("Studio", fontWeight = FontWeight.Bold)
                        if (selectedWallpaper != null) {
                            Text(
                                text = selectedWallpaper.title,
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis
                            )
                        }
                    }
                },
                actions = {
                    if (selectedWallpaper != null) {
                        if (previewWebView != null) {
                            IconButton(
                                onClick = {
                                    haptics.confirm()
                                    captureCurrentCustomizedLook(forceSync = true)
                                }
                            ) {
                                Icon(Icons.Rounded.Palette, contentDescription = "Sample colors from customized look")
                            }
                        }
                        IconButton(
                            onClick = {
                                haptics.click()
                                onResetProperties()
                                customizationVersion++
                            }
                        ) {
                            Icon(Icons.Rounded.RestartAlt, contentDescription = "Reset defaults")
                        }
                    }
                },
                colors = TopAppBarDefaults.topAppBarColors(
                    containerColor = MaterialTheme.colorScheme.surfaceContainer
                )
            )
        }
    ) { innerPadding ->
        if (selectedWallpaper == null) {
            Box(
                modifier = Modifier
                    .fillMaxSize()
                    .padding(innerPadding)
                    .padding(horizontal = 16.dp)
                    .padding(bottom = 110.dp),
                contentAlignment = Alignment.Center
            ) {
                RoundedCardContainer {
                    Surface(
                        shape = RoundedCornerShape(4.dp),
                        color = MaterialTheme.colorScheme.surfaceBright,
                        modifier = Modifier.fillMaxWidth()
                    ) {
                        Column(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(28.dp),
                            horizontalAlignment = Alignment.CenterHorizontally,
                            verticalArrangement = Arrangement.spacedBy(12.dp)
                        ) {
                            Box(
                                modifier = Modifier
                                    .size(56.dp)
                                    .clip(RoundedCornerShape(18.dp))
                                    .background(MaterialTheme.colorScheme.primaryContainer),
                                contentAlignment = Alignment.Center
                            ) {
                                Icon(
                                    imageVector = Icons.Rounded.AutoAwesome,
                                    contentDescription = null,
                                    tint = MaterialTheme.colorScheme.onPrimaryContainer,
                                    modifier = Modifier.size(26.dp)
                                )
                            }
                            Text("Nothing to preview", style = MaterialTheme.typography.titleLarge)
                            Text(
                                text = "Import a wallpaper first to preview it live and customize effects, presets & LivelyProperties.",
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant
                            )
                            Button(
                                onClick = {
                                    haptics.click()
                                    onOpenImportSheet()
                                },
                                shape = CircleShape
                            ) {
                                Icon(Icons.Rounded.Add, contentDescription = null, modifier = Modifier.size(18.dp))
                                Spacer(modifier = Modifier.width(6.dp))
                                Text("Import Wallpaper")
                            }
                        }
                    }
                }
            }
            return@Scaffold
        }

        LazyColumn(
            modifier = Modifier
                .fillMaxSize()
                .padding(top = innerPadding.calculateTopPadding()),
            contentPadding = PaddingValues(
                start = 16.dp,
                end = 16.dp,
                top = 8.dp,
                bottom = 116.dp
            ),
            verticalArrangement = Arrangement.spacedBy(12.dp)
        ) {
            // Live Preview Container with real-time Blur & Dim
            // Uses cached thumbnail during page swipe transitions so HorizontalPager stays 120Hz silky!
            item {
                val previewThumb = rememberCachedThumbnail(selectedWallpaper.thumbnailPath, maxSidePx = 720)
                val blurModifier = Modifier
                    .fillMaxSize()
                    .graphicsLayer {
                        renderEffect = if (effectiveBlur > 0.5f) {
                            RenderEffect.createBlurEffect(
                                effectiveBlur,
                                effectiveBlur,
                                Shader.TileMode.CLAMP
                            ).asComposeRenderEffect()
                        } else null
                    }
                Surface(
                    shape = RoundedCornerShape(28.dp),
                    color = Color.Black,
                    border = BorderStroke(1.dp, MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.5f)),
                    modifier = Modifier
                        .fillMaxWidth()
                        .aspectRatio(0.76f)
                ) {
                    Box(modifier = Modifier.fillMaxSize()) {
                        if (previewThumb != null) {
                            Image(
                                bitmap = previewThumb,
                                contentDescription = selectedWallpaper.title,
                                contentScale = ContentScale.Crop,
                                modifier = blurModifier
                            )
                        }
                        val mountLivePreview = !fullscreenOpen &&
                            (isPageSettled || selectedWallpaper.type == WallpaperType.LOCAL_IMAGE)
                        AnimatedVisibility(
                            visible = mountLivePreview,
                            enter = fadeIn(animationSpec = tween(220)),
                            exit = fadeOut(animationSpec = tween(120)),
                            modifier = Modifier.fillMaxSize()
                        ) {
                            LiveWallpaperPreview(
                                item = selectedWallpaper,
                                settings = settings,
                                properties = properties,
                                allowInteractiveTouch = false,
                                videoFileResolver = videoFileResolver,
                                imageFileResolver = imageFileResolver,
                                onWebViewReady = { previewWebView = it },
                                modifier = blurModifier
                            )
                        }
                        if (effectiveDim > 0) {
                            Box(
                                modifier = Modifier
                                    .fillMaxSize()
                                    .background(Color.Black.copy(alpha = effectiveDim / 100f))
                            )
                        }

                        FilledTonalIconButton(
                            onClick = {
                                haptics.thud()
                                fullscreenOpen = true
                            },
                            colors = IconButtonDefaults.filledTonalIconButtonColors(
                                containerColor = Color.Black.copy(alpha = 0.5f),
                                contentColor = Color.White
                            ),
                            modifier = Modifier
                                .align(Alignment.BottomEnd)
                                .padding(12.dp)
                        ) {
                            Icon(Icons.Rounded.Fullscreen, contentDescription = "Fullscreen preview")
                        }
                    }
                }
            }

            // Apply Action Bar
            item {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Button(
                        onClick = {
                            haptics.confirm()
                            // Capture the customized WebView appearance BEFORE applying so Monet syncs
                            // with the user's finished customized colors instead of the default look!
                            captureCurrentCustomizedLook(forceSync = true)
                            onApplyWallpaper(selectedWallpaper)
                        },
                        shape = CircleShape,
                        modifier = Modifier
                            .weight(1f)
                            .height(52.dp)
                    ) {
                        Icon(Icons.Rounded.Check, contentDescription = null, modifier = Modifier.size(18.dp))
                        Spacer(modifier = Modifier.width(8.dp))
                        Text(
                            text = when {
                                isActive && isSystemWallpaperActive -> "Applied • Live"
                                isSystemWallpaperActive -> "Apply Live Wallpaper"
                                else -> "Set as Live Wallpaper"
                            },
                            style = MaterialTheme.typography.labelLarge
                        )
                    }
                    FilledTonalIconButton(
                        onClick = {
                            haptics.click()
                            fullscreenOpen = true
                        },
                        modifier = Modifier.size(52.dp)
                    ) {
                        Icon(Icons.Rounded.Fullscreen, contentDescription = "Fullscreen")
                    }
                }
            }

            // Visual Effects (Blur & Dim — works on ALL wallpapers!)
            item {
                Column {
                    SectionHeader("Visual Effects")
                    RoundedCardContainer {
                        Surface(
                            shape = RoundedCornerShape(4.dp),
                            color = MaterialTheme.colorScheme.surfaceBright,
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            Column(modifier = Modifier.padding(horizontal = 18.dp, vertical = 14.dp)) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween
                                ) {
                                    Text("Blur", style = MaterialTheme.typography.titleMedium)
                                    Text(
                                        text = "${effects.blurRadius.roundToInt()} px",
                                        style = MaterialTheme.typography.labelLarge,
                                        color = MaterialTheme.colorScheme.primary
                                    )
                                }
                                ExpressiveHapticSlider(
                                    value = effects.blurRadius,
                                    valueRange = 0f..24f,
                                    onValueChange = { v -> onUpdateEffects(effects.copy(blurRadius = v)) }
                                )
                            }
                        }

                        Surface(
                            shape = RoundedCornerShape(4.dp),
                            color = MaterialTheme.colorScheme.surfaceBright,
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            Column(modifier = Modifier.padding(horizontal = 18.dp, vertical = 14.dp)) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween
                                ) {
                                    Text("Ambient dim", style = MaterialTheme.typography.titleMedium)
                                    Text(
                                        text = "${effects.dimPercent}%",
                                        style = MaterialTheme.typography.labelLarge,
                                        color = MaterialTheme.colorScheme.primary
                                    )
                                }
                                ExpressiveHapticSlider(
                                    value = effects.dimPercent.toFloat(),
                                    valueRange = 0f..80f,
                                    onValueChange = { v -> onUpdateEffects(effects.copy(dimPercent = v.roundToInt())) },
                                    onValueChangeFinished = { customizationVersion++ }
                                )
                            }
                        }
                    }
                }
            }

            // Saved Presets
            item {
                Column {
                    SectionHeader("Presets")
                    RoundedCardContainer {
                        Surface(
                            shape = RoundedCornerShape(4.dp),
                            color = MaterialTheme.colorScheme.surfaceBright,
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            Column(
                                modifier = Modifier.padding(16.dp),
                                verticalArrangement = Arrangement.spacedBy(10.dp)
                            ) {
                                Row(
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.spacedBy(8.dp)
                                ) {
                                    OutlinedTextField(
                                        value = presetNameInput,
                                        onValueChange = { presetNameInput = it },
                                        label = { Text("Preset name") },
                                        singleLine = true,
                                        shape = RoundedCornerShape(16.dp),
                                        modifier = Modifier.weight(1f)
                                    )
                                    FilledTonalIconButton(
                                        onClick = {
                                            haptics.confirm()
                                            onSavePreset(presetNameInput)
                                            presetNameInput = ""
                                        },
                                        modifier = Modifier.size(48.dp)
                                    ) {
                                        Icon(Icons.Rounded.BookmarkAdd, contentDescription = "Save preset")
                                    }
                                }

                                if (presets.isNotEmpty()) {
                                    LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                        items(presets, key = { it.name }) { preset ->
                                            InputChip(
                                                selected = false,
                                                onClick = {
                                                    haptics.click()
                                                    onApplyPreset(preset)
                                                    customizationVersion++
                                                },
                                                label = { Text(preset.name) },
                                                trailingIcon = {
                                                    Icon(
                                                        imageVector = Icons.Rounded.Close,
                                                        contentDescription = "Delete preset",
                                                        modifier = Modifier
                                                            .size(16.dp)
                                                            .clickable {
                                                                haptics.lowTick()
                                                                onDeletePreset(preset.name)
                                                            }
                                                    )
                                                }
                                            )
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }

            // LivelyProperties Section
            if (properties.isNotEmpty()) {
                item {
                    Column {
                        SectionHeader("Lively Properties")
                        RoundedCardContainer {
                            properties.forEach { prop ->
                                PropertyEditorRow(
                                    property = prop,
                                    onUpdate = { updated, jsLiteral ->
                                        dispatchPropUpdate(updated, jsLiteral)
                                    }
                                )
                            }
                        }
                    }
                }
            }
        }
    }

    if (fullscreenOpen && selectedWallpaper != null) {
        Dialog(
            onDismissRequest = { fullscreenOpen = false },
            properties = DialogProperties(usePlatformDefaultWidth = false, decorFitsSystemWindows = false)
        ) {
            var fsProgress by remember { mutableFloatStateOf(0f) }
            PredictiveBackHandler(enabled = true) { events ->
                try {
                    events.collect { fsProgress = it.progress }
                    fsProgress = 0f
                    haptics.lowTick()
                    fullscreenOpen = false
                } catch (_: CancellationException) {
                    fsProgress = 0f
                }
            }
            val smoothFs by animateFloatAsState(
                targetValue = fsProgress,
                animationSpec = spring(dampingRatio = 0.9f, stiffness = 600f),
                label = "fsBack"
            )
            val fsCorner by animateDpAsState(
                targetValue = (smoothFs * 32f).dp,
                animationSpec = spring(dampingRatio = 0.9f, stiffness = 600f),
                label = "fsCorner"
            )
            Box(
                modifier = Modifier
                    .fillMaxSize()
                    .graphicsLayer {
                        val s = 1f - smoothFs * 0.14f
                        scaleX = s
                        scaleY = s
                        alpha = 1f - smoothFs * 0.25f
                    }
                    .clip(RoundedCornerShape(fsCorner))
                    .background(Color.Black)
            ) {
                LiveWallpaperPreview(
                    item = selectedWallpaper,
                    settings = settings,
                    properties = properties,
                    allowInteractiveTouch = true,
                    videoFileResolver = videoFileResolver,
                    imageFileResolver = imageFileResolver,
                    onWebViewReady = { previewWebView = it },
                    modifier = Modifier
                        .fillMaxSize()
                        .graphicsLayer {
                            renderEffect = if (effectiveBlur > 0.5f) {
                                RenderEffect.createBlurEffect(
                                    effectiveBlur,
                                    effectiveBlur,
                                    Shader.TileMode.CLAMP
                                ).asComposeRenderEffect()
                            } else null
                        }
                )
                if (effectiveDim > 0) {
                    Box(
                        modifier = Modifier
                            .fillMaxSize()
                            .background(Color.Black.copy(alpha = effectiveDim / 100f))
                    )
                }
                IconButton(
                    onClick = {
                        haptics.click()
                        fullscreenOpen = false
                    },
                    colors = IconButtonDefaults.iconButtonColors(
                        containerColor = Color.Black.copy(alpha = 0.55f),
                        contentColor = Color.White
                    ),
                    modifier = Modifier
                        .align(Alignment.TopEnd)
                        .statusBarsPadding()
                        .padding(16.dp)
                ) {
                    Icon(Icons.Rounded.Close, contentDescription = "Close fullscreen")
                }
            }
        }
    }
}

@Composable
private fun PropertyEditorRow(
    property: LivelyProperty,
    onUpdate: (LivelyProperty, String) -> Unit
) {
    val haptics = LocalAliveHaptics.current
    Surface(
        shape = RoundedCornerShape(4.dp),
        color = MaterialTheme.colorScheme.surfaceBright,
        modifier = Modifier.fillMaxWidth()
    ) {
        when (property) {
            is LivelyProperty.SliderProp -> {
                Column(modifier = Modifier.padding(horizontal = 18.dp, vertical = 14.dp)) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Text(property.text, style = MaterialTheme.typography.titleMedium)
                        Text(
                            text = formatSliderValue(property.value, property.step),
                            style = MaterialTheme.typography.labelLarge,
                            color = MaterialTheme.colorScheme.primary
                        )
                    }
                    ExpressiveHapticSlider(
                        value = property.value.toFloat(),
                        valueRange = property.min.toFloat()..property.max.toFloat(),
                        onValueChange = { raw ->
                            val snapped = if (property.step > 0.0) {
                                val stepsCount = kotlin.math.round((raw - property.min) / property.step)
                                (property.min + stepsCount * property.step).coerceIn(property.min, property.max)
                            } else raw.toDouble()
                            val updated = property.copy(value = snapped)
                            onUpdate(updated, LivelyPropertiesParser.toJsLiteral(snapped))
                        }
                    )
                }
            }

            is LivelyProperty.ColorProp -> {
                Column(
                    modifier = Modifier.padding(horizontal = 18.dp, vertical = 14.dp),
                    verticalArrangement = Arrangement.spacedBy(10.dp)
                ) {
                    Text(property.text, style = MaterialTheme.typography.titleMedium)
                    ColorSwatchPicker(
                        selectedHex = property.value,
                        onColorSelected = { hex ->
                            val updated = property.copy(value = hex)
                            onUpdate(updated, LivelyPropertiesParser.toJsLiteral(hex))
                        }
                    )
                }
            }

            is LivelyProperty.CheckboxProp -> {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 18.dp, vertical = 12.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Text(property.text, style = MaterialTheme.typography.titleMedium)
                    Switch(
                        checked = property.value,
                        onCheckedChange = { checked ->
                            haptics.lowTick()
                            val updated = property.copy(value = checked)
                            onUpdate(updated, LivelyPropertiesParser.toJsLiteral(checked))
                        },
                        thumbContent = if (property.value) {
                            {
                                Icon(
                                    imageVector = Icons.Rounded.Check,
                                    contentDescription = null,
                                    modifier = Modifier.size(SwitchDefaults.IconSize)
                                )
                            }
                        } else null
                    )
                }
            }

            is LivelyProperty.DropdownProp -> {
                DropdownPropertyRow(property = property, onUpdate = onUpdate)
            }

            is LivelyProperty.TextboxProp -> {
                var text by remember(property.key, property.value) { mutableStateOf(property.value) }
                Column(
                    modifier = Modifier.padding(horizontal = 18.dp, vertical = 14.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    Text(property.text, style = MaterialTheme.typography.titleMedium)
                    OutlinedTextField(
                        value = text,
                        onValueChange = { next ->
                            text = next
                            val updated = property.copy(value = next)
                            onUpdate(updated, LivelyPropertiesParser.toJsLiteral(next))
                        },
                        singleLine = true,
                        shape = RoundedCornerShape(16.dp),
                        modifier = Modifier.fillMaxWidth()
                    )
                }
            }

            is LivelyProperty.ButtonProp -> {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 18.dp, vertical = 12.dp),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Text(property.text, style = MaterialTheme.typography.titleMedium)
                    Button(
                        onClick = {
                            haptics.click()
                            onUpdate(property, "true")
                        },
                        shape = CircleShape
                    ) {
                        Text("Trigger")
                    }
                }
            }

            is LivelyProperty.LabelProp -> {
                Text(
                    text = property.text,
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    modifier = Modifier.padding(horizontal = 18.dp, vertical = 12.dp)
                )
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun DropdownPropertyRow(
    property: LivelyProperty.DropdownProp,
    onUpdate: (LivelyProperty, String) -> Unit
) {
    val haptics = LocalAliveHaptics.current
    var expanded by remember { mutableStateOf(false) }
    val currentLabel = property.items.getOrElse(property.value) { property.items.firstOrNull().orEmpty() }

    Column(
        modifier = Modifier.padding(horizontal = 18.dp, vertical = 14.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp)
    ) {
        Text(property.text, style = MaterialTheme.typography.titleMedium)
        ExposedDropdownMenuBox(
            expanded = expanded,
            onExpandedChange = {
                haptics.lowTick()
                expanded = !expanded
            }
        ) {
            OutlinedTextField(
                value = currentLabel,
                onValueChange = {},
                readOnly = true,
                trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded) },
                shape = RoundedCornerShape(16.dp),
                modifier = Modifier
                    .menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable, enabled = true)
                    .fillMaxWidth()
            )
            DropdownMenu(
                expanded = expanded,
                onDismissRequest = { expanded = false },
                modifier = Modifier.exposedDropdownSize()
            ) {
                property.items.forEachIndexed { idx, label ->
                    DropdownMenuItem(
                        text = { Text(label) },
                        onClick = {
                            haptics.tick()
                            expanded = false
                            val updated = property.copy(value = idx)
                            onUpdate(updated, LivelyPropertiesParser.toJsLiteral(idx))
                        }
                    )
                }
            }
        }
    }
}

@SuppressLint("ClickableViewAccessibility")
@Composable
private fun LiveWallpaperPreview(
    item: WallpaperItem,
    settings: EngineSettings,
    properties: List<LivelyProperty>,
    allowInteractiveTouch: Boolean,
    videoFileResolver: (WallpaperItem) -> File?,
    imageFileResolver: (WallpaperItem) -> File?,
    onWebViewReady: (WebView?) -> Unit,
    modifier: Modifier = Modifier
) {
    val context = LocalContext.current
    if (item.type == WallpaperType.LOCAL_IMAGE) {
        val imageBitmap by produceState<androidx.compose.ui.graphics.ImageBitmap?>(
            initialValue = null,
            key1 = item.id,
            key2 = item.sourcePath
        ) {
            value = withContext(Dispatchers.IO) {
                val file = imageFileResolver(item) ?: return@withContext null
                runCatching {
                    val source = ImageDecoder.createSource(file)
                    ImageDecoder.decodeBitmap(source) { decoder, info, _ ->
                        decoder.allocator = ImageDecoder.ALLOCATOR_SOFTWARE
                        val w = info.size.width.coerceAtLeast(1)
                        val h = info.size.height.coerceAtLeast(1)
                        val maxSide = max(w, h)
                        if (maxSide > 1440) {
                            val s = 1440f / maxSide
                            decoder.setTargetSize(max(1, (w * s).toInt()), max(1, (h * s).toInt()))
                        }
                    }.asImageBitmap()
                }.getOrNull()
            }
        }
        DisposableEffect(item.id) {
            onWebViewReady(null)
            onDispose { }
        }
        if (imageBitmap != null) {
            Image(
                bitmap = imageBitmap!!,
                contentDescription = item.title,
                contentScale = ContentScale.Crop,
                modifier = modifier
            )
        } else {
            Box(modifier = modifier.background(Color.Black))
        }
    } else if (item.type == WallpaperType.LOCAL_VIDEO) {
        val file = remember(item.id) { videoFileResolver(item) }
        DisposableEffect(item.id) {
            onWebViewReady(null)
            onDispose { }
        }
        if (file == null) {
            Box(modifier = modifier.background(Color.Black), contentAlignment = Alignment.Center) {
                Text("Video file not found", color = Color.White)
            }
        } else {
            var playerRef by remember { mutableStateOf<MediaPlayer?>(null) }
            LaunchedEffect(settings.muteAudio) {
                val vol = if (settings.muteAudio) 0f else 1f
                runCatching { playerRef?.setVolume(vol, vol) }
            }
            AndroidView(
                factory = { ctx ->
                    SurfaceView(ctx).apply {
                        layoutParams = ViewGroup.LayoutParams(
                            ViewGroup.LayoutParams.MATCH_PARENT,
                            ViewGroup.LayoutParams.MATCH_PARENT
                        )
                        holder.addCallback(object : SurfaceHolder.Callback {
                            override fun surfaceCreated(holder: SurfaceHolder) {
                                runCatching {
                                    playerRef = MediaPlayer().apply {
                                        setSurface(holder.surface)
                                        setDataSource(file.absolutePath)
                                        isLooping = true
                                        setVideoScalingMode(MediaPlayer.VIDEO_SCALING_MODE_SCALE_TO_FIT_WITH_CROPPING)
                                        val vol = if (settings.muteAudio) 0f else 1f
                                        setVolume(vol, vol)
                                        setOnPreparedListener { it.start() }
                                        prepareAsync()
                                    }
                                }
                            }
                            override fun surfaceChanged(holder: SurfaceHolder, format: Int, width: Int, height: Int) = Unit
                            override fun surfaceDestroyed(holder: SurfaceHolder) {
                                runCatching { playerRef?.release() }
                                playerRef = null
                            }
                        })
                    }
                },
                onRelease = {
                    runCatching { playerRef?.release() }
                    playerRef = null
                },
                modifier = modifier
            )
        }
    } else {
        val url = remember(item.id, item.sourcePath) { WebWallpaperRuntime.resolveUrl(item) }
        val latestProps = remember { mutableStateOf(properties) }
        latestProps.value = properties
        val latestSettings = remember { mutableStateOf(settings) }
        latestSettings.value = settings

        AndroidView(
            factory = { ctx ->
                WebView(ctx).apply {
                    layoutParams = ViewGroup.LayoutParams(
                        ViewGroup.LayoutParams.MATCH_PARENT,
                        ViewGroup.LayoutParams.MATCH_PARENT
                    )
                    if (allowInteractiveTouch) {
                        setOnTouchListener { v, _ ->
                            v.parent?.requestDisallowInterceptTouchEvent(true)
                            false
                        }
                    } else {
                        // In inline card mode, let HorizontalPager & LazyColumn glide freely without fighting touch!
                        setOnTouchListener { _, _ -> false }
                        isClickable = false
                        isFocusable = false
                    }
                    WebWallpaperRuntime.configureWebView(
                        webView = this,
                        context = context,
                        settingsProvider = { latestSettings.value },
                        propertiesProvider = { latestProps.value }
                    )
                    loadUrl(url)
                    tag = url
                    onWebViewReady(this)
                }
            },
            update = { wv ->
                if (wv.tag != url) {
                    wv.tag = url
                    wv.loadUrl(url)
                }
                wv.evaluateJavascript(WebWallpaperRuntime.applyRuntimeSettingsJs(settings), null)
                onWebViewReady(wv)
            },
            onRelease = { wv ->
                onWebViewReady(null)
                runCatching {
                    wv.stopLoading()
                    wv.loadUrl("about:blank")
                    wv.destroy()
                }
            },
            modifier = modifier
        )
    }
}

private fun formatSliderValue(value: Double, step: Double): String {
    return if (step >= 1.0) {
        value.toInt().toString()
    } else {
        String.format(Locale.US, "%.2f", value).trimEnd('0').trimEnd('.')
    }
}

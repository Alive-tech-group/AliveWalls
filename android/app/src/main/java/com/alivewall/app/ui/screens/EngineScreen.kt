package com.alivewall.app.ui.screens

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.Send
import androidx.compose.material.icons.automirrored.rounded.VolumeOff
import androidx.compose.material.icons.rounded.AutoFixHigh
import androidx.compose.material.icons.rounded.BatterySaver
import androidx.compose.material.icons.rounded.BatteryStd
import androidx.compose.material.icons.rounded.Bedtime
import androidx.compose.material.icons.rounded.Check
import androidx.compose.material.icons.rounded.Code
import androidx.compose.material.icons.rounded.ColorLens
import androidx.compose.material.icons.rounded.FolderZip
import androidx.compose.material.icons.rounded.Lock
import androidx.compose.material.icons.rounded.Palette
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.RestartAlt
import androidx.compose.material.icons.rounded.ScreenRotation
import androidx.compose.material.icons.rounded.Security
import androidx.compose.material.icons.rounded.SelfImprovement
import androidx.compose.material.icons.rounded.Swipe
import androidx.compose.material.icons.rounded.SystemUpdate
import androidx.compose.material.icons.rounded.TouchApp
import androidx.compose.material.icons.rounded.UploadFile
import androidx.compose.material.icons.rounded.Vibration
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LargeTopAppBar
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.nestedscroll.nestedScroll
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.alivewall.app.data.BuildIntegrityStatus
import com.alivewall.app.data.DiscoverService
import com.alivewall.app.data.EngineSettings
import com.alivewall.app.data.MonetColorSpec
import com.alivewall.app.data.MonetStyle
import com.alivewall.app.data.PerformanceProfile
import com.alivewall.app.data.SystemColorBackend
import com.alivewall.app.data.ThemeMode
import com.alivewall.app.data.UpdateCheckSummary
import com.alivewall.app.theming.MonetColorEngine
import com.alivewall.app.theming.SystemColorStatus
import com.alivewall.app.ui.components.ActionListItem
import com.alivewall.app.ui.components.AliveBrandMark
import com.alivewall.app.ui.components.ColorSwatchPicker
import com.alivewall.app.ui.components.ExpressiveHapticSlider
import com.alivewall.app.ui.components.IconToggleItem
import com.alivewall.app.ui.components.RoundedCardContainer
import com.alivewall.app.ui.components.SectionHeader
import com.alivewall.app.ui.components.SegmentedPicker
import com.alivewall.app.ui.components.parseHexColor
import com.alivewall.app.ui.haptics.LocalAliveHaptics
import java.util.Locale
import kotlin.math.roundToInt

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun EngineScreen(
    settings: EngineSettings,
    systemColorStatus: SystemColorStatus,
    extractedPalette: List<String>,
    isApplyingColors: Boolean,
    updateSummary: UpdateCheckSummary?,
    isCheckingUpdates: Boolean,
    updateDownloadProgress: Int?,
    onUpdateSettings: ((EngineSettings) -> EngineSettings) -> Unit,
    onUpdateMonetSettings: (Boolean, (EngineSettings) -> EngineSettings) -> Unit,
    onApplyPerformanceProfile: (PerformanceProfile) -> Unit,
    onToggleFocusMode: () -> Unit,
    onRequestShizukuPermission: () -> Unit,
    onTestRootAccess: () -> Unit,
    onRefreshColorStatus: () -> Unit,
    onApplySystemColorsNow: () -> Unit,
    onResetSystemColors: () -> Unit,
    onExportAll: () -> Unit,
    onImportZip: () -> Unit,
    onToggleAutoUpdates: (Boolean) -> Unit,
    onCheckUpdates: () -> Unit,
    onDownloadUpdate: () -> Unit,
    onOpenUrl: (String) -> Unit,
    modifier: Modifier = Modifier
) {
    val haptics = LocalAliveHaptics.current
    val scrollBehavior = TopAppBarDefaults.exitUntilCollapsedScrollBehavior()

    val isDarkPreview = when (settings.themeMode) {
        ThemeMode.DARK -> true
        ThemeMode.LIGHT -> false
        ThemeMode.SYSTEM -> isSystemInDarkTheme()
    }

    val previewSeedHex = remember(
        extractedPalette,
        settings.monetUseCustomSeed,
        settings.monetCustomSeedHex,
        settings.monetChromaScale,
        settings.monetLightnessBias
    ) {
        val base = if (settings.monetUseCustomSeed) {
            settings.monetCustomSeedHex
        } else {
            extractedPalette.firstOrNull() ?: "#8B9BFF"
        }
        MonetColorEngine.tuneSeedColor(
            seedHex = base,
            chromaScale = settings.monetChromaScale,
            lightnessBias = settings.monetLightnessBias
        )
    }

    val previewSecondaryHex = remember(extractedPalette, previewSeedHex, settings.monetUseCustomSeed) {
        if (settings.monetUseCustomSeed) {
            extractedPalette.firstOrNull { !it.equals(previewSeedHex, ignoreCase = true) }
        } else {
            extractedPalette.getOrNull(1)
        }
    }

    val liveRoleSwatches = remember(
        previewSeedHex,
        previewSecondaryHex,
        settings.monetStyle,
        settings.monetColorSpec,
        isDarkPreview,
        settings.monetChromaScale,
        settings.monetLightnessBias
    ) {
        MonetColorEngine.generatePreviewSwatches(
            seedHex = previewSeedHex,
            secondarySeedHex = previewSecondaryHex,
            style = settings.monetStyle,
            spec = settings.monetColorSpec,
            isDark = isDarkPreview,
            chromaScale = settings.monetChromaScale,
            lightnessBias = settings.monetLightnessBias
        )
    }

    Scaffold(
        modifier = modifier
            .fillMaxSize()
            .nestedScroll(scrollBehavior.nestedScrollConnection),
        containerColor = MaterialTheme.colorScheme.surfaceContainer,
        topBar = {
            LargeTopAppBar(
                title = {
                    Text(
                        text = "Engine",
                        fontWeight = FontWeight.Bold
                    )
                },
                colors = TopAppBarDefaults.topAppBarColors(
                    containerColor = MaterialTheme.colorScheme.surfaceContainer,
                    scrolledContainerColor = MaterialTheme.colorScheme.surfaceContainer
                ),
                scrollBehavior = scrollBehavior
            )
        }
    ) { innerPadding ->
        LazyColumn(
            modifier = Modifier
                .fillMaxSize()
                .padding(top = innerPadding.calculateTopPadding()),
            contentPadding = PaddingValues(
                start = 16.dp,
                end = 16.dp,
                top = 4.dp,
                bottom = 116.dp
            ),
            verticalArrangement = Arrangement.spacedBy(16.dp)
        ) {
            // System Monet / Color Engine (Shizuku & Root)
            item {
                Column {
                    SectionHeader("System Monet Engine (Shizuku / Root)")
                    RoundedCardContainer {
                        IconToggleItem(
                            title = "Sync system Material You colors",
                            subtitle = "Automatically tint Android system UI from your active wallpaper",
                            icon = Icons.Rounded.Palette,
                            checked = settings.systemColorSyncEnabled,
                            onCheckedChange = { enabled ->
                                onUpdateMonetSettings(enabled) { it.copy(systemColorSyncEnabled = enabled) }
                            }
                        )

                        // Privilege & Connection Card
                        Surface(
                            shape = RoundedCornerShape(4.dp),
                            color = MaterialTheme.colorScheme.surfaceBright,
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            Column(
                                modifier = Modifier.padding(18.dp),
                                verticalArrangement = Arrangement.spacedBy(12.dp)
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically
                                ) {
                                    Row(
                                        verticalAlignment = Alignment.CenterVertically,
                                        horizontalArrangement = Arrangement.spacedBy(10.dp)
                                    ) {
                                        Icon(
                                            imageVector = Icons.Rounded.Security,
                                            contentDescription = null,
                                            tint = if (systemColorStatus.hasWriteSecureSettings || systemColorStatus.shizukuGranted || systemColorStatus.rootAvailable) {
                                                MaterialTheme.colorScheme.primary
                                            } else {
                                                MaterialTheme.colorScheme.onSurfaceVariant
                                            },
                                            modifier = Modifier.size(22.dp)
                                        )
                                        Column {
                                            Text("Privilege backend", style = MaterialTheme.typography.titleMedium)
                                            Text(
                                                text = buildString {
                                                    if (systemColorStatus.shizukuGranted) {
                                                        append(
                                                            when (systemColorStatus.shizukuUid) {
                                                                0 -> "Shizuku (Root)"
                                                                2000 -> "Shizuku (ADB)"
                                                                else -> "Shizuku ready"
                                                            }
                                                        )
                                                    } else if (systemColorStatus.hasWriteSecureSettings) {
                                                        append("Secure Settings ✓")
                                                    } else if (systemColorStatus.shizukuRunning) {
                                                        append("Shizuku running (needs grant)")
                                                    } else {
                                                        append("Shizuku inactive")
                                                    }
                                                    if (systemColorStatus.rootAvailable) {
                                                        append(" • Root OK")
                                                    }
                                                    if (systemColorStatus.isSamsungDevice) {
                                                        append(" • One UI")
                                                    }
                                                    systemColorStatus.currentSystemPaletteHex?.let { cur ->
                                                        append(" • Sys $cur")
                                                    }
                                                },
                                                style = MaterialTheme.typography.bodySmall,
                                                color = MaterialTheme.colorScheme.onSurfaceVariant
                                            )
                                        }
                                    }
                                    IconButton(onClick = {
                                        haptics.lowTick()
                                        onRefreshColorStatus()
                                    }) {
                                        Icon(Icons.Rounded.Refresh, contentDescription = "Refresh status")
                                    }
                                }

                                SegmentedPicker(
                                    options = SystemColorBackend.entries.map { it to it.label },
                                    selected = settings.systemColorBackend,
                                    onSelect = { backend ->
                                        onUpdateMonetSettings(true) { it.copy(systemColorBackend = backend) }
                                    }
                                )

                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.spacedBy(8.dp)
                                ) {
                                    FilledTonalButton(
                                        onClick = {
                                            haptics.click()
                                            onRequestShizukuPermission()
                                        },
                                        shape = CircleShape,
                                        modifier = Modifier.weight(1f)
                                    ) {
                                        Text(
                                            text = if (systemColorStatus.shizukuGranted) "Shizuku OK" else "Grant Shizuku",
                                            maxLines = 1
                                        )
                                    }
                                    FilledTonalButton(
                                        onClick = {
                                            haptics.click()
                                            onTestRootAccess()
                                        },
                                        shape = CircleShape,
                                        modifier = Modifier.weight(1f)
                                    ) {
                                        Text(
                                            text = if (systemColorStatus.rootAvailable) "Root OK" else "Check Root",
                                            maxLines = 1
                                        )
                                    }
                                }
                            }
                        }

                        // Monet Spec (2021 / 2025 / 2026), Style (+ CMF) & Clean HCT Preview Card
                        Surface(
                            shape = RoundedCornerShape(4.dp),
                            color = MaterialTheme.colorScheme.surfaceBright,
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            Column(
                                modifier = Modifier.padding(18.dp),
                                verticalArrangement = Arrangement.spacedBy(12.dp)
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically
                                ) {
                                    Column {
                                        Text("Color Spec version", style = MaterialTheme.typography.titleMedium)
                                        Text(
                                            text = "Google HCT engine • ${settings.monetColorSpec.subtitle}",
                                            style = MaterialTheme.typography.bodySmall,
                                            color = MaterialTheme.colorScheme.onSurfaceVariant
                                        )
                                    }
                                    Row(
                                        verticalAlignment = Alignment.CenterVertically,
                                        horizontalArrangement = Arrangement.spacedBy(6.dp)
                                    ) {
                                        Box(
                                            modifier = Modifier
                                                .size(16.dp)
                                                .clip(CircleShape)
                                                .background(parseHexColor(previewSeedHex))
                                                .border(1.dp, MaterialTheme.colorScheme.outlineVariant, CircleShape)
                                        )
                                        Text(
                                            text = previewSeedHex,
                                            style = MaterialTheme.typography.labelMedium,
                                            color = MaterialTheme.colorScheme.primary
                                        )
                                    }
                                }

                                SegmentedPicker(
                                    options = MonetColorSpec.entries.map { it to it.label },
                                    selected = settings.monetColorSpec,
                                    onSelect = { spec ->
                                        onUpdateMonetSettings(true) { cur ->
                                            val nextStyle = if (spec != MonetColorSpec.SPEC_2026 && cur.monetStyle == MonetStyle.CMF) {
                                                MonetStyle.TONAL_SPOT
                                            } else cur.monetStyle
                                            cur.copy(monetColorSpec = spec, monetStyle = nextStyle)
                                        }
                                    }
                                )

                                // Live 5-role HCT Palette Preview Strip (Primary, Container, Secondary, Tertiary, Surface)
                                Row(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .height(28.dp)
                                        .clip(RoundedCornerShape(14.dp))
                                        .border(1.dp, MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.6f), RoundedCornerShape(14.dp))
                                ) {
                                    liveRoleSwatches.forEach { argb ->
                                        Box(
                                            modifier = Modifier
                                                .weight(1f)
                                                .fillMaxSize()
                                                .background(Color(argb))
                                        )
                                    }
                                }

                                Text("Monet palette style", style = MaterialTheme.typography.titleSmall)

                                LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                    items(MonetStyle.entries) { style ->
                                        val selected = settings.monetStyle == style
                                        FilterChip(
                                            selected = selected,
                                            onClick = {
                                                haptics.tick()
                                                onUpdateMonetSettings(true) { cur ->
                                                    // CMF requires Spec 2026 in Google Material Color Utilities
                                                    val nextSpec = if (style == MonetStyle.CMF) {
                                                        MonetColorSpec.SPEC_2026
                                                    } else cur.monetColorSpec
                                                    cur.copy(monetStyle = style, monetColorSpec = nextSpec)
                                                }
                                            },
                                            label = { Text(style.label) },
                                            leadingIcon = if (selected) {
                                                {
                                                    Icon(
                                                        imageVector = Icons.Rounded.Check,
                                                        contentDescription = null,
                                                        modifier = Modifier.size(16.dp)
                                                    )
                                                }
                                            } else null
                                        )
                                    }
                                }

                                if (extractedPalette.isNotEmpty()) {
                                    Text(
                                        text = "Wallpaper extracted seeds (tap to pin)",
                                        style = MaterialTheme.typography.labelMedium,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant
                                    )
                                    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                                        extractedPalette.forEach { hex ->
                                            val isPinned = settings.monetUseCustomSeed &&
                                                settings.monetCustomSeedHex.equals(hex, ignoreCase = true)
                                            Box(
                                                modifier = Modifier
                                                    .size(34.dp)
                                                    .clip(CircleShape)
                                                    .background(parseHexColor(hex))
                                                    .border(
                                                        width = if (isPinned) 2.5.dp else 1.dp,
                                                        color = if (isPinned) MaterialTheme.colorScheme.primary
                                                        else MaterialTheme.colorScheme.outlineVariant,
                                                        shape = CircleShape
                                                    )
                                                    .clickable {
                                                        haptics.tick()
                                                        onUpdateMonetSettings(true) {
                                                            it.copy(
                                                                monetUseCustomSeed = true,
                                                                monetCustomSeedHex = hex
                                                            )
                                                        }
                                                    },
                                                contentAlignment = Alignment.Center
                                            ) {
                                                if (isPinned) {
                                                    Icon(
                                                        imageVector = Icons.Rounded.Check,
                                                        contentDescription = null,
                                                        tint = Color.White,
                                                        modifier = Modifier.size(16.dp)
                                                    )
                                                }
                                            }
                                        }
                                    }
                                }

                                // ColorBlendr-inspired Chroma & Lightness tuning
                                Column {
                                    Row(
                                        modifier = Modifier.fillMaxWidth(),
                                        horizontalArrangement = Arrangement.SpaceBetween
                                    ) {
                                        Text("Saturation boost", style = MaterialTheme.typography.titleSmall)
                                        Text(
                                            text = String.format(Locale.US, "%.2fx", settings.monetChromaScale),
                                            style = MaterialTheme.typography.labelLarge,
                                            color = MaterialTheme.colorScheme.primary
                                        )
                                    }
                                    ExpressiveHapticSlider(
                                        value = settings.monetChromaScale,
                                        valueRange = 0.5f..2.0f,
                                        onValueChange = { v -> onUpdateMonetSettings(false) { it.copy(monetChromaScale = v) } },
                                        onValueChangeFinished = { if (settings.systemColorSyncEnabled) onApplySystemColorsNow() }
                                    )
                                }

                                Column {
                                    Row(
                                        modifier = Modifier.fillMaxWidth(),
                                        horizontalArrangement = Arrangement.SpaceBetween
                                    ) {
                                        Text("Brightness bias", style = MaterialTheme.typography.titleSmall)
                                        Text(
                                            text = "${(settings.monetLightnessBias * 100f).roundToInt()}%",
                                            style = MaterialTheme.typography.labelLarge,
                                            color = MaterialTheme.colorScheme.primary
                                        )
                                    }
                                    ExpressiveHapticSlider(
                                        value = settings.monetLightnessBias,
                                        valueRange = -0.25f..0.25f,
                                        onValueChange = { v -> onUpdateMonetSettings(false) { it.copy(monetLightnessBias = v) } },
                                        onValueChangeFinished = { if (settings.systemColorSyncEnabled) onApplySystemColorsNow() }
                                    )
                                }
                            }
                        }

                        IconToggleItem(
                            title = "Use custom seed color",
                            subtitle = "Override auto wallpaper extraction with a fixed hex seed",
                            icon = Icons.Rounded.AutoFixHigh,
                            checked = settings.monetUseCustomSeed,
                            onCheckedChange = { useCustom ->
                                onUpdateMonetSettings(true) { it.copy(monetUseCustomSeed = useCustom) }
                            }
                        )

                        if (settings.monetUseCustomSeed) {
                            Surface(
                                shape = RoundedCornerShape(4.dp),
                                color = MaterialTheme.colorScheme.surfaceBright,
                                modifier = Modifier.fillMaxWidth()
                            ) {
                                Box(modifier = Modifier.padding(horizontal = 18.dp, vertical = 14.dp)) {
                                    ColorSwatchPicker(
                                        selectedHex = settings.monetCustomSeedHex,
                                        onColorSelected = { hex ->
                                            onUpdateMonetSettings(true) { it.copy(monetCustomSeedHex = hex) }
                                        }
                                    )
                                }
                            }
                        }

                        // Apply / Reset buttons
                        Surface(
                            shape = RoundedCornerShape(4.dp),
                            color = MaterialTheme.colorScheme.surfaceBright,
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            Column(
                                modifier = Modifier.padding(18.dp),
                                verticalArrangement = Arrangement.spacedBy(10.dp)
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.spacedBy(8.dp)
                                ) {
                                    Button(
                                        onClick = {
                                            haptics.confirm()
                                            onApplySystemColorsNow()
                                        },
                                        enabled = !isApplyingColors,
                                        shape = CircleShape,
                                        modifier = Modifier.weight(1f)
                                    ) {
                                        Icon(Icons.Rounded.Palette, contentDescription = null, modifier = Modifier.size(18.dp))
                                        Spacer(modifier = Modifier.width(6.dp))
                                        Text(if (isApplyingColors) "Applying..." else "Apply Now")
                                    }
                                    FilledTonalButton(
                                        onClick = {
                                            haptics.click()
                                            onResetSystemColors()
                                        },
                                        enabled = !isApplyingColors,
                                        shape = CircleShape
                                    ) {
                                        Icon(Icons.Rounded.RestartAlt, contentDescription = null, modifier = Modifier.size(18.dp))
                                        Spacer(modifier = Modifier.width(4.dp))
                                        Text("Reset")
                                    }
                                }

                                systemColorStatus.lastMessage?.let { statusMsg ->
                                    Text(
                                        text = statusMsg,
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant
                                    )
                                }
                            }
                        }
                    }
                }
            }

            item {
                Column {
                    SectionHeader("Performance")
                    RoundedCardContainer {
                        Surface(
                            shape = RoundedCornerShape(4.dp),
                            color = MaterialTheme.colorScheme.surfaceBright,
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            Column(
                                modifier = Modifier.padding(18.dp),
                                verticalArrangement = Arrangement.spacedBy(12.dp)
                            ) {
                                Text("Performance profile", style = MaterialTheme.typography.titleMedium)
                                SegmentedPicker(
                                    options = PerformanceProfile.entries.map { it to it.label },
                                    selected = settings.performanceProfile,
                                    onSelect = onApplyPerformanceProfile
                                )
                            }
                        }

                        IconToggleItem(
                            title = "Focus / Zen mode",
                            subtitle = "Calmly blur, dim, mute and pause active wallpaper",
                            icon = Icons.Rounded.SelfImprovement,
                            checked = settings.focusModeEnabled,
                            onCheckedChange = { onToggleFocusMode() }
                        )

                        Surface(
                            shape = RoundedCornerShape(4.dp),
                            color = MaterialTheme.colorScheme.surfaceBright,
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            Column(
                                modifier = Modifier.padding(18.dp),
                                verticalArrangement = Arrangement.spacedBy(12.dp)
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically
                                ) {
                                    Text("Target frame rate", style = MaterialTheme.typography.titleMedium)
                                    Text(
                                        text = "${settings.targetFps} FPS",
                                        style = MaterialTheme.typography.labelLarge,
                                        color = MaterialTheme.colorScheme.primary
                                    )
                                }
                                SegmentedPicker(
                                    options = listOf(30 to "30", 60 to "60", 90 to "90", 120 to "120"),
                                    selected = settings.targetFps,
                                    onSelect = { fps -> onUpdateSettings { it.copy(targetFps = fps) } }
                                )
                            }
                        }

                        Surface(
                            shape = RoundedCornerShape(4.dp),
                            color = MaterialTheme.colorScheme.surfaceBright,
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            Column(
                                modifier = Modifier.padding(18.dp),
                                verticalArrangement = Arrangement.spacedBy(12.dp)
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically
                                ) {
                                    Text("Render resolution", style = MaterialTheme.typography.titleMedium)
                                    Text(
                                        text = "${(settings.renderScale * 100).toInt()}%",
                                        style = MaterialTheme.typography.labelLarge,
                                        color = MaterialTheme.colorScheme.primary
                                    )
                                }
                                SegmentedPicker(
                                    options = listOf(0.5f to "50%", 0.75f to "75%", 1.0f to "100%"),
                                    selected = settings.renderScale,
                                    onSelect = { scale -> onUpdateSettings { it.copy(renderScale = scale) } }
                                )
                            }
                        }
                    }
                }
            }

            item {
                Column {
                    SectionHeader("Interaction")
                    RoundedCardContainer {
                        IconToggleItem(
                            title = "Touch input",
                            subtitle = "Forward taps and drags to web wallpapers",
                            icon = Icons.Rounded.TouchApp,
                            checked = settings.touchEnabled,
                            onCheckedChange = { v -> onUpdateSettings { it.copy(touchEnabled = v) } }
                        )
                        IconToggleItem(
                            title = "Home parallax",
                            subtitle = "Shift scene depth while swiping home pages",
                            icon = Icons.Rounded.Swipe,
                            checked = settings.parallaxEnabled,
                            onCheckedChange = { v -> onUpdateSettings { it.copy(parallaxEnabled = v) } }
                        )
                        IconToggleItem(
                            title = "Gyroscope motion",
                            subtitle = "React to device tilt (throttled)",
                            icon = Icons.Rounded.ScreenRotation,
                            checked = settings.gyroEnabled,
                            onCheckedChange = { v -> onUpdateSettings { it.copy(gyroEnabled = v) } }
                        )
                        if (settings.gyroEnabled) {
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
                                        Text("Gyro sensitivity", style = MaterialTheme.typography.titleMedium)
                                        Text(
                                            text = String.format(Locale.US, "%.1fx", settings.gyroSensitivity),
                                            style = MaterialTheme.typography.labelLarge,
                                            color = MaterialTheme.colorScheme.primary
                                        )
                                    }
                                    ExpressiveHapticSlider(
                                        value = settings.gyroSensitivity,
                                        valueRange = 0.2f..2.5f,
                                        onValueChange = { s -> onUpdateSettings { it.copy(gyroSensitivity = s) } }
                                    )
                                }
                            }
                        }
                    }
                }
            }

            item {
                Column {
                    SectionHeader("Battery & lock screen")
                    RoundedCardContainer {
                        IconToggleItem(
                            title = "Pause on battery saver",
                            subtitle = "Freeze rendering automatically in power-save mode",
                            icon = Icons.Rounded.BatterySaver,
                            checked = settings.pauseOnBatterySaver,
                            onCheckedChange = { v -> onUpdateSettings { it.copy(pauseOnBatterySaver = v) } }
                        )
                        IconToggleItem(
                            title = "Pause below 15%",
                            subtitle = "Save charge when unplugged on low battery",
                            icon = Icons.Rounded.BatteryStd,
                            checked = settings.pauseOnLowBattery,
                            onCheckedChange = { v -> onUpdateSettings { it.copy(pauseOnLowBattery = v) } }
                        )
                        IconToggleItem(
                            title = "Pause on lock screen",
                            subtitle = "Freeze last frame on lock screen; resume on unlock",
                            icon = Icons.Rounded.Lock,
                            checked = settings.pauseOnLockScreen,
                            onCheckedChange = { v -> onUpdateSettings { it.copy(pauseOnLockScreen = v) } }
                        )
                        IconToggleItem(
                            title = "Hibernate in background",
                            subtitle = "Release WebView 45s after leaving home screen",
                            icon = Icons.Rounded.Bedtime,
                            checked = settings.hibernateWhenHidden,
                            onCheckedChange = { v -> onUpdateSettings { it.copy(hibernateWhenHidden = v) } }
                        )
                        IconToggleItem(
                            title = "Mute wallpaper audio",
                            subtitle = "Silence web audio and video soundtrack",
                            icon = Icons.AutoMirrored.Rounded.VolumeOff,
                            checked = settings.muteAudio,
                            onCheckedChange = { v -> onUpdateSettings { it.copy(muteAudio = v) } }
                        )
                    }
                }
            }

            item {
                Column {
                    SectionHeader("Appearance & feel")
                    RoundedCardContainer {
                        IconToggleItem(
                            title = "Dynamic color",
                            subtitle = "Follow system Material You palette inside AliveWall",
                            icon = Icons.Rounded.ColorLens,
                            checked = settings.dynamicColorEnabled,
                            onCheckedChange = { v -> onUpdateSettings { it.copy(dynamicColorEnabled = v) } }
                        )
                        IconToggleItem(
                            title = "Tactile haptics",
                            subtitle = "Spring ticks, clicks and confirmation pulses",
                            icon = Icons.Rounded.Vibration,
                            checked = settings.hapticsEnabled,
                            onCheckedChange = { v -> onUpdateSettings { it.copy(hapticsEnabled = v) } }
                        )
                        Surface(
                            shape = RoundedCornerShape(4.dp),
                            color = MaterialTheme.colorScheme.surfaceBright,
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            Column(
                                modifier = Modifier.padding(18.dp),
                                verticalArrangement = Arrangement.spacedBy(12.dp)
                            ) {
                                Text("Theme", style = MaterialTheme.typography.titleMedium)
                                SegmentedPicker(
                                    options = ThemeMode.entries.map { it to it.label },
                                    selected = settings.themeMode,
                                    onSelect = { mode -> onUpdateSettings { it.copy(themeMode = mode) } }
                                )
                            }
                        }
                    }
                }
            }

            item {
                Column {
                    SectionHeader("Library & backup")
                    RoundedCardContainer {
                        ActionListItem(
                            title = "Export all wallpapers",
                            subtitle = "Save every installed wallpaper & setting to one ZIP",
                            icon = Icons.Rounded.UploadFile,
                            onClick = onExportAll
                        )
                        ActionListItem(
                            title = "Import backup or ZIP bundle",
                            subtitle = "Restore an AliveWall backup or multi-ZIP pack",
                            icon = Icons.Rounded.FolderZip,
                            onClick = onImportZip
                        )
                    }
                }
            }

            item {
                val ctx = LocalContext.current
                val appVersionName = remember(ctx) {
                    runCatching {
                        ctx.packageManager.getPackageInfo(ctx.packageName, 0).versionName ?: "1.0.0"
                    }.getOrDefault("1.0.0")
                }
                Column {
                    SectionHeader("Updates & about")
                    RoundedCardContainer {
                        Surface(
                            shape = RoundedCornerShape(4.dp),
                            color = MaterialTheme.colorScheme.surfaceBright,
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            Row(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(18.dp),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(14.dp)
                            ) {
                                AliveBrandMark(size = 44.dp)
                                Column {
                                    Text(
                                        text = "AliveWall v$appVersionName",
                                        style = MaterialTheme.typography.titleMedium
                                    )
                                    Text(
                                        text = "A Living Space Beyond the Screen.",
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant
                                    )
                                    Text(
                                        text = "Alive Tech Group • Lead Dev: ${DiscoverService.DEVELOPER_NAME}",
                                        style = MaterialTheme.typography.labelSmall,
                                        color = MaterialTheme.colorScheme.primary
                                    )
                                    updateSummary?.let { u ->
                                        val badgeText = when (u.integrityStatus) {
                                            BuildIntegrityStatus.VERIFIED -> "Official verified build ✓"
                                            BuildIntegrityStatus.MISMATCH -> "Custom or test build"
                                            BuildIntegrityStatus.UNPUBLISHED -> ""
                                            BuildIntegrityStatus.OFFLINE -> "Offline"
                                            BuildIntegrityStatus.NOT_CHECKED -> ""
                                        }
                                        if (badgeText.isNotEmpty()) {
                                            Text(
                                                text = badgeText,
                                                style = MaterialTheme.typography.labelSmall,
                                                color = if (u.integrityStatus == BuildIntegrityStatus.VERIFIED) {
                                                    MaterialTheme.colorScheme.primary
                                                } else {
                                                    MaterialTheme.colorScheme.onSurfaceVariant
                                                }
                                            )
                                        }
                                    }
                                }
                            }
                        }

                        IconToggleItem(
                            title = "Auto-check for updates",
                            subtitle = "Automatically check every 4 hours",
                            icon = Icons.Rounded.SystemUpdate,
                            checked = settings.autoCheckUpdates,
                            onCheckedChange = onToggleAutoUpdates
                        )

                        ActionListItem(
                            title = when {
                                updateDownloadProgress != null -> "Downloading update ($updateDownloadProgress%)..."
                                isCheckingUpdates -> "Checking for updates..."
                                updateSummary?.isUpdateAvailable == true -> "Update to v${updateSummary.latestVersion}"
                                else -> "Check for updates"
                            },
                            subtitle = updateSummary?.statusMessage
                                ?: "Checks for new AliveWall versions automatically",
                            icon = Icons.Rounded.SystemUpdate,
                            onClick = {
                                if (updateSummary?.isUpdateAvailable == true) {
                                    onDownloadUpdate()
                                } else {
                                    onCheckUpdates()
                                }
                            }
                        )
                        ActionListItem(
                            title = "Developer — ${DiscoverService.DEVELOPER_NAME}",
                            subtitle = "Telegram • t.me/mas_7er",
                            icon = Icons.AutoMirrored.Rounded.Send,
                            onClick = { onOpenUrl(DiscoverService.DEVELOPER_TELEGRAM_URL) }
                        )
                        ActionListItem(
                            title = "GitHub Repository",
                            subtitle = "Alive-tech-group/AliveWalls",
                            icon = Icons.Rounded.Code,
                            onClick = { onOpenUrl(DiscoverService.REPOSITORY_URL) }
                        )
                    }
                }
            }
        }
    }
}

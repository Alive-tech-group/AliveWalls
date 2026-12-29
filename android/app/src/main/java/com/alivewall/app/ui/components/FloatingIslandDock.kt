package com.alivewall.app.ui.components

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.AutoAwesome
import androidx.compose.material.icons.outlined.Collections
import androidx.compose.material.icons.outlined.Tune
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.Collections
import androidx.compose.material.icons.rounded.Tune
import androidx.compose.material3.ExperimentalMaterial3ExpressiveApi
import androidx.compose.material3.FloatingToolbarDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.alivewall.app.ui.haptics.LocalAliveHaptics
import kotlin.math.roundToInt

enum class AliveTab(
    val label: String,
    val selectedIcon: ImageVector,
    val unselectedIcon: ImageVector
) {
    GALLERY("Library", Icons.Rounded.Collections, Icons.Outlined.Collections),
    STUDIO("Studio", Icons.Rounded.AutoAwesome, Icons.Outlined.AutoAwesome),
    ENGINE("Engine", Icons.Rounded.Tune, Icons.Outlined.Tune)
}

/**
 * Essentials v23–inspired frosted floating dock island with pixel-perfect swipe tracking.
 *
 * [pagePosition] is driven directly by HorizontalPager's `currentPage + currentPageOffsetFraction`
 * so the gliding pill capsule follows the user's thumb at 120Hz with zero width jump or FAB shift.
 */
@OptIn(ExperimentalMaterial3ExpressiveApi::class)
@Composable
fun FloatingIslandDock(
    selectedTab: AliveTab,
    pagePositionProvider: () -> Float,
    onSelectTab: (AliveTab) -> Unit,
    onAddClick: () -> Unit,
    modifier: Modifier = Modifier
) {
    val haptics = LocalAliveHaptics.current
    val isDark = isSystemInDarkTheme()

    val slotWidth = 76.dp
    val railWidth = slotWidth * AliveTab.entries.size
    val fabInteraction = remember { MutableInteractionSource() }
    val maxPageIndex = AliveTab.entries.lastIndex.toFloat()

    val rimColor = if (isDark) Color.White.copy(alpha = 0.11f) else Color.Black.copy(alpha = 0.08f)

    Box(
        modifier = modifier
            .fillMaxWidth()
            .navigationBarsPadding(),
        contentAlignment = Alignment.BottomCenter
    ) {
        // Atmospheric multi-stop scrim softly blending scrolled cards beneath the dock
        ProgressiveEdgeScrim(
            fromTop = false,
            height = 104.dp,
            modifier = Modifier.align(Alignment.BottomCenter)
        )

        Row(
            modifier = Modifier
                .padding(bottom = 16.dp, start = 16.dp, end = 16.dp),
            horizontalArrangement = Arrangement.spacedBy(10.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            // Frosted Glass Navigation Island (fixed width — zero jitter, zero drag recomposition)
            Surface(
                shape = CircleShape,
                color = MaterialTheme.colorScheme.surfaceBright.copy(alpha = if (isDark) 0.84f else 0.90f),
                tonalElevation = 6.dp,
                shadowElevation = 14.dp,
                border = BorderStroke(1.dp, rimColor),
                modifier = Modifier
                    .height(60.dp)
                    .clip(CircleShape)
                    .glassSpecularRim(isDark = isDark)
            ) {
                Box(
                    modifier = Modifier
                        .padding(horizontal = 6.dp, vertical = 6.dp)
                        .width(railWidth)
                        .height(48.dp)
                ) {
                    // Layer 1: Smooth finger-tracking pill capsule (layout-phase only -> zero recomposition!)
                    Box(
                        modifier = Modifier
                            .offset {
                                val pos = pagePositionProvider().coerceIn(0f, maxPageIndex)
                                IntOffset(
                                    x = (slotWidth.toPx() * pos).roundToInt(),
                                    y = 0
                                )
                            }
                            .width(slotWidth)
                            .height(48.dp)
                            .padding(1.dp)
                            .clip(CircleShape)
                            .background(MaterialTheme.colorScheme.primaryContainer)
                    )

                    // Layer 2: Fixed-width tab buttons
                    Row(modifier = Modifier.fillMaxSize()) {
                        AliveTab.entries.forEach { tab ->
                            val isSelected = tab == selectedTab
                            val interaction = remember { MutableInteractionSource() }
                            val contentTint by animateColorAsState(
                                targetValue = if (isSelected) {
                                    MaterialTheme.colorScheme.onPrimaryContainer
                                } else {
                                    MaterialTheme.colorScheme.onSurfaceVariant
                                },
                                animationSpec = tween(durationMillis = 150),
                                label = "toolbarTint"
                            )

                            Column(
                                modifier = Modifier
                                    .width(slotWidth)
                                    .fillMaxHeight()
                                    .bouncyPress(interaction, pressedScale = 0.90f)
                                    .clip(CircleShape)
                                    .clickable(
                                        interactionSource = interaction,
                                        indication = null
                                    ) {
                                        if (!isSelected) {
                                            haptics.lowTick()
                                            onSelectTab(tab)
                                        }
                                    },
                                horizontalAlignment = Alignment.CenterHorizontally,
                                verticalArrangement = Arrangement.Center
                            ) {
                                Icon(
                                    imageVector = if (isSelected) tab.selectedIcon else tab.unselectedIcon,
                                    contentDescription = tab.label,
                                    tint = contentTint,
                                    modifier = Modifier.size(20.dp)
                                )
                                Spacer(modifier = Modifier.height(1.dp))
                                Text(
                                    text = tab.label,
                                    color = contentTint,
                                    fontSize = 11.sp,
                                    lineHeight = 13.sp,
                                    fontWeight = if (isSelected) FontWeight.SemiBold else FontWeight.Medium,
                                    maxLines = 1
                                )
                            }
                        }
                    }
                }
            }

            // Detached Vibrant FAB Island with bouncy spring press
            Box(modifier = Modifier.bouncyPress(fabInteraction, pressedScale = 0.88f)) {
                val corner by animateDpAsState(
                    targetValue = 20.dp,
                    animationSpec = spring(dampingRatio = 0.7f, stiffness = 600f),
                    label = "fabShape"
                )
                FloatingToolbarDefaults.VibrantFloatingActionButton(
                    onClick = {
                        haptics.thud()
                        onAddClick()
                    },
                    containerColor = MaterialTheme.colorScheme.primary,
                    contentColor = MaterialTheme.colorScheme.onPrimary,
                    modifier = Modifier
                        .size(60.dp)
                        .clip(RoundedCornerShape(corner))
                ) {
                    Icon(
                        imageVector = Icons.Rounded.Add,
                        contentDescription = "Add wallpaper",
                        modifier = Modifier.size(26.dp)
                    )
                }
            }
        }
    }
}

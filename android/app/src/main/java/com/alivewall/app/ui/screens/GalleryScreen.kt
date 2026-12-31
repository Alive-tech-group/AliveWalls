package com.alivewall.app.ui.screens

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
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
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.CheckCircle
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.CloudUpload
import androidx.compose.material.icons.rounded.DeleteOutline
import androidx.compose.material.icons.rounded.Explore
import androidx.compose.material.icons.rounded.Favorite
import androidx.compose.material.icons.rounded.FavoriteBorder
import androidx.compose.material.icons.rounded.FolderOpen
import androidx.compose.material.icons.rounded.FolderZip
import androidx.compose.material.icons.rounded.Image
import androidx.compose.material.icons.rounded.Language
import androidx.compose.material.icons.rounded.Movie
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Public
import androidx.compose.material.icons.rounded.RadioButtonUnchecked
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material.icons.rounded.SelectAll
import androidx.compose.material.icons.rounded.SelfImprovement
import androidx.compose.material.icons.rounded.Share
import androidx.compose.material.icons.rounded.Shuffle
import androidx.compose.material.icons.rounded.Tune
import androidx.compose.material.icons.rounded.Wallpaper
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LargeTopAppBar
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.input.nestedscroll.nestedScroll
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.alivewall.app.data.WallpaperItem
import com.alivewall.app.data.WallpaperType
import com.alivewall.app.ui.components.ActionListItem
import com.alivewall.app.ui.components.AliveBrandMark
import com.alivewall.app.ui.components.RoundedCardContainer
import com.alivewall.app.ui.components.SectionHeader
import com.alivewall.app.ui.components.SegmentedPicker
import com.alivewall.app.ui.components.rememberCachedThumbnail
import com.alivewall.app.ui.components.springTouchScale
import com.alivewall.app.ui.haptics.LocalAliveHaptics

enum class GalleryFilter(val label: String) {
    ALL("All"),
    FAV("Fav"),
    WEB("Web"),
    PHOTO("Photo"),
    VIDEO("Video"),
    URL("URL")
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun GalleryScreen(
    wallpapers: List<WallpaperItem>,
    activeWallpaperId: String,
    favoriteIds: Set<String>,
    focusModeEnabled: Boolean,
    isSystemWallpaperActive: Boolean,
    onSelectWallpaper: (WallpaperItem) -> Unit,
    onApplyWallpaper: (WallpaperItem) -> Unit,
    onToggleFavorite: (WallpaperItem) -> Unit,
    onToggleFocusMode: () -> Unit,
    onShuffleWallpaper: () -> Unit,
    onOpenDiscover: () -> Unit,
    onActivateSystemChooser: () -> Unit,
    onDeleteWallpaper: (WallpaperItem) -> Unit,
    onBatchDeleteWallpapers: (List<WallpaperItem>) -> Unit = {},
    onShareWallpaper: (WallpaperItem) -> Unit,
    onPublishToDiscover: (WallpaperItem) -> Unit,
    onBatchPublishToDiscover: (List<WallpaperItem>) -> Unit = {},
    onImportZip: () -> Unit,
    onImportFolder: () -> Unit,
    onImportImage: () -> Unit,
    onImportVideo: () -> Unit,
    onOpenImportSheet: () -> Unit,
    modifier: Modifier = Modifier
) {
    val haptics = LocalAliveHaptics.current
    val scrollBehavior = TopAppBarDefaults.exitUntilCollapsedScrollBehavior()
    var filter by remember { mutableStateOf(GalleryFilter.ALL) }
    var searchOpen by remember { mutableStateOf(false) }
    var searchQuery by remember { mutableStateOf("") }
    var pendingDelete by remember { mutableStateOf<WallpaperItem?>(null) }
    var pendingBatchDelete by remember { mutableStateOf<List<WallpaperItem>>(emptyList()) }
    var actionTarget by remember { mutableStateOf<WallpaperItem?>(null) }
    var selectedIds by remember { mutableStateOf<Set<String>>(emptySet()) }
    val selectionMode = selectedIds.isNotEmpty()

    val activeItem = remember(wallpapers, activeWallpaperId) {
        wallpapers.find { it.id == activeWallpaperId } ?: wallpapers.firstOrNull()
    }

    val filtered = remember(wallpapers, filter, favoriteIds, searchQuery) {
        val byFilter = when (filter) {
            GalleryFilter.ALL -> wallpapers
            GalleryFilter.FAV -> wallpapers.filter { favoriteIds.contains(it.id) }
            GalleryFilter.WEB -> wallpapers.filter { it.type == WallpaperType.LOCAL_WEB }
            GalleryFilter.PHOTO -> wallpapers.filter { it.type == WallpaperType.LOCAL_IMAGE }
            GalleryFilter.VIDEO -> wallpapers.filter { it.type == WallpaperType.LOCAL_VIDEO }
            GalleryFilter.URL -> wallpapers.filter { it.type == WallpaperType.WEB_URL }
        }
        val q = searchQuery.trim()
        if (q.isEmpty()) byFilter
        else byFilter.filter {
            it.title.contains(q, ignoreCase = true) ||
                it.author.contains(q, ignoreCase = true)
        }
    }

    Scaffold(
        modifier = modifier
            .fillMaxSize()
            .nestedScroll(scrollBehavior.nestedScrollConnection),
        containerColor = MaterialTheme.colorScheme.surfaceContainer,
        topBar = {
            LargeTopAppBar(
                title = {
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(10.dp)
                    ) {
                        AliveBrandMark(size = 28.dp)
                        Text(
                            text = "AliveWall",
                            fontWeight = FontWeight.Bold
                        )
                    }
                },
                actions = {
                    if (wallpapers.isNotEmpty()) {
                        IconButton(onClick = {
                            haptics.lowTick()
                            searchOpen = !searchOpen
                            if (!searchOpen) searchQuery = ""
                        }) {
                            Icon(
                                imageVector = if (searchOpen) Icons.Rounded.Close else Icons.Rounded.Search,
                                contentDescription = "Search"
                            )
                        }
                    }
                    IconButton(onClick = {
                        haptics.lowTick()
                        onToggleFocusMode()
                    }) {
                        Icon(
                            imageVector = Icons.Rounded.SelfImprovement,
                            contentDescription = "Focus Mode",
                            tint = if (focusModeEnabled) MaterialTheme.colorScheme.primary
                            else MaterialTheme.colorScheme.onSurfaceVariant
                        )
                    }
                    if (wallpapers.size >= 2) {
                        IconButton(onClick = {
                            haptics.click()
                            onShuffleWallpaper()
                        }) {
                            Icon(
                                imageVector = Icons.Rounded.Shuffle,
                                contentDescription = "Shuffle wallpaper"
                            )
                        }
                    }
                    IconButton(onClick = {
                        haptics.click()
                        onOpenDiscover()
                    }) {
                        Icon(
                            imageVector = Icons.Rounded.Explore,
                            contentDescription = "Discover packs"
                        )
                    }
                    Surface(
                        shape = CircleShape,
                        color = if (isSystemWallpaperActive) {
                            MaterialTheme.colorScheme.primaryContainer
                        } else {
                            MaterialTheme.colorScheme.surfaceBright
                        },
                        modifier = Modifier
                            .padding(end = 10.dp)
                            .clip(CircleShape)
                            .clickable {
                                haptics.click()
                                onActivateSystemChooser()
                            }
                    ) {
                        Row(
                            modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(5.dp)
                        ) {
                            Box(
                                modifier = Modifier
                                    .size(7.dp)
                                    .clip(CircleShape)
                                    .background(
                                        if (isSystemWallpaperActive) MaterialTheme.colorScheme.primary
                                        else MaterialTheme.colorScheme.onSurfaceVariant
                                    )
                            )
                            Text(
                                text = if (isSystemWallpaperActive) "Live" else "Enable",
                                style = MaterialTheme.typography.labelMedium,
                                color = if (isSystemWallpaperActive) {
                                    MaterialTheme.colorScheme.onPrimaryContainer
                                } else {
                                    MaterialTheme.colorScheme.onSurface
                                }
                            )
                        }
                    }
                },
                colors = TopAppBarDefaults.topAppBarColors(
                    containerColor = MaterialTheme.colorScheme.surfaceContainer,
                    scrolledContainerColor = MaterialTheme.colorScheme.surfaceContainer
                ),
                scrollBehavior = scrollBehavior
            )
        }
    ) { innerPadding ->
        LazyVerticalGrid(
            columns = GridCells.Fixed(2),
            modifier = Modifier
                .fillMaxSize()
                .padding(top = innerPadding.calculateTopPadding()),
            contentPadding = PaddingValues(
                start = 16.dp,
                end = 16.dp,
                top = 6.dp,
                bottom = 116.dp
            ),
            horizontalArrangement = Arrangement.spacedBy(10.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp)
        ) {
            item(span = { GridItemSpan(2) }) {
                AnimatedVisibility(
                    visible = searchOpen,
                    enter = fadeIn() + expandVertically(),
                    exit = fadeOut() + shrinkVertically()
                ) {
                    OutlinedTextField(
                        value = searchQuery,
                        onValueChange = { searchQuery = it },
                        placeholder = { Text("Search wallpapers...") },
                        singleLine = true,
                        leadingIcon = { Icon(Icons.Rounded.Search, contentDescription = null) },
                        shape = RoundedCornerShape(20.dp),
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(bottom = 8.dp)
                    )
                }
            }

            if (wallpapers.isEmpty()) {
                item(span = { GridItemSpan(2) }) {
                    RoundedCardContainer {
                        Surface(
                            shape = RoundedCornerShape(4.dp),
                            color = MaterialTheme.colorScheme.surfaceBright,
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            Column(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(horizontal = 24.dp, vertical = 28.dp),
                                horizontalAlignment = Alignment.CenterHorizontally,
                                verticalArrangement = Arrangement.spacedBy(10.dp)
                            ) {
                                AliveBrandMark(size = 64.dp)
                                Spacer(modifier = Modifier.height(2.dp))
                                Text(
                                    text = "No wallpapers yet",
                                    style = MaterialTheme.typography.titleLarge,
                                    color = MaterialTheme.colorScheme.onSurface
                                )
                                Text(
                                    text = "Import a Lively ZIP, multi-ZIP pack, photo, video, YouTube/Shadertoy URL, or browse GitHub packs.",
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant
                                )
                            }
                        }
                    }
                }

                item(span = { GridItemSpan(2) }) {
                    Column {
                        SectionHeader("Quick Import")
                        RoundedCardContainer {
                            ActionListItem(
                                title = "ZIP / Multi-ZIP / Backup",
                                subtitle = "Single Lively ZIP, multi-ZIP pack, or AliveWall backup",
                                icon = Icons.Rounded.FolderZip,
                                onClick = onImportZip
                            )
                            ActionListItem(
                                title = "Discover on GitHub",
                                subtitle = "Browse Alive-tech-group/AliveWalls packs",
                                icon = Icons.Rounded.Explore,
                                onClick = onOpenDiscover
                            )
                            ActionListItem(
                                title = "Web Project Folder",
                                subtitle = "Pick a folder with index.html & assets",
                                icon = Icons.Rounded.FolderOpen,
                                onClick = onImportFolder
                            )
                            ActionListItem(
                                title = "Photo / Image",
                                subtitle = "Static photo with optional parallax & 0% idle drain",
                                icon = Icons.Rounded.Image,
                                onClick = onImportImage
                            )
                            ActionListItem(
                                title = "Local Video",
                                subtitle = "Hardware-decoded looping MP4 or WebM",
                                icon = Icons.Rounded.Movie,
                                onClick = onImportVideo
                            )
                            ActionListItem(
                                title = "Live Web / YouTube / Shadertoy URL",
                                subtitle = "Auto-embeds YouTube & Shadertoy fullscreen",
                                icon = Icons.Rounded.Language,
                                onClick = onOpenImportSheet
                            )
                        }
                    }
                }
            } else {
                if (activeItem != null && !searchOpen) {
                    item(span = { GridItemSpan(2) }) {
                        ActiveWallpaperCard(
                            item = activeItem,
                            isSystemActive = isSystemWallpaperActive,
                            focusModeEnabled = focusModeEnabled,
                            onCardClick = {
                                haptics.click()
                                actionTarget = activeItem
                            },
                            onCustomize = {
                                haptics.click()
                                onSelectWallpaper(activeItem)
                            },
                            onApply = {
                                haptics.confirm()
                                onApplyWallpaper(activeItem)
                            }
                        )
                    }
                }

                item(span = { GridItemSpan(2) }) {
                    SegmentedPicker(
                        options = GalleryFilter.entries.map { it to it.label },
                        selected = filter,
                        onSelect = { filter = it },
                        modifier = Modifier.padding(top = 4.dp, bottom = 2.dp)
                    )
                }

                if (selectionMode) {
                    item(span = { GridItemSpan(2) }) {
                        val selectedItems = remember(wallpapers, selectedIds) {
                            wallpapers.filter { selectedIds.contains(it.id) }
                        }
                        val uploadableCount = selectedItems.count { it.type != WallpaperType.WEB_URL }
                        Surface(
                            shape = RoundedCornerShape(22.dp),
                            color = MaterialTheme.colorScheme.primaryContainer,
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            Column(
                                modifier = Modifier.padding(14.dp),
                                verticalArrangement = Arrangement.spacedBy(10.dp)
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.SpaceBetween
                                ) {
                                    Text(
                                        text = "${selectedItems.size} selected",
                                        style = MaterialTheme.typography.titleMedium,
                                        fontWeight = FontWeight.SemiBold,
                                        color = MaterialTheme.colorScheme.onPrimaryContainer
                                    )
                                    Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                                        IconButton(onClick = {
                                            haptics.tick()
                                            selectedIds = if (selectedIds.size == filtered.size) {
                                                emptySet()
                                            } else {
                                                filtered.map { it.id }.toSet()
                                            }
                                        }) {
                                            Icon(
                                                imageVector = Icons.Rounded.SelectAll,
                                                contentDescription = "Select all",
                                                tint = MaterialTheme.colorScheme.onPrimaryContainer
                                            )
                                        }
                                        IconButton(onClick = {
                                            haptics.lowTick()
                                            selectedIds = emptySet()
                                        }) {
                                            Icon(
                                                imageVector = Icons.Rounded.Close,
                                                contentDescription = "Cancel selection",
                                                tint = MaterialTheme.colorScheme.onPrimaryContainer
                                            )
                                        }
                                    }
                                }
                                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                    Button(
                                        enabled = uploadableCount > 0,
                                        onClick = {
                                            haptics.confirm()
                                            onBatchPublishToDiscover(selectedItems)
                                            selectedIds = emptySet()
                                        },
                                        shape = CircleShape,
                                        modifier = Modifier.weight(1f)
                                    ) {
                                        Icon(Icons.Rounded.CloudUpload, contentDescription = null, modifier = Modifier.size(16.dp))
                                        Spacer(modifier = Modifier.width(6.dp))
                                        Text("Publish ($uploadableCount)")
                                    }
                                    FilledTonalButton(
                                        onClick = {
                                            haptics.thud()
                                            pendingBatchDelete = selectedItems
                                        },
                                        shape = CircleShape
                                    ) {
                                        Icon(Icons.Rounded.DeleteOutline, contentDescription = null, modifier = Modifier.size(16.dp))
                                        Spacer(modifier = Modifier.width(5.dp))
                                        Text("Delete")
                                    }
                                }
                            }
                        }
                    }
                }

                if (filtered.isEmpty()) {
                    item(span = { GridItemSpan(2) }) {
                        Surface(
                            shape = RoundedCornerShape(24.dp),
                            color = MaterialTheme.colorScheme.surfaceBright,
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            Text(
                                text = when {
                                    searchQuery.isNotBlank() -> "No matches for \"$searchQuery\"."
                                    filter == GalleryFilter.FAV -> "Tap the heart on any wallpaper to save it here."
                                    else -> "No ${filter.label.lowercase()} wallpapers imported yet."
                                },
                                style = MaterialTheme.typography.bodyMedium,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                modifier = Modifier.padding(24.dp)
                            )
                        }
                    }
                } else {
                    items(filtered, key = { it.id }) { item ->
                        val isSelected = selectedIds.contains(item.id)
                        WallpaperGridCard(
                            item = item,
                            isActive = item.id == activeWallpaperId,
                            isFavorite = favoriteIds.contains(item.id),
                            selectionMode = selectionMode,
                            isSelected = isSelected,
                            onClick = {
                                haptics.click()
                                if (selectionMode) {
                                    selectedIds = if (isSelected) selectedIds - item.id else selectedIds + item.id
                                } else {
                                    actionTarget = item
                                }
                            },
                            onLongClick = {
                                haptics.thud()
                                selectedIds = if (isSelected) selectedIds - item.id else selectedIds + item.id
                            },
                            onToggleFavorite = {
                                haptics.lowTick()
                                onToggleFavorite(item)
                            },
                            onDeleteClick = {
                                haptics.thud()
                                pendingDelete = item
                            }
                        )
                    }
                }
            }
        }
    }

    actionTarget?.let { item ->
        val isActive = item.id == activeWallpaperId
        val isFav = favoriteIds.contains(item.id)
        WallpaperActionsBottomSheet(
            item = item,
            isActive = isActive,
            isFavorite = isFav,
            onApply = {
                actionTarget = null
                onApplyWallpaper(item)
            },
            onCustomize = {
                actionTarget = null
                onSelectWallpaper(item)
            },
            onPublishToDiscover = {
                actionTarget = null
                onPublishToDiscover(item)
            },
            onShare = {
                actionTarget = null
                onShareWallpaper(item)
            },
            onSelect = {
                actionTarget = null
                selectedIds = selectedIds + item.id
            },
            onToggleFavorite = {
                onToggleFavorite(item)
            },
            onDelete = {
                actionTarget = null
                pendingDelete = item
            },
            onDismiss = { actionTarget = null }
        )
    }

    if (pendingBatchDelete.isNotEmpty()) {
        AlertDialog(
            onDismissRequest = { pendingBatchDelete = emptyList() },
            icon = { Icon(Icons.Rounded.DeleteOutline, contentDescription = null) },
            title = { Text("Remove ${pendingBatchDelete.size} wallpapers?") },
            text = { Text("Delete the selected wallpapers and their saved properties, effects, and presets?") },
            confirmButton = {
                TextButton(onClick = {
                    haptics.error()
                    onBatchDeleteWallpapers(pendingBatchDelete)
                    pendingBatchDelete = emptyList()
                    selectedIds = emptySet()
                }) {
                    Text("Delete all", color = MaterialTheme.colorScheme.error)
                }
            },
            dismissButton = {
                TextButton(onClick = { pendingBatchDelete = emptyList() }) {
                    Text("Cancel")
                }
            }
        )
    }

    pendingDelete?.let { target ->
        AlertDialog(
            onDismissRequest = { pendingDelete = null },
            icon = { Icon(Icons.Rounded.DeleteOutline, contentDescription = null) },
            title = { Text("Remove wallpaper?") },
            text = { Text("Delete \"${target.title}\" and its saved properties, effects, and presets?") },
            confirmButton = {
                TextButton(onClick = {
                    haptics.error()
                    onDeleteWallpaper(target)
                    pendingDelete = null
                }) {
                    Text("Delete", color = MaterialTheme.colorScheme.error)
                }
            },
            dismissButton = {
                TextButton(onClick = { pendingDelete = null }) {
                    Text("Cancel")
                }
            }
        )
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun WallpaperActionsBottomSheet(
    item: WallpaperItem,
    isActive: Boolean,
    isFavorite: Boolean,
    onApply: () -> Unit,
    onCustomize: () -> Unit,
    onPublishToDiscover: () -> Unit,
    onShare: () -> Unit,
    onSelect: () -> Unit,
    onToggleFavorite: () -> Unit,
    onDelete: () -> Unit,
    onDismiss: () -> Unit
) {
    val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    val thumbBitmap = rememberCachedThumbnail(item.thumbnailPath, maxSidePx = 240)

    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = sheetState,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 20.dp)
                .padding(bottom = 28.dp),
            verticalArrangement = Arrangement.spacedBy(14.dp)
        ) {
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(14.dp)
            ) {
                Box(
                    modifier = Modifier
                        .size(56.dp)
                        .clip(RoundedCornerShape(16.dp))
                        .background(MaterialTheme.colorScheme.surfaceContainerHigh),
                    contentAlignment = Alignment.Center
                ) {
                    if (thumbBitmap != null) {
                        Image(
                            bitmap = thumbBitmap,
                            contentDescription = item.title,
                            contentScale = ContentScale.Crop,
                            modifier = Modifier.fillMaxSize()
                        )
                    } else {
                        Icon(
                            imageVector = typeIcon(item.type),
                            contentDescription = null,
                            tint = MaterialTheme.colorScheme.primary,
                            modifier = Modifier.size(26.dp)
                        )
                    }
                }
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = item.title,
                        style = MaterialTheme.typography.titleLarge,
                        color = MaterialTheme.colorScheme.onSurface,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis
                    )
                    Text(
                        text = "${item.type.label} • ${item.author}",
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis
                    )
                }
            }

            RoundedCardContainer {
                ActionListItem(
                    title = if (isActive) "Refresh Live Wallpaper" else "Set as Live Wallpaper",
                    subtitle = "Apply to home and lock screen",
                    icon = Icons.Rounded.PlayArrow,
                    onClick = onApply
                )
                ActionListItem(
                    title = "Customize in Studio",
                    subtitle = "Edit properties, blur, dim, and presets",
                    icon = Icons.Rounded.Tune,
                    onClick = onCustomize
                )
                if (item.type != WallpaperType.WEB_URL) {
                    ActionListItem(
                        title = "Publish to Discover",
                        subtitle = "Upload to AliveWall Discover (with optional Anonymous mode)",
                        icon = Icons.Rounded.CloudUpload,
                        onClick = onPublishToDiscover
                    )
                }
                ActionListItem(
                    title = "Share Wallpaper",
                    subtitle = if (item.type == WallpaperType.WEB_URL) "Share live URL" else "Share file or .zip package",
                    icon = Icons.Rounded.Share,
                    onClick = onShare
                )
                ActionListItem(
                    title = "Select Multiple",
                    subtitle = "Batch publish to Discover or delete multiple wallpapers",
                    icon = Icons.Rounded.SelectAll,
                    onClick = onSelect
                )
                ActionListItem(
                    title = if (isFavorite) "Remove from Favorites" else "Add to Favorites",
                    subtitle = if (isFavorite) "Saved in Favorites" else "Pin to Favorites filter",
                    icon = if (isFavorite) Icons.Rounded.Favorite else Icons.Rounded.FavoriteBorder,
                    onClick = onToggleFavorite
                )
                if (!isActive) {
                    ActionListItem(
                        title = "Remove Wallpaper",
                        subtitle = "Delete from local library",
                        icon = Icons.Rounded.DeleteOutline,
                        onClick = onDelete
                    )
                }
            }
        }
    }
}

@Composable
private fun ActiveWallpaperCard(
    item: WallpaperItem,
    isSystemActive: Boolean,
    focusModeEnabled: Boolean,
    onCardClick: () -> Unit,
    onCustomize: () -> Unit,
    onApply: () -> Unit
) {
    val thumbBitmap = rememberCachedThumbnail(item.thumbnailPath, maxSidePx = 240)

    RoundedCardContainer {
        Surface(
            shape = RoundedCornerShape(4.dp),
            color = MaterialTheme.colorScheme.surfaceBright,
            modifier = Modifier
                .fillMaxWidth()
                .clickable(onClick = onCardClick)
        ) {
            Column(
                modifier = Modifier.padding(18.dp),
                verticalArrangement = Arrangement.spacedBy(14.dp)
            ) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(14.dp)
                ) {
                    Box(
                        modifier = Modifier
                            .size(56.dp)
                            .clip(RoundedCornerShape(16.dp))
                            .background(MaterialTheme.colorScheme.surfaceContainerHigh),
                        contentAlignment = Alignment.Center
                    ) {
                        if (thumbBitmap != null) {
                            Image(
                                bitmap = thumbBitmap,
                                contentDescription = item.title,
                                contentScale = ContentScale.Crop,
                                modifier = Modifier.fillMaxSize()
                            )
                        } else {
                            Icon(
                                imageVector = typeIcon(item.type),
                                contentDescription = null,
                                tint = MaterialTheme.colorScheme.primary,
                                modifier = Modifier.size(26.dp)
                            )
                        }
                    }

                    Column(modifier = Modifier.weight(1f)) {
                        Text(
                            text = buildString {
                                append(if (isSystemActive) "ACTIVE" else "SELECTED")
                                append(" • ")
                                append(item.type.label.uppercase())
                                if (focusModeEnabled) append(" • ZEN")
                            },
                            style = MaterialTheme.typography.labelSmall,
                            color = MaterialTheme.colorScheme.primary
                        )
                        Text(
                            text = item.title,
                            style = MaterialTheme.typography.titleLarge,
                            color = MaterialTheme.colorScheme.onSurface,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis
                        )
                        Text(
                            text = item.author,
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis
                        )
                    }
                }

                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Button(
                        onClick = onApply,
                        shape = CircleShape,
                        modifier = Modifier.weight(1f)
                    ) {
                        Icon(Icons.Rounded.PlayArrow, contentDescription = null, modifier = Modifier.size(18.dp))
                        Spacer(modifier = Modifier.width(6.dp))
                        Text(if (isSystemActive) "Refresh" else "Set Live")
                    }
                    FilledTonalButton(
                        onClick = onCustomize,
                        shape = CircleShape,
                        modifier = Modifier.weight(1f)
                    ) {
                        Icon(Icons.Rounded.Tune, contentDescription = null, modifier = Modifier.size(18.dp))
                        Spacer(modifier = Modifier.width(6.dp))
                        Text("Studio")
                    }
                }
            }
        }
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun WallpaperGridCard(
    item: WallpaperItem,
    isActive: Boolean,
    isFavorite: Boolean,
    selectionMode: Boolean = false,
    isSelected: Boolean = false,
    onClick: () -> Unit,
    onLongClick: () -> Unit,
    onToggleFavorite: () -> Unit,
    onDeleteClick: () -> Unit
) {
    val thumbBitmap = rememberCachedThumbnail(item.thumbnailPath, maxSidePx = 560)

    Surface(
        shape = RoundedCornerShape(24.dp),
        color = MaterialTheme.colorScheme.surfaceBright,
        border = when {
            isSelected -> BorderStroke(2.5.dp, MaterialTheme.colorScheme.primary)
            isActive -> BorderStroke(2.dp, MaterialTheme.colorScheme.primary.copy(alpha = 0.7f))
            else -> null
        },
        modifier = Modifier
            .fillMaxWidth()
            .aspectRatio(0.72f)
            .springTouchScale(pressedScale = 0.955f)
            .clip(RoundedCornerShape(24.dp))
            .combinedClickable(
                onClick = onClick,
                onLongClick = onLongClick
            )
    ) {
        Box(modifier = Modifier.fillMaxSize()) {
            if (thumbBitmap != null) {
                Image(
                    bitmap = thumbBitmap,
                    contentDescription = item.title,
                    contentScale = ContentScale.Crop,
                    modifier = Modifier.fillMaxSize()
                )
                Box(
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(100.dp)
                        .align(Alignment.BottomCenter)
                        .background(
                            Brush.verticalGradient(
                                listOf(Color.Transparent, Color.Black.copy(alpha = 0.78f))
                            )
                        )
                )
            } else {
                Box(
                    modifier = Modifier
                        .fillMaxSize()
                        .background(MaterialTheme.colorScheme.surfaceBright),
                    contentAlignment = Alignment.Center
                ) {
                    Box(
                        modifier = Modifier
                            .padding(bottom = 32.dp)
                            .size(56.dp)
                            .clip(RoundedCornerShape(18.dp))
                            .background(MaterialTheme.colorScheme.surfaceContainerHigh),
                        contentAlignment = Alignment.Center
                    ) {
                        Icon(
                            imageVector = typeIcon(item.type),
                            contentDescription = null,
                            tint = MaterialTheme.colorScheme.primary,
                            modifier = Modifier.size(28.dp)
                        )
                    }
                }
            }

            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(10.dp),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Surface(
                    shape = CircleShape,
                    color = if (thumbBitmap != null) Color.Black.copy(alpha = 0.45f)
                    else MaterialTheme.colorScheme.surfaceContainerHigh
                ) {
                    Text(
                        text = item.type.label,
                        style = MaterialTheme.typography.labelSmall,
                        color = if (thumbBitmap != null) Color.White else MaterialTheme.colorScheme.onSurfaceVariant,
                        modifier = Modifier.padding(horizontal = 9.dp, vertical = 4.dp)
                    )
                }

                Row(horizontalArrangement = Arrangement.spacedBy(5.dp), verticalAlignment = Alignment.CenterVertically) {
                    if (selectionMode) {
                        Icon(
                            imageVector = if (isSelected) Icons.Rounded.CheckCircle else Icons.Rounded.RadioButtonUnchecked,
                            contentDescription = if (isSelected) "Selected" else "Not selected",
                            tint = if (isSelected) MaterialTheme.colorScheme.primary
                            else if (thumbBitmap != null) Color.White
                            else MaterialTheme.colorScheme.onSurfaceVariant,
                            modifier = Modifier.size(22.dp)
                        )
                    } else {
                        Box(
                            modifier = Modifier
                                .size(28.dp)
                                .clip(CircleShape)
                                .background(
                                    if (thumbBitmap != null) Color.Black.copy(alpha = 0.45f)
                                    else MaterialTheme.colorScheme.surfaceContainerHigh
                                )
                                .clickable(onClick = onToggleFavorite),
                            contentAlignment = Alignment.Center
                        ) {
                            Icon(
                                imageVector = if (isFavorite) Icons.Rounded.Favorite else Icons.Rounded.FavoriteBorder,
                                contentDescription = "Favorite",
                                tint = if (isFavorite) Color(0xFFFB7185)
                                else if (thumbBitmap != null) Color.White
                                else MaterialTheme.colorScheme.onSurfaceVariant,
                                modifier = Modifier.size(16.dp)
                            )
                        }

                        if (isActive) {
                            Icon(
                                imageVector = Icons.Rounded.CheckCircle,
                                contentDescription = "Active",
                                tint = MaterialTheme.colorScheme.primary,
                                modifier = Modifier.size(20.dp)
                            )
                        } else {
                            Box(
                                modifier = Modifier
                                    .size(28.dp)
                                    .clip(CircleShape)
                                    .background(
                                        if (thumbBitmap != null) Color.Black.copy(alpha = 0.45f)
                                        else MaterialTheme.colorScheme.surfaceContainerHigh
                                    )
                                    .clickable(onClick = onDeleteClick),
                                contentAlignment = Alignment.Center
                            ) {
                                Icon(
                                    imageVector = Icons.Rounded.DeleteOutline,
                                    contentDescription = "Delete",
                                    tint = if (thumbBitmap != null) Color.White else MaterialTheme.colorScheme.onSurfaceVariant,
                                    modifier = Modifier.size(16.dp)
                                )
                            }
                        }
                    }
                }
            }

            Column(
                modifier = Modifier
                    .align(Alignment.BottomStart)
                    .padding(14.dp),
                verticalArrangement = Arrangement.spacedBy(2.dp)
            ) {
                Text(
                    text = item.title,
                    style = MaterialTheme.typography.titleMedium,
                    color = if (thumbBitmap != null) Color.White else MaterialTheme.colorScheme.onSurface,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis
                )
                Text(
                    text = if (item.hasLivelyProperties) "Customizable" else item.author,
                    style = MaterialTheme.typography.labelSmall,
                    color = if (thumbBitmap != null) Color.White.copy(alpha = 0.78f)
                    else MaterialTheme.colorScheme.onSurfaceVariant,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis
                )
            }
        }
    }
}

private fun typeIcon(type: WallpaperType) = when (type) {
    WallpaperType.LOCAL_WEB -> Icons.Rounded.Public
    WallpaperType.LOCAL_IMAGE -> Icons.Rounded.Image
    WallpaperType.LOCAL_VIDEO -> Icons.Rounded.Movie
    WallpaperType.WEB_URL -> Icons.Rounded.Language
}

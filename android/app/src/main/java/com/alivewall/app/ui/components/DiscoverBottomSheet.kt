package com.alivewall.app.ui.components

import android.net.Uri
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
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
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.ArrowBack
import androidx.compose.material.icons.automirrored.rounded.Logout
import androidx.compose.material.icons.automirrored.rounded.OpenInNew
import androidx.compose.material.icons.rounded.AccountCircle
import androidx.compose.material.icons.rounded.AdminPanelSettings
import androidx.compose.material.icons.rounded.Check
import androidx.compose.material.icons.rounded.CloudUpload
import androidx.compose.material.icons.rounded.DeleteOutline
import androidx.compose.material.icons.rounded.Download
import androidx.compose.material.icons.rounded.Explore
import androidx.compose.material.icons.rounded.FolderZip
import androidx.compose.material.icons.rounded.Image
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.FilledTonalIconButton
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.alivewall.app.data.DiscoverCatalogResult
import com.alivewall.app.data.DiscoverGoogleAccount
import com.alivewall.app.data.DiscoverService
import com.alivewall.app.data.DiscoverUploadProgress
import com.alivewall.app.data.DiscoverUploadRequest
import com.alivewall.app.data.DiscoverWallpaperEntry
import com.alivewall.app.data.WallpaperItem
import com.alivewall.app.data.WallpaperType
import com.alivewall.app.ui.haptics.LocalAliveHaptics
import java.io.File

private enum class DiscoverFilter(val key: String, val label: String) {
    ALL("all", "All"),
    OFFICIAL("official", "Official"),
    COMMUNITY("community", "Community")
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun DiscoverBottomSheet(
    isLoading: Boolean,
    catalog: DiscoverCatalogResult?,
    downloadingId: String?,
    uploadProgress: DiscoverUploadProgress?,
    localLibrary: List<WallpaperItem>,
    initialUploadWallpaper: WallpaperItem? = null,
    googleAccount: DiscoverGoogleAccount = DiscoverGoogleAccount(),
    onSignInWithGoogle: () -> Unit = {},
    onSignOutGoogle: () -> Unit = {},
    onDeleteEntry: (DiscoverWallpaperEntry) -> Unit = {},
    onRefresh: () -> Unit,
    onOpenGitHub: () -> Unit,
    onDownloadEntry: (DiscoverWallpaperEntry) -> Unit,
    onLoadPreviewFile: suspend (DiscoverWallpaperEntry) -> File?,
    onUpload: (DiscoverUploadRequest, onDone: () -> Unit) -> Unit,
    onDismiss: () -> Unit
) {
    val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    val haptics = LocalAliveHaptics.current

    var uploadMode by remember(initialUploadWallpaper) { mutableStateOf(initialUploadWallpaper != null) }
    var searchQuery by remember { mutableStateOf("") }
    var selectedFilterKey by remember { mutableStateOf("all") }
    var pendingDeleteEntry by remember { mutableStateOf<DiscoverWallpaperEntry?>(null) }

    val filterOptions = remember {
        buildList {
            DiscoverFilter.entries.forEach { add(it.key to it.label) }
            DiscoverService.STANDARD_CATEGORIES.forEach { add(it to it) }
        }
    }

    val filteredEntries = remember(catalog, searchQuery, selectedFilterKey) {
        val items = catalog?.items.orEmpty()
        val q = searchQuery.trim()
        items.filter { entry ->
            val matchesQuery = q.isEmpty() ||
                entry.title.contains(q, ignoreCase = true) ||
                entry.author.contains(q, ignoreCase = true) ||
                entry.description.contains(q, ignoreCase = true) ||
                entry.category.contains(q, ignoreCase = true)

            val matchesFilter = when (selectedFilterKey) {
                "all" -> true
                "official" -> !entry.isCommunity
                "community" -> entry.isCommunity
                else -> entry.category.equals(selectedFilterKey, ignoreCase = true)
            }
            matchesQuery && matchesFilter
        }
    }

    ModalBottomSheet(
        onDismissRequest = {
            if (uploadProgress == null) onDismiss()
        },
        sheetState = sheetState,
        shape = RoundedCornerShape(topStart = 28.dp, topEnd = 28.dp),
        containerColor = MaterialTheme.colorScheme.surfaceContainer
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 16.dp)
                .padding(bottom = 24.dp)
        ) {
            // Header
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 4.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.SpaceBetween
            ) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    modifier = Modifier.weight(1f)
                ) {
                    if (uploadMode) {
                        FilledTonalIconButton(
                            enabled = uploadProgress == null,
                            onClick = {
                                haptics.lowTick()
                                uploadMode = false
                            }
                        ) {
                            Icon(Icons.AutoMirrored.Rounded.ArrowBack, contentDescription = "Back")
                        }
                    }
                    Column {
                        Text(
                            text = if (uploadMode) "Upload to Discover" else "Discover",
                            style = MaterialTheme.typography.headlineSmall,
                            color = MaterialTheme.colorScheme.onSurface
                        )
                        Text(
                            text = if (uploadMode) {
                                "Shared live with Windows & Android • No account needed"
                            } else {
                                catalog?.statusMessage ?: "Live community & official packs"
                            },
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis
                        )
                    }
                }

                if (!uploadMode) {
                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
                        FilledTonalButton(
                            onClick = {
                                haptics.click()
                                uploadMode = true
                            },
                            shape = CircleShape,
                            contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp)
                        ) {
                            Icon(Icons.Rounded.CloudUpload, contentDescription = null, modifier = Modifier.size(16.dp))
                            Spacer(modifier = Modifier.width(5.dp))
                            Text("Upload", style = MaterialTheme.typography.labelLarge)
                        }
                        FilledTonalIconButton(onClick = {
                            haptics.click()
                            onRefresh()
                        }) {
                            Icon(Icons.Rounded.Refresh, contentDescription = "Refresh catalog")
                        }
                    }
                }
            }

            Spacer(modifier = Modifier.height(10.dp))

            // Google Sign-In / Admin Account Bar
            Surface(
                shape = RoundedCornerShape(18.dp),
                color = MaterialTheme.colorScheme.surfaceBright,
                modifier = Modifier.fillMaxWidth()
            ) {
                Row(
                    modifier = Modifier.padding(horizontal = 12.dp, vertical = 8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(10.dp),
                        modifier = Modifier.weight(1f)
                    ) {
                        Icon(
                            imageVector = if (googleAccount.isAdminModerator) Icons.Rounded.AdminPanelSettings
                            else Icons.Rounded.AccountCircle,
                            contentDescription = null,
                            tint = if (googleAccount.isAdminModerator) MaterialTheme.colorScheme.primary
                            else MaterialTheme.colorScheme.onSurfaceVariant,
                            modifier = Modifier.size(22.dp)
                        )
                        Column {
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(6.dp)
                            ) {
                                Text(
                                    text = if (googleAccount.isSignedIn) googleAccount.displayName else "Guest mode",
                                    style = MaterialTheme.typography.labelLarge,
                                    color = MaterialTheme.colorScheme.onSurface,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis
                                )
                                if (googleAccount.isAdminModerator) {
                                    Surface(
                                        shape = CircleShape,
                                        color = MaterialTheme.colorScheme.primaryContainer
                                    ) {
                                        Text(
                                            text = "ADMIN",
                                            style = MaterialTheme.typography.labelSmall,
                                            fontWeight = FontWeight.Bold,
                                            color = MaterialTheme.colorScheme.onPrimaryContainer,
                                            modifier = Modifier.padding(horizontal = 7.dp, vertical = 2.dp)
                                        )
                                    }
                                }
                            }
                            Text(
                                text = if (googleAccount.isSignedIn) {
                                    googleAccount.email.ifBlank { "Verified Google account" }
                                } else {
                                    "Sign in with Google for verified uploads & admin tools"
                                },
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis
                            )
                        }
                    }

                    if (googleAccount.isSignedIn) {
                        IconButton(onClick = {
                            haptics.lowTick()
                            onSignOutGoogle()
                        }) {
                            Icon(
                                imageVector = Icons.AutoMirrored.Rounded.Logout,
                                contentDescription = "Sign out"
                            )
                        }
                    } else {
                        FilledTonalButton(
                            onClick = {
                                haptics.click()
                                onSignInWithGoogle()
                            },
                            shape = CircleShape,
                            contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp)
                        ) {
                            Text("Sign in", style = MaterialTheme.typography.labelLarge)
                        }
                    }
                }
            }

            Spacer(modifier = Modifier.height(10.dp))

            if (uploadMode) {
                DiscoverUploadPanel(
                    localLibrary = localLibrary,
                    initialWallpaper = initialUploadWallpaper,
                    defaultAuthor = if (googleAccount.isSignedIn) googleAccount.displayName else "",
                    uploadProgress = uploadProgress,
                    onUpload = { req ->
                        onUpload(req) {
                            uploadMode = false
                        }
                    }
                )
                return@ModalBottomSheet
            }

            // Search + Category/Source Filter Chips
            OutlinedTextField(
                value = searchQuery,
                onValueChange = { searchQuery = it },
                placeholder = { Text("Search community & official packs...") },
                singleLine = true,
                leadingIcon = { Icon(Icons.Rounded.Search, contentDescription = null) },
                shape = RoundedCornerShape(20.dp),
                modifier = Modifier.fillMaxWidth()
            )

            Spacer(modifier = Modifier.height(8.dp))

            LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                items(filterOptions, key = { it.first }) { (key, label) ->
                    val selected = selectedFilterKey == key
                    FilterChip(
                        selected = selected,
                        onClick = {
                            haptics.tick()
                            selectedFilterKey = key
                        },
                        label = { Text(label) },
                        leadingIcon = if (selected) {
                            { Icon(Icons.Rounded.Check, contentDescription = null, modifier = Modifier.size(15.dp)) }
                        } else null
                    )
                }
            }

            Spacer(modifier = Modifier.height(10.dp))

            when {
                isLoading && (catalog == null || catalog.items.isEmpty()) -> {
                    RoundedCardContainer {
                        Surface(
                            shape = RoundedCornerShape(4.dp),
                            color = MaterialTheme.colorScheme.surfaceBright,
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            Row(
                                modifier = Modifier.padding(24.dp),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(14.dp)
                            ) {
                                CircularProgressIndicator(modifier = Modifier.size(22.dp), strokeWidth = 2.5.dp)
                                Text(
                                    text = "Connecting to AliveWall Discover...",
                                    style = MaterialTheme.typography.bodyMedium,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant
                                )
                            }
                        }
                    }
                }

                filteredEntries.isEmpty() -> {
                    RoundedCardContainer {
                        Surface(
                            shape = RoundedCornerShape(4.dp),
                            color = MaterialTheme.colorScheme.surfaceBright,
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            Column(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(24.dp),
                                horizontalAlignment = Alignment.CenterHorizontally,
                                verticalArrangement = Arrangement.spacedBy(10.dp)
                            ) {
                                Box(
                                    modifier = Modifier
                                        .size(52.dp)
                                        .clip(RoundedCornerShape(16.dp))
                                        .background(MaterialTheme.colorScheme.primaryContainer),
                                    contentAlignment = Alignment.Center
                                ) {
                                    Icon(
                                        imageVector = Icons.Rounded.Explore,
                                        contentDescription = null,
                                        tint = MaterialTheme.colorScheme.onPrimaryContainer
                                    )
                                }
                                Text(
                                    text = if (catalog?.items.isNullOrEmpty()) "Discover is ready" else "No matching packs",
                                    style = MaterialTheme.typography.titleMedium
                                )
                                Text(
                                    text = catalog?.statusMessage
                                        ?: "Upload a wallpaper directly or tap Refresh.",
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant
                                )
                                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                    Button(
                                        onClick = {
                                            haptics.click()
                                            uploadMode = true
                                        },
                                        shape = CircleShape
                                    ) {
                                        Icon(Icons.Rounded.CloudUpload, contentDescription = null, modifier = Modifier.size(16.dp))
                                        Spacer(modifier = Modifier.width(6.dp))
                                        Text("Upload Wallpaper")
                                    }
                                    FilledTonalButton(
                                        onClick = {
                                            haptics.click()
                                            onOpenGitHub()
                                        },
                                        shape = CircleShape
                                    ) {
                                        Icon(Icons.AutoMirrored.Rounded.OpenInNew, contentDescription = null, modifier = Modifier.size(16.dp))
                                        Spacer(modifier = Modifier.width(6.dp))
                                        Text("GitHub")
                                    }
                                }
                            }
                        }
                    }
                }

                else -> {
                    LazyColumn(
                        verticalArrangement = Arrangement.spacedBy(10.dp),
                        modifier = Modifier.fillMaxWidth()
                    ) {
                        items(filteredEntries, key = { it.id }) { entry ->
                            val canDelete = entry.isCommunity && (
                                googleAccount.isAdminModerator ||
                                    (googleAccount.isSignedIn && entry.authorUid.isNotBlank() && entry.authorUid == googleAccount.uid)
                                )
                            DiscoverCard(
                                entry = entry,
                                isDownloading = downloadingId == entry.id,
                                canDelete = canDelete,
                                onLoadPreviewFile = onLoadPreviewFile,
                                onDelete = {
                                    haptics.thud()
                                    pendingDeleteEntry = entry
                                },
                                onDownload = {
                                    haptics.confirm()
                                    onDownloadEntry(entry)
                                }
                            )
                        }
                    }
                }
            }
        }
    }

    pendingDeleteEntry?.let { target ->
        AlertDialog(
            onDismissRequest = { pendingDeleteEntry = null },
            icon = { Icon(Icons.Rounded.DeleteOutline, contentDescription = null) },
            title = { Text("Delete from Discover?") },
            text = { Text("Permanently remove \"${target.title}\" from AliveWall Discover for all users?") },
            confirmButton = {
                TextButton(onClick = {
                    haptics.error()
                    onDeleteEntry(target)
                    pendingDeleteEntry = null
                }) {
                    Text("Delete", color = MaterialTheme.colorScheme.error)
                }
            },
            dismissButton = {
                TextButton(onClick = { pendingDeleteEntry = null }) {
                    Text("Cancel")
                }
            }
        )
    }
}

@Composable
private fun DiscoverCard(
    entry: DiscoverWallpaperEntry,
    isDownloading: Boolean,
    canDelete: Boolean,
    onLoadPreviewFile: suspend (DiscoverWallpaperEntry) -> File?,
    onDelete: () -> Unit,
    onDownload: () -> Unit
) {
    val previewBitmap by produceState<ImageBitmap?>(initialValue = null, key1 = entry.id, key2 = entry.previewUrl) {
        val file = onLoadPreviewFile(entry) ?: return@produceState
        value = ThumbnailCache.load(file.absolutePath, maxSidePx = 640)
    }

    Surface(
        shape = RoundedCornerShape(22.dp),
        color = MaterialTheme.colorScheme.surfaceBright,
        modifier = Modifier.fillMaxWidth()
    ) {
        Column {
            // 16:9 Preview Banner matching Windows Discover cards
            Box(
                modifier = Modifier
                    .fillMaxWidth()
                    .aspectRatio(16f / 9f)
                    .background(
                        Brush.linearGradient(
                            listOf(Color(0xFF161830), Color(0xFF0C101E))
                        )
                    )
            ) {
                if (previewBitmap != null) {
                    Image(
                        bitmap = previewBitmap!!,
                        contentDescription = entry.title,
                        contentScale = ContentScale.Crop,
                        modifier = Modifier.fillMaxSize()
                    )
                }

                Box(
                    modifier = Modifier
                        .fillMaxSize()
                        .background(
                            Brush.verticalGradient(
                                listOf(Color.Black.copy(alpha = 0.12f), Color.Black.copy(alpha = 0.72f))
                            )
                        )
                )

                // Top-left Format • Category • Size pill
                Surface(
                    shape = CircleShape,
                    color = Color.Black.copy(alpha = 0.58f),
                    modifier = Modifier
                        .align(Alignment.TopStart)
                        .padding(10.dp)
                ) {
                    val leftLabel = buildString {
                        append(entry.typeLabel.uppercase())
                        append(" • ")
                        append(entry.category)
                        entry.sizeLabel?.let { append(" • $it") }
                    }
                    Text(
                        text = leftLabel,
                        style = MaterialTheme.typography.labelSmall,
                        color = Color.White,
                        modifier = Modifier.padding(horizontal = 10.dp, vertical = 4.dp)
                    )
                }

                // Top-right Official / Community badge
                Surface(
                    shape = CircleShape,
                    color = if (entry.isCommunity) Color(0xCC0D9488) else MaterialTheme.colorScheme.primary,
                    modifier = Modifier
                        .align(Alignment.TopEnd)
                        .padding(10.dp)
                ) {
                    Text(
                        text = if (entry.isCommunity) "COMMUNITY" else "OFFICIAL",
                        style = MaterialTheme.typography.labelSmall,
                        fontWeight = FontWeight.Bold,
                        color = Color.White,
                        modifier = Modifier.padding(horizontal = 9.dp, vertical = 4.dp)
                    )
                }

                // Bottom Overlay: Title + Author + Install button
                Row(
                    modifier = Modifier
                        .align(Alignment.BottomStart)
                        .fillMaxWidth()
                        .padding(horizontal = 14.dp, vertical = 12.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(10.dp)
                ) {
                    Column(modifier = Modifier.weight(1f)) {
                        Text(
                            text = entry.title,
                            style = MaterialTheme.typography.titleMedium,
                            fontWeight = FontWeight.SemiBold,
                            color = Color.White,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis
                        )
                        Text(
                            text = if (entry.description.isBlank()) {
                                "by ${entry.author}"
                            } else {
                                "${entry.author} • ${entry.description}"
                            },
                            style = MaterialTheme.typography.bodySmall,
                            color = Color.White.copy(alpha = 0.82f),
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis
                        )
                    }

                    if (canDelete && !isDownloading) {
                        FilledTonalIconButton(
                            onClick = onDelete,
                            modifier = Modifier.padding(end = 6.dp)
                        ) {
                            Icon(
                                imageVector = Icons.Rounded.DeleteOutline,
                                contentDescription = "Delete from Discover",
                                tint = MaterialTheme.colorScheme.error
                            )
                        }
                    }

                    if (isDownloading) {
                        CircularProgressIndicator(
                            modifier = Modifier.size(26.dp),
                            strokeWidth = 2.5.dp,
                            color = Color.White
                        )
                    } else {
                        Button(
                            onClick = onDownload,
                            shape = CircleShape,
                            contentPadding = PaddingValues(horizontal = 14.dp, vertical = 8.dp)
                        ) {
                            Icon(Icons.Rounded.Download, contentDescription = null, modifier = Modifier.size(16.dp))
                            Spacer(modifier = Modifier.width(5.dp))
                            Text("Install")
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun DiscoverUploadPanel(
    localLibrary: List<WallpaperItem>,
    initialWallpaper: WallpaperItem? = null,
    defaultAuthor: String = "",
    uploadProgress: DiscoverUploadProgress?,
    onUpload: (DiscoverUploadRequest) -> Unit
) {
    val haptics = LocalAliveHaptics.current
    val uploadableLibrary = remember(localLibrary) {
        localLibrary.filter { it.type != WallpaperType.WEB_URL }
    }

    var useLibraryMode by remember(initialWallpaper, uploadableLibrary) {
        mutableStateOf(initialWallpaper != null || uploadableLibrary.isNotEmpty())
    }
    var selectedLibItem by remember(initialWallpaper, uploadableLibrary) {
        mutableStateOf(
            initialWallpaper?.takeIf { it.type != WallpaperType.WEB_URL }
                ?: uploadableLibrary.firstOrNull()
        )
    }
    var pickedFileUri by remember { mutableStateOf<Uri?>(null) }
    var pickedPreviewUri by remember { mutableStateOf<Uri?>(null) }

    var title by remember(useLibraryMode, selectedLibItem) {
        mutableStateOf(if (useLibraryMode) selectedLibItem?.title.orEmpty() else "")
    }
    var publishAnonymously by remember { mutableStateOf(false) }
    var author by remember(defaultAuthor) { mutableStateOf(defaultAuthor) }
    var category by remember { mutableStateOf(DiscoverService.STANDARD_CATEGORIES.first()) }
    var description by remember { mutableStateOf("") }

    val filePicker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) {
            pickedFileUri = uri
            if (title.isBlank()) {
                title = uri.lastPathSegment?.substringAfterLast('/')?.substringBeforeLast('.')?.take(40).orEmpty()
            }
        }
    }
    val previewPicker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) pickedPreviewUri = uri
    }

    val busy = uploadProgress != null

    Column(
        modifier = Modifier
            .fillMaxWidth()
            .verticalScroll(rememberScrollState()),
        verticalArrangement = Arrangement.spacedBy(12.dp)
    ) {
        SegmentedPicker(
            options = listOf(
                true to "My Library (${uploadableLibrary.size})",
                false to "Pick File"
            ),
            selected = useLibraryMode,
            onSelect = { useLib ->
                if (!busy && (!useLib || uploadableLibrary.isNotEmpty())) {
                    useLibraryMode = useLib
                }
            }
        )

        if (useLibraryMode) {
            if (uploadableLibrary.isEmpty()) {
                Text(
                    text = "Import a ZIP, photo, or video wallpaper first, or switch to Pick File.",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant
                )
            } else {
                LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    items(uploadableLibrary, key = { it.id }) { item ->
                        val selected = selectedLibItem?.id == item.id
                        FilterChip(
                            selected = selected,
                            onClick = {
                                if (!busy) {
                                    haptics.tick()
                                    selectedLibItem = item
                                    title = item.title
                                }
                            },
                            label = { Text(item.title, maxLines = 1, overflow = TextOverflow.Ellipsis) },
                            leadingIcon = if (selected) {
                                { Icon(Icons.Rounded.Check, contentDescription = null, modifier = Modifier.size(15.dp)) }
                            } else null
                        )
                    }
                }
            }
        } else {
            RoundedCardContainer {
                ActionListItem(
                    title = if (pickedFileUri != null) "Wallpaper file selected ✓" else "Choose wallpaper file",
                    subtitle = ".zip, .mp4, .webm, .gif, .png, .jpg, .html (max 200 MB)",
                    icon = Icons.Rounded.FolderZip,
                    onClick = {
                        if (!busy) {
                            filePicker.launch(arrayOf("*/*"))
                        }
                    }
                )
                ActionListItem(
                    title = if (pickedPreviewUri != null) "Preview image selected ✓" else "Optional preview image",
                    subtitle = "16:9 PNG, JPG, WebP, or GIF (auto-extracted for ZIPs)",
                    icon = Icons.Rounded.Image,
                    onClick = {
                        if (!busy) {
                            previewPicker.launch(arrayOf("image/*"))
                        }
                    }
                )
            }
        }

        OutlinedTextField(
            value = title,
            onValueChange = { title = it },
            enabled = !busy,
            label = { Text("Wallpaper title") },
            singleLine = true,
            shape = RoundedCornerShape(16.dp),
            modifier = Modifier.fillMaxWidth()
        )

        Surface(
            shape = RoundedCornerShape(16.dp),
            color = MaterialTheme.colorScheme.surfaceBright,
            modifier = Modifier
                .fillMaxWidth()
                .clip(RoundedCornerShape(16.dp))
                .clickable(enabled = !busy) {
                    haptics.tick()
                    publishAnonymously = !publishAnonymously
                }
        ) {
            Row(
                modifier = Modifier.padding(horizontal = 14.dp, vertical = 10.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.SpaceBetween
            ) {
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = "Publish anonymously",
                        style = MaterialTheme.typography.titleSmall,
                        color = MaterialTheme.colorScheme.onSurface
                    )
                    Text(
                        text = "Hide your name and show \"Anonymous\" as creator",
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant
                    )
                }
                Switch(
                    checked = publishAnonymously,
                    onCheckedChange = {
                        if (!busy) {
                            haptics.tick()
                            publishAnonymously = it
                        }
                    },
                    enabled = !busy
                )
            }
        }

        if (!publishAnonymously) {
            OutlinedTextField(
                value = author,
                onValueChange = { author = it },
                enabled = !busy,
                label = { Text("Author / @handle (optional)") },
                singleLine = true,
                shape = RoundedCornerShape(16.dp),
                modifier = Modifier.fillMaxWidth()
            )
        }

        Text("Category", style = MaterialTheme.typography.labelLarge, color = MaterialTheme.colorScheme.primary)
        LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            items(DiscoverService.STANDARD_CATEGORIES) { cat ->
                val selected = category == cat
                FilterChip(
                    selected = selected,
                    onClick = {
                        if (!busy) {
                            haptics.tick()
                            category = cat
                        }
                    },
                    label = { Text(cat) }
                )
            }
        }

        OutlinedTextField(
            value = description,
            onValueChange = { description = it },
            enabled = !busy,
            label = { Text("Short description (optional)") },
            maxLines = 2,
            shape = RoundedCornerShape(16.dp),
            modifier = Modifier.fillMaxWidth()
        )

        uploadProgress?.let { prog ->
            Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                LinearProgressIndicator(
                    progress = { (prog.percent / 100f).coerceIn(0f, 1f) },
                    modifier = Modifier.fillMaxWidth()
                )
                Text(
                    text = prog.status,
                    style = MaterialTheme.typography.labelMedium,
                    color = MaterialTheme.colorScheme.primary
                )
            }
        }

        val canSubmit = !busy && title.trim().length >= 2 &&
            ((useLibraryMode && selectedLibItem != null) || (!useLibraryMode && pickedFileUri != null))

        Button(
            enabled = canSubmit,
            onClick = {
                haptics.confirm()
                onUpload(
                    DiscoverUploadRequest(
                        title = title,
                        author = if (publishAnonymously) "Anonymous" else author,
                        category = category,
                        description = description,
                        libraryWallpaper = if (useLibraryMode) selectedLibItem else null,
                        localFileUri = if (!useLibraryMode) pickedFileUri else null,
                        previewImageUri = if (!useLibraryMode) pickedPreviewUri else null
                    )
                )
            },
            shape = CircleShape,
            modifier = Modifier
                .fillMaxWidth()
                .height(50.dp)
        ) {
            Icon(Icons.Rounded.CloudUpload, contentDescription = null, modifier = Modifier.size(18.dp))
            Spacer(modifier = Modifier.width(8.dp))
            Text(if (busy) "Publishing..." else "Publish to Discover")
        }
    }
}

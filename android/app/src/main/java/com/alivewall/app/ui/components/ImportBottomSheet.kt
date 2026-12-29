package com.alivewall.app.ui.components

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.FolderOpen
import androidx.compose.material.icons.rounded.FolderZip
import androidx.compose.material.icons.rounded.Image
import androidx.compose.material.icons.rounded.Language
import androidx.compose.material.icons.rounded.Movie
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ExperimentalMaterial3ExpressiveApi
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import com.alivewall.app.ui.haptics.LocalAliveHaptics

@OptIn(ExperimentalMaterial3Api::class, ExperimentalMaterial3ExpressiveApi::class)
@Composable
fun ImportBottomSheet(
    onDismiss: () -> Unit,
    onImportZip: () -> Unit,
    onImportFolder: () -> Unit,
    onImportImage: () -> Unit,
    onImportVideo: () -> Unit,
    onAddUrl: (title: String, url: String) -> Unit
) {
    val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    val haptics = LocalAliveHaptics.current
    val motion = MaterialTheme.motionScheme
    var showUrlForm by remember { mutableStateOf(false) }
    var urlTitle by remember { mutableStateOf("") }
    var urlInput by remember { mutableStateOf("https://") }

    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = sheetState,
        shape = RoundedCornerShape(topStart = 28.dp, topEnd = 28.dp),
        containerColor = MaterialTheme.colorScheme.surfaceContainer
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 16.dp)
                .padding(bottom = 28.dp)
        ) {
            Text(
                text = "Import Wallpaper",
                style = MaterialTheme.typography.headlineSmall,
                color = MaterialTheme.colorScheme.onSurface,
                modifier = Modifier.padding(horizontal = 8.dp)
            )
            Text(
                text = "Choose a local package, folder, video, or live URL.",
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
                modifier = Modifier.padding(horizontal = 8.dp, vertical = 4.dp)
            )

            Spacer(modifier = Modifier.height(14.dp))

            RoundedCardContainer {
                ActionListItem(
                    title = "ZIP / Multi-ZIP / Backup",
                    subtitle = "Single Lively ZIP, multi-ZIP pack, or AliveWall backup",
                    icon = Icons.Rounded.FolderZip,
                    onClick = {
                        onDismiss()
                        onImportZip()
                    }
                )
                ActionListItem(
                    title = "Web Project Folder",
                    subtitle = "Select a folder containing index.html & assets",
                    icon = Icons.Rounded.FolderOpen,
                    onClick = {
                        onDismiss()
                        onImportFolder()
                    }
                )
                ActionListItem(
                    title = "Photo / Image",
                    subtitle = "Static wallpaper with optional parallax & 0% idle drain",
                    icon = Icons.Rounded.Image,
                    onClick = {
                        onDismiss()
                        onImportImage()
                    }
                )
                ActionListItem(
                    title = "Local Video",
                    subtitle = "Hardware-decoded looping MP4 or WebM",
                    icon = Icons.Rounded.Movie,
                    onClick = {
                        onDismiss()
                        onImportVideo()
                    }
                )
                ActionListItem(
                    title = "Live Web URL",
                    subtitle = "Render any website or WebGL demo directly",
                    icon = Icons.Rounded.Language,
                    onClick = { showUrlForm = !showUrlForm }
                )
            }

            AnimatedVisibility(
                visible = showUrlForm,
                enter = fadeIn(motion.fastEffectsSpec()) + expandVertically(motion.fastSpatialSpec()),
                exit = fadeOut(motion.fastEffectsSpec()) + shrinkVertically(motion.fastSpatialSpec())
            ) {
                Surface(
                    shape = RoundedCornerShape(24.dp),
                    color = MaterialTheme.colorScheme.surfaceBright,
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(top = 12.dp)
                ) {
                    Column(
                        modifier = Modifier.padding(16.dp),
                        verticalArrangement = Arrangement.spacedBy(10.dp)
                    ) {
                        OutlinedTextField(
                            value = urlTitle,
                            onValueChange = { urlTitle = it },
                            label = { Text("Title (optional)") },
                            singleLine = true,
                            shape = RoundedCornerShape(16.dp),
                            modifier = Modifier.fillMaxWidth()
                        )
                        OutlinedTextField(
                            value = urlInput,
                            onValueChange = { urlInput = it },
                            label = { Text("Website URL") },
                            placeholder = { Text("https://example.com/shader") },
                            singleLine = true,
                            shape = RoundedCornerShape(16.dp),
                            modifier = Modifier.fillMaxWidth()
                        )
                        Button(
                            onClick = {
                                haptics.confirm()
                                onAddUrl(urlTitle, urlInput)
                                onDismiss()
                            },
                            shape = RoundedCornerShape(50),
                            modifier = Modifier
                                .fillMaxWidth()
                                .height(48.dp)
                        ) {
                            Text("Add URL")
                        }
                    }
                }
            }
        }
    }
}

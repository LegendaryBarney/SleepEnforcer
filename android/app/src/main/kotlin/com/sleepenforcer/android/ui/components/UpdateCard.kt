package com.sleepenforcer.android.ui.components

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.CheckCircle
import androidx.compose.material.icons.rounded.Info
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.Warning
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.sleepenforcer.android.ui.theme.SleepColors
import com.sleepenforcer.android.update.UpdateUiSnapshot
import com.sleepenforcer.domain.update.UpdatePolicy
import com.sleepenforcer.domain.update.UpdateState
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale

private val LAST_CHECK_FORMATTER: DateTimeFormatter =
    DateTimeFormatter.ofPattern("yyyy/MM/dd HH:mm", Locale.TRADITIONAL_CHINESE)

/**
 * 首頁頂部精簡新版提示膠囊（置於 StatusHeroCard 下方）。
 * 僅在 [UpdateState.UpdateAvailable] 或 [UpdateState.ReadyToInstall] 時顯示，點擊平滑捲動至 [UpdateCard]。
 */
@Composable
fun UpdateAvailableBannerChip(
    snapshot: UpdateUiSnapshot,
    onClick: () -> Unit,
    modifier: Modifier = Modifier
) {
    val isVisible = snapshot.state == UpdateState.UpdateAvailable ||
        snapshot.state == UpdateState.ReadyToInstall
    val versionTag = snapshot.candidate?.tagName.orEmpty().ifBlank { "新版" }

    AnimatedVisibility(visible = isVisible, modifier = modifier.fillMaxWidth()) {
        val isReady = snapshot.state == UpdateState.ReadyToInstall
        val accentColor = if (isReady) SleepColors.PillActiveText else SleepColors.IceBlueLight
        val containerColor = if (isReady) SleepColors.PillActiveBg else SleepColors.PillInfoBg
        val borderColor = if (isReady) SleepColors.PillActiveBorder else SleepColors.PillInfoBorder
        val bannerText = if (isReady) {
            "\u2713 新版本 $versionTag 已就緒 · 點此安裝"
        } else {
            "\u2605 發現新版本 $versionTag · 點此更新"
        }

        Surface(
            onClick = onClick,
            modifier = Modifier.fillMaxWidth(),
            shape = RoundedCornerShape(12.dp),
            color = containerColor,
            border = BorderStroke(1.dp, borderColor)
        ) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 14.dp, vertical = 12.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(10.dp)
            ) {
                Icon(
                    imageVector = if (isReady) Icons.Rounded.CheckCircle else Icons.Rounded.Info,
                    contentDescription = null,
                    tint = accentColor,
                    modifier = Modifier.size(18.dp)
                )
                Text(
                    text = bannerText,
                    style = MaterialTheme.typography.labelLarge,
                    color = SleepColors.TextPrimary,
                    modifier = Modifier.weight(1f)
                )
            }
        }
    }
}

/**
 * 精簡單行版本列（v1.4.0 常駐於主畫面底部）。
 * 僅顯示版本膠囊、mini「自動檢查」開關與「檢查更新」小按鈕；
 * 當狀態為 UpdateAvailable / Downloading / Verifying / Applying / ReadyToInstall / Error
 * 或外部強制展開（通知點擊／點擊橫幅膠囊）時，平滑展開完整 [UpdateCard]。
 */
@Composable
fun CompactUpdateBar(
    snapshot: UpdateUiSnapshot,
    forceExpanded: Boolean,
    onAutoCheckChanged: (Boolean) -> Unit,
    onCheckUpdatesClick: () -> Unit,
    onStartOrInstallClick: () -> Unit,
    onCancelDownloadClick: () -> Unit,
    onSnoozeClick: () -> Unit,
    onSkipClick: () -> Unit,
    onOpenReleasesPageClick: (String) -> Unit,
    modifier: Modifier = Modifier
) {
    val autoExpandByState = snapshot.state != UpdateState.Idle &&
        snapshot.state != UpdateState.UpToDate &&
        snapshot.state != UpdateState.Checking
    val showFullCard = forceExpanded || autoExpandByState

    Column(
        modifier = modifier.fillMaxWidth(),
        verticalArrangement = Arrangement.spacedBy(10.dp)
    ) {
        Surface(
            modifier = Modifier.fillMaxWidth(),
            shape = RoundedCornerShape(12.dp),
            color = SleepColors.CardSurface,
            border = BorderStroke(
                1.dp,
                when (snapshot.state) {
                    UpdateState.ReadyToInstall -> SleepColors.PillActiveBorder
                    UpdateState.UpdateAvailable -> SleepColors.CardBorderAccent
                    UpdateState.Error -> SleepColors.PillLockBorder
                    else -> SleepColors.CardBorder
                }
            )
        ) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 10.dp, vertical = 6.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                SemanticPill(
                    text = "v${snapshot.currentVersionName}",
                    bgColor = SleepColors.InputSurface,
                    borderColor = SleepColors.CardBorder,
                    textColor = SleepColors.IceBlueLight,
                    monospace = true
                )

                Row(
                    modifier = Modifier.weight(1f),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.Center
                ) {
                    Text(
                        text = "自動檢查",
                        style = MaterialTheme.typography.labelMedium,
                        color = SleepColors.TextSecondary,
                        maxLines = 1,
                        softWrap = false,
                        overflow = TextOverflow.Ellipsis
                    )
                    Spacer(modifier = Modifier.width(6.dp))
                    Switch(
                        checked = snapshot.autoCheckUpdates,
                        onCheckedChange = onAutoCheckChanged,
                        colors = SwitchDefaults.colors(
                            checkedThumbColor = SleepColors.Background,
                            checkedTrackColor = SleepColors.Indigo,
                            uncheckedThumbColor = SleepColors.TextSecondary,
                            uncheckedTrackColor = SleepColors.InputSurface,
                            uncheckedBorderColor = SleepColors.CardBorder
                        )
                    )
                }

                OutlinedButton(
                    onClick = onCheckUpdatesClick,
                    enabled = !snapshot.isBusy,
                    shape = RoundedCornerShape(10.dp),
                    border = BorderStroke(
                        1.dp,
                        if (snapshot.isBusy) SleepColors.CardBorder else SleepColors.Indigo.copy(alpha = 0.65f)
                    ),
                    colors = ButtonDefaults.outlinedButtonColors(
                        containerColor = SleepColors.InputSurface,
                        contentColor = SleepColors.TextPrimary,
                        disabledContainerColor = SleepColors.InputSurface.copy(alpha = 0.6f),
                        disabledContentColor = SleepColors.TextMuted
                    ),
                    contentPadding = PaddingValues(horizontal = 10.dp, vertical = 6.dp)
                ) {
                    if (snapshot.isBusy) {
                        CircularProgressIndicator(
                            modifier = Modifier.size(14.dp),
                            strokeWidth = 2.dp,
                            color = SleepColors.Indigo
                        )
                        Spacer(modifier = Modifier.width(4.dp))
                        Text(
                            text = if (snapshot.state == UpdateState.Checking) "檢查中" else "處理中",
                            style = MaterialTheme.typography.labelMedium,
                            maxLines = 1,
                            softWrap = false
                        )
                    } else {
                        Text(
                            text = "檢查更新",
                            style = MaterialTheme.typography.labelMedium,
                            maxLines = 1,
                            softWrap = false
                        )
                    }
                }
            }
        }

        AnimatedVisibility(visible = showFullCard) {
            UpdateCard(
                snapshot = snapshot,
                onAutoCheckChanged = onAutoCheckChanged,
                onCheckUpdatesClick = onCheckUpdatesClick,
                onStartOrInstallClick = onStartOrInstallClick,
                onCancelDownloadClick = onCancelDownloadClick,
                onSnoozeClick = onSnoozeClick,
                onSkipClick = onSkipClick,
                onOpenReleasesPageClick = onOpenReleasesPageClick
            )
        }
    }
}

/**
 * 深色 Material 3「版本與更新」卡片（置於 SafeTestCard 正下方）。
 * 支援 Edge-to-Edge、大螢幕上限 600dp，並確保窄螢幕與系統字級放大時皆正常換行不裁切。
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun UpdateCard(
    snapshot: UpdateUiSnapshot,
    onAutoCheckChanged: (Boolean) -> Unit,
    onCheckUpdatesClick: () -> Unit,
    onStartOrInstallClick: () -> Unit,
    onCancelDownloadClick: () -> Unit,
    onSnoozeClick: () -> Unit,
    onSkipClick: () -> Unit,
    onOpenReleasesPageClick: (String) -> Unit,
    modifier: Modifier = Modifier
) {
    val cardBorderColor = when (snapshot.state) {
        UpdateState.ReadyToInstall -> SleepColors.PillActiveBorder
        UpdateState.UpdateAvailable -> SleepColors.CardBorderAccent
        else -> SleepColors.CardBorder
    }

    Card(
        modifier = modifier.fillMaxWidth(),
        shape = RoundedCornerShape(16.dp),
        colors = CardDefaults.cardColors(containerColor = SleepColors.CardSurface),
        border = BorderStroke(1.dp, cardBorderColor)
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(18.dp)
        ) {
            // 標題列：「版本與更新」+ 目前版本膠囊
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    text = "版本與更新",
                    style = MaterialTheme.typography.titleLarge,
                    color = SleepColors.TextPrimary,
                    modifier = Modifier.weight(1f, fill = false)
                )
                Spacer(modifier = Modifier.width(8.dp))
                SemanticPill(
                    text = "v${snapshot.currentVersionName}",
                    bgColor = SleepColors.InputSurface,
                    borderColor = SleepColors.CardBorder,
                    textColor = SleepColors.IceBlueLight,
                    monospace = true
                )
            }

            Spacer(modifier = Modifier.height(14.dp))

            // 自動檢查開關
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = "自動檢查更新",
                        style = MaterialTheme.typography.titleMedium,
                        color = SleepColors.TextPrimary
                    )
                    Spacer(modifier = Modifier.height(2.dp))
                    Text(
                        text = "僅向 GitHub Releases 單向查詢，零追蹤零上傳；鎖定期間絕不打擾",
                        style = MaterialTheme.typography.bodySmall,
                        color = SleepColors.TextSecondary
                    )
                }
                Spacer(modifier = Modifier.width(12.dp))
                Switch(
                    checked = snapshot.autoCheckUpdates,
                    onCheckedChange = onAutoCheckChanged,
                    colors = SwitchDefaults.colors(
                        checkedThumbColor = SleepColors.Background,
                        checkedTrackColor = SleepColors.Indigo,
                        uncheckedThumbColor = SleepColors.TextSecondary,
                        uncheckedTrackColor = SleepColors.InputSurface,
                        uncheckedBorderColor = SleepColors.CardBorder
                    )
                )
            }

            Spacer(modifier = Modifier.height(12.dp))

            // 手動「檢查更新」按鈕
            OutlinedButton(
                onClick = onCheckUpdatesClick,
                enabled = !snapshot.isBusy,
                modifier = Modifier.fillMaxWidth(),
                shape = RoundedCornerShape(12.dp),
                border = BorderStroke(
                    1.dp,
                    if (snapshot.isBusy) SleepColors.CardBorder else SleepColors.Indigo.copy(alpha = 0.65f)
                ),
                colors = ButtonDefaults.outlinedButtonColors(
                    containerColor = SleepColors.InputSurface,
                    contentColor = SleepColors.TextPrimary,
                    disabledContainerColor = SleepColors.InputSurface.copy(alpha = 0.6f),
                    disabledContentColor = SleepColors.TextMuted
                ),
                contentPadding = PaddingValues(horizontal = 16.dp, vertical = 12.dp)
            ) {
                if (snapshot.isBusy) {
                    CircularProgressIndicator(
                        modifier = Modifier.size(16.dp),
                        strokeWidth = 2.dp,
                        color = SleepColors.Indigo
                    )
                    Spacer(modifier = Modifier.width(8.dp))
                    Text(
                        text = if (snapshot.state == UpdateState.Checking) "檢查中…" else "更新處理中…",
                        style = MaterialTheme.typography.labelLarge
                    )
                } else {
                    Icon(
                        imageVector = Icons.Rounded.Refresh,
                        contentDescription = null,
                        tint = SleepColors.Indigo,
                        modifier = Modifier.size(18.dp)
                    )
                    Spacer(modifier = Modifier.width(8.dp))
                    Text(
                        text = "檢查更新",
                        style = MaterialTheme.typography.labelLarge
                    )
                }
            }

            Spacer(modifier = Modifier.height(14.dp))

            // 動態狀態區
            Surface(
                modifier = Modifier.fillMaxWidth(),
                shape = RoundedCornerShape(14.dp),
                color = SleepColors.InputSurface,
                border = BorderStroke(1.dp, SleepColors.CardBorder)
            ) {
                Column(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(14.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    when (snapshot.state) {
                        UpdateState.Idle,
                        UpdateState.UpToDate -> IdleOrUpToDateSection(snapshot)

                        UpdateState.Checking -> Row(
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(10.dp)
                        ) {
                            CircularProgressIndicator(
                                modifier = Modifier.size(16.dp),
                                strokeWidth = 2.dp,
                                color = SleepColors.Indigo
                            )
                            Text(
                                text = "正在檢查 GitHub Releases...",
                                style = MaterialTheme.typography.bodyMedium,
                                color = SleepColors.TextSecondary
                            )
                        }

                        UpdateState.Error -> ErrorSection(
                            snapshot = snapshot,
                            onOpenReleasesPageClick = onOpenReleasesPageClick
                        )

                        UpdateState.UpdateAvailable -> UpdateAvailableSection(
                            snapshot = snapshot,
                            onStartUpdateClick = onStartOrInstallClick,
                            onSnoozeClick = onSnoozeClick,
                            onSkipClick = onSkipClick
                        )

                        UpdateState.Downloading,
                        UpdateState.Verifying,
                        UpdateState.Applying -> DownloadingSection(
                            snapshot = snapshot,
                            onCancelDownloadClick = onCancelDownloadClick
                        )

                        UpdateState.ReadyToInstall -> ReadyToInstallSection(
                            snapshot = snapshot,
                            onInstallNowClick = onStartOrInstallClick
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun IdleOrUpToDateSection(snapshot: UpdateUiSnapshot) {
    Row(
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(8.dp)
    ) {
        if (snapshot.state == UpdateState.UpToDate) {
            Icon(
                imageVector = Icons.Rounded.CheckCircle,
                contentDescription = null,
                tint = SleepColors.Emerald,
                modifier = Modifier.size(18.dp)
            )
        }
        val mainText = when {
            snapshot.state == UpdateState.UpToDate -> "目前已是最新版本"
            !snapshot.statusMessage.isNullOrBlank() -> snapshot.statusMessage
            else -> "尚未檢查更新"
        }
        Text(
            text = mainText,
            style = MaterialTheme.typography.bodyMedium,
            color = if (snapshot.state == UpdateState.UpToDate) {
                SleepColors.Emerald
            } else {
                SleepColors.TextSecondary
            }
        )
    }

    if (snapshot.lastCheckEpochMs > 0L) {
        Text(
            text = "上次檢查：${formatEpochTime(snapshot.lastCheckEpochMs)}",
            style = MaterialTheme.typography.bodySmall,
            color = SleepColors.TextMuted
        )
    }
}

@Composable
private fun ErrorSection(
    snapshot: UpdateUiSnapshot,
    onOpenReleasesPageClick: (String) -> Unit
) {
    Row(
        verticalAlignment = Alignment.Top,
        horizontalArrangement = Arrangement.spacedBy(8.dp)
    ) {
        Icon(
            imageVector = Icons.Rounded.Warning,
            contentDescription = null,
            tint = SleepColors.CoralRed,
            modifier = Modifier
                .padding(top = 2.dp)
                .size(18.dp)
        )
        Text(
            text = snapshot.errorMessage ?: "目前無法檢查更新，請稍後再試",
            style = MaterialTheme.typography.bodyMedium,
            color = SleepColors.CoralRed,
            modifier = Modifier.weight(1f)
        )
    }

    val safeReleasesUrl = snapshot.candidate?.htmlUrl ?: UpdatePolicy.RELEASES_PAGE_URL
    Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.End
    ) {
        TextButton(onClick = { onOpenReleasesPageClick(safeReleasesUrl) }) {
            Text(
                text = "前往 GitHub Releases",
                color = SleepColors.Indigo,
                style = MaterialTheme.typography.labelLarge
            )
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun UpdateAvailableSection(
    snapshot: UpdateUiSnapshot,
    onStartUpdateClick: () -> Unit,
    onSnoozeClick: () -> Unit,
    onSkipClick: () -> Unit
) {
    val candidate = snapshot.candidate
    val versionLabel = candidate?.tagName ?: "新版本"

    Text(
        text = "發現新版本 $versionLabel",
        style = MaterialTheme.typography.titleMedium,
        color = SleepColors.Indigo
    )

    if (!candidate?.summary.isNullOrBlank()) {
        Text(
            text = candidate.summary,
            style = MaterialTheme.typography.bodySmall,
            color = SleepColors.TextSecondary,
            maxLines = 4,
            overflow = TextOverflow.Ellipsis
        )
    }

    val note = snapshot.statusMessage
    if (!note.isNullOrBlank() && !note.startsWith("發現新版本")) {
        Text(
            text = note,
            style = MaterialTheme.typography.bodySmall,
            color = SleepColors.TextMuted
        )
    }

    if (snapshot.needsInstallPermission) {
        Text(
            text = "尚需開啟「允許安裝未知應用程式」權限，點擊「立即更新」將引導前往設定。",
            style = MaterialTheme.typography.bodySmall,
            color = SleepColors.Amber
        )
    }

    if (snapshot.isLocked) {
        Text(
            text = "目前處於睡眠鎖定期間，鎖定結束後即可執行更新。",
            style = MaterialTheme.typography.bodySmall,
            color = SleepColors.Amber
        )
    }

    Spacer(modifier = Modifier.height(2.dp))

    Button(
        onClick = onStartUpdateClick,
        enabled = !snapshot.isLocked,
        modifier = Modifier
            .fillMaxWidth()
            .height(48.dp),
        shape = RoundedCornerShape(12.dp),
        colors = ButtonDefaults.buttonColors(
            containerColor = SleepColors.Indigo,
            contentColor = SleepColors.TextPrimary,
            disabledContainerColor = SleepColors.CardBorder,
            disabledContentColor = SleepColors.TextMuted
        )
    ) {
        Text(
            text = "立即更新",
            style = MaterialTheme.typography.labelLarge.copy(fontWeight = FontWeight.Bold)
        )
    }

    FlowRow(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
        verticalArrangement = Arrangement.spacedBy(4.dp)
    ) {
        TextButton(onClick = onSnoozeClick) {
            Text(
                text = "稍後",
                color = SleepColors.TextSecondary,
                style = MaterialTheme.typography.labelLarge
            )
        }
        TextButton(onClick = onSkipClick) {
            Text(
                text = "略過此版",
                color = SleepColors.TextSecondary,
                style = MaterialTheme.typography.labelLarge
            )
        }
    }
}

@Composable
private fun DownloadingSection(
    snapshot: UpdateUiSnapshot,
    onCancelDownloadClick: () -> Unit
) {
    val label = when (snapshot.state) {
        UpdateState.Verifying -> "正在驗證 SHA-256 安全指紋…"
        UpdateState.Applying -> "正在套用更新…"
        else -> "正在下載 ${snapshot.candidate?.tagName ?: "新版本"}…"
    }
    Text(
        text = label,
        style = MaterialTheme.typography.bodyMedium,
        color = SleepColors.TextPrimary
    )

    val determinate = snapshot.state == UpdateState.Downloading && snapshot.totalBytes > 0L
    if (determinate) {
        LinearProgressIndicator(
            progress = { (snapshot.progressPercent / 100f).coerceIn(0f, 1f) },
            modifier = Modifier
                .fillMaxWidth()
                .height(8.dp)
                .clip(RoundedCornerShape(999.dp)),
            color = SleepColors.Indigo,
            trackColor = SleepColors.CardBorder
        )
    } else {
        LinearProgressIndicator(
            modifier = Modifier
                .fillMaxWidth()
                .height(8.dp)
                .clip(RoundedCornerShape(999.dp)),
            color = SleepColors.Indigo,
            trackColor = SleepColors.CardBorder
        )
    }

    Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
    ) {
        val progressText = if (snapshot.totalBytes > 0L) {
            "${snapshot.progressPercent}% (${formatMb(snapshot.downloadedBytes)} / ${formatMb(snapshot.totalBytes)} MB)"
        } else {
            "${snapshot.progressPercent}%"
        }
        Text(
            text = progressText,
            style = MaterialTheme.typography.bodySmall,
            color = SleepColors.TextSecondary,
            modifier = Modifier.weight(1f)
        )
        if (snapshot.state == UpdateState.Downloading) {
            TextButton(onClick = onCancelDownloadClick) {
                Text(
                    text = "取消",
                    color = SleepColors.Amber,
                    style = MaterialTheme.typography.labelLarge
                )
            }
        }
    }
}

@Composable
private fun ReadyToInstallSection(
    snapshot: UpdateUiSnapshot,
    onInstallNowClick: () -> Unit
) {
    Row(
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(8.dp)
    ) {
        Icon(
            imageVector = Icons.Rounded.CheckCircle,
            contentDescription = null,
            tint = SleepColors.Emerald,
            modifier = Modifier.size(18.dp)
        )
        Text(
            text = "檔案已通過 SHA-256 安全校驗",
            style = MaterialTheme.typography.titleMedium,
            color = SleepColors.Emerald
        )
    }

    snapshot.candidate?.tagName?.let { tag ->
        Text(
            text = "準備安裝 $tag（既有設定與無障礙授權將完整保留）",
            style = MaterialTheme.typography.bodySmall,
            color = SleepColors.TextSecondary
        )
    }

    if (snapshot.isLocked) {
        Text(
            text = "目前處於睡眠鎖定期間，鎖定結束後即可安裝更新。",
            style = MaterialTheme.typography.bodySmall,
            color = SleepColors.Amber
        )
    }

    Spacer(modifier = Modifier.height(2.dp))

    Button(
        onClick = onInstallNowClick,
        enabled = !snapshot.isLocked,
        modifier = Modifier
            .fillMaxWidth()
            .height(48.dp),
        shape = RoundedCornerShape(12.dp),
        colors = ButtonDefaults.buttonColors(
            containerColor = SleepColors.Emerald,
            contentColor = SleepColors.Background,
            disabledContainerColor = SleepColors.CardBorder,
            disabledContentColor = SleepColors.TextMuted
        )
    ) {
        Text(
            text = "立即安裝更新",
            style = MaterialTheme.typography.labelLarge.copy(fontWeight = FontWeight.Bold)
        )
    }
}

/**
 * 尚未授權「允許安裝未知應用程式」時顯示的單步引導對話框。
 */
@Composable
fun InstallPermissionGuideDialog(
    onGoToSettings: () -> Unit,
    onDismiss: () -> Unit
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = SleepColors.CardSurface,
        titleContentColor = SleepColors.TextPrimary,
        textContentColor = SleepColors.TextSecondary,
        icon = {
            Icon(
                imageVector = Icons.Rounded.Info,
                contentDescription = null,
                tint = SleepColors.Indigo
            )
        },
        title = {
            Text(
                text = "允許安裝未知應用程式",
                style = MaterialTheme.typography.titleLarge
            )
        },
        text = {
            Text(
                text = "只需 1 步即可在 App 內一鍵升級：點擊「前往授權」後，開啟本 App 的「允許安裝未知應用程式」，返回即會自動繼續更新。",
                style = MaterialTheme.typography.bodyMedium,
                color = SleepColors.TextSecondary
            )
        },
        dismissButton = {
            TextButton(onClick = onDismiss) {
                Text("取消", color = SleepColors.TextSecondary)
            }
        },
        confirmButton = {
            Button(
                onClick = onGoToSettings,
                colors = ButtonDefaults.buttonColors(
                    containerColor = SleepColors.Indigo,
                    contentColor = SleepColors.TextPrimary
                )
            ) {
                Text(
                    text = "前往授權",
                    fontWeight = FontWeight.Bold
                )
            }
        }
    )
}

private fun formatMb(bytes: Long): String {
    val mb = bytes.coerceAtLeast(0L).toDouble() / (1024.0 * 1024.0)
    return String.format(Locale.US, "%.1f", mb)
}

private fun formatEpochTime(epochMs: Long): String {
    return runCatching {
        Instant.ofEpochMilli(epochMs)
            .atZone(ZoneId.systemDefault())
            .format(LAST_CHECK_FORMATTER)
    }.getOrDefault("")
}

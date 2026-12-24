package com.sleepenforcer.android.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.sleepenforcer.android.sync.SyncConnectionState
import com.sleepenforcer.android.sync.SyncStatusSnapshot
import com.sleepenforcer.android.ui.theme.SleepColors
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale

private val SYNC_TIME_FORMATTER: DateTimeFormatter =
    DateTimeFormatter.ofPattern("yyyy/MM/dd HH:mm", Locale.TRADITIONAL_CHINESE)

/**
 * 分頁 3：同區網加密直連同步（v1.4.0 收折瘦身版，對齊 design.md §7.1）。
 */
@Composable
fun DeviceSyncTab(
    syncSnapshot: SyncStatusSnapshot,
    isPairing: Boolean,
    isSyncing: Boolean,
    manualIpInput: String,
    manualPortInput: String,
    manualPinInput: String,
    pairErrorMessage: String?,
    onScanQrClick: () -> Unit,
    onManualIpChanged: (String) -> Unit,
    onManualPortChanged: (String) -> Unit,
    onManualPinChanged: (String) -> Unit,
    onPairByPinClick: () -> Unit,
    onTriggerImmediateSync: () -> Unit,
    onUnpairClick: () -> Unit,
    onSyncNightFlagChanged: (Boolean) -> Unit,
    onSyncAudioFlagChanged: (Boolean) -> Unit,
    onSyncWorkFlagChanged: (Boolean) -> Unit,
    onSyncActivityFlagChanged: (Boolean) -> Unit,
    modifier: Modifier = Modifier
) {
    var showUnpairDialog by rememberSaveable { mutableStateOf(false) }
    var advancedExpanded by rememberSaveable { mutableStateOf(false) }

    val (pillLabel, pillBg, pillBorder, pillColor) = mapConnectionPill(syncSnapshot.connectionState)

    Column(
        modifier = modifier.fillMaxWidth(),
        verticalArrangement = Arrangement.spacedBy(14.dp)
    ) {
        // 連線狀態與裝置摘要卡（首屏常駐，錯誤訊息絕不藏於收折區）
        MidnightCard(
            containerColor = SleepColors.CardElevated,
            borderColor = if (syncSnapshot.connectionState == SyncConnectionState.Connected) {
                SleepColors.PillActiveBorder
            } else {
                SleepColors.CardBorderAccent
            }
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    text = "區網裝置配對狀態",
                    style = MaterialTheme.typography.titleLarge,
                    color = SleepColors.TextPrimary
                )
                SemanticPill(
                    text = pillLabel,
                    bgColor = pillBg,
                    borderColor = pillBorder,
                    textColor = pillColor,
                    showDot = true
                )
            }

            Spacer(modifier = Modifier.height(10.dp))

            Text(
                text = syncSnapshot.statusMessage,
                style = MaterialTheme.typography.bodyMedium,
                color = SleepColors.TextSecondary
            )

            if (syncSnapshot.hasDeferredNightSchedule) {
                Spacer(modifier = Modifier.height(10.dp))
                CalloutStrip(
                    text = "已收到較新的夜間排程，目前正在鎖定期間，將於鎖定自然結束後自動套用。",
                    stripeColor = SleepColors.PillWarnText,
                    bgColor = SleepColors.PillWarnBg,
                    borderColor = SleepColors.PillWarnBorder,
                    textColor = SleepColors.PillWarnText
                )
            }

            if (!syncSnapshot.lastErrorMessage.isNullOrBlank()) {
                Spacer(modifier = Modifier.height(10.dp))
                CalloutStrip(
                    text = syncSnapshot.lastErrorMessage,
                    stripeColor = SleepColors.PillLockText,
                    bgColor = SleepColors.PillLockBg,
                    borderColor = SleepColors.PillLockBorder,
                    textColor = SleepColors.PillLockText
                )
            }

            if (!pairErrorMessage.isNullOrBlank()) {
                Spacer(modifier = Modifier.height(10.dp))
                CalloutStrip(
                    text = pairErrorMessage,
                    stripeColor = SleepColors.PillLockText,
                    bgColor = SleepColors.PillLockBg,
                    borderColor = SleepColors.PillLockBorder,
                    textColor = SleepColors.PillLockText
                )
            }

            if (syncSnapshot.paired) {
                // 已配對：清爽裝置摘要卡（無空白 QR 佔位框）
                Spacer(modifier = Modifier.height(12.dp))
                Surface(
                    modifier = Modifier.fillMaxWidth(),
                    shape = RoundedCornerShape(12.dp),
                    color = SleepColors.InputSurface,
                    border = BorderStroke(1.dp, SleepColors.CardBorder)
                ) {
                    Column(
                        modifier = Modifier.padding(14.dp),
                        verticalArrangement = Arrangement.spacedBy(6.dp)
                    ) {
                        SyncInfoRow(
                            label = "配對電腦",
                            value = syncSnapshot.peerDeviceName.ifBlank { "Windows 電腦" },
                            monospace = false
                        )
                        SyncInfoRow(
                            label = "區網位址",
                            value = if (syncSnapshot.peerLastIp.isNotBlank()) {
                                "${syncSnapshot.peerLastIp}:${syncSnapshot.peerLastPort}"
                            } else {
                                "待自動探測"
                            },
                            monospace = true
                        )
                        SyncInfoRow(
                            label = "上次同步",
                            value = if (syncSnapshot.lastSyncEpochMs > 0L) {
                                formatSyncEpoch(syncSnapshot.lastSyncEpochMs)
                            } else {
                                "尚未同步"
                            },
                            monospace = true
                        )
                    }
                }

                Spacer(modifier = Modifier.height(12.dp))
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(10.dp)
                ) {
                    Button(
                        onClick = onTriggerImmediateSync,
                        enabled = !isSyncing && !isPairing,
                        modifier = Modifier
                            .weight(1f)
                            .height(46.dp),
                        shape = RoundedCornerShape(12.dp),
                        colors = ButtonDefaults.buttonColors(
                            containerColor = SleepColors.IceBlue,
                            contentColor = SleepColors.BgMidnight
                        ),
                        contentPadding = PaddingValues(horizontal = 12.dp, vertical = 10.dp)
                    ) {
                        Text(
                            text = if (isSyncing) "同步中…" else "\u21BB 立即同步",
                            style = MaterialTheme.typography.labelLarge.copy(fontWeight = FontWeight.Bold),
                            maxLines = 1,
                            softWrap = false
                        )
                    }
                    OutlinedButton(
                        onClick = onScanQrClick,
                        enabled = !isPairing,
                        modifier = Modifier
                            .weight(1f)
                            .height(46.dp),
                        shape = RoundedCornerShape(12.dp),
                        border = BorderStroke(1.dp, SleepColors.Lavender),
                        colors = ButtonDefaults.outlinedButtonColors(
                            containerColor = SleepColors.InputSurface,
                            contentColor = SleepColors.LavenderLight
                        ),
                        contentPadding = PaddingValues(horizontal = 12.dp, vertical = 10.dp)
                    ) {
                        if (isPairing) {
                            CircularProgressIndicator(
                                modifier = Modifier.size(16.dp),
                                strokeWidth = 2.dp,
                                color = SleepColors.LavenderLight
                            )
                            Spacer(modifier = Modifier.width(6.dp))
                            Text(
                                text = "配對中…",
                                style = MaterialTheme.typography.labelLarge,
                                maxLines = 1,
                                softWrap = false
                            )
                        } else {
                            Text(
                                text = "重新配對",
                                style = MaterialTheme.typography.labelLarge,
                                maxLines = 1,
                                softWrap = false
                            )
                        }
                    }
                }
            } else {
                // 未配對：主操作按鈕「掃描 QR Code 配對」
                Spacer(modifier = Modifier.height(14.dp))
                Button(
                    onClick = onScanQrClick,
                    enabled = !isPairing,
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(48.dp),
                    shape = RoundedCornerShape(12.dp),
                    colors = ButtonDefaults.buttonColors(
                        containerColor = SleepColors.Lavender,
                        contentColor = SleepColors.BgMidnight
                    )
                ) {
                    if (isPairing) {
                        CircularProgressIndicator(
                            modifier = Modifier.size(16.dp),
                            strokeWidth = 2.dp,
                            color = SleepColors.BgMidnight
                        )
                        Spacer(modifier = Modifier.width(8.dp))
                        Text(
                            text = "加密配對中…",
                            style = MaterialTheme.typography.labelLarge.copy(fontWeight = FontWeight.Bold)
                        )
                    } else {
                        Text(
                            text = "掃描 QR Code 配對",
                            style = MaterialTheme.typography.labelLarge.copy(fontWeight = FontWeight.Bold)
                        )
                    }
                }
            }
        }

        // 4 組獨立同步數據開關（交集原則，首屏常駐）
        MidnightCard {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    text = "自選同步數據",
                    style = MaterialTheme.typography.titleLarge,
                    color = SleepColors.TextPrimary
                )
                SemanticPill(
                    text = "交集原則",
                    bgColor = SleepColors.PillInfoBg,
                    borderColor = SleepColors.PillInfoBorder,
                    textColor = SleepColors.LavenderLight
                )
            }
            Spacer(modifier = Modifier.height(6.dp))
            Text(
                text = "自由決定哪些項目要與電腦同步（預設全開）；兩端皆勾選同一開關時才會生效。",
                style = MaterialTheme.typography.bodySmall,
                color = SleepColors.TextSecondary
            )

            Spacer(modifier = Modifier.height(12.dp))

            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                SyncFlagToggleCard(
                    stepNumber = "01",
                    title = "夜間睡眠排程與防反悔鎖定對齊",
                    description = "同步就寢時間、持續分鐘、啟用星期、預警與標語；正式鎖定期間收到較新修改將延後套用。",
                    checked = syncSnapshot.flags.night,
                    onCheckedChange = onSyncNightFlagChanged
                )
                SyncFlagToggleCard(
                    stepNumber = "02",
                    title = "舒眠音樂與靜音偏好",
                    description = "同步提醒方式（音樂／通知）、舒眠旋律音量與鎖定時自動靜音設定。",
                    checked = syncSnapshot.flags.audio,
                    onCheckedChange = onSyncAudioFlagChanged
                )
                SyncFlagToggleCard(
                    stepNumber = "03",
                    title = "久坐與護眼參數",
                    description = "同步守護總開關、護眼間隔／休息秒數與久坐倍率／休息分鐘。",
                    checked = syncSnapshot.flags.work,
                    onCheckedChange = onSyncWorkFlagChanged
                )
                SyncFlagToggleCard(
                    stepNumber = "04",
                    title = "即時活動狀態互認（起身／離開重置）",
                    description = "任一端偵測到起身走動或離開電腦達標，兩端立即同步重置久坐計時並取消 30 秒預告。",
                    checked = syncSnapshot.flags.activity,
                    onCheckedChange = onSyncActivityFlagChanged
                )
            }
        }

        // 預設收折區：手動 IP 配對與連線進階
        CollapsibleSection(
            title = "手動 IP 配對與連線進階",
            expanded = advancedExpanded,
            onToggle = { advancedExpanded = !advancedExpanded }
        ) {
            Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Text(
                    text = "若不便使用相機或未授權相機權限，可直接輸入 Windows 畫面上顯示的區網 IP、埠號與 6 位數配對碼。",
                    style = MaterialTheme.typography.bodySmall,
                    color = SleepColors.TextSecondary
                )

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    OutlinedTextField(
                        value = manualIpInput,
                        onValueChange = onManualIpChanged,
                        modifier = Modifier.weight(1.7f),
                        label = { Text("電腦區網 IP") },
                        placeholder = { Text("192.168.1.10", color = SleepColors.TextMuted) },
                        singleLine = true,
                        textStyle = TextStyle(fontFamily = FontFamily.Monospace, fontFeatureSettings = "tnum"),
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                        colors = syncTextFieldColors(),
                        shape = RoundedCornerShape(10.dp)
                    )
                    OutlinedTextField(
                        value = manualPortInput,
                        onValueChange = onManualPortChanged,
                        modifier = Modifier.weight(1f),
                        label = { Text("埠號") },
                        placeholder = { Text("47821", color = SleepColors.TextMuted) },
                        singleLine = true,
                        textStyle = TextStyle(fontFamily = FontFamily.Monospace, fontFeatureSettings = "tnum"),
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                        colors = syncTextFieldColors(),
                        shape = RoundedCornerShape(10.dp)
                    )
                }

                OutlinedTextField(
                    value = manualPinInput,
                    onValueChange = onManualPinChanged,
                    modifier = Modifier.fillMaxWidth(),
                    label = { Text("6 位數配對碼（5 分鐘內有效）") },
                    placeholder = { Text("482 913", color = SleepColors.TextMuted) },
                    singleLine = true,
                    textStyle = TextStyle(
                        fontFamily = FontFamily.Monospace,
                        fontFeatureSettings = "tnum",
                        fontSize = 18.sp,
                        letterSpacing = 2.sp
                    ),
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                    colors = syncTextFieldColors(),
                    shape = RoundedCornerShape(10.dp)
                )

                if (!pairErrorMessage.isNullOrBlank()) {
                    Text(
                        text = pairErrorMessage,
                        style = MaterialTheme.typography.bodySmall,
                        color = SleepColors.PillLockText
                    )
                }

                OutlinedButton(
                    onClick = onPairByPinClick,
                    enabled = !isPairing,
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(46.dp),
                    shape = RoundedCornerShape(12.dp),
                    border = BorderStroke(1.dp, SleepColors.Lavender),
                    colors = ButtonDefaults.outlinedButtonColors(
                        containerColor = SleepColors.InputSurface,
                        contentColor = SleepColors.LavenderLight
                    )
                ) {
                    Text(
                        text = if (isPairing) "連線配對中…" else "以配對碼建立連線",
                        style = MaterialTheme.typography.labelLarge.copy(fontWeight = FontWeight.Bold)
                    )
                }

                CalloutStrip(
                    text = "僅支援同一 Wi-Fi 私人區網（RFC 1918），全程 ECDH P-256 + AES-256 加密，不經雲端伺服器。若無法連線，請確認 Windows 防火牆已放行 SleepEnforcer（TCP 47821 / UDP 47822）。"
                )

                Text(
                    text = "裝置專屬設定絕不跨機同步：開機自啟、封鎖手把映射、自動更新偏好、感測器開關與門檻、今日 HP 血條與系統權限。",
                    style = MaterialTheme.typography.bodySmall,
                    color = SleepColors.TextMuted
                )

                if (syncSnapshot.paired) {
                    HorizontalDivider(color = SleepColors.Divider)
                    OutlinedButton(
                        onClick = { showUnpairDialog = true },
                        enabled = !isPairing,
                        modifier = Modifier
                            .fillMaxWidth()
                            .height(44.dp),
                        shape = RoundedCornerShape(10.dp),
                        border = BorderStroke(1.dp, SleepColors.PillLockBorder),
                        colors = ButtonDefaults.outlinedButtonColors(
                            containerColor = SleepColors.PillLockBg,
                            contentColor = SleepColors.PillLockText
                        )
                    ) {
                        Text(
                            text = "解除配對",
                            style = MaterialTheme.typography.labelLarge.copy(fontWeight = FontWeight.SemiBold)
                        )
                    }
                }
            }
        }
    }

    if (showUnpairDialog) {
        AlertDialog(
            onDismissRequest = { showUnpairDialog = false },
            containerColor = SleepColors.CardSurface,
            titleContentColor = SleepColors.TextPrimary,
            textContentColor = SleepColors.TextSecondary,
            title = { Text("確定解除裝置配對？", style = MaterialTheme.typography.titleLarge) },
            text = {
                Text(
                    "解除後將清除本機配對金鑰並停止自動同步，原有排程與護眼設定皆會完整保留。日後可隨時重新掃描配對。",
                    style = MaterialTheme.typography.bodyMedium
                )
            },
            dismissButton = {
                TextButton(onClick = { showUnpairDialog = false }) {
                    Text("取消", color = SleepColors.TextSecondary)
                }
            },
            confirmButton = {
                Button(
                    onClick = {
                        showUnpairDialog = false
                        onUnpairClick()
                    },
                    colors = ButtonDefaults.buttonColors(
                        containerColor = SleepColors.PillLockText,
                        contentColor = SleepColors.BgMidnight
                    )
                ) {
                    Text("確定解除", fontWeight = FontWeight.Bold)
                }
            }
        )
    }
}

@Composable
private fun SyncFlagToggleCard(
    stepNumber: String,
    title: String,
    description: String,
    checked: Boolean,
    onCheckedChange: (Boolean) -> Unit
) {
    Surface(
        modifier = Modifier.fillMaxWidth(),
        shape = RoundedCornerShape(12.dp),
        color = SleepColors.InputSurface,
        border = BorderStroke(1.dp, if (checked) SleepColors.CardBorderAccent else SleepColors.CardBorder)
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 12.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(10.dp)
        ) {
            Surface(
                shape = RoundedCornerShape(6.dp),
                color = SleepColors.PillInfoBg,
                border = BorderStroke(1.dp, SleepColors.PillInfoBorder)
            ) {
                Text(
                    text = stepNumber,
                    color = if (checked) SleepColors.LavenderLight else SleepColors.TextMuted,
                    style = TextStyle(
                        fontFamily = FontFamily.Monospace,
                        fontSize = 11.sp,
                        fontWeight = FontWeight.Bold,
                        fontFeatureSettings = "tnum"
                    ),
                    modifier = Modifier.padding(horizontal = 7.dp, vertical = 3.dp)
                )
            }
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = title,
                    style = MaterialTheme.typography.titleMedium,
                    color = SleepColors.TextPrimary
                )
                Spacer(modifier = Modifier.height(2.dp))
                Text(
                    text = description,
                    style = MaterialTheme.typography.bodySmall,
                    color = SleepColors.TextSecondary
                )
            }
            Switch(
                checked = checked,
                onCheckedChange = onCheckedChange,
                colors = midnightSwitchColors(SleepColors.Lavender)
            )
        }
    }
}

@Composable
private fun SyncInfoRow(
    label: String,
    value: String,
    monospace: Boolean
) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
    ) {
        Text(
            text = label,
            style = MaterialTheme.typography.bodySmall,
            color = SleepColors.TextMuted
        )
        Text(
            text = value,
            style = MaterialTheme.typography.labelLarge.copy(
                fontFamily = if (monospace) FontFamily.Monospace else FontFamily.Default,
                fontFeatureSettings = "tnum"
            ),
            color = SleepColors.TextPrimary
        )
    }
}

@Composable
private fun syncTextFieldColors() = OutlinedTextFieldDefaults.colors(
    focusedTextColor = SleepColors.TextPrimary,
    unfocusedTextColor = SleepColors.TextPrimary,
    focusedContainerColor = SleepColors.InputSurface,
    unfocusedContainerColor = SleepColors.InputSurface,
    focusedBorderColor = SleepColors.Lavender,
    unfocusedBorderColor = SleepColors.CardBorder,
    focusedLabelColor = SleepColors.LavenderLight,
    unfocusedLabelColor = SleepColors.TextSecondary,
    cursorColor = SleepColors.Lavender
)

private data class PillStyle(
    val label: String,
    val bg: Color,
    val border: Color,
    val text: Color
)

private fun mapConnectionPill(state: SyncConnectionState): PillStyle = when (state) {
    SyncConnectionState.Unpaired ->
        PillStyle("未配對", SleepColors.InputSurface, SleepColors.CardBorder, SleepColors.TextMuted)
    SyncConnectionState.PairedStandby ->
        PillStyle("已配對 · 待命", SleepColors.PillInfoBg, SleepColors.PillInfoBorder, SleepColors.LavenderLight)
    SyncConnectionState.Pairing ->
        PillStyle("配對中", SleepColors.PillWarnBg, SleepColors.PillWarnBorder, SleepColors.PillWarnText)
    SyncConnectionState.Syncing ->
        PillStyle("同步中", SleepColors.PillInfoBg, SleepColors.PillInfoBorder, SleepColors.IceBlueLight)
    SyncConnectionState.Connected ->
        PillStyle("已連線", SleepColors.PillActiveBg, SleepColors.PillActiveBorder, SleepColors.PillActiveText)
    SyncConnectionState.Offline ->
        PillStyle("離線", SleepColors.PillWarnBg, SleepColors.PillWarnBorder, SleepColors.PillWarnText)
    SyncConnectionState.ClockSkewError ->
        PillStyle("時鐘偏差", SleepColors.PillLockBg, SleepColors.PillLockBorder, SleepColors.PillLockText)
    SyncConnectionState.Error ->
        PillStyle("連線異常", SleepColors.PillLockBg, SleepColors.PillLockBorder, SleepColors.PillLockText)
}

private fun formatSyncEpoch(epochMs: Long): String {
    return runCatching {
        Instant.ofEpochMilli(epochMs)
            .atZone(ZoneId.systemDefault())
            .format(SYNC_TIME_FORMATTER)
    }.getOrDefault("")
}

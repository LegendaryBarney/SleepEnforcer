package com.sleepenforcer.android.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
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
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.Edit
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Warning
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CheckboxDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TimePicker
import androidx.compose.material3.TimePickerDefaults
import androidx.compose.material3.rememberTimePickerState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.sleepenforcer.android.platform.PermissionId
import com.sleepenforcer.android.platform.PermissionSnapshot
import com.sleepenforcer.android.ui.theme.SleepColors
import com.sleepenforcer.domain.ReminderMode
import com.sleepenforcer.domain.SleepSettings
import java.time.DayOfWeek
import java.util.Locale
import kotlin.math.roundToInt

/**
 * 睡眠排程設定卡（v1.4.0 收折瘦身版，對齊 design.md §7.1）：
 * - 首屏常駐：缺漏權限提醒條（若缺必要權限）、總開關、開始鎖定時間、持續時間（30/60/90/120 + 自訂輸入）、
 *   啟用星期（每天/平日 + 區間預覽）、單一「開啟睡前提醒」Checkbox、儲存按鈕。
 * - 預設收折區 ①：「調整睡前提醒與舒眠音效」
 * - 預設收折區 ②：「進階保護與個人化設定」（自動靜音、霸屏標語、系統權限檢核中心）
 */
@OptIn(ExperimentalMaterial3Api::class, ExperimentalLayoutApi::class)
@Composable
fun ScheduleConfigCard(
    draftSettings: SleepSettings,
    durationInputText: String,
    isDurationOutOfRange: Boolean,
    hasUnsavedChanges: Boolean,
    isSaving: Boolean,
    isMelodyPreviewPlaying: Boolean,
    permissionSnapshot: PermissionSnapshot,
    onRequestPermission: (PermissionId) -> Unit,
    onScheduleEnabledChanged: (Boolean) -> Unit,
    onStartTimeChanged: (hour: Int, minute: Int) -> Unit,
    onDurationPresetSelected: (Int) -> Unit,
    onDurationInputChanged: (String) -> Unit,
    onDayToggled: (DayOfWeek) -> Unit,
    onSelectEveryDay: () -> Unit,
    onSelectWeekdays: () -> Unit,
    onPreWarningEnabledChanged: (Boolean) -> Unit,
    onPreWarningSelected: (Int) -> Unit,
    onReminderModeSelected: (ReminderMode) -> Unit,
    onMusicVolumeChanged: (Int) -> Unit,
    onAutoMuteOnLockChanged: (Boolean) -> Unit,
    onToggleMelodyPreview: () -> Unit,
    onReminderMessageChanged: (String) -> Unit,
    onSaveClick: () -> Unit,
    modifier: Modifier = Modifier
) {
    var showTimePickerDialog by rememberSaveable { mutableStateOf(false) }
    var audioSectionExpanded by rememberSaveable { mutableStateOf(false) }
    var advancedSectionExpanded by rememberSaveable { mutableStateOf(false) }

    val missingRequiredCount = permissionSnapshot.missingRequiredItems().size
    val preWarningEnabled = draftSettings.preWarningMinutes > 0
    val clampedVolume = draftSettings.musicVolumePercent.coerceIn(
        SleepSettings.MIN_MUSIC_VOLUME_PERCENT,
        SleepSettings.MAX_MUSIC_VOLUME_PERCENT
    )
    val formattedStartTime = String.format(
        Locale.US,
        "%02d:%02d",
        draftSettings.startHour.coerceIn(0, 23),
        draftSettings.startMinute.coerceIn(0, 59)
    )
    val reminderModeShortLabel = when (draftSettings.reminderMode) {
        ReminderMode.AudioOnly -> "僅舒眠音樂"
        ReminderMode.AudioAndNotification -> "音樂＋通知"
        ReminderMode.NotificationOnly -> "僅畫面通知"
    }

    Card(
        modifier = modifier.fillMaxWidth(),
        shape = RoundedCornerShape(16.dp),
        colors = CardDefaults.cardColors(containerColor = SleepColors.CardSurface),
        border = BorderStroke(1.dp, SleepColors.CardBorder)
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(18.dp),
            verticalArrangement = Arrangement.spacedBy(14.dp)
        ) {
            Text(
                text = "睡眠排程設定",
                style = MaterialTheme.typography.titleLarge,
                color = SleepColors.TextPrimary
            )

            // 關鍵防呆：尚缺必要權限時於首屏保留精簡琥珀提示條＋一鍵展開權限引導（含「允許受限設定」）
            if (missingRequiredCount > 0) {
                Surface(
                    modifier = Modifier.fillMaxWidth(),
                    shape = RoundedCornerShape(12.dp),
                    color = SleepColors.PillWarnBg,
                    border = BorderStroke(1.dp, SleepColors.PillWarnBorder)
                ) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 12.dp, vertical = 10.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(10.dp)
                    ) {
                        Icon(
                            imageVector = Icons.Rounded.Warning,
                            contentDescription = null,
                            tint = SleepColors.PillWarnText,
                            modifier = Modifier.size(18.dp)
                        )
                        Text(
                            text = "尚缺 $missingRequiredCount 項必要權限（含「允許受限設定」前置引導與無障礙服務）",
                            style = MaterialTheme.typography.bodySmall.copy(fontWeight = FontWeight.SemiBold),
                            color = SleepColors.PillWarnText,
                            modifier = Modifier.weight(1f)
                        )
                        OutlinedButton(
                            onClick = { advancedSectionExpanded = true },
                            shape = RoundedCornerShape(8.dp),
                            border = BorderStroke(1.dp, SleepColors.PillWarnText.copy(alpha = 0.7f)),
                            colors = ButtonDefaults.outlinedButtonColors(
                                containerColor = SleepColors.CardSurface,
                                contentColor = SleepColors.PillWarnText
                            ),
                            contentPadding = PaddingValues(horizontal = 10.dp, vertical = 6.dp)
                        ) {
                            Text(
                                text = "查看",
                                style = MaterialTheme.typography.labelMedium,
                                maxLines = 1,
                                softWrap = false
                            )
                        }
                    }
                }
            }

            // 1. 排程總開關
            Surface(
                modifier = Modifier.fillMaxWidth(),
                shape = RoundedCornerShape(14.dp),
                color = SleepColors.InputSurface,
                border = BorderStroke(1.dp, SleepColors.CardBorder)
            ) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 14.dp, vertical = 12.dp),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Column(modifier = Modifier.weight(1f)) {
                        Text(
                            text = "排程總開關",
                            style = MaterialTheme.typography.titleMedium,
                            color = SleepColors.TextPrimary
                        )
                        Spacer(modifier = Modifier.height(2.dp))
                        Text(
                            text = if (draftSettings.scheduleEnabled) {
                                "已啟用每日自動排程與睡前預警"
                            } else {
                                "已暫停，不會自動觸發睡眠鎖定"
                            },
                            style = MaterialTheme.typography.bodySmall,
                            color = if (draftSettings.scheduleEnabled) {
                                SleepColors.Emerald
                            } else {
                                SleepColors.CoralRed
                            }
                        )
                    }
                    Spacer(modifier = Modifier.width(12.dp))
                    Switch(
                        checked = draftSettings.scheduleEnabled,
                        onCheckedChange = onScheduleEnabledChanged,
                        colors = SwitchDefaults.colors(
                            checkedThumbColor = SleepColors.Background,
                            checkedTrackColor = SleepColors.Emerald,
                            uncheckedThumbColor = SleepColors.TextSecondary,
                            uncheckedTrackColor = SleepColors.CardSurface,
                            uncheckedBorderColor = SleepColors.CardBorder
                        )
                    )
                }
            }

            // 2. 開始鎖定時間（點擊開啟 24 小時制 TimePicker）
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(
                    text = "開始鎖定時間（24 小時制）",
                    style = MaterialTheme.typography.titleMedium,
                    color = SleepColors.TextPrimary
                )
                Surface(
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(RoundedCornerShape(14.dp))
                        .clickable { showTimePickerDialog = true },
                    shape = RoundedCornerShape(14.dp),
                    color = SleepColors.InputSurface,
                    border = BorderStroke(1.dp, SleepColors.CardBorder)
                ) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 16.dp, vertical = 14.dp),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Column {
                            Text(
                                text = formattedStartTime,
                                style = MaterialTheme.typography.headlineSmall.copy(
                                    fontFamily = FontFamily.Monospace,
                                    fontSize = 26.sp,
                                    fontFeatureSettings = "tnum"
                                ),
                                color = SleepColors.IceBlueLight
                            )
                            Text(
                                text = "支援跨午夜排程（例：23:30 開始持續 90 分鐘）",
                                style = MaterialTheme.typography.bodySmall,
                                color = SleepColors.TextSecondary
                            )
                        }
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Icon(
                                imageVector = Icons.Rounded.Edit,
                                contentDescription = "調整開始時間",
                                tint = SleepColors.Indigo,
                                modifier = Modifier.size(18.dp)
                            )
                            Spacer(modifier = Modifier.width(4.dp))
                            Text(
                                text = "調整",
                                style = MaterialTheme.typography.labelLarge,
                                color = SleepColors.Indigo
                            )
                        }
                    }
                }
            }

            // 3. 持續時間（快速晶片 + 自訂數字欄）
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(
                    text = "持續時間",
                    style = MaterialTheme.typography.titleMedium,
                    color = SleepColors.TextPrimary
                )
                FlowRow(
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    SleepSettings.DURATION_PRESETS.forEach { preset ->
                        val selected = durationInputText.toIntOrNull() == preset
                        FilterChip(
                            selected = selected,
                            onClick = { onDurationPresetSelected(preset) },
                            label = { Text("$preset 分") },
                            colors = sleepFilterChipColors()
                        )
                    }
                }
                OutlinedTextField(
                    value = durationInputText,
                    onValueChange = onDurationInputChanged,
                    modifier = Modifier.fillMaxWidth(),
                    label = { Text("自訂持續分鐘數（5～480 分鐘）") },
                    suffix = { Text("分鐘", color = SleepColors.TextSecondary) },
                    singleLine = true,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                    isError = isDurationOutOfRange,
                    supportingText = {
                        if (isDurationOutOfRange) {
                            Text(
                                text = "輸入超出範圍或空白，儲存時將自動夾限至 5～480 分鐘",
                                color = SleepColors.Amber
                            )
                        } else {
                            Text(
                                text = "預計鎖定區間：${draftSettings.sanitized().formatWindowRange()}",
                                color = SleepColors.TextSecondary
                            )
                        }
                    },
                    colors = sleepTextFieldColors(),
                    shape = RoundedCornerShape(12.dp)
                )
            }

            HorizontalDivider(color = SleepColors.CardBorder)

            // 4. 啟用星期
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Text(
                        text = "啟用星期",
                        style = MaterialTheme.typography.titleMedium,
                        color = SleepColors.TextPrimary
                    )
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        QuickDayPresetButton(
                            label = "每天",
                            selected = draftSettings.enabledDays == SleepSettings.EVERY_DAY,
                            onClick = onSelectEveryDay
                        )
                        QuickDayPresetButton(
                            label = "平日",
                            selected = draftSettings.enabledDays == SleepSettings.WEEKDAYS,
                            onClick = onSelectWeekdays
                        )
                    }
                }
                Text(
                    text = "依鎖定開始時間所屬星期判定",
                    style = MaterialTheme.typography.bodySmall,
                    color = SleepColors.TextSecondary
                )
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    DayOfWeek.entries.forEach { day ->
                        val selected = day in draftSettings.enabledDays
                        DayCircleButton(
                            label = shortChineseDay(day),
                            selected = selected,
                            onClick = { onDayToggled(day) }
                        )
                    }
                }

                if (draftSettings.enabledDays.isEmpty()) {
                    Surface(
                        modifier = Modifier.fillMaxWidth(),
                        shape = RoundedCornerShape(12.dp),
                        color = SleepColors.AmberContainer,
                        border = BorderStroke(1.dp, SleepColors.Amber.copy(alpha = 0.45f))
                    ) {
                        Row(
                            modifier = Modifier.padding(horizontal = 12.dp, vertical = 10.dp),
                            verticalAlignment = Alignment.CenterVertically
                        ) {
                            Icon(
                                imageVector = Icons.Rounded.Warning,
                                contentDescription = null,
                                tint = SleepColors.Amber,
                                modifier = Modifier.size(18.dp)
                            )
                            Spacer(modifier = Modifier.width(8.dp))
                            Text(
                                text = "尚未勾選任何星期，排程不會自動觸發",
                                style = MaterialTheme.typography.bodySmall.copy(
                                    fontWeight = FontWeight.SemiBold
                                ),
                                color = SleepColors.Amber
                            )
                        }
                    }
                }
            }

            HorizontalDivider(color = SleepColors.CardBorder)

            // 5. 單一「開啟睡前提醒」Checkbox（預設勾選，細節收折至下方）
            Surface(
                modifier = Modifier
                    .fillMaxWidth()
                    .clip(RoundedCornerShape(12.dp))
                    .clickable { onPreWarningEnabledChanged(!preWarningEnabled) },
                shape = RoundedCornerShape(12.dp),
                color = SleepColors.InputSurface,
                border = BorderStroke(
                    1.dp,
                    if (preWarningEnabled) SleepColors.CardBorderAccent else SleepColors.CardBorder
                )
            ) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 8.dp, vertical = 8.dp),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Checkbox(
                        checked = preWarningEnabled,
                        onCheckedChange = onPreWarningEnabledChanged,
                        colors = CheckboxDefaults.colors(
                            checkedColor = SleepColors.IceBlue,
                            uncheckedColor = SleepColors.TextSecondary,
                            checkmarkColor = SleepColors.BgMidnight
                        )
                    )
                    Column(modifier = Modifier.weight(1f)) {
                        Text(
                            text = "開啟睡前提醒",
                            style = MaterialTheme.typography.titleMedium,
                            color = SleepColors.TextPrimary
                        )
                        Text(
                            text = if (preWarningEnabled) {
                                "鎖前 ${draftSettings.preWarningMinutes} 分鐘與最後 1 分鐘 · $reminderModeShortLabel · 音量 $clampedVolume%"
                            } else {
                                "已關閉睡前預警，鎖定時間到達將直接進入黑屏守護"
                            },
                            style = MaterialTheme.typography.bodySmall,
                            color = SleepColors.TextSecondary
                        )
                    }
                }
            }

            // 預設收折區 ①：調整睡前提醒與舒眠音效
            CollapsibleSection(
                title = "調整睡前提醒與舒眠音效",
                expanded = audioSectionExpanded,
                onToggle = { audioSectionExpanded = !audioSectionExpanded }
            ) {
                Column(
                    modifier = Modifier
                        .fillMaxWidth()
                        .alpha(if (preWarningEnabled) 1f else 0.55f),
                    verticalArrangement = Arrangement.spacedBy(12.dp)
                ) {
                    if (!preWarningEnabled) {
                        CalloutStrip(
                            text = "上方未勾選「開啟睡前提醒」，目前不會播放旋律或發送通知；勾選後即可調整以下細項。",
                            stripeColor = SleepColors.PillWarnText,
                            bgColor = SleepColors.PillWarnBg,
                            borderColor = SleepColors.PillWarnBorder,
                            textColor = SleepColors.PillWarnText
                        )
                    }

                    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        Text(
                            text = "提前預警分鐘數",
                            style = MaterialTheme.typography.titleMedium,
                            color = SleepColors.TextPrimary
                        )
                        FlowRow(
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                            verticalArrangement = Arrangement.spacedBy(8.dp)
                        ) {
                            listOf(5, 10, 15).forEach { option ->
                                FilterChip(
                                    selected = preWarningEnabled && draftSettings.preWarningMinutes == option,
                                    enabled = preWarningEnabled,
                                    onClick = { onPreWarningSelected(option) },
                                    label = { Text("$option 分鐘") },
                                    colors = sleepFilterChipColors()
                                )
                            }
                        }
                        Text(
                            text = "啟用後將於鎖定前最後 1 分鐘再次提醒",
                            style = MaterialTheme.typography.bodySmall,
                            color = SleepColors.TextSecondary
                        )
                    }

                    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        Text(
                            text = "睡前提醒方式",
                            style = MaterialTheme.typography.titleMedium,
                            color = SleepColors.TextPrimary
                        )
                        FlowRow(
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                            verticalArrangement = Arrangement.spacedBy(8.dp)
                        ) {
                            FilterChip(
                                selected = draftSettings.reminderMode == ReminderMode.AudioOnly,
                                enabled = preWarningEnabled,
                                onClick = { onReminderModeSelected(ReminderMode.AudioOnly) },
                                label = { Text("僅舒眠音樂（不彈通知）") },
                                colors = sleepFilterChipColors()
                            )
                            FilterChip(
                                selected = draftSettings.reminderMode == ReminderMode.AudioAndNotification,
                                enabled = preWarningEnabled,
                                onClick = { onReminderModeSelected(ReminderMode.AudioAndNotification) },
                                label = { Text("音樂 ＋ 通知") },
                                colors = sleepFilterChipColors()
                            )
                            FilterChip(
                                selected = draftSettings.reminderMode == ReminderMode.NotificationOnly,
                                enabled = preWarningEnabled,
                                onClick = { onReminderModeSelected(ReminderMode.NotificationOnly) },
                                label = { Text("僅畫面通知") },
                                colors = sleepFilterChipColors()
                            )
                        }
                    }

                    Surface(
                        modifier = Modifier.fillMaxWidth(),
                        shape = RoundedCornerShape(12.dp),
                        color = SleepColors.InputSurface,
                        border = BorderStroke(1.dp, SleepColors.CardBorder)
                    ) {
                        Column(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(horizontal = 14.dp, vertical = 12.dp)
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically
                            ) {
                                Text(
                                    text = "舒眠音樂音量",
                                    style = MaterialTheme.typography.titleMedium,
                                    color = SleepColors.TextPrimary
                                )
                                Text(
                                    text = "$clampedVolume%",
                                    style = MaterialTheme.typography.titleMedium.copy(
                                        fontFeatureSettings = "tnum"
                                    ),
                                    color = SleepColors.Indigo
                                )
                            }
                            Slider(
                                value = clampedVolume.toFloat(),
                                enabled = preWarningEnabled,
                                onValueChange = { rawValue ->
                                    onMusicVolumeChanged(
                                        rawValue.roundToInt().coerceIn(
                                            SleepSettings.MIN_MUSIC_VOLUME_PERCENT,
                                            SleepSettings.MAX_MUSIC_VOLUME_PERCENT
                                        )
                                    )
                                },
                                valueRange = SleepSettings.MIN_MUSIC_VOLUME_PERCENT.toFloat()..
                                    SleepSettings.MAX_MUSIC_VOLUME_PERCENT.toFloat(),
                                steps = 17,
                                colors = SliderDefaults.colors(
                                    thumbColor = SleepColors.Indigo,
                                    activeTrackColor = SleepColors.Indigo,
                                    inactiveTrackColor = SleepColors.CardBorder,
                                    activeTickColor = SleepColors.IndigoContainer,
                                    inactiveTickColor = SleepColors.TextMuted.copy(alpha = 0.4f)
                                )
                            )
                            Spacer(modifier = Modifier.height(4.dp))
                            OutlinedButton(
                                onClick = onToggleMelodyPreview,
                                enabled = preWarningEnabled,
                                modifier = Modifier.fillMaxWidth(),
                                shape = RoundedCornerShape(12.dp),
                                border = BorderStroke(
                                    width = 1.dp,
                                    color = if (isMelodyPreviewPlaying) SleepColors.Amber else SleepColors.Indigo
                                ),
                                colors = ButtonDefaults.outlinedButtonColors(
                                    containerColor = if (isMelodyPreviewPlaying) {
                                        SleepColors.AmberContainer
                                    } else {
                                        SleepColors.IndigoContainer
                                    },
                                    contentColor = if (isMelodyPreviewPlaying) {
                                        SleepColors.Amber
                                    } else {
                                        SleepColors.TextPrimary
                                    }
                                )
                            ) {
                                Icon(
                                    imageVector = if (isMelodyPreviewPlaying) {
                                        Icons.Rounded.Close
                                    } else {
                                        Icons.Rounded.PlayArrow
                                    },
                                    contentDescription = null,
                                    modifier = Modifier.size(18.dp)
                                )
                                Spacer(modifier = Modifier.width(6.dp))
                                Text(
                                    text = if (isMelodyPreviewPlaying) "停止試聽" else "試聽舒眠音樂",
                                    style = MaterialTheme.typography.labelLarge
                                )
                            }
                        }
                    }
                }
            }

            // 預設收折區 ②：進階保護與個人化設定（含自動靜音、霸屏標語與系統權限檢核明細）
            CollapsibleSection(
                title = "進階保護與個人化設定",
                expanded = advancedSectionExpanded,
                onToggle = { advancedSectionExpanded = !advancedSectionExpanded },
                badgeText = if (missingRequiredCount > 0) "尚缺 $missingRequiredCount 項" else null,
                badgeIsWarning = missingRequiredCount > 0
            ) {
                Column(verticalArrangement = Arrangement.spacedBy(14.dp)) {
                    // 鎖定時自動靜音
                    Surface(
                        modifier = Modifier.fillMaxWidth(),
                        shape = RoundedCornerShape(12.dp),
                        color = SleepColors.InputSurface,
                        border = BorderStroke(1.dp, SleepColors.CardBorder)
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(horizontal = 14.dp, vertical = 12.dp),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(
                                    text = "鎖定時自動靜音",
                                    style = MaterialTheme.typography.titleMedium,
                                    color = SleepColors.TextPrimary
                                )
                                Spacer(modifier = Modifier.height(2.dp))
                                Text(
                                    text = "僅靜音媒體聲道，結束後自動恢復原音量；絕不影響來電鈴聲與鬧鐘",
                                    style = MaterialTheme.typography.bodySmall,
                                    color = SleepColors.TextSecondary
                                )
                            }
                            Spacer(modifier = Modifier.width(12.dp))
                            Switch(
                                checked = draftSettings.autoMuteOnLock,
                                onCheckedChange = onAutoMuteOnLockChanged,
                                colors = SwitchDefaults.colors(
                                    checkedThumbColor = SleepColors.Background,
                                    checkedTrackColor = SleepColors.Emerald,
                                    uncheckedThumbColor = SleepColors.TextSecondary,
                                    uncheckedTrackColor = SleepColors.CardSurface,
                                    uncheckedBorderColor = SleepColors.CardBorder
                                )
                            )
                        }
                    }

                    // 霸屏提醒標語（上限 40 字）
                    val messageLength = draftSettings.reminderMessage.length
                    val isTooLong = messageLength > SleepSettings.MAX_REMINDER_LENGTH
                    OutlinedTextField(
                        value = draftSettings.reminderMessage,
                        onValueChange = onReminderMessageChanged,
                        modifier = Modifier.fillMaxWidth(),
                        label = { Text("霸屏提醒標語") },
                        placeholder = {
                            Text(
                                text = SleepSettings.DEFAULT_REMINDER_MESSAGE,
                                color = SleepColors.TextMuted
                            )
                        },
                        singleLine = true,
                        isError = isTooLong,
                        supportingText = {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween
                            ) {
                                Text(
                                    text = if (isTooLong) {
                                        "超過 40 字，儲存時將自動截斷"
                                    } else {
                                        "留空儲存自動恢復為「${SleepSettings.DEFAULT_REMINDER_MESSAGE}」"
                                    },
                                    color = if (isTooLong) SleepColors.Amber else SleepColors.TextSecondary,
                                    modifier = Modifier.weight(1f)
                                )
                                Spacer(modifier = Modifier.width(8.dp))
                                Text(
                                    text = "$messageLength / ${SleepSettings.MAX_REMINDER_LENGTH}",
                                    color = if (isTooLong) SleepColors.Amber else SleepColors.TextSecondary
                                )
                            }
                        },
                        colors = sleepTextFieldColors(),
                        shape = RoundedCornerShape(12.dp)
                    )

                    HorizontalDivider(color = SleepColors.Divider)

                    // 內嵌系統權限檢核明細（含「允許受限設定」前置步驟）
                    PermissionCenterCard(
                        permissionSnapshot = permissionSnapshot,
                        onRequestPermission = onRequestPermission,
                        embedded = true
                    )
                }
            }

            if (hasUnsavedChanges) {
                Text(
                    text = "\u25CF 有尚未儲存的排程變更",
                    style = MaterialTheme.typography.bodySmall.copy(fontWeight = FontWeight.SemiBold),
                    color = SleepColors.Amber
                )
            }

            // 儲存按鈕
            Button(
                onClick = onSaveClick,
                enabled = !isSaving,
                modifier = Modifier
                    .fillMaxWidth()
                    .height(50.dp),
                shape = RoundedCornerShape(12.dp),
                colors = ButtonDefaults.buttonColors(
                    containerColor = SleepColors.IceBlue,
                    contentColor = SleepColors.BgMidnight
                )
            ) {
                Text(
                    text = if (isSaving) "儲存中…" else "儲存排程設定",
                    style = MaterialTheme.typography.labelLarge.copy(
                        fontSize = 15.sp,
                        fontWeight = FontWeight.Bold
                    )
                )
            }
        }
    }

    if (showTimePickerDialog) {
        val timePickerState = rememberTimePickerState(
            initialHour = draftSettings.startHour.coerceIn(0, 23),
            initialMinute = draftSettings.startMinute.coerceIn(0, 59),
            is24Hour = true
        )

        AlertDialog(
            onDismissRequest = { showTimePickerDialog = false },
            containerColor = SleepColors.CardSurface,
            titleContentColor = SleepColors.TextPrimary,
            textContentColor = SleepColors.TextPrimary,
            title = {
                Text(
                    text = "選擇開始鎖定時間",
                    style = MaterialTheme.typography.titleLarge
                )
            },
            text = {
                Box(
                    modifier = Modifier.fillMaxWidth(),
                    contentAlignment = Alignment.Center
                ) {
                    TimePicker(
                        state = timePickerState,
                        colors = TimePickerDefaults.colors(
                            clockDialColor = SleepColors.InputSurface,
                            clockDialSelectedContentColor = SleepColors.BgMidnight,
                            clockDialUnselectedContentColor = SleepColors.TextSecondary,
                            selectorColor = SleepColors.IceBlue,
                            containerColor = SleepColors.CardSurface,
                            timeSelectorSelectedContainerColor = SleepColors.PillInfoBg,
                            timeSelectorUnselectedContainerColor = SleepColors.InputSurface,
                            timeSelectorSelectedContentColor = SleepColors.IceBlueLight,
                            timeSelectorUnselectedContentColor = SleepColors.TextSecondary
                        )
                    )
                }
            },
            dismissButton = {
                TextButton(onClick = { showTimePickerDialog = false }) {
                    Text("取消", color = SleepColors.TextSecondary)
                }
            },
            confirmButton = {
                Button(
                    onClick = {
                        onStartTimeChanged(timePickerState.hour, timePickerState.minute)
                        showTimePickerDialog = false
                    },
                    colors = ButtonDefaults.buttonColors(
                        containerColor = SleepColors.Indigo,
                        contentColor = SleepColors.TextPrimary
                    )
                ) {
                    Text("確定")
                }
            }
        )
    }
}

@Composable
private fun QuickDayPresetButton(
    label: String,
    selected: Boolean,
    onClick: () -> Unit
) {
    OutlinedButton(
        onClick = onClick,
        shape = RoundedCornerShape(10.dp),
        border = BorderStroke(
            width = 1.dp,
            color = if (selected) SleepColors.Indigo else SleepColors.CardBorder
        ),
        colors = ButtonDefaults.outlinedButtonColors(
            containerColor = if (selected) SleepColors.IndigoContainer else SleepColors.InputSurface,
            contentColor = if (selected) SleepColors.TextPrimary else SleepColors.TextSecondary
        ),
        contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp)
    ) {
        Text(
            text = label,
            style = MaterialTheme.typography.labelMedium
        )
    }
}

@Composable
private fun DayCircleButton(
    label: String,
    selected: Boolean,
    onClick: () -> Unit
) {
    val bgColor = if (selected) SleepColors.Indigo else SleepColors.InputSurface
    val borderColor = if (selected) SleepColors.Indigo else SleepColors.CardBorder
    val textColor = if (selected) SleepColors.TextPrimary else SleepColors.TextSecondary

    Box(
        modifier = Modifier
            .size(40.dp)
            .clip(CircleShape)
            .background(bgColor)
            .border(1.dp, borderColor, CircleShape)
            .clickable(onClick = onClick),
        contentAlignment = Alignment.Center
    ) {
        Text(
            text = label,
            style = MaterialTheme.typography.labelLarge,
            color = textColor
        )
    }
}

@Composable
internal fun sleepFilterChipColors() = FilterChipDefaults.filterChipColors(
    containerColor = SleepColors.InputSurface,
    labelColor = SleepColors.TextSecondary,
    selectedContainerColor = SleepColors.IndigoContainer,
    selectedLabelColor = SleepColors.TextPrimary
)

@Composable
private fun sleepTextFieldColors() = OutlinedTextFieldDefaults.colors(
    focusedTextColor = SleepColors.TextPrimary,
    unfocusedTextColor = SleepColors.TextPrimary,
    focusedContainerColor = SleepColors.InputSurface,
    unfocusedContainerColor = SleepColors.InputSurface,
    focusedBorderColor = SleepColors.Indigo,
    unfocusedBorderColor = SleepColors.CardBorder,
    errorBorderColor = SleepColors.Amber,
    focusedLabelColor = SleepColors.Indigo,
    unfocusedLabelColor = SleepColors.TextSecondary,
    errorLabelColor = SleepColors.Amber,
    cursorColor = SleepColors.Indigo
)

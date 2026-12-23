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
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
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
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.sleepenforcer.android.ui.theme.SleepColors
import com.sleepenforcer.android.work.WorkSensorStatus
import com.sleepenforcer.domain.CountdownFormatter
import com.sleepenforcer.domain.SleepSettings
import com.sleepenforcer.domain.work.SedentaryPreset
import com.sleepenforcer.domain.work.WorkGuardSettings
import com.sleepenforcer.domain.work.WorkGuardSnapshot
import com.sleepenforcer.domain.work.WorkGuardState
import java.time.DayOfWeek
import java.util.Locale
import kotlin.math.roundToInt

/**
 * 分頁 2：亮屏護眼與工作久坐守護（對標 design.md §3.3 & §4.2 A）。
 */
@OptIn(ExperimentalMaterial3Api::class, ExperimentalLayoutApi::class)
@Composable
fun WorkGuardTab(
    draftSettings: WorkGuardSettings,
    hasUnsavedChanges: Boolean,
    isSaving: Boolean,
    workSnapshot: WorkGuardSnapshot,
    sensorStatus: WorkSensorStatus,
    onWorkEnabledChanged: (Boolean) -> Unit,
    onAllDayEyeCareChanged: (Boolean) -> Unit,
    onWorkStartTimeChanged: (hour: Int, minute: Int) -> Unit,
    onWorkEndTimeChanged: (hour: Int, minute: Int) -> Unit,
    onWorkDayToggled: (DayOfWeek) -> Unit,
    onSelectWeekdays: () -> Unit,
    onSelectEveryDay: () -> Unit,
    onPresetSelected: (SedentaryPreset) -> Unit,
    onEyeIntervalChanged: (Int) -> Unit,
    onEyeDurationChanged: (Int) -> Unit,
    onSedentaryMultiplierChanged: (Int) -> Unit,
    onSedentaryBreakMinutesChanged: (Int) -> Unit,
    onStepDetectionToggleRequested: (Boolean) -> Unit,
    onStepThresholdChanged: (Int) -> Unit,
    onLocationMoveToggleRequested: (Boolean) -> Unit,
    onSaveClick: () -> Unit,
    onPreviewEyeCareClick: () -> Unit,
    onTestSedentaryBreakClick: () -> Unit,
    modifier: Modifier = Modifier
) {
    var showStartTimePicker by rememberSaveable { mutableStateOf(false) }
    var showEndTimePicker by rememberSaveable { mutableStateOf(false) }

    val cleanDraft = draftSettings.sanitized()
    val isCompletelyOff = !cleanDraft.enabled && !cleanDraft.allDayEyeCare

    Column(
        modifier = modifier.fillMaxWidth(),
        verticalArrangement = Arrangement.spacedBy(14.dp)
    ) {
        // 關閉狀態醒目琥珀提示橫幅
        if (isCompletelyOff) {
            CalloutStrip(
                text = "\u25CF 目前為關閉狀態（不會觸發護眼提醒與久坐霸屏）。開啟下方「工作久坐護眼」或「全天監測亮屏護眼」即可開始守護。",
                stripeColor = SleepColors.PillWarnText,
                bgColor = SleepColors.PillWarnBg,
                borderColor = SleepColors.PillWarnBorder,
                textColor = SleepColors.PillWarnText
            )
        }

        // 遠端活動重置提示膠囊（例如電腦離座達標同步過來）
        if (workSnapshot.isRecentlyResetByRemote) {
            Surface(
                modifier = Modifier.fillMaxWidth(),
                shape = RoundedCornerShape(12.dp),
                color = SleepColors.PillActiveBg,
                border = BorderStroke(1.dp, SleepColors.PillActiveBorder)
            ) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 14.dp, vertical = 10.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    SemanticPill(
                        text = workSnapshot.remoteResetStatusText ?: "已由電腦活動重置",
                        bgColor = SleepColors.CardSurface,
                        borderColor = SleepColors.PillActiveBorder,
                        textColor = SleepColors.PillActiveText,
                        showDot = true
                    )
                    Text(
                        text = "久坐週期已同步重新計時",
                        style = MaterialTheme.typography.bodySmall,
                        color = SleepColors.PillActiveText
                    )
                }
            }
        }

        // 即時狀態總覽卡
        WorkGuardLiveStatusCard(workSnapshot = workSnapshot, draft = cleanDraft)

        // 工作時段與星期設定卡
        MidnightCard {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    text = "工作時段與亮屏護眼",
                    style = MaterialTheme.typography.titleLarge,
                    color = SleepColors.TextPrimary
                )
                SemanticPill(
                    text = "支援跨午夜",
                    bgColor = SleepColors.PillInfoBg,
                    borderColor = SleepColors.PillInfoBorder,
                    textColor = SleepColors.IceBlueLight
                )
            }

            Spacer(modifier = Modifier.height(14.dp))

            // 開關 1：啟用工作久坐護眼
            WorkToggleRow(
                title = "啟用工作久坐護眼",
                subtitle = if (cleanDraft.enabled) {
                    "工作時段內依亮屏時間執行護眼與久坐大休息"
                } else {
                    "目前關閉，不會觸發工作時段久坐霸屏"
                },
                checked = cleanDraft.enabled,
                accentColor = SleepColors.IceBlue,
                onCheckedChange = onWorkEnabledChanged
            )

            Spacer(modifier = Modifier.height(10.dp))

            // 開關 2：全天監測亮屏護眼
            WorkToggleRow(
                title = "全天監測亮屏護眼",
                subtitle = "非工作時段仍以底部懸浮條提醒護眼，但不觸發久坐大休息霸屏（本機獨立設定）",
                checked = cleanDraft.allDayEyeCare,
                accentColor = SleepColors.Lavender,
                onCheckedChange = onAllDayEyeCareChanged
            )

            Spacer(modifier = Modifier.height(16.dp))
            HorizontalDivider(color = SleepColors.Divider)
            Spacer(modifier = Modifier.height(14.dp))

            // 工作時間區間（24 小時制 TimePicker）
            Text(
                text = "工作時間區間（${cleanDraft.formatWorkWindowRange()}）",
                style = MaterialTheme.typography.titleMedium,
                color = SleepColors.TextPrimary
            )
            Spacer(modifier = Modifier.height(8.dp))
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(10.dp)
            ) {
                WorkTimeBox(
                    label = "開始時間",
                    hour = cleanDraft.workStartHour,
                    minute = cleanDraft.workStartMinute,
                    onClick = { showStartTimePicker = true },
                    modifier = Modifier.weight(1f)
                )
                WorkTimeBox(
                    label = "結束時間",
                    hour = cleanDraft.workEndHour,
                    minute = cleanDraft.workEndMinute,
                    onClick = { showEndTimePicker = true },
                    modifier = Modifier.weight(1f)
                )
            }

            Spacer(modifier = Modifier.height(14.dp))

            // 工作日選取
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    text = "啟用工作日",
                    style = MaterialTheme.typography.titleMedium,
                    color = SleepColors.TextPrimary
                )
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    WorkQuickDayButton(
                        label = "平日",
                        selected = cleanDraft.workDays == SleepSettings.WEEKDAYS,
                        onClick = onSelectWeekdays
                    )
                    WorkQuickDayButton(
                        label = "每天",
                        selected = cleanDraft.workDays == SleepSettings.EVERY_DAY,
                        onClick = onSelectEveryDay
                    )
                }
            }

            Spacer(modifier = Modifier.height(10.dp))

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                DayOfWeek.entries.forEach { day ->
                    val selected = day in cleanDraft.workDays
                    Box(
                        modifier = Modifier
                            .size(38.dp)
                            .clip(CircleShape)
                            .background(if (selected) SleepColors.IceBlue else SleepColors.InputSurface)
                            .border(
                                1.dp,
                                if (selected) SleepColors.IceBlue else SleepColors.CardBorder,
                                CircleShape
                            )
                            .clickable { onWorkDayToggled(day) },
                        contentAlignment = Alignment.Center
                    ) {
                        Text(
                            text = shortChineseDay(day),
                            style = MaterialTheme.typography.labelLarge,
                            color = if (selected) SleepColors.BgMidnight else SleepColors.TextSecondary
                        )
                    }
                }
            }

            if (cleanDraft.enabled && cleanDraft.workDays.isEmpty()) {
                Spacer(modifier = Modifier.height(10.dp))
                CalloutStrip(
                    text = "尚未勾選任何工作日，久坐大休息排程不會自動觸發。",
                    stripeColor = SleepColors.PillWarnText,
                    bgColor = SleepColors.PillWarnBg,
                    borderColor = SleepColors.PillWarnBorder,
                    textColor = SleepColors.PillWarnText
                )
            }
        }

        // 護眼與久坐節奏卡
        MidnightCard {
            Text(
                text = "護眼與久坐節奏",
                style = MaterialTheme.typography.titleLarge,
                color = SleepColors.TextPrimary
            )
            Spacer(modifier = Modifier.height(6.dp))
            Text(
                text = "久坐週期恆為護眼間隔的整數倍，節奏清爽不打斷心流",
                style = MaterialTheme.typography.bodySmall,
                color = SleepColors.TextSecondary
            )

            Spacer(modifier = Modifier.height(12.dp))

            FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                WorkPresetChip(
                    label = "均衡 25/×2",
                    selected = matchesPreset(cleanDraft, SedentaryPreset.FlowBalanced),
                    onClick = { onPresetSelected(SedentaryPreset.FlowBalanced) }
                )
                WorkPresetChip(
                    label = "嚴格 20/×3",
                    selected = matchesPreset(cleanDraft, SedentaryPreset.StrictHealth),
                    onClick = { onPresetSelected(SedentaryPreset.StrictHealth) }
                )
                WorkPresetChip(
                    label = "深度 50/×1",
                    selected = matchesPreset(cleanDraft, SedentaryPreset.DeepFlow),
                    onClick = { onPresetSelected(SedentaryPreset.DeepFlow) }
                )
            }

            Spacer(modifier = Modifier.height(14.dp))

            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                NumericStepperRow(
                    label = "護眼間隔",
                    valueText = "${cleanDraft.eyeIntervalMinutes} 分鐘",
                    rangeHint = "10–120 分鐘",
                    onDecrement = { onEyeIntervalChanged(cleanDraft.eyeIntervalMinutes - 5) },
                    onIncrement = { onEyeIntervalChanged(cleanDraft.eyeIntervalMinutes + 5) },
                    canDecrement = cleanDraft.eyeIntervalMinutes > WorkGuardSettings.MIN_EYE_INTERVAL_MINUTES,
                    canIncrement = cleanDraft.eyeIntervalMinutes < WorkGuardSettings.MAX_EYE_INTERVAL_MINUTES
                )
                NumericStepperRow(
                    label = "護眼休息時長",
                    valueText = "${cleanDraft.eyeDurationSeconds} 秒",
                    rangeHint = "15–180 秒",
                    onDecrement = { onEyeDurationChanged(cleanDraft.eyeDurationSeconds - 5) },
                    onIncrement = { onEyeDurationChanged(cleanDraft.eyeDurationSeconds + 5) },
                    canDecrement = cleanDraft.eyeDurationSeconds > WorkGuardSettings.MIN_EYE_DURATION_SECONDS,
                    canIncrement = cleanDraft.eyeDurationSeconds < WorkGuardSettings.MAX_EYE_DURATION_SECONDS
                )
                NumericStepperRow(
                    label = "久坐週期倍率",
                    valueText = "×${cleanDraft.sedentaryMultiplier}",
                    rangeHint = "每 ${cleanDraft.sedentaryIntervalMinutes()} 分鐘大休息",
                    onDecrement = { onSedentaryMultiplierChanged(cleanDraft.sedentaryMultiplier - 1) },
                    onIncrement = { onSedentaryMultiplierChanged(cleanDraft.sedentaryMultiplier + 1) },
                    canDecrement = cleanDraft.sedentaryMultiplier > WorkGuardSettings.MIN_SEDENTARY_MULTIPLIER,
                    canIncrement = cleanDraft.sedentaryMultiplier < WorkGuardSettings.MAX_SEDENTARY_MULTIPLIER
                )
                NumericStepperRow(
                    label = "久坐大休息時長",
                    valueText = "${cleanDraft.sedentaryBreakMinutes} 分鐘",
                    rangeHint = "1–30 分鐘",
                    onDecrement = { onSedentaryBreakMinutesChanged(cleanDraft.sedentaryBreakMinutes - 1) },
                    onIncrement = { onSedentaryBreakMinutesChanged(cleanDraft.sedentaryBreakMinutes + 1) },
                    canDecrement = cleanDraft.sedentaryBreakMinutes > WorkGuardSettings.MIN_SEDENTARY_BREAK_MINUTES,
                    canIncrement = cleanDraft.sedentaryBreakMinutes < WorkGuardSettings.MAX_SEDENTARY_BREAK_MINUTES
                )
            }

            Spacer(modifier = Modifier.height(12.dp))

            CalloutStrip(
                text = "\u25C9 ${cleanDraft.formatRhythmSummary()}（久坐前 30 秒發出靜音預告；人休息、背景下載與音樂不停工）"
            )
        }

        // 低耗電移動偵測與隱私設定卡
        MidnightCard {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    text = "移動偵測與隱私",
                    style = MaterialTheme.typography.titleLarge,
                    color = SleepColors.TextPrimary
                )
                SemanticPill(
                    text = "本機獨立",
                    bgColor = SleepColors.PillInfoBg,
                    borderColor = SleepColors.PillInfoBorder,
                    textColor = SleepColors.LavenderLight
                )
            }
            Spacer(modifier = Modifier.height(6.dp))
            Text(
                text = "偵測起身走動達門檻後自動重置久坐計時；以下感測器開關與門檻絕不同步至其他裝置。",
                style = MaterialTheme.typography.bodySmall,
                color = SleepColors.TextSecondary
            )

            Spacer(modifier = Modifier.height(14.dp))

            // 1. 低耗電硬體計步（主偵測）
            val stepBadgeText = when {
                !cleanDraft.stepDetectionEnabled -> "已關閉"
                !sensorStatus.stepSensorAvailable -> "裝置無計步感測器"
                !sensorStatus.stepPermissionGranted -> "待授權身體活動"
                sensorStatus.stepTrackingActive -> "監測中"
                else -> "待命中"
            }
            val stepBadgeColors = when {
                !cleanDraft.stepDetectionEnabled -> Triple(SleepColors.InputSurface, SleepColors.CardBorder, SleepColors.TextMuted)
                !sensorStatus.stepSensorAvailable || !sensorStatus.stepPermissionGranted ->
                    Triple(SleepColors.PillWarnBg, SleepColors.PillWarnBorder, SleepColors.PillWarnText)
                else -> Triple(SleepColors.PillActiveBg, SleepColors.PillActiveBorder, SleepColors.PillActiveText)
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
                        .padding(horizontal = 14.dp, vertical = 12.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(8.dp)
                            ) {
                                Text(
                                    text = "室內低耗電計步",
                                    style = MaterialTheme.typography.titleMedium,
                                    color = SleepColors.TextPrimary
                                )
                                SemanticPill(
                                    text = stepBadgeText,
                                    bgColor = stepBadgeColors.first,
                                    borderColor = stepBadgeColors.second,
                                    textColor = stepBadgeColors.third
                                )
                            }
                            Spacer(modifier = Modifier.height(2.dp))
                            Text(
                                text = "使用硬體計步晶片批次上報（預設 30 步自動重置久坐）",
                                style = MaterialTheme.typography.bodySmall,
                                color = SleepColors.TextSecondary
                            )
                        }
                        Spacer(modifier = Modifier.width(8.dp))
                        Switch(
                            checked = cleanDraft.stepDetectionEnabled,
                            onCheckedChange = onStepDetectionToggleRequested,
                            colors = midnightSwitchColors(SleepColors.IceBlue)
                        )
                    }

                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Text(
                            text = "重置步數門檻（15–100 步）",
                            style = MaterialTheme.typography.bodySmall,
                            color = SleepColors.TextSecondary
                        )
                        Text(
                            text = "${cleanDraft.stepThreshold} 步",
                            style = MaterialTheme.typography.labelLarge.copy(
                                fontFamily = FontFamily.Monospace,
                                fontFeatureSettings = "tnum"
                            ),
                            color = SleepColors.IceBlueLight
                        )
                    }
                    Slider(
                        value = cleanDraft.stepThreshold.toFloat(),
                        onValueChange = { raw ->
                            onStepThresholdChanged(
                                raw.roundToInt().coerceIn(
                                    WorkGuardSettings.MIN_STEP_THRESHOLD,
                                    WorkGuardSettings.MAX_STEP_THRESHOLD
                                )
                            )
                        },
                        enabled = cleanDraft.stepDetectionEnabled,
                        valueRange = WorkGuardSettings.MIN_STEP_THRESHOLD.toFloat()..
                            WorkGuardSettings.MAX_STEP_THRESHOLD.toFloat(),
                        colors = SliderDefaults.colors(
                            thumbColor = SleepColors.IceBlue,
                            activeTrackColor = SleepColors.IceBlue,
                            inactiveTrackColor = SleepColors.CardBorder
                        )
                    )
                }
            }

            Spacer(modifier = Modifier.height(10.dp))

            // 2. 選配約略定位移動（預設關閉）
            val locBadgeText = when {
                !cleanDraft.locationMoveEnabled -> "預設關閉"
                !sensorStatus.locationPermissionGranted -> "待授權約略定位"
                sensorStatus.locationTrackingActive -> "監測中"
                else -> "待命中"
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
                        .padding(horizontal = 14.dp, vertical = 12.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(8.dp)
                            ) {
                                Text(
                                    text = "選配：約略定位移動偵測",
                                    style = MaterialTheme.typography.titleMedium,
                                    color = SleepColors.TextPrimary
                                )
                                SemanticPill(
                                    text = locBadgeText,
                                    bgColor = if (cleanDraft.locationMoveEnabled) SleepColors.PillInfoBg else SleepColors.CardSurface,
                                    borderColor = if (cleanDraft.locationMoveEnabled) SleepColors.PillInfoBorder else SleepColors.CardBorder,
                                    textColor = if (cleanDraft.locationMoveEnabled) SleepColors.IceBlueLight else SleepColors.TextMuted
                                )
                            }
                            Spacer(modifier = Modifier.height(2.dp))
                            Text(
                                text = "預設關閉。僅在開啟時才會請求「約略位置」權限，移動達 50 公尺以上即重置久坐。",
                                style = MaterialTheme.typography.bodySmall,
                                color = SleepColors.TextSecondary
                            )
                        }
                        Spacer(modifier = Modifier.width(8.dp))
                        Switch(
                            checked = cleanDraft.locationMoveEnabled,
                            onCheckedChange = onLocationMoveToggleRequested,
                            colors = midnightSwitchColors(SleepColors.IceBlue)
                        )
                    }

                    CalloutStrip(
                        text = "隱私承諾：僅使用低耗電網路定位，不啟用精確衛星定位；在記憶體內比對移動距離 ≥ 50 公尺後立即丟棄座標，絕不落地儲存亦絕不上傳。",
                        stripeColor = SleepColors.Lavender,
                        bgColor = SleepColors.PillInfoBg.copy(alpha = 0.65f),
                        borderColor = SleepColors.PillInfoBorder,
                        textColor = SleepColors.TextSecondary
                    )
                }
            }

            Spacer(modifier = Modifier.height(14.dp))

            if (hasUnsavedChanges) {
                Text(
                    text = "● 有尚未儲存的護眼與久坐設定變更",
                    style = MaterialTheme.typography.bodySmall.copy(fontWeight = FontWeight.SemiBold),
                    color = SleepColors.PillWarnText,
                    modifier = Modifier.padding(bottom = 8.dp)
                )
            }

            Button(
                onClick = onSaveClick,
                enabled = !isSaving,
                modifier = Modifier
                    .fillMaxWidth()
                    .height(48.dp),
                shape = RoundedCornerShape(12.dp),
                colors = ButtonDefaults.buttonColors(
                    containerColor = SleepColors.IceBlue,
                    contentColor = SleepColors.BgMidnight
                )
            ) {
                Text(
                    text = if (isSaving) "儲存中…" else "儲存護眼與久坐設定",
                    style = MaterialTheme.typography.labelLarge.copy(fontWeight = FontWeight.Bold)
                )
            }
        }

        // 護眼提示條預覽與 15 秒久坐霸屏安全測試卡
        MidnightCard(borderColor = SleepColors.PillWarnBorder) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    text = "即時預覽與安全測試",
                    style = MaterialTheme.typography.titleLarge,
                    color = SleepColors.TextPrimary
                )
                SemanticPill(
                    text = "不搶焦點",
                    bgColor = SleepColors.PillWarnBg,
                    borderColor = SleepColors.PillWarnBorder,
                    textColor = SleepColors.PillWarnText,
                    showDot = true
                )
            }
            Spacer(modifier = Modifier.height(6.dp))
            Text(
                text = "隨時驗證底部護眼懸浮條樣式，以及久坐大休息的長按 3 秒緊急解鎖（背景程式照常運行、絕不靜音）。",
                style = MaterialTheme.typography.bodySmall,
                color = SleepColors.TextSecondary
            )
            Spacer(modifier = Modifier.height(14.dp))
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(10.dp)
            ) {
                OutlinedButton(
                    onClick = onPreviewEyeCareClick,
                    modifier = Modifier.weight(1f),
                    shape = RoundedCornerShape(12.dp),
                    border = BorderStroke(1.dp, SleepColors.IceBlue.copy(alpha = 0.7f)),
                    colors = ButtonDefaults.outlinedButtonColors(
                        containerColor = SleepColors.InputSurface,
                        contentColor = SleepColors.IceBlueLight
                    ),
                    contentPadding = PaddingValues(horizontal = 10.dp, vertical = 12.dp)
                ) {
                    Text(
                        text = "\u25C9 預覽護眼條",
                        style = MaterialTheme.typography.labelMedium,
                        maxLines = 1,
                        softWrap = false
                    )
                }
                Button(
                    onClick = onTestSedentaryBreakClick,
                    modifier = Modifier.weight(1f),
                    shape = RoundedCornerShape(12.dp),
                    colors = ButtonDefaults.buttonColors(
                        containerColor = SleepColors.PillWarnText,
                        contentColor = SleepColors.OnAmber
                    ),
                    contentPadding = PaddingValues(horizontal = 10.dp, vertical = 12.dp)
                ) {
                    Text(
                        text = "\u25C6 測試 15s 久坐",
                        style = MaterialTheme.typography.labelMedium.copy(fontWeight = FontWeight.Bold),
                        maxLines = 1,
                        softWrap = false
                    )
                }
            }
        }
    }

    if (showStartTimePicker) {
        WorkTimePickerDialog(
            title = "選擇工作開始時間",
            initialHour = cleanDraft.workStartHour,
            initialMinute = cleanDraft.workStartMinute,
            onDismiss = { showStartTimePicker = false },
            onConfirm = { h, m ->
                onWorkStartTimeChanged(h, m)
                showStartTimePicker = false
            }
        )
    }

    if (showEndTimePicker) {
        WorkTimePickerDialog(
            title = "選擇工作結束時間",
            initialHour = cleanDraft.workEndHour,
            initialMinute = cleanDraft.workEndMinute,
            onDismiss = { showEndTimePicker = false },
            onConfirm = { h, m ->
                onWorkEndTimeChanged(h, m)
                showEndTimePicker = false
            }
        )
    }
}

@Composable
private fun WorkGuardLiveStatusCard(
    workSnapshot: WorkGuardSnapshot,
    draft: WorkGuardSettings
) {
    val (label, bg, border, fg) = when (workSnapshot.state) {
        WorkGuardState.Disabled -> Quad("已關閉", SleepColors.PillWarnBg, SleepColors.PillWarnBorder, SleepColors.PillWarnText)
        WorkGuardState.OutsideWorkHours -> Quad("非工作時段", SleepColors.PillInfoBg, SleepColors.PillInfoBorder, SleepColors.TextSecondary)
        WorkGuardState.Working -> Quad("亮屏監測中", SleepColors.PillActiveBg, SleepColors.PillActiveBorder, SleepColors.PillActiveText)
        WorkGuardState.EyeCareBanner -> Quad("護眼微休息中", SleepColors.PillInfoBg, SleepColors.PillInfoBorder, SleepColors.IceBlueLight)
        WorkGuardState.PreBreakWarning -> Quad("久坐大休息預告", SleepColors.PillWarnBg, SleepColors.PillWarnBorder, SleepColors.PillWarnText)
        WorkGuardState.SedentaryBreakLock -> Quad("久坐大休息中", SleepColors.PillLockBg, SleepColors.PillLockBorder, SleepColors.PillLockText)
        WorkGuardState.PreviewEyeCare -> Quad("護眼條預覽中", SleepColors.PillInfoBg, SleepColors.PillInfoBorder, SleepColors.IceBlueLight)
        WorkGuardState.TestSedentaryBreak -> Quad("久坐測試中", SleepColors.PillWarnBg, SleepColors.PillWarnBorder, SleepColors.PillWarnText)
        WorkGuardState.YieldedToNightLock -> Quad("已讓位給夜間鎖", SleepColors.PillInfoBg, SleepColors.PillInfoBorder, SleepColors.LavenderLight)
    }

    MidnightCard(containerColor = SleepColors.CardElevated, borderColor = SleepColors.CardBorderAccent) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically
        ) {
            Text(
                text = "護眼與久坐即時狀態",
                style = MaterialTheme.typography.titleMedium,
                color = SleepColors.TextPrimary
            )
            SemanticPill(
                text = label,
                bgColor = bg,
                borderColor = border,
                textColor = fg,
                showDot = true
            )
        }
        Spacer(modifier = Modifier.height(10.dp))
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(10.dp)
        ) {
            StatusMiniMetric(
                label = if (workSnapshot.isNextCycleSedentaryBreak) "距下次久坐大休息" else "距下次護眼微休息",
                value = if (workSnapshot.state == WorkGuardState.Working ||
                    workSnapshot.state == WorkGuardState.PreBreakWarning
                ) {
                    CountdownFormatter.formatHms(workSnapshot.timeUntilNextCycle)
                } else {
                    "--:--:--"
                },
                modifier = Modifier.weight(1f)
            )
            StatusMiniMetric(
                label = "目前設定節奏",
                value = "${draft.eyeIntervalMinutes}m / ×${draft.sedentaryMultiplier}",
                modifier = Modifier.weight(1f)
            )
        }
    }
}

private data class Quad<A, B, C, D>(val first: A, val second: B, val third: C, val fourth: D)

@Composable
private fun StatusMiniMetric(
    label: String,
    value: String,
    modifier: Modifier = Modifier
) {
    Surface(
        modifier = modifier,
        shape = RoundedCornerShape(10.dp),
        color = SleepColors.InputSurface,
        border = BorderStroke(1.dp, SleepColors.CardBorder)
    ) {
        Column(modifier = Modifier.padding(horizontal = 12.dp, vertical = 10.dp)) {
            Text(
                text = label,
                style = MaterialTheme.typography.bodySmall,
                color = SleepColors.TextMuted,
                maxLines = 1
            )
            Spacer(modifier = Modifier.height(3.dp))
            Text(
                text = value,
                style = MaterialTheme.typography.titleMedium.copy(
                    fontFamily = FontFamily.Monospace,
                    fontFeatureSettings = "tnum",
                    fontWeight = FontWeight.Bold
                ),
                color = SleepColors.IceBlueLight
            )
        }
    }
}

@Composable
private fun WorkToggleRow(
    title: String,
    subtitle: String,
    checked: Boolean,
    accentColor: androidx.compose.ui.graphics.Color,
    onCheckedChange: (Boolean) -> Unit
) {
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
                    text = title,
                    style = MaterialTheme.typography.titleMedium,
                    color = SleepColors.TextPrimary
                )
                Spacer(modifier = Modifier.height(2.dp))
                Text(
                    text = subtitle,
                    style = MaterialTheme.typography.bodySmall,
                    color = SleepColors.TextSecondary
                )
            }
            Spacer(modifier = Modifier.width(12.dp))
            Switch(
                checked = checked,
                onCheckedChange = onCheckedChange,
                colors = midnightSwitchColors(accentColor)
            )
        }
    }
}

@Composable
private fun WorkTimeBox(
    label: String,
    hour: Int,
    minute: Int,
    onClick: () -> Unit,
    modifier: Modifier = Modifier
) {
    val text = String.format(Locale.US, "%02d:%02d", hour.coerceIn(0, 23), minute.coerceIn(0, 59))
    Surface(
        modifier = modifier
            .clip(RoundedCornerShape(12.dp))
            .clickable(onClick = onClick),
        shape = RoundedCornerShape(12.dp),
        color = SleepColors.InputSurface,
        border = BorderStroke(1.dp, SleepColors.CardBorder)
    ) {
        Column(modifier = Modifier.padding(horizontal = 14.dp, vertical = 12.dp)) {
            Text(
                text = label,
                style = MaterialTheme.typography.bodySmall,
                color = SleepColors.TextSecondary
            )
            Spacer(modifier = Modifier.height(2.dp))
            Text(
                text = text,
                style = MaterialTheme.typography.headlineSmall.copy(
                    fontFamily = FontFamily.Monospace,
                    fontFeatureSettings = "tnum"
                ),
                color = SleepColors.IceBlueLight
            )
        }
    }
}

@Composable
private fun WorkQuickDayButton(
    label: String,
    selected: Boolean,
    onClick: () -> Unit
) {
    OutlinedButton(
        onClick = onClick,
        shape = RoundedCornerShape(8.dp),
        border = BorderStroke(
            1.dp,
            if (selected) SleepColors.IceBlue else SleepColors.CardBorder
        ),
        colors = ButtonDefaults.outlinedButtonColors(
            containerColor = if (selected) SleepColors.PillInfoBg else SleepColors.InputSurface,
            contentColor = if (selected) SleepColors.IceBlueLight else SleepColors.TextSecondary
        ),
        contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp)
    ) {
        Text(text = label, style = MaterialTheme.typography.labelMedium)
    }
}

@Composable
private fun WorkPresetChip(
    label: String,
    selected: Boolean,
    onClick: () -> Unit
) {
    FilterChip(
        selected = selected,
        onClick = onClick,
        label = {
            Text(
                text = label,
                style = MaterialTheme.typography.labelMedium.copy(
                    fontFamily = FontFamily.Monospace,
                    fontFeatureSettings = "tnum"
                )
            )
        },
        colors = FilterChipDefaults.filterChipColors(
            containerColor = SleepColors.InputSurface,
            labelColor = SleepColors.TextSecondary,
            selectedContainerColor = SleepColors.PillInfoBg,
            selectedLabelColor = SleepColors.IceBlueLight
        ),
        border = FilterChipDefaults.filterChipBorder(
            enabled = true,
            selected = selected,
            borderColor = SleepColors.CardBorder,
            selectedBorderColor = SleepColors.IceBlue
        )
    )
}

@Composable
private fun NumericStepperRow(
    label: String,
    valueText: String,
    rangeHint: String,
    onDecrement: () -> Unit,
    onIncrement: () -> Unit,
    canDecrement: Boolean,
    canIncrement: Boolean
) {
    Surface(
        modifier = Modifier.fillMaxWidth(),
        shape = RoundedCornerShape(12.dp),
        color = SleepColors.InputSurface,
        border = BorderStroke(1.dp, SleepColors.CardBorder)
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 14.dp, vertical = 10.dp),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically
        ) {
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = label,
                    style = MaterialTheme.typography.titleMedium,
                    color = SleepColors.TextPrimary
                )
                Text(
                    text = rangeHint,
                    style = MaterialTheme.typography.bodySmall,
                    color = SleepColors.TextMuted
                )
            }
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                StepperButton(text = "−", enabled = canDecrement, onClick = onDecrement)
                Text(
                    text = valueText,
                    style = MaterialTheme.typography.labelLarge.copy(
                        fontFamily = FontFamily.Monospace,
                        fontFeatureSettings = "tnum",
                        fontSize = 14.sp
                    ),
                    color = SleepColors.IceBlueLight
                )
                StepperButton(text = "+", enabled = canIncrement, onClick = onIncrement)
            }
        }
    }
}

@Composable
private fun StepperButton(
    text: String,
    enabled: Boolean,
    onClick: () -> Unit
) {
    Surface(
        modifier = Modifier
            .size(34.dp)
            .clip(RoundedCornerShape(8.dp))
            .clickable(enabled = enabled, onClick = onClick),
        shape = RoundedCornerShape(8.dp),
        color = if (enabled) SleepColors.CardElevated else SleepColors.CardSurface,
        border = BorderStroke(1.dp, if (enabled) SleepColors.CardBorderAccent else SleepColors.Divider)
    ) {
        Box(contentAlignment = Alignment.Center) {
            Text(
                text = text,
                color = if (enabled) SleepColors.TextPrimary else SleepColors.TextMuted,
                fontSize = 18.sp,
                fontWeight = FontWeight.Bold
            )
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun WorkTimePickerDialog(
    title: String,
    initialHour: Int,
    initialMinute: Int,
    onDismiss: () -> Unit,
    onConfirm: (Int, Int) -> Unit
) {
    val state = rememberTimePickerState(
        initialHour = initialHour.coerceIn(0, 23),
        initialMinute = initialMinute.coerceIn(0, 59),
        is24Hour = true
    )

    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = SleepColors.CardSurface,
        titleContentColor = SleepColors.TextPrimary,
        textContentColor = SleepColors.TextPrimary,
        title = { Text(text = title, style = MaterialTheme.typography.titleLarge) },
        text = {
            Box(modifier = Modifier.fillMaxWidth(), contentAlignment = Alignment.Center) {
                TimePicker(
                    state = state,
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
            TextButton(onClick = onDismiss) {
                Text("取消", color = SleepColors.TextSecondary)
            }
        },
        confirmButton = {
            Button(
                onClick = { onConfirm(state.hour, state.minute) },
                colors = ButtonDefaults.buttonColors(
                    containerColor = SleepColors.IceBlue,
                    contentColor = SleepColors.BgMidnight
                )
            ) {
                Text("確定", fontWeight = FontWeight.Bold)
            }
        }
    )
}

@Composable
internal fun midnightSwitchColors(checkedTrack: androidx.compose.ui.graphics.Color) =
    SwitchDefaults.colors(
        checkedThumbColor = SleepColors.BgMidnight,
        checkedTrackColor = checkedTrack,
        uncheckedThumbColor = SleepColors.TextSecondary,
        uncheckedTrackColor = SleepColors.CardSurface,
        uncheckedBorderColor = SleepColors.CardBorder
    )

private fun matchesPreset(settings: WorkGuardSettings, preset: SedentaryPreset): Boolean {
    return settings.eyeIntervalMinutes == preset.eyeIntervalMinutes &&
        settings.eyeDurationSeconds == preset.eyeDurationSeconds &&
        settings.sedentaryMultiplier == preset.sedentaryMultiplier &&
        settings.sedentaryBreakMinutes == preset.sedentaryBreakMinutes
}

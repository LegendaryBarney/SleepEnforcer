package com.sleepenforcer.android.ui.components

import androidx.compose.foundation.BorderStroke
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
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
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
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.sleepenforcer.android.ui.theme.SleepColors
import com.sleepenforcer.android.work.WorkSensorStatus
import com.sleepenforcer.domain.CountdownFormatter
import com.sleepenforcer.domain.work.DailyHealthStats
import com.sleepenforcer.domain.work.SedentaryPreset
import com.sleepenforcer.domain.work.WorkGuardSettings
import com.sleepenforcer.domain.work.WorkGuardSnapshot
import com.sleepenforcer.domain.work.WorkGuardState
import kotlin.math.roundToInt

/**
 * 分頁 2：全自動亮屏護眼與久坐守護（v1.4.0 收折瘦身＋雙 HP 血條，對齊 design.md §7.1）。
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun WorkGuardTab(
    draftSettings: WorkGuardSettings,
    hasUnsavedChanges: Boolean,
    isSaving: Boolean,
    workSnapshot: WorkGuardSnapshot,
    sensorStatus: WorkSensorStatus,
    healthStats: DailyHealthStats,
    onWorkEnabledChanged: (Boolean) -> Unit,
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
    var detailsExpanded by rememberSaveable { mutableStateOf(false) }

    val cleanDraft = draftSettings.sanitized()
    val isCompletelyOff = !cleanDraft.enabled

    Column(
        modifier = modifier.fillMaxWidth(),
        verticalArrangement = Arrangement.spacedBy(14.dp)
    ) {
        // 關閉狀態醒目琥珀提示橫幅
        if (isCompletelyOff) {
            CalloutStrip(
                text = "\u25CF 目前為關閉狀態（不會觸發護眼提醒與久坐霸屏）。開啟下方「啟用久坐與護眼守護」即可自動偵測使用並開始計時。",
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

        // 總開關與精簡即時狀態卡
        WorkGuardLiveStatusCard(
            workSnapshot = workSnapshot,
            draft = cleanDraft,
            onWorkEnabledChanged = onWorkEnabledChanged
        )

        // 雙 HP 遊戲血條獎勵卡片
        HealthBarCard(stats = healthStats)

        // 快速節奏＋預覽測試＋預設收折細節＋儲存卡
        MidnightCard {
            Text(
                text = "護眼與久坐節奏",
                style = MaterialTheme.typography.titleMedium,
                color = SleepColors.TextPrimary
            )
            Spacer(modifier = Modifier.height(10.dp))

            FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                WorkPresetChip(
                    label = "心流平衡 (25/×2)",
                    selected = matchesPreset(cleanDraft, SedentaryPreset.FlowBalanced),
                    onClick = { onPresetSelected(SedentaryPreset.FlowBalanced) }
                )
                WorkPresetChip(
                    label = "嚴格衛教 (20/×3)",
                    selected = matchesPreset(cleanDraft, SedentaryPreset.StrictHealth),
                    onClick = { onPresetSelected(SedentaryPreset.StrictHealth) }
                )
                WorkPresetChip(
                    label = "深度心流 (50/×1)",
                    selected = matchesPreset(cleanDraft, SedentaryPreset.DeepFlow),
                    onClick = { onPresetSelected(SedentaryPreset.DeepFlow) }
                )
            }

            Spacer(modifier = Modifier.height(10.dp))

            CalloutStrip(
                text = "\u25C9 ${cleanDraft.formatRhythmSummary()}"
            )

            Spacer(modifier = Modifier.height(12.dp))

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
                    contentPadding = PaddingValues(horizontal = 10.dp, vertical = 11.dp)
                ) {
                    Text(
                        text = "\u25C9 預覽護眼條 (10s)",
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
                    contentPadding = PaddingValues(horizontal = 10.dp, vertical = 11.dp)
                ) {
                    Text(
                        text = "\u25C6 測試久坐霸屏 (15s)",
                        style = MaterialTheme.typography.labelMedium.copy(fontWeight = FontWeight.Bold),
                        maxLines = 1,
                        softWrap = false
                    )
                }
            }

            Spacer(modifier = Modifier.height(14.dp))

            // 預設收折區：自訂間隔、時長與偵測細節
            CollapsibleSection(
                title = "自訂間隔、時長與偵測細節",
                expanded = detailsExpanded,
                onToggle = { detailsExpanded = !detailsExpanded }
            ) {
                Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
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

                    CalloutStrip(
                        text = "自動停止待機：關屏或鎖定連續達「護眼休息時長（${cleanDraft.eyeDurationSeconds} 秒）」即自動停止並歸零護眼計時；達「久坐大休息時長（${cleanDraft.sedentaryBreakMinutes} 分鐘）」一併重置久坐並進入待機，重新亮屏解鎖後自動起算。人休息、背景下載與音樂不停工。"
                    )

                    HorizontalDivider(color = SleepColors.Divider)

                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Text(
                            text = "移動偵測與隱私",
                            style = MaterialTheme.typography.titleMedium,
                            color = SleepColors.TextPrimary
                        )
                        SemanticPill(
                            text = "本機獨立",
                            bgColor = SleepColors.PillInfoBg,
                            borderColor = SleepColors.PillInfoBorder,
                            textColor = SleepColors.LavenderLight
                        )
                    }

                    // 1. 室內低耗電計步
                    val stepBadgeText = when {
                        !cleanDraft.stepDetectionEnabled -> "已關閉"
                        !sensorStatus.stepSensorAvailable -> "裝置無計步感測器"
                        !sensorStatus.stepPermissionGranted -> "待授權身體活動"
                        sensorStatus.stepTrackingActive -> "監測中"
                        else -> "待命中"
                    }
                    val stepBadgeColors = when {
                        !cleanDraft.stepDetectionEnabled ->
                            Triple(SleepColors.InputSurface, SleepColors.CardBorder, SleepColors.TextMuted)
                        !sensorStatus.stepSensorAvailable || !sensorStatus.stepPermissionGranted ->
                            Triple(SleepColors.PillWarnBg, SleepColors.PillWarnBorder, SleepColors.PillWarnText)
                        else ->
                            Triple(SleepColors.PillActiveBg, SleepColors.PillActiveBorder, SleepColors.PillActiveText)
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
                                        text = "使用硬體計步晶片批次上報（達標自動重置久坐）",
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
                                            bgColor = if (cleanDraft.locationMoveEnabled) {
                                                SleepColors.PillInfoBg
                                            } else {
                                                SleepColors.CardSurface
                                            },
                                            borderColor = if (cleanDraft.locationMoveEnabled) {
                                                SleepColors.PillInfoBorder
                                            } else {
                                                SleepColors.CardBorder
                                            },
                                            textColor = if (cleanDraft.locationMoveEnabled) {
                                                SleepColors.IceBlueLight
                                            } else {
                                                SleepColors.TextMuted
                                            }
                                        )
                                    }
                                    Spacer(modifier = Modifier.height(2.dp))
                                    Text(
                                        text = "僅在開啟時請求「約略位置」權限，移動達 50 公尺以上重置久坐",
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
                }
            }

            if (hasUnsavedChanges) {
                Spacer(modifier = Modifier.height(10.dp))
                Text(
                    text = "\u25CF 有尚未儲存的護眼與久坐設定變更",
                    style = MaterialTheme.typography.bodySmall.copy(fontWeight = FontWeight.SemiBold),
                    color = SleepColors.PillWarnText
                )
            }

            Spacer(modifier = Modifier.height(12.dp))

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
    }
}

@Composable
private fun WorkGuardLiveStatusCard(
    workSnapshot: WorkGuardSnapshot,
    draft: WorkGuardSettings,
    onWorkEnabledChanged: (Boolean) -> Unit
) {
    val (label, bg, border, fg) = when (workSnapshot.state) {
        WorkGuardState.Disabled ->
            Quad("已關閉", SleepColors.PillWarnBg, SleepColors.PillWarnBorder, SleepColors.PillWarnText)
        WorkGuardState.Working -> if (workSnapshot.isScreenOffResting) {
            Quad("待機中", SleepColors.PillInfoBg, SleepColors.PillInfoBorder, SleepColors.TextSecondary)
        } else {
            Quad("亮屏監測中", SleepColors.PillActiveBg, SleepColors.PillActiveBorder, SleepColors.PillActiveText)
        }
        WorkGuardState.EyeCareBanner ->
            Quad("護眼微休息中", SleepColors.PillInfoBg, SleepColors.PillInfoBorder, SleepColors.IceBlueLight)
        WorkGuardState.PreBreakWarning ->
            Quad("久坐大休息預告", SleepColors.PillWarnBg, SleepColors.PillWarnBorder, SleepColors.PillWarnText)
        WorkGuardState.SedentaryBreakLock ->
            Quad("久坐大休息中", SleepColors.PillLockBg, SleepColors.PillLockBorder, SleepColors.PillLockText)
        WorkGuardState.PreviewEyeCare ->
            Quad("護眼條預覽中", SleepColors.PillInfoBg, SleepColors.PillInfoBorder, SleepColors.IceBlueLight)
        WorkGuardState.TestSedentaryBreak ->
            Quad("久坐測試中", SleepColors.PillWarnBg, SleepColors.PillWarnBorder, SleepColors.PillWarnText)
        WorkGuardState.YieldedToNightLock ->
            Quad("已讓位給夜間鎖", SleepColors.PillInfoBg, SleepColors.PillInfoBorder, SleepColors.LavenderLight)
        else ->
            Quad("待機中", SleepColors.PillInfoBg, SleepColors.PillInfoBorder, SleepColors.TextSecondary)
    }

    MidnightCard(containerColor = SleepColors.CardElevated, borderColor = SleepColors.CardBorderAccent) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically
        ) {
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = "啟用久坐與護眼守護",
                    style = MaterialTheme.typography.titleMedium,
                    color = SleepColors.TextPrimary
                )
                Spacer(modifier = Modifier.height(2.dp))
                Text(
                    text = "偵測到使用自動起算，無需工作時段",
                    style = MaterialTheme.typography.bodySmall,
                    color = SleepColors.TextSecondary
                )
            }
            Spacer(modifier = Modifier.width(10.dp))
            Switch(
                checked = draft.enabled,
                onCheckedChange = onWorkEnabledChanged,
                colors = midnightSwitchColors(SleepColors.IceBlue)
            )
        }

        Spacer(modifier = Modifier.height(10.dp))
        HorizontalDivider(color = SleepColors.Divider)
        Spacer(modifier = Modifier.height(10.dp))

        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically
        ) {
            Text(
                text = "即時狀態",
                style = MaterialTheme.typography.bodySmall,
                color = SleepColors.TextSecondary
            )
            SemanticPill(
                text = label,
                bgColor = bg,
                borderColor = border,
                textColor = fg,
                showDot = true
            )
        }
        Spacer(modifier = Modifier.height(8.dp))
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(10.dp)
        ) {
            StatusMiniMetric(
                label = if (workSnapshot.isNextCycleSedentaryBreak) "距下次久坐大休息" else "距下次護眼微休息",
                value = if ((workSnapshot.state == WorkGuardState.Working && !workSnapshot.isScreenOffResting) ||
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

@Composable
internal fun midnightSwitchColors(checkedTrack: Color) =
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

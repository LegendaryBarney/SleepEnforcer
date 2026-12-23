package com.sleepenforcer.android.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.sleepenforcer.android.engine.LockRuntimeSnapshot
import com.sleepenforcer.android.ui.theme.SleepColors
import com.sleepenforcer.domain.CountdownFormatter
import com.sleepenforcer.domain.SleepGuardState
import com.sleepenforcer.domain.SleepSettings
import java.time.DayOfWeek
import java.time.LocalDateTime
import java.util.Locale

private data class HeroStatusDisplay(
    val badgeText: String,
    val badgeBg: Color,
    val badgeBorder: Color,
    val badgeTextColor: Color,
    val windowText: String,
    val countdownHeadline: String,
    val detailHint: String?
)

/**
 * 精簡午夜質感狀態總覽卡（對標 design.md §3.3 D 與 ig-card-1.png）：
 * 品牌膠囊 `● SleepEnforcer` ＋ 語意狀態膠囊 ＋ 預計時段與等寬倒數。
 */
@Composable
fun StatusHeroCard(
    runtimeSnapshot: LockRuntimeSnapshot,
    previewSettings: SleepSettings,
    hasUnsavedChanges: Boolean,
    nowLocal: LocalDateTime,
    modifier: Modifier = Modifier
) {
    val display = computeHeroStatus(
        runtimeSnapshot = runtimeSnapshot,
        previewSettings = previewSettings,
        hasUnsavedChanges = hasUnsavedChanges,
        nowLocal = nowLocal
    )

    Card(
        modifier = modifier.fillMaxWidth(),
        shape = RoundedCornerShape(16.dp),
        colors = CardDefaults.cardColors(containerColor = SleepColors.CardElevated),
        border = BorderStroke(1.dp, SleepColors.CardBorderAccent)
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 18.dp, vertical = 16.dp)
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                SemanticPill(
                    text = "SLEEPENFORCER",
                    bgColor = SleepColors.PillInfoBg,
                    borderColor = SleepColors.PillInfoBorder,
                    textColor = SleepColors.IceBlueLight,
                    showDot = true
                )

                Spacer(modifier = Modifier.width(8.dp))

                SemanticPill(
                    text = display.badgeText,
                    bgColor = display.badgeBg,
                    borderColor = display.badgeBorder,
                    textColor = display.badgeTextColor,
                    showDot = true
                )
            }

            Spacer(modifier = Modifier.height(12.dp))
            HorizontalDivider(color = SleepColors.Divider)
            Spacer(modifier = Modifier.height(12.dp))

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    text = "全天候健康守護",
                    style = MaterialTheme.typography.titleMedium,
                    color = SleepColors.TextPrimary
                )
                Text(
                    text = display.windowText,
                    style = MaterialTheme.typography.labelLarge.copy(
                        fontFamily = FontFamily.Monospace,
                        fontFeatureSettings = "tnum",
                        fontSize = 14.sp
                    ),
                    color = SleepColors.IceBlueLight
                )
            }

            Spacer(modifier = Modifier.height(6.dp))

            Text(
                text = display.countdownHeadline,
                style = MaterialTheme.typography.titleMedium.copy(
                    fontWeight = FontWeight.Bold,
                    fontFeatureSettings = "tnum",
                    fontSize = 15.sp
                ),
                color = display.badgeTextColor
            )

            if (!display.detailHint.isNullOrBlank()) {
                Spacer(modifier = Modifier.height(4.dp))
                Text(
                    text = display.detailHint,
                    style = MaterialTheme.typography.bodySmall,
                    color = SleepColors.TextSecondary
                )
            }

            if (hasUnsavedChanges && !runtimeSnapshot.isLocked) {
                Spacer(modifier = Modifier.height(10.dp))
                CalloutStrip(
                    text = "以上為目前草稿之即時預覽，請點擊「儲存排程設定」以套用生效。",
                    stripeColor = SleepColors.PillWarnText,
                    bgColor = SleepColors.PillWarnBg,
                    borderColor = SleepColors.PillWarnBorder,
                    textColor = SleepColors.PillWarnText
                )
            }
        }
    }
}

private fun computeHeroStatus(
    runtimeSnapshot: LockRuntimeSnapshot,
    previewSettings: SleepSettings,
    hasUnsavedChanges: Boolean,
    nowLocal: LocalDateTime
): HeroStatusDisplay {
    return when (val state = runtimeSnapshot.guardState) {
        is SleepGuardState.TestLock -> {
            HeroStatusDisplay(
                badgeText = "測試霸屏中",
                badgeBg = SleepColors.PillWarnBg,
                badgeBorder = SleepColors.PillWarnBorder,
                badgeTextColor = SleepColors.PillWarnText,
                windowText = state.settings.formatWindowRange(),
                countdownHeadline = "測試倒數剩餘：${CountdownFormatter.formatHms(state.remaining)}",
                detailHint = "倒數結束將立即歸還手機操作控制權"
            )
        }

        is SleepGuardState.ScheduledLock -> {
            HeroStatusDisplay(
                badgeText = "霸屏鎖定中",
                badgeBg = SleepColors.PillLockBg,
                badgeBorder = SleepColors.PillLockBorder,
                badgeTextColor = SleepColors.PillLockText,
                windowText = state.settings.formatWindowRange(),
                countdownHeadline = "距離結束尚餘：${CountdownFormatter.formatHms(state.remaining)}",
                detailHint = "來電、緊急撥號與系統鬧鐘不受阻擋"
            )
        }

        else -> {
            val clean = previewSettings.sanitized()
            val windowText = clean.formatWindowRange()

            when {
                !clean.scheduleEnabled -> {
                    HeroStatusDisplay(
                        badgeText = "排程已暫停",
                        badgeBg = SleepColors.PillLockBg,
                        badgeBorder = SleepColors.PillLockBorder,
                        badgeTextColor = SleepColors.PillLockText,
                        windowText = windowText,
                        countdownHeadline = "夜間排程已暫停，不會自動觸發睡眠鎖定",
                        detailHint = "開啟「夜間守護」內的排程總開關即可恢復"
                    )
                }

                clean.enabledDays.isEmpty() -> {
                    HeroStatusDisplay(
                        badgeText = "未勾選星期",
                        badgeBg = SleepColors.PillWarnBg,
                        badgeBorder = SleepColors.PillWarnBorder,
                        badgeTextColor = SleepColors.PillWarnText,
                        windowText = windowText,
                        countdownHeadline = "尚未勾選任何星期，排程不會自動觸發",
                        detailHint = "請於「夜間守護」至少選擇一天啟用星期"
                    )
                }

                else -> {
                    val policy = clean.toSchedulePolicy()
                    if (policy.isWithinLockWindow(nowLocal)) {
                        val remaining = policy.getRemainingLockDuration(nowLocal)
                        HeroStatusDisplay(
                            badgeText = if (hasUnsavedChanges) "待命中" else "霸屏鎖定中",
                            badgeBg = if (hasUnsavedChanges) SleepColors.PillInfoBg else SleepColors.PillLockBg,
                            badgeBorder = if (hasUnsavedChanges) SleepColors.PillInfoBorder else SleepColors.PillLockBorder,
                            badgeTextColor = if (hasUnsavedChanges) SleepColors.IceBlueLight else SleepColors.PillLockText,
                            windowText = windowText,
                            countdownHeadline = if (hasUnsavedChanges) {
                                "儲存後將立即進入鎖定（剩餘約 ${CountdownFormatter.formatUntilNext(remaining)}）"
                            } else {
                                "目前正處於鎖定時段內（剩餘 ${CountdownFormatter.formatHms(remaining)}）"
                            },
                            detailHint = null
                        )
                    } else {
                        val nextStart = policy.getNextLockStart(nowLocal)
                        val until = policy.getTimeUntilNextLock(nowLocal)
                        val untilText = if (until != null) {
                            "距離下次鎖定：${CountdownFormatter.formatUntilNext(until)}"
                        } else {
                            "尚未勾選任何星期，排程不會自動觸發"
                        }
                        val nextHint = nextStart?.let { target ->
                            val dayLabel = formatDayRelation(nowLocal, target)
                            val timeStr = String.format(
                                Locale.US,
                                "%02d:%02d",
                                target.hour,
                                target.minute
                            )
                            val warningNote = if (clean.preWarningMinutes > 0) {
                                " · 前 ${clean.preWarningMinutes} 分鐘及最後 1 分鐘提醒"
                            } else {
                                " · 睡前預警已關閉"
                            }
                            "下次啟動：$dayLabel $timeStr（共 ${clean.durationMinutes} 分鐘）$warningNote"
                        }
                        HeroStatusDisplay(
                            badgeText = "待命中",
                            badgeBg = SleepColors.PillActiveBg,
                            badgeBorder = SleepColors.PillActiveBorder,
                            badgeTextColor = SleepColors.PillActiveText,
                            windowText = windowText,
                            countdownHeadline = untilText,
                            detailHint = nextHint
                        )
                    }
                }
            }
        }
    }
}

private fun formatDayRelation(now: LocalDateTime, target: LocalDateTime): String {
    val today = now.toLocalDate()
    val targetDate = target.toLocalDate()
    return when (targetDate) {
        today -> "今日（週${shortChineseDay(target.dayOfWeek)}）"
        today.plusDays(1) -> "明日（週${shortChineseDay(target.dayOfWeek)}）"
        else -> "週${shortChineseDay(target.dayOfWeek)}"
    }
}

internal fun shortChineseDay(day: DayOfWeek): String = when (day) {
    DayOfWeek.MONDAY -> "一"
    DayOfWeek.TUESDAY -> "二"
    DayOfWeek.WEDNESDAY -> "三"
    DayOfWeek.THURSDAY -> "四"
    DayOfWeek.FRIDAY -> "五"
    DayOfWeek.SATURDAY -> "六"
    DayOfWeek.SUNDAY -> "日"
}

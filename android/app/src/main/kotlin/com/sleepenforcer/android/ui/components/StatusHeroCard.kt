package com.sleepenforcer.android.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Lock
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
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
    val badgeTextColor: Color,
    val windowText: String,
    val countdownHeadline: String,
    val detailHint: String?
)

/**
 * 守護狀態總覽卡：呈現目前鎖定狀態膠囊、預計鎖定時段與距離下次鎖定即時倒數。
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
        shape = RoundedCornerShape(20.dp),
        colors = CardDefaults.cardColors(containerColor = SleepColors.CardSurface),
        border = BorderStroke(1.dp, SleepColors.CardBorder)
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(20.dp)
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    modifier = Modifier.weight(1f)
                ) {
                    Surface(
                        shape = RoundedCornerShape(12.dp),
                        color = SleepColors.IndigoContainer,
                        border = BorderStroke(1.dp, SleepColors.Indigo.copy(alpha = 0.4f))
                    ) {
                        Icon(
                            imageVector = Icons.Rounded.Lock,
                            contentDescription = null,
                            tint = SleepColors.Indigo,
                            modifier = Modifier
                                .padding(8.dp)
                                .size(20.dp)
                        )
                    }
                    Spacer(modifier = Modifier.width(12.dp))
                    Column {
                        Text(
                            text = "SleepEnforcer",
                            style = MaterialTheme.typography.titleLarge,
                            color = SleepColors.TextPrimary
                        )
                        Text(
                            text = "強制睡眠守護",
                            style = MaterialTheme.typography.bodySmall,
                            color = SleepColors.TextSecondary
                        )
                    }
                }

                Spacer(modifier = Modifier.width(8.dp))

                Surface(
                    shape = RoundedCornerShape(999.dp),
                    color = display.badgeBg,
                    border = BorderStroke(1.dp, display.badgeTextColor.copy(alpha = 0.45f))
                ) {
                    Text(
                        text = display.badgeText,
                        color = display.badgeTextColor,
                        style = MaterialTheme.typography.labelMedium,
                        modifier = Modifier.padding(horizontal = 12.dp, vertical = 6.dp)
                    )
                }
            }

            Spacer(modifier = Modifier.height(16.dp))
            HorizontalDivider(color = SleepColors.CardBorder)
            Spacer(modifier = Modifier.height(16.dp))

            Text(
                text = "預計鎖定時段",
                style = MaterialTheme.typography.bodySmall,
                color = SleepColors.TextSecondary
            )
            Spacer(modifier = Modifier.height(4.dp))
            Text(
                text = display.windowText,
                style = MaterialTheme.typography.headlineSmall.copy(
                    fontFeatureSettings = "tnum",
                    fontSize = 21.sp
                ),
                color = SleepColors.TextPrimary
            )

            Spacer(modifier = Modifier.height(12.dp))

            Text(
                text = display.countdownHeadline,
                style = MaterialTheme.typography.titleMedium.copy(
                    fontWeight = FontWeight.SemiBold,
                    fontFeatureSettings = "tnum"
                ),
                color = display.badgeTextColor
            )

            if (!display.detailHint.isNullOrBlank()) {
                Spacer(modifier = Modifier.height(6.dp))
                Text(
                    text = display.detailHint,
                    style = MaterialTheme.typography.bodySmall,
                    color = SleepColors.TextSecondary
                )
            }

            if (hasUnsavedChanges && !runtimeSnapshot.isLocked) {
                Spacer(modifier = Modifier.height(10.dp))
                Surface(
                    shape = RoundedCornerShape(10.dp),
                    color = SleepColors.AmberContainer,
                    border = BorderStroke(1.dp, SleepColors.Amber.copy(alpha = 0.35f))
                ) {
                    Text(
                        text = "以上為目前草稿之即時預覽，請點擊下方「儲存排程設定」以套用生效",
                        style = MaterialTheme.typography.bodySmall,
                        color = SleepColors.Amber,
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 12.dp, vertical = 8.dp)
                    )
                }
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
                badgeBg = SleepColors.AmberContainer,
                badgeTextColor = SleepColors.Amber,
                windowText = "${state.settings.formatWindowRange()}（共 ${state.settings.durationMinutes} 分鐘）",
                countdownHeadline = "測試倒數剩餘：${CountdownFormatter.formatHms(state.remaining)}",
                detailHint = "倒數結束將立即歸還手機操作控制權"
            )
        }

        is SleepGuardState.ScheduledLock -> {
            HeroStatusDisplay(
                badgeText = "鎖定守護中",
                badgeBg = SleepColors.IndigoContainer,
                badgeTextColor = SleepColors.Indigo,
                windowText = "${state.settings.formatWindowRange()}（共 ${state.settings.durationMinutes} 分鐘）",
                countdownHeadline = "距離結束尚餘：${CountdownFormatter.formatHms(state.remaining)}",
                detailHint = "來電、緊急撥號與系統鬧鐘不受阻擋"
            )
        }

        else -> {
            val clean = previewSettings.sanitized()
            val windowText = "${clean.formatWindowRange()}（共 ${clean.durationMinutes} 分鐘）"

            when {
                !clean.scheduleEnabled -> {
                    HeroStatusDisplay(
                        badgeText = "排程已暫停",
                        badgeBg = SleepColors.CoralRedContainer,
                        badgeTextColor = SleepColors.CoralRed,
                        windowText = windowText,
                        countdownHeadline = "排程已暫停，不會自動觸發睡眠鎖定",
                        detailHint = "開啟下方「排程總開關」即可恢復自動守護"
                    )
                }

                clean.enabledDays.isEmpty() -> {
                    HeroStatusDisplay(
                        badgeText = "未勾選星期",
                        badgeBg = SleepColors.AmberContainer,
                        badgeTextColor = SleepColors.Amber,
                        windowText = windowText,
                        countdownHeadline = "尚未勾選任何星期，排程不會自動觸發",
                        detailHint = "請於下方至少選擇一天啟用星期"
                    )
                }

                else -> {
                    val policy = clean.toSchedulePolicy()
                    if (policy.isWithinLockWindow(nowLocal)) {
                        val remaining = policy.getRemainingLockDuration(nowLocal)
                        HeroStatusDisplay(
                            badgeText = if (hasUnsavedChanges) "待命中" else "鎖定守護中",
                            badgeBg = SleepColors.IndigoContainer,
                            badgeTextColor = SleepColors.Indigo,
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
                                "・鎖定前 ${clean.preWarningMinutes} 分鐘及最後 1 分鐘提醒"
                            } else {
                                "・睡前預警已關閉"
                            }
                            "下次啟動：$dayLabel $timeStr$warningNote"
                        }
                        HeroStatusDisplay(
                            badgeText = "待命中",
                            badgeBg = SleepColors.EmeraldContainer,
                            badgeTextColor = SleepColors.Emerald,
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

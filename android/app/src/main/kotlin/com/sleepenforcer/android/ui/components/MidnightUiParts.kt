package com.sleepenforcer.android.ui.components

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.sleepenforcer.android.ui.MainTab
import com.sleepenforcer.android.ui.theme.SleepColors
import com.sleepenforcer.domain.work.DailyHealthStats
import com.sleepenforcer.domain.work.HpFeedbackTier

/**
 * 午夜質感圓角卡片容器（統一 14dp 圓角與 1dp 微亮細框）。
 */
@Composable
fun MidnightCard(
    modifier: Modifier = Modifier,
    containerColor: Color = SleepColors.CardSurface,
    borderColor: Color = SleepColors.CardBorder,
    content: @Composable ColumnScope.() -> Unit
) {
    Card(
        modifier = modifier.fillMaxWidth(),
        shape = RoundedCornerShape(16.dp),
        colors = CardDefaults.cardColors(containerColor = containerColor),
        border = BorderStroke(1.dp, borderColor)
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(18.dp),
            content = content
        )
    }
}

/**
 * 語意狀態膠囊（對標 ig-card-1..3 膠囊風格，可選前置圓點燈）。
 */
@Composable
fun SemanticPill(
    text: String,
    bgColor: Color,
    borderColor: Color,
    textColor: Color,
    modifier: Modifier = Modifier,
    showDot: Boolean = false,
    monospace: Boolean = false
) {
    Surface(
        modifier = modifier,
        shape = RoundedCornerShape(999.dp),
        color = bgColor,
        border = BorderStroke(1.dp, borderColor)
    ) {
        Row(
            modifier = Modifier.padding(horizontal = 10.dp, vertical = 4.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(5.dp)
        ) {
            if (showDot) {
                Box(
                    modifier = Modifier
                        .size(6.dp)
                        .clip(CircleShape)
                        .background(textColor)
                )
            }
            Text(
                text = text,
                style = MaterialTheme.typography.labelMedium.copy(
                    fontFamily = if (monospace) FontFamily.Monospace else FontFamily.Default,
                    fontFeatureSettings = "tnum"
                ),
                color = textColor,
                maxLines = 1,
                softWrap = false,
                overflow = TextOverflow.Ellipsis
            )
        }
    }
}

/**
 * 左側 4dp 豎條重點提示條（對標 ig-card-2 底部摘要卡）。
 */
@Composable
fun CalloutStrip(
    text: String,
    modifier: Modifier = Modifier,
    stripeColor: Color = SleepColors.CalloutStripe,
    bgColor: Color = SleepColors.CalloutBg,
    borderColor: Color = SleepColors.CalloutBorder,
    textColor: Color = SleepColors.TextPrimary
) {
    Surface(
        modifier = modifier.fillMaxWidth(),
        shape = RoundedCornerShape(10.dp),
        color = bgColor,
        border = BorderStroke(1.dp, borderColor)
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .height(IntrinsicSize.Min)
        ) {
            Box(
                modifier = Modifier
                    .width(4.dp)
                    .fillMaxHeight()
                    .background(stripeColor)
            )
            Text(
                text = text,
                style = MaterialTheme.typography.bodySmall.copy(lineHeight = 18.sp),
                color = textColor,
                modifier = Modifier
                    .weight(1f)
                    .padding(horizontal = 12.dp, vertical = 10.dp)
            )
        }
    }
}

/**
 * 雙平台對稱 3 分頁分段切換列（嚴格使用 BMP 單碼點符號）：
 * `☾ 夜間守護` ｜ `☀ 久坐護眼` ｜ `⇄ 裝置同步`
 */
@Composable
fun SegmentedTabBar(
    selectedTab: MainTab,
    onSelectTab: (MainTab) -> Unit,
    modifier: Modifier = Modifier
) {
    Surface(
        modifier = modifier.fillMaxWidth(),
        shape = RoundedCornerShape(14.dp),
        color = SleepColors.InputSurface,
        border = BorderStroke(1.dp, SleepColors.CardBorder)
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(4.dp),
            horizontalArrangement = Arrangement.spacedBy(4.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            val items = listOf(
                Triple(MainTab.Night, "\u263E", "夜間守護"),
                Triple(MainTab.Work, "\u2600", "久坐護眼"),
                Triple(MainTab.Sync, "\u21C4", "裝置同步")
            )
            items.forEach { (tab, symbol, label) ->
                val isSelected = selectedTab == tab
                val bg = if (isSelected) SleepColors.CardElevated else Color.Transparent
                val border = if (isSelected) SleepColors.CardBorderAccent else Color.Transparent
                val textColor = when {
                    isSelected && tab == MainTab.Sync -> SleepColors.LavenderLight
                    isSelected && tab == MainTab.Work -> SleepColors.IceBlueLight
                    isSelected -> SleepColors.TextPrimary
                    else -> SleepColors.TextSecondary
                }

                Surface(
                    modifier = Modifier
                        .weight(1f)
                        .clip(RoundedCornerShape(10.dp))
                        .clickable { onSelectTab(tab) },
                    shape = RoundedCornerShape(10.dp),
                    color = bg,
                    border = if (isSelected) BorderStroke(1.dp, border) else null
                ) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 6.dp, vertical = 10.dp),
                        horizontalArrangement = Arrangement.Center,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Text(
                            text = symbol,
                            color = textColor,
                            fontSize = 13.sp,
                            fontWeight = FontWeight.Bold
                        )
                        Spacer(modifier = Modifier.width(4.dp))
                        Text(
                            text = label,
                            color = textColor,
                            style = MaterialTheme.typography.labelMedium.copy(
                                fontWeight = if (isSelected) FontWeight.Bold else FontWeight.Medium
                            ),
                            maxLines = 1,
                            softWrap = false,
                            overflow = TextOverflow.Ellipsis
                        )
                    }
                }
            }
        }
    }
}

/**
 * 預設收折／按需展開之午夜風格區塊容器（使用 BMP 箭頭 ▸ \u25B8 / ▾ \u25BE）。
 */
@Composable
fun CollapsibleSection(
    title: String,
    expanded: Boolean,
    onToggle: () -> Unit,
    modifier: Modifier = Modifier,
    badgeText: String? = null,
    badgeIsWarning: Boolean = false,
    content: @Composable ColumnScope.() -> Unit
) {
    val borderColor = when {
        badgeIsWarning -> SleepColors.PillWarnBorder
        expanded -> SleepColors.CardBorderAccent
        else -> SleepColors.CardBorder
    }
    val arrowColor = if (badgeIsWarning) SleepColors.PillWarnText else SleepColors.IceBlueLight

    Surface(
        modifier = modifier.fillMaxWidth(),
        shape = RoundedCornerShape(14.dp),
        color = SleepColors.CardSurface,
        border = BorderStroke(1.dp, borderColor)
    ) {
        Column(modifier = Modifier.fillMaxWidth()) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .clickable(onClick = onToggle)
                    .padding(horizontal = 14.dp, vertical = 12.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                Text(
                    text = if (expanded) "\u25BE" else "\u25B8",
                    color = arrowColor,
                    fontSize = 14.sp,
                    fontWeight = FontWeight.Bold
                )
                Text(
                    text = title,
                    style = MaterialTheme.typography.titleMedium,
                    color = SleepColors.TextPrimary,
                    modifier = Modifier.weight(1f),
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis
                )
                if (!badgeText.isNullOrBlank()) {
                    SemanticPill(
                        text = badgeText,
                        bgColor = if (badgeIsWarning) SleepColors.PillWarnBg else SleepColors.PillInfoBg,
                        borderColor = if (badgeIsWarning) SleepColors.PillWarnBorder else SleepColors.PillInfoBorder,
                        textColor = if (badgeIsWarning) SleepColors.PillWarnText else SleepColors.LavenderLight,
                        showDot = badgeIsWarning
                    )
                }
            }

            AnimatedVisibility(visible = expanded) {
                Column(modifier = Modifier.fillMaxWidth()) {
                    HorizontalDivider(color = SleepColors.Divider)
                    Column(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 14.dp, vertical = 14.dp),
                        content = content
                    )
                }
            }
        }
    }
}

/**
 * 護眼與久坐雙遊戲血條（HP）獎勵卡片（直接採用 DailyHealthStats 五級色階與逐字評語）。
 */
@Composable
fun HealthBarCard(
    stats: DailyHealthStats,
    modifier: Modifier = Modifier
) {
    MidnightCard(
        modifier = modifier,
        containerColor = SleepColors.CardSurface,
        borderColor = SleepColors.CardBorder
    ) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically
        ) {
            Text(
                text = "今日健康能量",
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

        Spacer(modifier = Modifier.height(12.dp))

        HpMeterRow(
            label = "護眼 HP",
            remindedCount = stats.eyeRemindedCount,
            completedCount = stats.eyeCompletedCount,
            hp = stats.eyeHp,
            tier = stats.eyeFeedbackTier(),
            feedbackMessage = stats.eyeFeedbackMessage()
        )

        Spacer(modifier = Modifier.height(12.dp))
        HorizontalDivider(color = SleepColors.Divider)
        Spacer(modifier = Modifier.height(12.dp))

        HpMeterRow(
            label = "久坐 HP",
            remindedCount = stats.sedentaryRemindedCount,
            completedCount = stats.sedentaryCompletedCount,
            hp = stats.sedentaryHp,
            tier = stats.sedentaryFeedbackTier(),
            feedbackMessage = stats.sedentaryFeedbackMessage()
        )
    }
}

@Composable
private fun HpMeterRow(
    label: String,
    remindedCount: Int,
    completedCount: Int,
    hp: Int,
    tier: HpFeedbackTier,
    feedbackMessage: String
) {
    val cleanHp = hp.coerceIn(DailyHealthStats.MIN_HP, DailyHealthStats.MAX_HP)
    val accentColor = hpTierColor(tier)

    Column(
        modifier = Modifier.fillMaxWidth(),
        verticalArrangement = Arrangement.spacedBy(6.dp)
    ) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically
        ) {
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = label,
                    style = MaterialTheme.typography.labelLarge,
                    color = SleepColors.TextPrimary
                )
                Text(
                    text = "今日提醒 $remindedCount 次 · 完成 $completedCount 次",
                    style = MaterialTheme.typography.bodySmall.copy(fontFeatureSettings = "tnum"),
                    color = SleepColors.TextSecondary
                )
            }
            Spacer(modifier = Modifier.width(8.dp))
            Text(
                text = "$cleanHp%",
                style = MaterialTheme.typography.titleMedium.copy(
                    fontFamily = FontFamily.Monospace,
                    fontFeatureSettings = "tnum",
                    fontWeight = FontWeight.Bold
                ),
                color = accentColor
            )
        }

        Box(
            modifier = Modifier
                .fillMaxWidth()
                .height(12.dp)
                .clip(RoundedCornerShape(999.dp))
                .background(SleepColors.InputSurface)
                .border(1.dp, SleepColors.CardBorder, RoundedCornerShape(999.dp))
        ) {
            if (cleanHp > 0) {
                val fraction = cleanHp / 100f
                val fillModifier = if (tier == HpFeedbackTier.Perfect) {
                    Modifier
                        .fillMaxWidth(fraction)
                        .fillMaxHeight()
                        .clip(RoundedCornerShape(999.dp))
                        .background(
                            Brush.horizontalGradient(
                                colors = listOf(SleepColors.HpFullStart, SleepColors.HpFullEnd)
                            )
                        )
                } else {
                    Modifier
                        .fillMaxWidth(fraction)
                        .fillMaxHeight()
                        .clip(RoundedCornerShape(999.dp))
                        .background(accentColor)
                }
                Box(modifier = fillModifier)
            }
        }

        Text(
            text = feedbackMessage,
            style = MaterialTheme.typography.bodySmall.copy(fontWeight = FontWeight.Medium),
            color = accentColor
        )
    }
}

private fun hpTierColor(tier: HpFeedbackTier): Color = when (tier) {
    HpFeedbackTier.Critical -> SleepColors.PillLockText
    HpFeedbackTier.Steady -> SleepColors.IceBlue
    HpFeedbackTier.Good -> SleepColors.PillActiveText
    HpFeedbackTier.Great -> SleepColors.HpEmeraldBright
    HpFeedbackTier.Perfect -> SleepColors.HpFullEnd
}

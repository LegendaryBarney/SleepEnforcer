package com.sleepenforcer.android.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.sleepenforcer.android.ui.theme.SleepColors

/**
 * 全螢幕純黑 OLED 護眼鎖屏介面（對標 ig-card-1.png 右側手機卡片，視覺與 OverlayShieldController 完全一致）。
 * - 絕無任何退出、關閉、跳過、延後或返回按鈕。
 * - 正式鎖定與測試模式皆恆顯示頂部語意狀態膠囊。
 * - 支援手機直橫向與平板／摺疊螢幕彈性置中重排，並以 safeDrawingPadding 避開鏡頭挖孔。
 */
@Composable
fun LockScreenContent(
    headline: String,
    countdownHms: String,
    subtitle: String,
    isTestMode: Boolean,
    modifier: Modifier = Modifier
) {
    val pillBg = if (isTestMode) SleepColors.PillWarnBg else SleepColors.PillLockBg
    val pillBorder = if (isTestMode) SleepColors.PillWarnBorder else SleepColors.PillLockBorder
    val pillTextColor = if (isTestMode) SleepColors.PillWarnText else SleepColors.PillLockText
    val pillText = if (isTestMode) {
        "\u25CF 測試模式 · 倒數結束自動還原"
    } else {
        "\u25CF 霸屏鎖定中"
    }

    Box(
        modifier = modifier
            .fillMaxSize()
            .background(SleepColors.BgLockPure)
            .safeDrawingPadding()
            .padding(horizontal = 24.dp, vertical = 24.dp),
        contentAlignment = Alignment.Center
    ) {
        Column(
            modifier = Modifier
                .widthIn(max = 560.dp)
                .fillMaxWidth()
                .verticalScroll(rememberScrollState()),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.Center
        ) {
            Surface(
                shape = RoundedCornerShape(999.dp),
                color = pillBg,
                border = BorderStroke(1.dp, pillBorder)
            ) {
                Text(
                    text = pillText,
                    color = pillTextColor,
                    fontSize = 13.sp,
                    fontWeight = FontWeight.SemiBold,
                    textAlign = TextAlign.Center,
                    modifier = Modifier.padding(horizontal = 16.dp, vertical = 7.dp)
                )
            }

            Spacer(modifier = Modifier.height(28.dp))

            Text(
                text = headline,
                color = SleepColors.TextPrimary,
                fontSize = 34.sp,
                lineHeight = 42.sp,
                fontWeight = FontWeight.Bold,
                textAlign = TextAlign.Center
            )

            Spacer(modifier = Modifier.height(22.dp))

            Text(
                text = countdownHms,
                color = SleepColors.LavenderLight,
                style = TextStyle(
                    fontFamily = FontFamily.Monospace,
                    fontSize = 56.sp,
                    fontWeight = FontWeight.Bold,
                    fontFeatureSettings = "tnum",
                    letterSpacing = 1.sp
                ),
                maxLines = 1,
                textAlign = TextAlign.Center
            )

            Spacer(modifier = Modifier.height(20.dp))

            Text(
                text = subtitle,
                color = SleepColors.TextSecondary,
                fontSize = 16.sp,
                lineHeight = 22.sp,
                textAlign = TextAlign.Center
            )

            Spacer(modifier = Modifier.height(48.dp))

            Text(
                text = "來電、緊急撥號與系統鬧鐘可正常使用",
                color = SleepColors.TextMuted,
                fontSize = 13.sp,
                textAlign = TextAlign.Center
            )
        }
    }
}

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
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

private val LockPureBlack = Color(0xFF000000)
private val LockHeadlineWhite = Color(0xFFF2F4F8)
private val LockCountdownIvory = Color(0xFFFFF2D6)
private val LockSubtitleMuted = Color(0xFF9BA4B5)
private val LockSafetyHint = Color(0xFF6B7280)
private val LockTestAmber = Color(0xFFFFC450)
private val LockTestAmberBg = Color(0x2BFFC450)

/**
 * 全螢幕純黑護眼鎖屏介面（視覺與 OverlayShieldController 完全一致）。
 * - 絕無任何退出、關閉、跳過、延後或返回按鈕。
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
    Box(
        modifier = modifier
            .fillMaxSize()
            .background(LockPureBlack)
            .safeDrawingPadding()
            .padding(horizontal = 28.dp, vertical = 24.dp),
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
            if (isTestMode) {
                Surface(
                    shape = RoundedCornerShape(999.dp),
                    color = LockTestAmberBg,
                    border = BorderStroke(1.dp, LockTestAmber)
                ) {
                    Text(
                        text = "【測試霸屏中】倒數結束將自動歸還控制權",
                        color = LockTestAmber,
                        fontSize = 13.sp,
                        fontWeight = FontWeight.Bold,
                        textAlign = TextAlign.Center,
                        modifier = Modifier.padding(horizontal = 16.dp, vertical = 8.dp)
                    )
                }
                Spacer(modifier = Modifier.height(28.dp))
            }

            Text(
                text = headline,
                color = LockHeadlineWhite,
                fontSize = 34.sp,
                lineHeight = 42.sp,
                fontWeight = FontWeight.Bold,
                textAlign = TextAlign.Center
            )

            Spacer(modifier = Modifier.height(20.dp))

            Text(
                text = countdownHms,
                color = LockCountdownIvory,
                style = TextStyle(
                    fontSize = 56.sp,
                    fontWeight = FontWeight.Bold,
                    fontFeatureSettings = "tnum",
                    letterSpacing = 1.sp
                ),
                maxLines = 1,
                textAlign = TextAlign.Center
            )

            Spacer(modifier = Modifier.height(18.dp))

            Text(
                text = subtitle,
                color = LockSubtitleMuted,
                fontSize = 16.sp,
                lineHeight = 22.sp,
                textAlign = TextAlign.Center
            )

            Spacer(modifier = Modifier.height(48.dp))

            Text(
                text = "來電、緊急撥號與系統鬧鐘可正常使用",
                color = LockSafetyHint,
                fontSize = 13.sp,
                textAlign = TextAlign.Center
            )
        }
    }
}

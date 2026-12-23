package com.sleepenforcer.android.ui.components

import android.os.SystemClock
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.sleepenforcer.android.ui.theme.SleepColors
import com.sleepenforcer.domain.work.HoldToUnlockTracker
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

private val SEDENTARY_ACTION_STEPS: List<Pair<String, String>> = listOf(
    "01" to "起身喝一口水",
    "02" to "遠眺 6 公尺以上目標",
    "03" to "伸展肩頸與手腕",
    "04" to "深呼吸放鬆肩膀"
)

/**
 * 午夜質感久坐大休息全螢幕介面（對標 design.md §3.3 D 與 ig-card-3.png 編號膠囊卡片）。
 * - 支援 Edge-to-Edge、直橫向與摺疊機置中捲動，絕不裁切。
 * - 「人休息、機器不停工」：背景程式、音樂、下載、來電與鬧鐘皆照常運作。
 * - 底部長按 3 秒緊急解鎖（途中放開立即歸零取消）。
 */
@Composable
fun SedentaryBreakScreen(
    countdownText: String,
    isTestMode: Boolean,
    onEmergencyUnlocked: () -> Unit,
    modifier: Modifier = Modifier,
    elapsedMsProvider: () -> Long = { SystemClock.elapsedRealtime() }
) {
    val holdTracker = remember { HoldToUnlockTracker() }
    val scope = rememberCoroutineScope()
    var holdProgress by remember { mutableFloatStateOf(0f) }
    var isHolding by remember { mutableStateOf(false) }

    val pillBg = if (isTestMode) SleepColors.PillWarnBg else SleepColors.PillInfoBg
    val pillBorder = if (isTestMode) SleepColors.PillWarnBorder else SleepColors.PillInfoBorder
    val pillTextColor = if (isTestMode) SleepColors.PillWarnText else SleepColors.IceBlueLight
    val pillLabel = if (isTestMode) "測試模式 · 久坐大休息" else "久坐大休息"

    Box(
        modifier = modifier
            .fillMaxSize()
            .background(SleepColors.BgMidnight)
            .windowInsetsPadding(WindowInsets.safeDrawing)
            .padding(horizontal = 24.dp, vertical = 20.dp),
        contentAlignment = Alignment.Center
    ) {
        Column(
            modifier = Modifier
                .widthIn(max = 520.dp)
                .fillMaxWidth()
                .verticalScroll(rememberScrollState()),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(14.dp)
        ) {
            SemanticPill(
                text = pillLabel,
                bgColor = pillBg,
                borderColor = pillBorder,
                textColor = pillTextColor,
                showDot = true
            )

            Text(
                text = "起來動一動，讓眼睛與身體喘口氣",
                color = SleepColors.TextPrimary,
                fontSize = 24.sp,
                lineHeight = 32.sp,
                fontWeight = FontWeight.Bold,
                textAlign = TextAlign.Center
            )

            Text(
                text = countdownText,
                color = SleepColors.IceBlueLight,
                style = TextStyle(
                    fontFamily = FontFamily.Monospace,
                    fontSize = 52.sp,
                    fontWeight = FontWeight.Bold,
                    fontFeatureSettings = "tnum",
                    letterSpacing = 1.sp
                ),
                maxLines = 1,
                textAlign = TextAlign.Center
            )

            Column(
                modifier = Modifier.fillMaxWidth(),
                verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                SEDENTARY_ACTION_STEPS.forEach { (num, label) ->
                    Surface(
                        modifier = Modifier.fillMaxWidth(),
                        shape = RoundedCornerShape(12.dp),
                        color = SleepColors.CardSurface,
                        border = BorderStroke(1.dp, SleepColors.CardBorder)
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(horizontal = 14.dp, vertical = 12.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(12.dp)
                        ) {
                            Surface(
                                shape = RoundedCornerShape(7.dp),
                                color = SleepColors.PillInfoBg,
                                border = BorderStroke(1.dp, SleepColors.PillInfoBorder)
                            ) {
                                Text(
                                    text = num,
                                    color = SleepColors.IceBlueLight,
                                    style = TextStyle(
                                        fontFamily = FontFamily.Monospace,
                                        fontSize = 12.sp,
                                        fontWeight = FontWeight.Bold,
                                        fontFeatureSettings = "tnum"
                                    ),
                                    modifier = Modifier.padding(horizontal = 8.dp, vertical = 4.dp)
                                )
                            }
                            Text(
                                text = label,
                                color = SleepColors.TextPrimary,
                                fontSize = 15.sp,
                                fontWeight = FontWeight.Medium
                            )
                        }
                    }
                }
            }

            CalloutStrip(
                text = "人休息、機器不停工：背景下載、音樂、來電與系統鬧鐘皆照常運作，不會自動靜音。"
            )

            Spacer(modifier = Modifier.height(4.dp))

            val buttonBorderColor = if (isHolding) SleepColors.IceBlue else SleepColors.CardBorderAccent
            val buttonBgColor = if (isHolding) SleepColors.CardElevated else SleepColors.CardSurface
            val buttonText = if (isHolding) {
                "請繼續按住 3 秒緊急解鎖…"
            } else {
                "長按 3 秒緊急解鎖"
            }

            Surface(
                modifier = Modifier
                    .fillMaxWidth()
                    .pointerInput(Unit) {
                        detectTapGestures(
                            onPress = {
                                isHolding = true
                                holdTracker.beginHold(elapsedMsProvider())
                                val ticker = scope.launch {
                                    while (isHolding) {
                                        val unlocked = holdTracker.update(elapsedMsProvider())
                                        holdProgress = holdTracker.progress.toFloat().coerceIn(0f, 1f)
                                        if (unlocked) {
                                            isHolding = false
                                            onEmergencyUnlocked()
                                            break
                                        }
                                        delay(32L)
                                    }
                                }
                                tryAwaitRelease()
                                isHolding = false
                                ticker.cancel()
                                if (!holdTracker.isUnlocked) {
                                    holdTracker.cancelHold()
                                    holdProgress = 0f
                                }
                            }
                        )
                    },
                shape = RoundedCornerShape(12.dp),
                color = buttonBgColor,
                border = BorderStroke(1.dp, buttonBorderColor)
            ) {
                Column(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 16.dp, vertical = 14.dp),
                    horizontalAlignment = Alignment.CenterHorizontally,
                    verticalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    Text(
                        text = buttonText,
                        color = if (isHolding) SleepColors.IceBlueLight else SleepColors.TextSecondary,
                        fontSize = 14.sp,
                        fontWeight = FontWeight.SemiBold,
                        textAlign = TextAlign.Center
                    )
                    LinearProgressIndicator(
                        progress = { holdProgress },
                        modifier = Modifier
                            .fillMaxWidth()
                            .height(6.dp)
                            .clip(RoundedCornerShape(999.dp)),
                        color = SleepColors.IceBlue,
                        trackColor = SleepColors.InputSurface
                    )
                }
            }
        }
    }
}

package com.sleepenforcer.android.work

import android.content.Context
import android.content.Intent
import android.graphics.Color
import android.os.Bundle
import android.os.SystemClock
import android.window.OnBackInvokedCallback
import android.window.OnBackInvokedDispatcher
import androidx.activity.ComponentActivity
import androidx.activity.OnBackPressedCallback
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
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
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.sleepenforcer.domain.CountdownFormatter
import com.sleepenforcer.domain.work.HoldToUnlockTracker
import com.sleepenforcer.domain.work.WorkGuardState
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/**
 * 久坐大休息覆蓋 Activity（T4 最小可編譯初版，供 T5 接手升級為 `SedentaryBreakScreen`）。
 *
 * - Android 16/17 合規：Edge-to-Edge、不鎖死直向、大螢幕置中自適應、雙重返回攔截。
 * - 人休息、機器不停工：絕不停止背景程式、絕不自動靜音、放行來電與鬧鐘。
 * - 底部長按 3 秒緊急解鎖（途中放開立即歸零）；夜間睡眠鎖啟動時立即讓位關閉。
 */
class SedentaryBreakOverlayActivity : ComponentActivity() {

    private lateinit var workGuardCoordinator: WorkGuardCoordinator

    private var backInvokedRegistered: Boolean = false
    private val backInvokedCallback = OnBackInvokedCallback {
        // 大休息期間攔截預測性返回，引導長按 3 秒緊急解鎖或等待結束
    }

    private val backPressedCallback = object : OnBackPressedCallback(true) {
        override fun handleOnBackPressed() {
            // 雙重攔截返回鍵
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        enableEdgeToEdge(
            statusBarStyle = SystemBarStyle.dark(Color.TRANSPARENT),
            navigationBarStyle = SystemBarStyle.dark(Color.TRANSPARENT)
        )

        workGuardCoordinator = WorkGuardCoordinator.getInstance(applicationContext)
        if (!workGuardCoordinator.snapshot.value.shouldShowOverlay) {
            finishAndRemoveTask()
            return
        }

        registerBackInterceptors()

        setContent {
            val snapshot by workGuardCoordinator.snapshot.collectAsStateWithLifecycle()

            LaunchedEffect(snapshot.shouldShowOverlay) {
                if (!snapshot.shouldShowOverlay) {
                    releaseAndFinish()
                }
            }

            MinimalSedentaryBreakContent(
                countdownText = CountdownFormatter.formatHms(snapshot.phaseRemaining),
                isTestMode = snapshot.state == WorkGuardState.TestSedentaryBreak,
                onEmergencyUnlocked = {
                    workGuardCoordinator.completeEmergencyUnlock()
                    releaseAndFinish()
                }
            )
        }
    }

    override fun onResume() {
        super.onResume()
        if (!workGuardCoordinator.snapshot.value.shouldShowOverlay) {
            releaseAndFinish()
        }
    }

    private fun registerBackInterceptors() {
        onBackPressedDispatcher.addCallback(this, backPressedCallback)
        if (!backInvokedRegistered) {
            onBackInvokedDispatcher.registerOnBackInvokedCallback(
                OnBackInvokedDispatcher.PRIORITY_OVERLAY,
                backInvokedCallback
            )
            backInvokedRegistered = true
        }
    }

    private fun unregisterBackInterceptors() {
        backPressedCallback.isEnabled = false
        if (backInvokedRegistered) {
            runCatching {
                onBackInvokedDispatcher.unregisterOnBackInvokedCallback(backInvokedCallback)
            }
            backInvokedRegistered = false
        }
    }

    private fun releaseAndFinish() {
        unregisterBackInterceptors()
        if (!isFinishing && !isDestroyed) {
            finishAndRemoveTask()
        }
    }

    override fun onDestroy() {
        unregisterBackInterceptors()
        super.onDestroy()
    }

    companion object {
        fun launchSafely(context: Context): Boolean {
            val intent = Intent(context, SedentaryBreakOverlayActivity::class.java).apply {
                addFlags(
                    Intent.FLAG_ACTIVITY_NEW_TASK or
                        Intent.FLAG_ACTIVITY_SINGLE_TOP or
                        Intent.FLAG_ACTIVITY_REORDER_TO_FRONT
                )
            }
            return try {
                context.startActivity(intent)
                true
            } catch (_: Exception) {
                false
            }
        }
    }
}

@Composable
private fun MinimalSedentaryBreakContent(
    countdownText: String,
    isTestMode: Boolean,
    onEmergencyUnlocked: () -> Unit
) {
    val bgMidnight = androidx.compose.ui.graphics.Color(0xFF0B0F1A)
    val cardSurface = androidx.compose.ui.graphics.Color(0xFF13192B)
    val cardBorder = androidx.compose.ui.graphics.Color(0xFF232D47)
    val iceBlue = androidx.compose.ui.graphics.Color(0xFF38BDF8)
    val iceBlueLight = androidx.compose.ui.graphics.Color(0xFF7DD3FC)
    val textPrimary = androidx.compose.ui.graphics.Color(0xFFF8FAFC)
    val textSecondary = androidx.compose.ui.graphics.Color(0xFF94A3B8)
    val warnBg = androidx.compose.ui.graphics.Color(0xFF2A200E)
    val warnBorder = androidx.compose.ui.graphics.Color(0xFF5C4518)
    val warnText = androidx.compose.ui.graphics.Color(0xFFFBBF24)
    val pillInfoBg = androidx.compose.ui.graphics.Color(0xFF1B2240)
    val pillInfoBorder = androidx.compose.ui.graphics.Color(0xFF2D3860)

    val holdTracker = remember { HoldToUnlockTracker() }
    val scope = rememberCoroutineScope()
    var holdProgress by remember { mutableFloatStateOf(0f) }
    var isHolding by remember { mutableStateOf(false) }

    Box(
        modifier = Modifier
            .fillMaxSize()
            .background(bgMidnight)
            .windowInsetsPadding(WindowInsets.safeDrawing)
            .padding(24.dp),
        contentAlignment = Alignment.Center
    ) {
        Column(
            modifier = Modifier.widthIn(max = 520.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(16.dp)
        ) {
            Surface(
                shape = RoundedCornerShape(999.dp),
                color = if (isTestMode) warnBg else pillInfoBg,
                border = BorderStroke(1.dp, if (isTestMode) warnBorder else pillInfoBorder)
            ) {
                Text(
                    text = if (isTestMode) "● 久坐休息測試模式" else "● 久坐大休息",
                    color = if (isTestMode) warnText else iceBlueLight,
                    fontSize = 13.sp,
                    fontWeight = FontWeight.SemiBold,
                    modifier = Modifier.padding(horizontal = 16.dp, vertical = 6.dp)
                )
            }

            Text(
                text = "起來動一動，讓眼睛與身體喘口氣",
                color = textPrimary,
                fontSize = 24.sp,
                fontWeight = FontWeight.Bold,
                textAlign = TextAlign.Center
            )

            Text(
                text = countdownText,
                color = iceBlueLight,
                style = TextStyle(
                    fontFamily = FontFamily.Monospace,
                    fontSize = 52.sp,
                    fontWeight = FontWeight.Bold,
                    fontFeatureSettings = "tnum"
                )
            )

            Text(
                text = "背景下載、音樂與來電皆照常運作",
                color = textSecondary,
                fontSize = 13.sp,
                textAlign = TextAlign.Center
            )

            val steps = listOf(
                "01" to "起身喝一口水",
                "02" to "遠眺 6 公尺以上目標",
                "03" to "伸展肩頸與手腕",
                "04" to "深呼吸放鬆肩膀"
            )
            Column(
                modifier = Modifier.fillMaxWidth(),
                verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                steps.forEach { (num, label) ->
                    Surface(
                        modifier = Modifier.fillMaxWidth(),
                        shape = RoundedCornerShape(12.dp),
                        color = cardSurface,
                        border = BorderStroke(1.dp, cardBorder)
                    ) {
                        Row(
                            modifier = Modifier.padding(horizontal = 14.dp, vertical = 10.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(12.dp)
                        ) {
                            Surface(
                                shape = RoundedCornerShape(6.dp),
                                color = pillInfoBg
                            ) {
                                Text(
                                    text = num,
                                    color = iceBlueLight,
                                    style = TextStyle(
                                        fontFamily = FontFamily.Monospace,
                                        fontSize = 12.sp,
                                        fontWeight = FontWeight.Bold,
                                        fontFeatureSettings = "tnum"
                                    ),
                                    modifier = Modifier.padding(horizontal = 8.dp, vertical = 3.dp)
                                )
                            }
                            Text(
                                text = label,
                                color = textPrimary,
                                fontSize = 14.sp
                            )
                        }
                    }
                }
            }

            Spacer(modifier = Modifier.height(8.dp))

            Surface(
                modifier = Modifier
                    .fillMaxWidth()
                    .pointerInput(Unit) {
                        detectTapGestures(
                            onPress = {
                                isHolding = true
                                holdTracker.beginHold(SystemClock.elapsedRealtime())
                                val ticker = scope.launch {
                                    while (isHolding) {
                                        val unlocked = holdTracker.update(SystemClock.elapsedRealtime())
                                        holdProgress = holdTracker.progress.toFloat()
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
                color = cardSurface,
                border = BorderStroke(1.dp, cardBorder)
            ) {
                Column(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 16.dp, vertical = 12.dp),
                    horizontalAlignment = Alignment.CenterHorizontally,
                    verticalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    Text(
                        text = if (isHolding) "請繼續按住 3 秒解鎖…" else "長按 3 秒緊急解鎖",
                        color = if (isHolding) iceBlue else textSecondary,
                        fontSize = 14.sp,
                        fontWeight = FontWeight.SemiBold
                    )
                    LinearProgressIndicator(
                        progress = { holdProgress },
                        modifier = Modifier.fillMaxWidth(),
                        color = iceBlue,
                        trackColor = cardBorder
                    )
                }
            }
        }
    }
}

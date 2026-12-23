package com.sleepenforcer.android.work

import android.content.Context
import android.content.Intent
import android.graphics.Color
import android.os.Bundle
import android.window.OnBackInvokedCallback
import android.window.OnBackInvokedDispatcher
import androidx.activity.ComponentActivity
import androidx.activity.OnBackPressedCallback
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.sleepenforcer.android.ui.components.SedentaryBreakScreen
import com.sleepenforcer.android.ui.theme.SleepEnforcerTheme
import com.sleepenforcer.domain.CountdownFormatter
import com.sleepenforcer.domain.work.WorkGuardState

/**
 * 久坐大休息覆蓋 Activity（渲染 [SedentaryBreakScreen]）。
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
            SleepEnforcerTheme {
                val snapshot by workGuardCoordinator.snapshot.collectAsStateWithLifecycle()

                LaunchedEffect(snapshot.shouldShowOverlay) {
                    if (!snapshot.shouldShowOverlay) {
                        releaseAndFinish()
                    }
                }

                SedentaryBreakScreen(
                    countdownText = CountdownFormatter.formatHms(snapshot.phaseRemaining),
                    isTestMode = snapshot.state == WorkGuardState.TestSedentaryBreak,
                    onEmergencyUnlocked = {
                        workGuardCoordinator.completeEmergencyUnlock()
                        releaseAndFinish()
                    }
                )
            }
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

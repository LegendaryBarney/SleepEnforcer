package com.sleepenforcer.android.guard

import android.content.Context
import android.content.Intent
import android.graphics.Color
import android.os.Bundle
import android.view.WindowManager
import android.window.OnBackInvokedCallback
import android.window.OnBackInvokedDispatcher
import androidx.activity.ComponentActivity
import androidx.activity.OnBackPressedCallback
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.lifecycleScope
import com.sleepenforcer.android.engine.LockRuntimeSnapshot
import com.sleepenforcer.android.engine.SleepEngineCoordinator
import com.sleepenforcer.android.engine.TriggerSource
import com.sleepenforcer.android.ui.components.LockScreenContent
import com.sleepenforcer.domain.SleepGuardState
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.time.Instant
import java.time.LocalDateTime

/**
 * 沉浸式全螢幕純黑鎖屏 Activity（Android 16/17 Edge-to-Edge ＋ 雙重 Predictive Back 攔截 ＋ 看門狗 #3）。
 * - 絕不設 FLAG_KEEP_SCREEN_ON，允許螢幕自然息屏保護 OLED。
 * - 不限制螢幕方向，支援直橫向與摺疊機無縫重排。
 * - 鎖定到期於 <= 500ms 內自動反註冊返回攔截並呼叫 finishAndRemoveTask() 歸還控制權。
 */
class LockOverlayActivity : ComponentActivity() {

    private lateinit var coordinator: SleepEngineCoordinator

    private var backInvokedRegistered: Boolean = false
    private val backInvokedCallback = OnBackInvokedCallback {
        // 鎖定期間吞掉 Android 16/17 預測性返回手勢
    }

    private val backPressedCallback = object : OnBackPressedCallback(true) {
        override fun handleOnBackPressed() {
            // 雙重攔截：鎖定期間不允許關閉鎖屏 Activity
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        enableEdgeToEdge(
            statusBarStyle = SystemBarStyle.dark(Color.TRANSPARENT),
            navigationBarStyle = SystemBarStyle.dark(Color.TRANSPARENT)
        )

        window.attributes = window.attributes.apply {
            layoutInDisplayCutoutMode =
                WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS
        }
        applyImmersiveSystemBars()

        coordinator = SleepEngineCoordinator.getInstance(applicationContext)

        // 若啟動瞬間鎖定其實已結束，直接歸還控制權不閃黑屏
        val initial = coordinator.runtimeSnapshot.value
        if (!initial.isLocked || isSnapshotExpiredNow(initial)) {
            finishAndRemoveTask()
            return
        }

        // Android 17 前景保底：鎖屏 Activity 進入前景時補確認媒體靜音已生效
        coordinator.ensureLockMuteAppliedIfNeeded()

        registerBackInterceptors()
        startIndependentWatchdog()

        setContent {
            val snapshot by coordinator.runtimeSnapshot.collectAsStateWithLifecycle()

            LaunchedEffect(snapshot.isLocked) {
                if (!snapshot.isLocked) {
                    releaseAndFinish()
                }
            }

            val display = OverlayDisplayModel.fromSnapshot(snapshot)
            LockScreenContent(
                headline = display.headline,
                countdownHms = display.countdownHms,
                subtitle = display.subtitle,
                isTestMode = display.isTestMode
            )
        }
    }

    override fun onResume() {
        super.onResume()
        applyImmersiveSystemBars()
        val current = coordinator.runtimeSnapshot.value
        if (!current.isLocked || isSnapshotExpiredNow(current)) {
            releaseAndFinish()
        }
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus) {
            applyImmersiveSystemBars()
        }
    }

    private fun applyImmersiveSystemBars() {
        WindowInsetsControllerCompat(window, window.decorView).apply {
            hide(WindowInsetsCompat.Type.systemBars())
            systemBarsBehavior =
                WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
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

    /**
     * 獨立到期看門狗 #3：每 500ms 檢查狀態與結束時刻，時間一到立刻解除攔截並關閉任務。
     */
    private fun startIndependentWatchdog() {
        lifecycleScope.launch {
            while (isActive) {
                delay(WATCHDOG_INTERVAL_MS)
                val updated = coordinator.evaluateNow(TriggerSource.PERIODIC_TICK)
                if (!updated.isLocked || isSnapshotExpiredNow(updated)) {
                    releaseAndFinish()
                    break
                }
            }
        }
    }

    private fun isSnapshotExpiredNow(snapshot: LockRuntimeSnapshot): Boolean {
        return when (val state = snapshot.guardState) {
            is SleepGuardState.ScheduledLock -> !LocalDateTime.now().isBefore(state.windowEnd)
            is SleepGuardState.TestLock -> !Instant.now().isBefore(state.endInstant)
            else -> true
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
        private const val WATCHDOG_INTERVAL_MS = 500L

        fun launchSafely(context: Context): Boolean {
            val intent = Intent(context, LockOverlayActivity::class.java).apply {
                addFlags(
                    Intent.FLAG_ACTIVITY_NEW_TASK or
                        Intent.FLAG_ACTIVITY_SINGLE_TOP or
                        Intent.FLAG_ACTIVITY_REORDER_TO_FRONT or
                        Intent.FLAG_ACTIVITY_NO_ANIMATION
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

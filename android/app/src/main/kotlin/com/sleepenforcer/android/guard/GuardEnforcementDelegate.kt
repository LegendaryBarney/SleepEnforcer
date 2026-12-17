package com.sleepenforcer.android.guard

import android.content.Context
import com.sleepenforcer.android.engine.LockEnforcementDelegate
import com.sleepenforcer.android.engine.LockRuntimeSnapshot
import com.sleepenforcer.android.engine.TriggerSource

/**
 * 串接協調中樞與實際守護元件（LockEnforcerService 與 LockOverlayActivity）。
 * - 嚴格透過 LockEnforcerService.startSafely() 捕獲 ForegroundServiceStartNotAllowedException。
 * - 若目前處於來電或系統鎖屏，禮讓不強搶前景。
 */
class GuardEnforcementDelegate(
    context: Context
) : LockEnforcementDelegate {

    private val appContext: Context = context.applicationContext

    override fun onLockActive(snapshot: LockRuntimeSnapshot, triggerSource: TriggerSource) {
        if (!snapshot.isLocked) {
            return
        }

        // 嘗試啟動 specialUse 前景服務（背景／BOOT_COMPLETED 受限時自動安全降級不崩潰）
        LockEnforcerService.startSafely(appContext)

        // 僅於事件驅動觸發時主動拉起鎖屏 Activity（週期 tick 期間交由 AccessibilityService 節流管控）
        val shouldLaunchOverlayActivity = triggerSource != TriggerSource.PERIODIC_TICK
        if (!shouldLaunchOverlayActivity) {
            return
        }

        val inCallOrRinging = DynamicWhitelistResolver.isAudioInCallOrRinging(appContext) ||
            DynamicWhitelistResolver.isTelecomInCallSafely(appContext)
        val keyguardLocked = DynamicWhitelistResolver.isDeviceKeyguardLocked(appContext)

        if (!inCallOrRinging && !keyguardLocked) {
            LockOverlayActivity.launchSafely(appContext)
        }
    }

    override fun onLockReleased(snapshot: LockRuntimeSnapshot) {
        LockEnforcerService.stopSafely(appContext)
    }
}

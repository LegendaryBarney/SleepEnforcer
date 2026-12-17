package com.sleepenforcer.android.platform

import android.Manifest
import android.accessibilityservice.AccessibilityServiceInfo
import android.annotation.SuppressLint
import android.app.Activity
import android.app.AlarmManager
import android.content.ActivityNotFoundException
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.PowerManager
import android.provider.Settings
import android.view.accessibility.AccessibilityManager
import androidx.core.content.ContextCompat
import androidx.core.net.toUri

enum class PermissionId {
    ACCESSIBILITY,
    OVERLAY,
    NOTIFICATION,
    EXACT_ALARM,
    BATTERY_OPTIMIZATION
}

data class PermissionItemStatus(
    val id: PermissionId,
    val title: String,
    val description: String,
    val isRequired: Boolean,
    val isGranted: Boolean
)

data class PermissionSnapshot(
    val accessibilityGranted: Boolean,
    val overlayGranted: Boolean,
    val notificationGranted: Boolean,
    val exactAlarmGranted: Boolean,
    val batteryOptimizationIgnored: Boolean
) {
    val hasAllRequiredPermissions: Boolean
        get() = accessibilityGranted && overlayGranted

    val requiredTotalCount: Int
        get() = 2

    val requiredReadyCount: Int
        get() = (if (accessibilityGranted) 1 else 0) + (if (overlayGranted) 1 else 0)

    val items: List<PermissionItemStatus>
        get() = listOf(
            PermissionItemStatus(
                id = PermissionId.ACCESSIBILITY,
                title = "無障礙守護服務",
                description = "必要：重開機自動恢復、1 秒內攔截切出與主黑屏覆蓋（100% 離線不讀螢幕內容）",
                isRequired = true,
                isGranted = accessibilityGranted
            ),
            PermissionItemStatus(
                id = PermissionId.OVERLAY,
                title = "顯示在其他應用程式上層",
                description = "必要：備援全螢幕黑屏覆蓋層，確保鎖屏期間不會漏出其他 App",
                isRequired = true,
                isGranted = overlayGranted
            ),
            PermissionItemStatus(
                id = PermissionId.NOTIFICATION,
                title = "系統通知權限",
                description = "建議：接收睡前收尾預警、最後 1 分鐘提醒與鎖定倒數通知",
                isRequired = false,
                isGranted = notificationGranted
            ),
            PermissionItemStatus(
                id = PermissionId.EXACT_ALARM,
                title = "精準排程（鬧鐘與提醒）",
                description = "建議：於設定時刻準時喚醒啟動鎖定與預警，不受系統待機延遲",
                isRequired = false,
                isGranted = exactAlarmGranted
            ),
            PermissionItemStatus(
                id = PermissionId.BATTERY_OPTIMIZATION,
                title = "忽略電池最佳化",
                description = "建議：避免系統在深夜省電模式中止背景守護排程",
                isRequired = false,
                isGranted = batteryOptimizationIgnored
            )
        )

    fun missingRequiredItems(): List<PermissionItemStatus> =
        items.filter { it.isRequired && !it.isGranted }
}

/**
 * 5 項 Android 16+ 系統權限即時檢核與安全設定頁跳轉工具。
 */
class PermissionChecker(
    context: Context,
    private val accessibilityRunningProvider: () -> Boolean = { false }
) {
    private val appContext: Context = context.applicationContext

    fun inspect(): PermissionSnapshot {
        return PermissionSnapshot(
            accessibilityGranted = isAccessibilityServiceEnabled(),
            overlayGranted = isOverlayPermissionGranted(),
            notificationGranted = isNotificationPermissionGranted(),
            exactAlarmGranted = isExactAlarmGranted(),
            batteryOptimizationIgnored = isIgnoringBatteryOptimizations()
        )
    }

    fun isAccessibilityServiceEnabled(): Boolean {
        if (accessibilityRunningProvider()) {
            return true
        }
        val expectedComponent = ComponentName(
            appContext.packageName,
            ACCESSIBILITY_SERVICE_CLASS_NAME
        )
        val manager = appContext.getSystemService(AccessibilityManager::class.java) ?: return false
        val enabledServices = manager.getEnabledAccessibilityServiceList(
            AccessibilityServiceInfo.FEEDBACK_ALL_MASK
        )
        return enabledServices.any { info ->
            val serviceInfo = info.resolveInfo?.serviceInfo ?: return@any false
            val serviceComponent = ComponentName(serviceInfo.packageName, serviceInfo.name)
            serviceComponent == expectedComponent
        }
    }

    fun isOverlayPermissionGranted(): Boolean = Settings.canDrawOverlays(appContext)

    fun isNotificationPermissionGranted(): Boolean {
        return ContextCompat.checkSelfPermission(
            appContext,
            Manifest.permission.POST_NOTIFICATIONS
        ) == PackageManager.PERMISSION_GRANTED
    }

    fun isExactAlarmGranted(): Boolean {
        val alarmManager = appContext.getSystemService(AlarmManager::class.java) ?: return false
        return alarmManager.canScheduleExactAlarms()
    }

    fun isIgnoringBatteryOptimizations(): Boolean {
        val powerManager = appContext.getSystemService(PowerManager::class.java) ?: return false
        return powerManager.isIgnoringBatteryOptimizations(appContext.packageName)
    }

    fun buildIntentFor(id: PermissionId): Intent {
        return when (id) {
            PermissionId.ACCESSIBILITY -> buildAccessibilitySettingsIntent()
            PermissionId.OVERLAY -> buildOverlaySettingsIntent()
            PermissionId.NOTIFICATION -> buildNotificationSettingsIntent()
            PermissionId.EXACT_ALARM -> buildExactAlarmSettingsIntent()
            PermissionId.BATTERY_OPTIMIZATION -> buildBatteryOptimizationIntent()
        }
    }

    fun buildAccessibilitySettingsIntent(): Intent =
        Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS)

    fun buildOverlaySettingsIntent(): Intent =
        Intent(
            Settings.ACTION_MANAGE_OVERLAY_PERMISSION,
            "package:${appContext.packageName}".toUri()
        )

    fun buildNotificationSettingsIntent(): Intent =
        Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).apply {
            putExtra(Settings.EXTRA_APP_PACKAGE, appContext.packageName)
        }

    fun buildExactAlarmSettingsIntent(): Intent =
        Intent(
            Settings.ACTION_REQUEST_SCHEDULE_EXACT_ALARM,
            "package:${appContext.packageName}".toUri()
        )

    // 側載 MVP 必要權限（不上架 Play Store），避免深夜省電模式中斷背景守護排程
    @SuppressLint("BatteryLife")
    fun buildBatteryOptimizationIntent(): Intent =
        Intent(
            Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS,
            "package:${appContext.packageName}".toUri()
        )

    fun buildAppDetailsIntent(): Intent =
        Intent(
            Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
            "package:${appContext.packageName}".toUri()
        )

    /**
     * 安全開啟對應系統設定頁；若該機型缺少特定設定頁或拋出例外，自動降級開啟 App 詳細資訊頁。
     */
    fun openPermissionSettings(hostContext: Context, id: PermissionId): Boolean {
        val primary = buildIntentFor(id)
        if (launchSafely(hostContext, primary)) {
            return true
        }
        return launchSafely(hostContext, buildAppDetailsIntent())
    }

    private fun launchSafely(hostContext: Context, intent: Intent): Boolean {
        if (hostContext !is Activity) {
            intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        }
        return try {
            hostContext.startActivity(intent)
            true
        } catch (_: ActivityNotFoundException) {
            false
        } catch (_: SecurityException) {
            false
        }
    }

    companion object {
        const val ACCESSIBILITY_SERVICE_CLASS_NAME =
            "com.sleepenforcer.android.guard.SleepGuardAccessibilityService"
    }
}

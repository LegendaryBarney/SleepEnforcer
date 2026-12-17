package com.sleepenforcer.domain

enum class WhitelistReason {
    ACTIVE_CALL_OR_RINGING,
    DYNAMIC_SYSTEM_DIALER_OR_ALARM,
    EMERGENCY_OR_DIALER_PACKAGE,
    SYSTEM_ALARM_PACKAGE,
    SYSTEM_KEYGUARD_LOCKSCREEN,
    SELF_APP_LOCK_SCREEN
}

data class ForegroundSnapshot(
    val packageName: String?,
    val className: String?,
    val isAudioInCallOrRinging: Boolean = false,
    val isTelecomInCall: Boolean = false,
    val isDeviceKeyguardLocked: Boolean = false,
    val dynamicAllowedPackages: Set<String> = emptySet()
)

data class WhitelistDecision(
    val allowWithoutShield: Boolean,
    val reason: WhitelistReason? = null
)

/**
 * 安全底線白名單純函式判定器。
 * 目標：絕對放行來電、緊急撥號、系統鬧鐘與系統鎖屏，同時嚴密防堵透過主設定頁、
 * 聯絡人清單、通知欄下拉、最近任務（Recents）或任意第三方 App 繞過鎖屏。
 */
object SafetyWhitelistPolicy {

    private const val SYSTEM_UI_PACKAGE = "com.android.systemui"
    private const val CONTACTS_PACKAGE = "com.android.contacts"
    private const val LOCK_OVERLAY_ACTIVITY_SIMPLE_NAME = "LockOverlayActivity"

    private val STATIC_DIALER_AND_EMERGENCY_PACKAGES: Set<String> = setOf(
        "com.android.phone",
        "com.android.server.telecom",
        "com.android.dialer",
        "com.google.android.dialer",
        "com.android.incallui",
        "com.samsung.android.dialer",
        "com.samsung.android.incallui",
        "com.miui.phone",
        "com.oplus.incallui",
        "com.coloros.incallui",
        "com.vivo.incallui",
        "com.android.emergency",
        "com.google.android.apps.safetyhub"
    )

    private val STATIC_ALARM_PACKAGES: Set<String> = setOf(
        "com.google.android.deskclock",
        "com.android.deskclock",
        "com.sec.android.app.clockpackage",
        "com.miui.clock",
        "com.coloros.alarmclock",
        "com.oneplus.deskclock",
        "com.vivo.alarmclock",
        "com.huawei.deskclock",
        "com.asus.deskclock",
        "com.sonyericsson.organizer",
        "com.lge.clock"
    )

    private val CONTACTS_CALL_OR_EMERGENCY_KEYWORDS: List<String> = listOf(
        "incall",
        "emergency",
        "dial"
    )

    private val DIALER_CLASS_KEYWORDS: List<String> = listOf(
        "emergencydialer",
        "incallactivity",
        "incallscreen",
        "emergencycall"
    )

    private val ALARM_CLASS_KEYWORDS: List<String> = listOf(
        "alarmalert",
        "alarmactivity",
        "alarmringing",
        "firedalarm"
    )

    fun evaluate(snapshot: ForegroundSnapshot, selfPackageName: String): WhitelistDecision {
        // 規則 1（最高優先）：通話中或來電響鈴一律放行，不依賴廠商撥號器套件名稱
        if (snapshot.isAudioInCallOrRinging || snapshot.isTelecomInCall) {
            return WhitelistDecision(
                allowWithoutShield = true,
                reason = WhitelistReason.ACTIVE_CALL_OR_RINGING
            )
        }

        val pkg = snapshot.packageName?.trim()?.takeIf { it.isNotEmpty() }
        val cls = snapshot.className?.trim()?.takeIf { it.isNotEmpty() }
        val clsLower = cls?.lowercase()

        // 規則 2（本 App 嚴格區分）：僅允許 LockOverlayActivity，封鎖 MainActivity 等設定介面防反悔繞過
        if (pkg != null && pkg == selfPackageName) {
            val isLockOverlay = cls != null && (
                cls == LOCK_OVERLAY_ACTIVITY_SIMPLE_NAME ||
                    cls.endsWith(".$LOCK_OVERLAY_ACTIVITY_SIMPLE_NAME") ||
                    cls.endsWith(LOCK_OVERLAY_ACTIVITY_SIMPLE_NAME)
                )
            return if (isLockOverlay) {
                WhitelistDecision(
                    allowWithoutShield = true,
                    reason = WhitelistReason.SELF_APP_LOCK_SCREEN
                )
            } else {
                WhitelistDecision(allowWithoutShield = false, reason = null)
            }
        }

        // 規則 3：動態解析之系統撥號 / 緊急 / 鬧鐘套件（排除 systemui 避免誤放行 Recents）
        if (pkg != null && pkg != SYSTEM_UI_PACKAGE && pkg in snapshot.dynamicAllowedPackages) {
            return WhitelistDecision(
                allowWithoutShield = true,
                reason = WhitelistReason.DYNAMIC_SYSTEM_DIALER_OR_ALARM
            )
        }

        // 規則 4：靜態緊急撥號與通話套件／關鍵字
        if (pkg != null && pkg in STATIC_DIALER_AND_EMERGENCY_PACKAGES) {
            return WhitelistDecision(
                allowWithoutShield = true,
                reason = WhitelistReason.EMERGENCY_OR_DIALER_PACKAGE
            )
        }
        if (pkg == CONTACTS_PACKAGE && clsLower != null &&
            CONTACTS_CALL_OR_EMERGENCY_KEYWORDS.any { clsLower.contains(it) }
        ) {
            return WhitelistDecision(
                allowWithoutShield = true,
                reason = WhitelistReason.EMERGENCY_OR_DIALER_PACKAGE
            )
        }
        if (clsLower != null && DIALER_CLASS_KEYWORDS.any { clsLower.contains(it) }) {
            return WhitelistDecision(
                allowWithoutShield = true,
                reason = WhitelistReason.EMERGENCY_OR_DIALER_PACKAGE
            )
        }

        // 規則 5：靜態系統鬧鐘套件／關鍵字
        if (pkg != null && pkg in STATIC_ALARM_PACKAGES) {
            return WhitelistDecision(
                allowWithoutShield = true,
                reason = WhitelistReason.SYSTEM_ALARM_PACKAGE
            )
        }
        if (clsLower != null && ALARM_CLASS_KEYWORDS.any { clsLower.contains(it) }) {
            return WhitelistDecision(
                allowWithoutShield = true,
                reason = WhitelistReason.SYSTEM_ALARM_PACKAGE
            )
        }

        // 規則 6：系統鎖屏（Keyguard）放行；但未上鎖時的 SystemUI（下拉通知列 / Recents）一律攔截
        if (snapshot.isDeviceKeyguardLocked) {
            return WhitelistDecision(
                allowWithoutShield = true,
                reason = WhitelistReason.SYSTEM_KEYGUARD_LOCKSCREEN
            )
        }
        if (pkg == SYSTEM_UI_PACKAGE) {
            return WhitelistDecision(allowWithoutShield = false, reason = null)
        }

        // 規則 7：其餘所有 App（桌面、瀏覽器、社群、影音、設定等）一律攔截
        return WhitelistDecision(allowWithoutShield = false, reason = null)
    }
}

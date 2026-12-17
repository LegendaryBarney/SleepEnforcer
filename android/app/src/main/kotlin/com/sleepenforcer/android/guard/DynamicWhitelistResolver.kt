package com.sleepenforcer.android.guard

import android.app.KeyguardManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.media.AudioManager
import android.provider.AlarmClock
import android.telecom.TelecomManager

/**
 * 動態解析系統預設撥號器、緊急撥號與系統鬧鐘套件，並提供零敏感權限之即時環境訊號查詢。
 */
object DynamicWhitelistResolver {

    private const val SYSTEM_UI_PACKAGE = "com.android.systemui"
    private const val ACTION_CALL_EMERGENCY = "android.intent.action.CALL_EMERGENCY"

    fun resolveDynamicAllowedPackages(context: Context): Set<String> {
        val appContext = context.applicationContext
        val selfPackage = appContext.packageName
        val resolved = linkedSetOf<String>()

        runCatching {
            val telecomManager = appContext.getSystemService(TelecomManager::class.java)
            telecomManager?.defaultDialerPackage?.let { pkg ->
                if (isEligiblePackage(pkg, selfPackage)) {
                    resolved += pkg
                }
            }
        }

        val probeIntents = listOf(
            Intent(Intent.ACTION_DIAL),
            Intent(ACTION_CALL_EMERGENCY),
            Intent(AlarmClock.ACTION_DISMISS_ALARM),
            Intent(AlarmClock.ACTION_SET_ALARM),
            Intent(AlarmClock.ACTION_SHOW_ALARMS)
        )

        val pm = appContext.packageManager
        val flags = PackageManager.ResolveInfoFlags.of(PackageManager.MATCH_DEFAULT_ONLY.toLong())
        for (intent in probeIntents) {
            runCatching {
                pm.queryIntentActivities(intent, flags).forEach { info ->
                    val pkg = info.activityInfo?.packageName
                    if (isEligiblePackage(pkg, selfPackage)) {
                        resolved += pkg!!
                    }
                }
            }
        }

        return resolved
    }

    fun isAudioInCallOrRinging(context: Context): Boolean {
        return runCatching {
            val audioManager = context.applicationContext.getSystemService(AudioManager::class.java)
            val mode = audioManager?.mode ?: AudioManager.MODE_NORMAL
            mode == AudioManager.MODE_RINGTONE ||
                mode == AudioManager.MODE_IN_CALL ||
                mode == AudioManager.MODE_IN_COMMUNICATION
        }.getOrDefault(false)
    }

    fun isDeviceKeyguardLocked(context: Context): Boolean {
        return runCatching {
            val keyguardManager = context.applicationContext.getSystemService(KeyguardManager::class.java)
            keyguardManager?.isKeyguardLocked == true
        }.getOrDefault(false)
    }

    fun isTelecomInCallSafely(context: Context): Boolean {
        return try {
            val telecomManager = context.applicationContext.getSystemService(TelecomManager::class.java)
            telecomManager?.isInCall == true
        } catch (_: SecurityException) {
            false
        } catch (_: Exception) {
            false
        }
    }

    private fun isEligiblePackage(pkg: String?, selfPackage: String): Boolean {
        if (pkg.isNullOrBlank()) return false
        if (pkg == selfPackage) return false
        if (pkg == SYSTEM_UI_PACKAGE) return false
        return true
    }
}

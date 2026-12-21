package com.sleepenforcer.android.guard

import android.Manifest
import android.annotation.SuppressLint
import android.app.KeyguardManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.media.AudioManager
import android.provider.AlarmClock
import android.telecom.TelecomManager
import androidx.core.content.ContextCompat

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
            isCallOrRingingAudioMode(mode)
        }.getOrDefault(false)
    }

    internal fun isCallOrRingingAudioMode(mode: Int): Boolean {
        return mode == AudioManager.MODE_RINGTONE ||
            mode == AudioManager.MODE_IN_CALL ||
            mode == AudioManager.MODE_IN_COMMUNICATION ||
            mode == AudioManager.MODE_CALL_SCREENING
    }

    fun isDeviceKeyguardLocked(context: Context): Boolean {
        return runCatching {
            val keyguardManager = context.applicationContext.getSystemService(KeyguardManager::class.java)
            keyguardManager?.isKeyguardLocked == true
        }.getOrDefault(false)
    }

    /**
     * 安全查詢 TelecomManager 通話狀態。
     * 本 App 刻意不在 Manifest 宣告 READ_PHONE_STATE（遵循最小權限原則，主力通話偵測由免權限的
     * AudioManager.mode 與動態撥號器白名單負責）；呼叫前已明確檢查 runtime 權限並攔截 SecurityException。
     */
    @SuppressLint("MissingPermission")
    fun isTelecomInCallSafely(context: Context): Boolean {
        val appContext = context.applicationContext
        if (ContextCompat.checkSelfPermission(
                appContext,
                Manifest.permission.READ_PHONE_STATE
            ) != PackageManager.PERMISSION_GRANTED
        ) {
            return false
        }
        return try {
            val telecomManager = appContext.getSystemService(TelecomManager::class.java)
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

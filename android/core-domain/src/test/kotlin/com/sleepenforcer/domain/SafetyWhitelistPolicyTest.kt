package com.sleepenforcer.domain

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class SafetyWhitelistPolicyTest {

    private val selfPkg = "com.sleepenforcer.android"

    @Test
    fun rule1ActiveCallOrRingingAlwaysAllowedWithHighestPriority() {
        val audioCall = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = "com.google.android.youtube",
                className = "com.google.android.youtube.WatchActivity",
                isAudioInCallOrRinging = true
            ),
            selfPkg
        )
        assertTrue(audioCall.allowWithoutShield)
        assertEquals(WhitelistReason.ACTIVE_CALL_OR_RINGING, audioCall.reason)

        val telecomCall = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = selfPkg,
                className = "$selfPkg.ui.MainActivity",
                isTelecomInCall = true
            ),
            selfPkg
        )
        assertTrue(telecomCall.allowWithoutShield)
        assertEquals(WhitelistReason.ACTIVE_CALL_OR_RINGING, telecomCall.reason)
    }

    @Test
    fun rule2SelfAppAllowsOnlyLockOverlayActivityAndBlocksMainActivity() {
        val lockActivity = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = selfPkg,
                className = "$selfPkg.guard.LockOverlayActivity"
            ),
            selfPkg
        )
        assertTrue(lockActivity.allowWithoutShield)
        assertEquals(WhitelistReason.SELF_APP_LOCK_SCREEN, lockActivity.reason)

        val mainActivity = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = selfPkg,
                className = "$selfPkg.ui.MainActivity"
            ),
            selfPkg
        )
        assertFalse(mainActivity.allowWithoutShield)
        assertNull(mainActivity.reason)

        val unknownSelfClass = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = selfPkg,
                className = null
            ),
            selfPkg
        )
        assertFalse(unknownSelfClass.allowWithoutShield)
        assertNull(unknownSelfClass.reason)
    }

    @Test
    fun rule3DynamicWhitelistAllowsResolvedDialerOrAlarmButNeverSystemUiOrSelfMain() {
        val dynamicDialer = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = "com.vendor.customdialer",
                className = "com.vendor.customdialer.CallScreen",
                dynamicAllowedPackages = setOf("com.vendor.customdialer")
            ),
            selfPkg
        )
        assertTrue(dynamicDialer.allowWithoutShield)
        assertEquals(WhitelistReason.DYNAMIC_SYSTEM_DIALER_OR_ALARM, dynamicDialer.reason)

        // Even if someone erroneously passes systemui in dynamicAllowedPackages, Recents must stay blocked
        val systemUiDynamic = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = "com.android.systemui",
                className = "com.android.systemui.recents.RecentsActivity",
                isDeviceKeyguardLocked = false,
                dynamicAllowedPackages = setOf("com.android.systemui")
            ),
            selfPkg
        )
        assertFalse(systemUiDynamic.allowWithoutShield)
    }

    @Test
    fun rule4StaticEmergencyAndDialerRulesProtectSafetyWithoutLeakingPlainContacts() {
        val emergency = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = "com.android.emergency",
                className = "com.android.emergency.EmergencyInfoActivity"
            ),
            selfPkg
        )
        assertTrue(emergency.allowWithoutShield)
        assertEquals(WhitelistReason.EMERGENCY_OR_DIALER_PACKAGE, emergency.reason)

        val googleDialer = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = "com.google.android.dialer",
                className = "com.android.dialer.main.impl.MainActivity"
            ),
            selfPkg
        )
        assertTrue(googleDialer.allowWithoutShield)
        assertEquals(WhitelistReason.EMERGENCY_OR_DIALER_PACKAGE, googleDialer.reason)

        // com.android.contacts with Emergency/InCall/Dial -> allowed
        val contactsEmergency = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = "com.android.contacts",
                className = "com.android.contacts.activities.EmergencyDialActivity"
            ),
            selfPkg
        )
        assertTrue(contactsEmergency.allowWithoutShield)
        assertEquals(WhitelistReason.EMERGENCY_OR_DIALER_PACKAGE, contactsEmergency.reason)

        // com.android.contacts plain browsing -> blocked!
        val contactsBrowse = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = "com.android.contacts",
                className = "com.android.contacts.activities.PeopleActivity"
            ),
            selfPkg
        )
        assertFalse(contactsBrowse.allowWithoutShield)

        // Generic vendor EmergencyDialer class keyword
        val vendorEmergency = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = "com.unknown.oem",
                className = "com.unknown.oem.EmergencyDialer"
            ),
            selfPkg
        )
        assertTrue(vendorEmergency.allowWithoutShield)
        assertEquals(WhitelistReason.EMERGENCY_OR_DIALER_PACKAGE, vendorEmergency.reason)
    }

    @Test
    fun rule5StaticAlarmPackagesAndClassKeywordsAreAllowed() {
        val googleClock = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = "com.google.android.deskclock",
                className = "com.android.deskclock.DeskClock"
            ),
            selfPkg
        )
        assertTrue(googleClock.allowWithoutShield)
        assertEquals(WhitelistReason.SYSTEM_ALARM_PACKAGE, googleClock.reason)

        val samsungClock = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = "com.sec.android.app.clockpackage",
                className = "com.sec.android.app.clockpackage.alarm.AlarmAlert"
            ),
            selfPkg
        )
        assertTrue(samsungClock.allowWithoutShield)
        assertEquals(WhitelistReason.SYSTEM_ALARM_PACKAGE, samsungClock.reason)

        val thirdPartyAlarmClass = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = "com.oem.customclock",
                className = "com.oem.customclock.AlarmRingingActivity"
            ),
            selfPkg
        )
        assertTrue(thirdPartyAlarmClass.allowWithoutShield)
        assertEquals(WhitelistReason.SYSTEM_ALARM_PACKAGE, thirdPartyAlarmClass.reason)
    }

    @Test
    fun rule6KeyguardLockscreenAllowedButUnlockedSystemUiShadeOrRecentsBlocked() {
        val keyguard = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = "com.android.systemui",
                className = "com.android.systemui.shade.NotificationShadeWindowView",
                isDeviceKeyguardLocked = true
            ),
            selfPkg
        )
        assertTrue(keyguard.allowWithoutShield)
        assertEquals(WhitelistReason.SYSTEM_KEYGUARD_LOCKSCREEN, keyguard.reason)

        val unlockedRecents = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = "com.android.systemui",
                className = "com.android.systemui.recents.RecentsActivity",
                isDeviceKeyguardLocked = false
            ),
            selfPkg
        )
        assertFalse(unlockedRecents.allowWithoutShield)
        assertNull(unlockedRecents.reason)

        val unlockedShade = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = "com.android.systemui",
                className = "com.android.systemui.statusbar.StatusBarWindowView",
                isDeviceKeyguardLocked = false
            ),
            selfPkg
        )
        assertFalse(unlockedShade.allowWithoutShield)
    }

    @Test
    fun rule7EntertainmentLauncherSettingsAndNullSnapshotsAreBlocked() {
        val blockedPackages = listOf(
            "com.google.android.apps.nexuslauncher" to "com.android.launcher3.NexusLauncherActivity",
            "com.google.android.youtube" to "com.google.android.youtube.HomeActivity",
            "com.zhiliaoapp.musically" to "com.ss.android.ugc.aweme.main.MainActivity",
            "com.android.chrome" to "org.chromium.chrome.browser.ChromeTabbedActivity",
            "com.android.settings" to "com.android.settings.Settings",
            null to null
        )

        for ((pkg, cls) in blockedPackages) {
            val decision = SafetyWhitelistPolicy.evaluate(
                ForegroundSnapshot(packageName = pkg, className = cls),
                selfPkg
            )
            assertFalse("Expected $pkg ($cls) to be blocked", decision.allowWithoutShield)
            assertNull(decision.reason)
        }
    }
}

package com.sleepenforcer.domain

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.DayOfWeek
import java.time.Duration
import java.time.Instant
import java.time.LocalDateTime

/**
 * 獨立 QA 規格驗收測試套件。
 * 嚴格依據 docs/specs/R-20261217-android-mvp/requirements.md 的 5 個使用者故事、規則與反目標設計。
 */
class QaSpecAcceptanceTest {

    // =========================================================================
    // 故事 1：獨立設定每日就寢鎖定排程、跨午夜、起始日星期、邊界正規化與停用提示
    // =========================================================================

    @Test
    fun story1_defaultsAndPresetsAlignWithRequirementsAndWindowsEdition() {
        val defaults = SleepSettings()

        assertTrue(defaults.scheduleEnabled)
        assertEquals(1, defaults.startHour)
        assertEquals(30, defaults.startMinute)
        assertEquals(60, defaults.durationMinutes)
        assertEquals(SleepSettings.EVERY_DAY, defaults.enabledDays)
        assertEquals(5, defaults.preWarningMinutes)
        assertEquals("該去睡覺了", defaults.reminderMessage)
        assertEquals("01:30 – 02:30", defaults.formatWindowRange())

        assertEquals(listOf(30, 60, 90, 120), SleepSettings.DURATION_PRESETS)
        assertEquals(listOf(0, 5, 10, 15), SleepSettings.PRE_WARNING_OPTIONS)
        assertEquals(listOf(10, 15, 30), SleepSettings.TEST_DURATION_OPTIONS_SECONDS)
        assertEquals(
            setOf(
                DayOfWeek.MONDAY,
                DayOfWeek.TUESDAY,
                DayOfWeek.WEDNESDAY,
                DayOfWeek.THURSDAY,
                DayOfWeek.FRIDAY
            ),
            SleepSettings.WEEKDAYS
        )
        assertEquals(7, SleepSettings.EVERY_DAY.size)
    }

    @Test
    fun story1_crossMidnightWindowExactBoundariesFrom2330Plus90Minutes() {
        val settings = SleepSettings(
            scheduleEnabled = true,
            startHour = 23,
            startMinute = 30,
            durationMinutes = 90,
            enabledDays = SleepSettings.EVERY_DAY
        )
        assertEquals("23:30 – 01:00", settings.formatWindowRange())

        val policy = settings.toSchedulePolicy()
        val expectedEnd = LocalDateTime.of(2026, 12, 18, 1, 0, 0)

        // 23:29:59.999 -> 尚未進入鎖定
        val justBeforeStart = LocalDateTime.of(2026, 12, 17, 23, 29, 59, 999_000_000)
        assertFalse(policy.isWithinLockWindow(justBeforeStart))
        assertNull(policy.getActiveWindowEnd(justBeforeStart))

        // 23:30:00 -> 精準進入鎖定
        val exactStart = LocalDateTime.of(2026, 12, 17, 23, 30, 0)
        assertTrue(policy.isWithinLockWindow(exactStart))
        assertEquals(expectedEnd, policy.getActiveWindowEnd(exactStart))
        assertEquals("01:30:00", CountdownFormatter.formatHms(policy.getRemainingLockDuration(exactStart)))

        // 23:45:00 -> 鎖定中
        val lateNight = LocalDateTime.of(2026, 12, 17, 23, 45, 0)
        assertTrue(policy.isWithinLockWindow(lateNight))
        assertEquals("01:15:00", CountdownFormatter.formatHms(policy.getRemainingLockDuration(lateNight)))

        // 23:59:59 -> 跨日前 1 秒仍鎖定
        val beforeMidnight = LocalDateTime.of(2026, 12, 17, 23, 59, 59)
        assertTrue(policy.isWithinLockWindow(beforeMidnight))
        assertEquals("01:00:01", CountdownFormatter.formatHms(policy.getRemainingLockDuration(beforeMidnight)))

        // 00:00:00 -> 午夜整點持續鎖定
        val exactMidnight = LocalDateTime.of(2026, 12, 18, 0, 0, 0)
        assertTrue(policy.isWithinLockWindow(exactMidnight))
        assertEquals(expectedEnd, policy.getActiveWindowEnd(exactMidnight))
        assertEquals("01:00:00", CountdownFormatter.formatHms(policy.getRemainingLockDuration(exactMidnight)))

        // 00:30:00 -> 隔日凌晨仍在鎖定窗內
        val afterMidnight = LocalDateTime.of(2026, 12, 18, 0, 30, 0)
        assertTrue(policy.isWithinLockWindow(afterMidnight))
        assertEquals("00:30:00", CountdownFormatter.formatHms(policy.getRemainingLockDuration(afterMidnight)))

        // 00:59:59.999 -> 最後 1 毫秒仍鎖定且顯示 00:00:01 不提前歸零
        val lastMillisecond = LocalDateTime.of(2026, 12, 18, 0, 59, 59, 999_000_000)
        assertTrue(policy.isWithinLockWindow(lastMillisecond))
        assertEquals("00:00:01", CountdownFormatter.formatHms(policy.getRemainingLockDuration(lastMillisecond)))

        // 01:00:00 -> 準時結束歸還控制權
        assertFalse(policy.isWithinLockWindow(expectedEnd))
        assertNull(policy.getActiveWindowEnd(expectedEnd))
        assertEquals(Duration.ZERO, policy.getRemainingLockDuration(expectedEnd))
        assertEquals("00:00:00", CountdownFormatter.formatHms(policy.getRemainingLockDuration(expectedEnd)))
    }

    @Test
    fun story1_crossMidnightEvaluatesStartDayOfWeekStrictly() {
        // 2026-12-18 是星期五，2026-12-19 是星期六，2026-12-20 是星期日
        assertEquals(DayOfWeek.FRIDAY, LocalDateTime.of(2026, 12, 18, 23, 30).dayOfWeek)

        val fridayOnlyPolicy = SleepSettings(
            scheduleEnabled = true,
            startHour = 23,
            startMinute = 30,
            durationMinutes = 90,
            enabledDays = setOf(DayOfWeek.FRIDAY)
        ).toSchedulePolicy()

        // 週五起始 -> 週五 23:45 與週六 00:30 皆須鎖定，週六 01:00 釋放
        assertTrue(fridayOnlyPolicy.isWithinLockWindow(LocalDateTime.of(2026, 12, 18, 23, 45)))
        assertTrue(fridayOnlyPolicy.isWithinLockWindow(LocalDateTime.of(2026, 12, 19, 0, 30)))
        assertFalse(fridayOnlyPolicy.isWithinLockWindow(LocalDateTime.of(2026, 12, 19, 1, 0)))

        // 週六起始未勾選 -> 週六 23:45 與週日 00:30 皆不可觸發
        assertFalse(fridayOnlyPolicy.isWithinLockWindow(LocalDateTime.of(2026, 12, 19, 23, 45)))
        assertFalse(fridayOnlyPolicy.isWithinLockWindow(LocalDateTime.of(2026, 12, 20, 0, 30)))

        // 反向驗證：僅勾選週六，週五晚間與週六凌晨 00:30 不可被誤判為鎖定
        val saturdayOnlyPolicy = SleepSettings(
            scheduleEnabled = true,
            startHour = 23,
            startMinute = 30,
            durationMinutes = 90,
            enabledDays = setOf(DayOfWeek.SATURDAY)
        ).toSchedulePolicy()

        assertFalse(saturdayOnlyPolicy.isWithinLockWindow(LocalDateTime.of(2026, 12, 18, 23, 45)))
        assertFalse(saturdayOnlyPolicy.isWithinLockWindow(LocalDateTime.of(2026, 12, 19, 0, 30)))
        assertTrue(saturdayOnlyPolicy.isWithinLockWindow(LocalDateTime.of(2026, 12, 19, 23, 45)))
        assertTrue(saturdayOnlyPolicy.isWithinLockWindow(LocalDateTime.of(2026, 12, 20, 0, 30)))
    }

    @Test
    fun story1_sanitizationClampsDurationAndNormalizesBlankOrOverlongReminder() {
        // 空白標語與低於下限（4 分鐘）
        val blankAndLow = SleepSettings(
            durationMinutes = 4,
            reminderMessage = "   \t  "
        ).sanitized()
        assertEquals(5, blankAndLow.durationMinutes)
        assertEquals("該去睡覺了", blankAndLow.reminderMessage)

        // 下限精準邊界 5 分鐘與 40 字標語完整保留
        val exact40 = "晚".repeat(40)
        val exactLowAnd40 = SleepSettings(
            durationMinutes = 5,
            reminderMessage = exact40
        ).sanitized()
        assertEquals(5, exactLowAnd40.durationMinutes)
        assertEquals(exact40, exactLowAnd40.reminderMessage)

        // 上限精準邊界 480 分鐘與超過 40 字（41 字與 80 字）精準截斷
        val exactHigh = SleepSettings(
            durationMinutes = 480,
            reminderMessage = "A".repeat(41)
        ).sanitized()
        assertEquals(480, exactHigh.durationMinutes)
        assertEquals(40, exactHigh.reminderMessage.length)
        assertEquals("A".repeat(40), exactHigh.reminderMessage)

        // 超過上限 481 分鐘、負值與超長含空白標語
        val overHigh = SleepSettings(
            startHour = 25,
            startMinute = -3,
            durationMinutes = 481,
            preWarningMinutes = -10,
            reminderMessage = "  " + "睡".repeat(60) + "  "
        ).sanitized()
        assertEquals(1, overHigh.startHour)
        assertEquals(30, overHigh.startMinute)
        assertEquals(480, overHigh.durationMinutes)
        assertEquals(5, overHigh.preWarningMinutes)
        assertEquals(40, overHigh.reminderMessage.length)
        assertEquals("睡".repeat(40), overHigh.reminderMessage)

        val negativeDuration = SleepSettings(durationMinutes = -99, reminderMessage = "").sanitized()
        assertEquals(5, negativeDuration.durationMinutes)
        assertEquals("該去睡覺了", negativeDuration.reminderMessage)
    }

    @Test
    fun story1_disabledScheduleAndEmptyDaysNeverLockAndReportExplicitStates() {
        val lockTime = LocalDateTime.of(2026, 12, 18, 1, 45, 0)
        val instant = Instant.parse("2026-12-17T17:45:00Z")
        val machine = SleepStateMachine()

        // 排程總開關關閉 -> Paused，不鎖且無下次鎖定時間
        val pausedSettings = SleepSettings(
            scheduleEnabled = false,
            startHour = 1,
            startMinute = 30,
            durationMinutes = 60,
            enabledDays = SleepSettings.EVERY_DAY
        )
        val pausedResult = machine.evaluate(pausedSettings, lockTime, instant)
        assertTrue(pausedResult.state is SleepGuardState.Paused)
        assertFalse(pausedResult.state.isLocked)
        assertNull(pausedResult.warningToEmit)
        assertNull(pausedSettings.toSchedulePolicy().getNextLockStart(lockTime))

        // 開關開啟但未勾選任何星期 -> NoDaysSelected，不鎖且不自動補滿星期
        val emptyDaysSettings = SleepSettings(
            scheduleEnabled = true,
            startHour = 1,
            startMinute = 30,
            durationMinutes = 60,
            enabledDays = emptySet()
        )
        assertTrue(emptyDaysSettings.sanitized().enabledDays.isEmpty())
        val emptyDaysResult = machine.evaluate(emptyDaysSettings, lockTime, instant)
        assertTrue(emptyDaysResult.state is SleepGuardState.NoDaysSelected)
        assertFalse(emptyDaysResult.state.isLocked)
        assertNull(emptyDaysResult.warningToEmit)
        assertNull(emptyDaysSettings.toSchedulePolicy().getNextLockStart(lockTime))
    }

    // =========================================================================
    // 故事 2：睡前預警通知（0/5/10/15 分鐘 ＋ 最後 1 分鐘，同場次不重複轟炸）
    // =========================================================================

    @Test
    fun story2_preWarningOptions5_10_15FireOncePrimaryAndOnceFinalPerSession() {
        val lockStart = LocalDateTime.of(2026, 12, 18, 1, 30, 0)

        for (warningMinutes in listOf(5, 10, 15)) {
            val tracker = WarningTracker()
            val settings = SleepSettings(
                scheduleEnabled = true,
                startHour = 1,
                startMinute = 30,
                durationMinutes = 60,
                enabledDays = SleepSettings.EVERY_DAY,
                preWarningMinutes = warningMinutes
            )
            val policy = settings.toSchedulePolicy()

            // 進入預警前 1 秒 -> 不觸發
            val beforeWindow = lockStart.minusMinutes(warningMinutes.toLong()).minusSeconds(1)
            assertNull(
                "preWarning=$warningMinutes should not fire before window",
                tracker.evaluate(settings, policy, beforeWindow)
            )

            // 進入主預警窗 -> 精準觸發 1 次 PRIMARY
            val primaryTime = lockStart.minusMinutes(warningMinutes.toLong())
            val primaryEvent = tracker.evaluate(settings, policy, primaryTime)
            assertNotNull("preWarning=$warningMinutes must fire PRIMARY", primaryEvent)
            assertEquals(WarningKind.PRIMARY, primaryEvent!!.kind)
            assertEquals(lockStart, primaryEvent.targetLockStart)
            assertEquals(warningMinutes, primaryEvent.remainingMinutes)

            // 同一場次後續多次檢查（> 1 分鐘）-> 絕不重複轟炸
            assertNull(tracker.evaluate(settings, policy, lockStart.minusMinutes(2)))
            assertNull(tracker.evaluate(settings, policy, lockStart.minusSeconds(61)))

            // 進入最後 1 分鐘 -> 精準觸發 1 次 FINAL_ONE_MINUTE
            val finalEvent = tracker.evaluate(settings, policy, lockStart.minusSeconds(60))
            assertNotNull("preWarning=$warningMinutes must fire FINAL_ONE_MINUTE", finalEvent)
            assertEquals(WarningKind.FINAL_ONE_MINUTE, finalEvent!!.kind)
            assertEquals(lockStart, finalEvent.targetLockStart)
            assertEquals(1, finalEvent.remainingMinutes)

            // 最後 1 分鐘內重複評估 -> 絕不重複轟炸
            assertNull(tracker.evaluate(settings, policy, lockStart.minusSeconds(30)))
            assertNull(tracker.evaluate(settings, policy, lockStart.minusSeconds(10)))

            // 進入鎖定窗後 -> 不發預警
            assertNull(tracker.evaluate(settings, policy, lockStart))

            // 隔天新場次 -> 可正常再次觸發 PRIMARY 與 FINAL_ONE_MINUTE
            val nextDayLockStart = lockStart.plusDays(1)
            val nextDayPrimary = tracker.evaluate(
                settings,
                policy,
                nextDayLockStart.minusMinutes(warningMinutes.toLong())
            )
            assertNotNull(nextDayPrimary)
            assertEquals(WarningKind.PRIMARY, nextDayPrimary!!.kind)
            assertEquals(nextDayLockStart, nextDayPrimary.targetLockStart)

            val nextDayFinal = tracker.evaluate(settings, policy, nextDayLockStart.minusSeconds(45))
            assertNotNull(nextDayFinal)
            assertEquals(WarningKind.FINAL_ONE_MINUTE, nextDayFinal!!.kind)
        }
    }

    @Test
    fun story2_preWarningDisabledIsCompletelySilentIncludingFinalMinute() {
        val tracker = WarningTracker()
        val settings = SleepSettings(
            scheduleEnabled = true,
            startHour = 1,
            startMinute = 30,
            durationMinutes = 60,
            enabledDays = SleepSettings.EVERY_DAY,
            preWarningMinutes = 0
        )
        val policy = settings.toSchedulePolicy()
        val lockStart = LocalDateTime.of(2026, 12, 18, 1, 30, 0)

        assertNull(tracker.evaluate(settings, policy, lockStart.minusMinutes(15)))
        assertNull(tracker.evaluate(settings, policy, lockStart.minusMinutes(5)))
        assertNull(tracker.evaluate(settings, policy, lockStart.minusSeconds(60)))
        assertNull(tracker.evaluate(settings, policy, lockStart.minusSeconds(30)))
        assertNull(tracker.evaluate(settings, policy, lockStart.minusSeconds(10)))
    }

    // =========================================================================
    // 故事 3：安全白名單（來電／緊急撥號／鬧鐘／鎖屏放行）＋ 防切出攔截（無後門）
    // =========================================================================

    @Test
    fun story3_safetyWhitelistAllowsCallsEmergencyAlarmsAndKeyguardAndResumesLockAfterward() {
        val selfPkg = "com.sleepenforcer.android"

        // 1. 來電響鈴／通話中（即使前景套件不明或為娛樂 App）一律放行
        val ringingDecision = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = "com.google.android.youtube",
                className = "com.google.android.youtube.HomeActivity",
                isAudioInCallOrRinging = true
            ),
            selfPackageName = selfPkg
        )
        assertTrue(ringingDecision.allowWithoutShield)
        assertEquals(WhitelistReason.ACTIVE_CALL_OR_RINGING, ringingDecision.reason)

        val telecomCallDecision = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = "com.unknown.oem.dialer",
                className = "CallScreen",
                isTelecomInCall = true
            ),
            selfPackageName = selfPkg
        )
        assertTrue(telecomCallDecision.allowWithoutShield)
        assertEquals(WhitelistReason.ACTIVE_CALL_OR_RINGING, telecomCallDecision.reason)

        // 2. 緊急撥號與各品牌系統撥號套件放行
        val emergencyPackages = listOf(
            "com.android.emergency",
            "com.google.android.apps.safetyhub",
            "com.google.android.dialer",
            "com.android.dialer",
            "com.android.incallui",
            "com.samsung.android.incallui",
            "com.miui.phone",
            "com.oplus.incallui"
        )
        for (pkg in emergencyPackages) {
            val decision = SafetyWhitelistPolicy.evaluate(
                ForegroundSnapshot(packageName = pkg, className = "Main"),
                selfPackageName = selfPkg
            )
            assertTrue("Must allow emergency/dialer package: $pkg", decision.allowWithoutShield)
            assertEquals(WhitelistReason.EMERGENCY_OR_DIALER_PACKAGE, decision.reason)
        }

        // 3. 系統鬧鐘與第三方鬧鐘響鈴頁放行
        val alarmPackages = listOf(
            "com.google.android.deskclock",
            "com.android.deskclock",
            "com.sec.android.app.clockpackage",
            "com.miui.clock",
            "com.coloros.alarmclock",
            "com.oneplus.deskclock",
            "com.vivo.alarmclock"
        )
        for (pkg in alarmPackages) {
            val decision = SafetyWhitelistPolicy.evaluate(
                ForegroundSnapshot(packageName = pkg, className = "Clock"),
                selfPackageName = selfPkg
            )
            assertTrue("Must allow alarm package: $pkg", decision.allowWithoutShield)
            assertEquals(WhitelistReason.SYSTEM_ALARM_PACKAGE, decision.reason)
        }

        val thirdPartyAlarmRing = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = "droom.sleepIfUCan",
                className = "droom.sleepIfUCan.AlarmAlertActivity"
            ),
            selfPackageName = selfPkg
        )
        assertTrue(thirdPartyAlarmRing.allowWithoutShield)
        assertEquals(WhitelistReason.SYSTEM_ALARM_PACKAGE, thirdPartyAlarmRing.reason)

        // 4. 系統鎖屏（Keyguard）放行，確保能正常看時間或接聽
        val keyguardDecision = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = "com.android.systemui",
                className = "Keyguard",
                isDeviceKeyguardLocked = true
            ),
            selfPackageName = selfPkg
        )
        assertTrue(keyguardDecision.allowWithoutShield)
        assertEquals(WhitelistReason.SYSTEM_KEYGUARD_LOCKSCREEN, keyguardDecision.reason)

        // 5. 本 App 鎖屏頁放行（SELF_APP_LOCK_SCREEN）
        val selfLockDecision = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = selfPkg,
                className = "com.sleepenforcer.android.guard.LockOverlayActivity"
            ),
            selfPackageName = selfPkg
        )
        assertTrue(selfLockDecision.allowWithoutShield)
        assertEquals(WhitelistReason.SELF_APP_LOCK_SCREEN, selfLockDecision.reason)

        // 6. 通話／鬧鐘結束後回到桌面或娛樂 App -> 立即恢復鎖屏攔截
        val afterCallEnded = SafetyWhitelistPolicy.evaluate(
            ForegroundSnapshot(
                packageName = "com.google.android.apps.nexuslauncher",
                className = "com.android.launcher3.NexusLauncherActivity",
                isAudioInCallOrRinging = false,
                isTelecomInCall = false,
                isDeviceKeyguardLocked = false
            ),
            selfPackageName = selfPkg
        )
        assertFalse(afterCallEnded.allowWithoutShield)
        assertNull(afterCallEnded.reason)
    }

    @Test
    fun story3_blocksLauncherEntertainmentSettingsRecentsNotificationShadeAndOwnMainActivity() {
        val selfPkg = "com.sleepenforcer.android"

        val blockedCases = listOf(
            // 本 App 主設定畫面（防反悔切回關開關）
            ForegroundSnapshot(selfPkg, "com.sleepenforcer.android.ui.MainActivity"),
            ForegroundSnapshot(selfPkg, null),
            // 桌面、短影音、社群、瀏覽器、系統設定
            ForegroundSnapshot("com.google.android.apps.nexuslauncher", "Launcher"),
            ForegroundSnapshot("com.google.android.youtube", "WatchWhileActivity"),
            ForegroundSnapshot("com.zhiliaoapp.musically", "SplashActivity"),
            ForegroundSnapshot("com.instagram.android", "MainTabActivity"),
            ForegroundSnapshot("com.android.chrome", "ChromeTabbedActivity"),
            ForegroundSnapshot("com.android.settings", "Settings"),
            // 聯絡人瀏覽頁（非通話／緊急頁）不可成為逃脫口
            ForegroundSnapshot("com.android.contacts", "com.android.contacts.activities.PeopleActivity"),
            // 未上鎖時的 SystemUI（Recents / 通知列下拉）即使誤入動態白名單也絕不放行
            ForegroundSnapshot(
                packageName = "com.android.systemui",
                className = "com.android.systemui.recents.RecentsActivity",
                isDeviceKeyguardLocked = false,
                dynamicAllowedPackages = setOf("com.android.systemui")
            ),
            // 未知／空套件
            ForegroundSnapshot(null, null)
        )

        for (snapshot in blockedCases) {
            val decision = SafetyWhitelistPolicy.evaluate(snapshot, selfPackageName = selfPkg)
            assertFalse(
                "Must block escape attempt: pkg=${snapshot.packageName}, cls=${snapshot.className}",
                decision.allowWithoutShield
            )
            assertNull(decision.reason)
        }
    }

    // =========================================================================
    // 故事 4：跨重開機持續鎖定恢復與逾時不誤鎖
    // =========================================================================

    @Test
    fun story4_rebootDuringCrossMidnightLockResumesUntilOriginalEndAndReleasesOnTime() {
        val persistedSettings = SleepSettings(
            scheduleEnabled = true,
            startHour = 23,
            startMinute = 30,
            durationMinutes = 90,
            enabledDays = setOf(DayOfWeek.FRIDAY)
        )
        val originalEnd = LocalDateTime.of(2026, 12, 19, 1, 0, 0)

        // 模擬手機於週六凌晨 00:20 強制重開機：全新 SleepStateMachine（無記憶體狀態）
        val freshMachineAfterReboot = SleepStateMachine()
        val bootUnlockedAt = LocalDateTime.of(2026, 12, 19, 0, 20, 0)
        val bootInstant = Instant.parse("2026-12-18T16:20:00Z")

        val resumed = freshMachineAfterReboot.evaluate(persistedSettings, bootUnlockedAt, bootInstant)
        val lockState = resumed.state as? SleepGuardState.ScheduledLock
        assertNotNull("Must immediately resume ScheduledLock after reboot", lockState)
        assertTrue(lockState!!.isLocked)
        assertFalse(lockState.isTestMode)
        assertEquals(originalEnd, lockState.windowEnd)
        assertEquals(Duration.ofMinutes(40), lockState.remaining)

        // 走到原訂結束時間 01:00:00 -> 立刻釋放歸還控制權
        val released = freshMachineAfterReboot.evaluate(
            persistedSettings,
            originalEnd,
            bootInstant.plus(Duration.ofMinutes(40))
        )
        assertTrue(released.state is SleepGuardState.Standby)
        assertFalse(released.state.isLocked)
    }

    @Test
    fun story4_rebootAfterLockWindowEndedEntersStandbyWithoutFalseLock() {
        val persistedSettings = SleepSettings(
            scheduleEnabled = true,
            startHour = 23,
            startMinute = 30,
            durationMinutes = 90,
            enabledDays = SleepSettings.EVERY_DAY
        )

        val freshMachine = SleepStateMachine()
        val bootAfterEnd = LocalDateTime.of(2026, 12, 19, 1, 5, 0)
        val bootInstant = Instant.parse("2026-12-18T17:05:00Z")

        val result = freshMachine.evaluate(persistedSettings, bootAfterEnd, bootInstant)
        assertTrue(result.state is SleepGuardState.Standby)
        assertFalse(result.state.isLocked)
        assertEquals(
            LocalDateTime.of(2026, 12, 19, 23, 30, 0),
            (result.state as SleepGuardState.Standby).nextLockStart
        )
    }

    // =========================================================================
    // 故事 5：安全一鍵測試模式（10/15/30 秒、60 秒安全上限、不可覆蓋正式鎖定、不卡死）
    // =========================================================================

    @Test
    fun story5_safeTestMode10_15_30SecondsCompletesCleanlyAndClampsTo60sCeiling() {
        val settings = SleepSettings(
            scheduleEnabled = true,
            startHour = 1,
            startMinute = 30,
            durationMinutes = 60,
            enabledDays = SleepSettings.EVERY_DAY
        )
        val localNow = LocalDateTime.of(2026, 12, 17, 21, 0, 0)
        val t0 = Instant.parse("2026-12-17T13:00:00Z")

        // 1. 驗證 10 / 15 / 30 秒完整生命週期
        for (seconds in listOf(10, 15, 30)) {
            val machine = SleepStateMachine()
            assertTrue(machine.startTestLock(seconds, t0, settings, localNow))

            val active = machine.evaluate(settings, localNow, t0)
            val testState = active.state as? SleepGuardState.TestLock
            assertNotNull(testState)
            assertTrue(testState!!.isLocked)
            assertTrue(testState.isTestMode)
            assertEquals(Duration.ofSeconds(seconds.toLong()), testState.remaining)
            assertFalse(active.testJustCompleted)

            // 最後 1 秒仍在測試鎖定
            val lastSecond = machine.evaluate(
                settings,
                localNow.plusSeconds((seconds - 1).toLong()),
                t0.plusSeconds((seconds - 1).toLong())
            )
            assertTrue(lastSecond.state is SleepGuardState.TestLock)
            assertFalse(lastSecond.testJustCompleted)

            // 倒數歸零瞬間準時釋放並觸發一次 testJustCompleted
            val completed = machine.evaluate(
                settings,
                localNow.plusSeconds(seconds.toLong()),
                t0.plusSeconds(seconds.toLong())
            )
            assertTrue(completed.state is SleepGuardState.Standby)
            assertFalse(completed.state.isLocked)
            assertTrue(completed.testJustCompleted)

            // 下一次 tick 不重複彈出完成提示
            val afterCompleted = machine.evaluate(
                settings,
                localNow.plusSeconds((seconds + 1).toLong()),
                t0.plusSeconds((seconds + 1).toLong())
            )
            assertFalse(afterCompleted.testJustCompleted)
        }

        // 2. 安全上限保護：61s / 999s 夾限 60s；0s / -5s 夾限 5s
        val ceilingMachine = SleepStateMachine()
        assertTrue(ceilingMachine.startTestLock(999, t0, settings, localNow))
        val clampedHigh = ceilingMachine.evaluate(settings, localNow, t0).state as SleepGuardState.TestLock
        assertEquals(Duration.ofSeconds(60), clampedHigh.remaining)

        val releasedAt60 = ceilingMachine.evaluate(settings, localNow.plusSeconds(60), t0.plusSeconds(60))
        assertFalse(releasedAt60.state.isLocked)
        assertTrue(releasedAt60.testJustCompleted)

        val floorMachine = SleepStateMachine()
        assertTrue(floorMachine.startTestLock(-5, t0, settings, localNow))
        val clampedLow = floorMachine.evaluate(settings, localNow, t0).state as SleepGuardState.TestLock
        assertEquals(Duration.ofSeconds(5), clampedLow.remaining)
    }

    @Test
    fun story5_testModeCannotOverrideActiveScheduledLockEvenOnFreshStateMachine() {
        val settings = SleepSettings(
            scheduleEnabled = true,
            startHour = 1,
            startMinute = 30,
            durationMinutes = 60,
            enabledDays = SleepSettings.EVERY_DAY
        )
        val insideLock = LocalDateTime.of(2026, 12, 18, 1, 45, 0)
        val t0 = Instant.parse("2026-12-17T17:45:00Z")

        // 即使尚未呼叫過 evaluate()，仍不可啟動短測試覆蓋正式鎖屏
        val freshMachine = SleepStateMachine()
        assertFalse(freshMachine.startTestLock(10, t0, settings, insideLock))
        assertNull(freshMachine.activeTestEndInstant)

        val result = freshMachine.evaluate(settings, insideLock, t0)
        assertTrue(result.state is SleepGuardState.ScheduledLock)
        assertFalse(result.state.isTestMode)
    }

    @Test
    fun story5_testModeWorksWhenSchedulePausedAndTransitionsIntoScheduledLockIfBoundaryCrossed() {
        val t0 = Instant.parse("2026-12-17T17:29:50Z")

        // 情境 A：排程關閉時仍可執行 10 秒安全測試，結束後回到 Paused
        val pausedSettings = SleepSettings(scheduleEnabled = false)
        val machineA = SleepStateMachine()
        assertTrue(machineA.startTestLock(10, t0, pausedSettings, LocalDateTime.of(2026, 12, 18, 1, 29, 50)))
        assertTrue(machineA.evaluate(pausedSettings, LocalDateTime.of(2026, 12, 18, 1, 29, 55), t0.plusSeconds(5)).state is SleepGuardState.TestLock)
        val endedA = machineA.evaluate(pausedSettings, LocalDateTime.of(2026, 12, 18, 1, 30, 0), t0.plusSeconds(10))
        assertTrue(endedA.state is SleepGuardState.Paused)
        assertFalse(endedA.state.isLocked)
        assertTrue(endedA.testJustCompleted)

        // 情境 B：測試於正式鎖定開始前 10 秒啟動，結束於 01:30:00 剛好進入正式鎖定 -> 無縫銜接 ScheduledLock 不漏鎖
        val activeSettings = SleepSettings(
            scheduleEnabled = true,
            startHour = 1,
            startMinute = 30,
            durationMinutes = 60,
            enabledDays = SleepSettings.EVERY_DAY
        )
        val machineB = SleepStateMachine()
        assertTrue(machineB.startTestLock(10, t0, activeSettings, LocalDateTime.of(2026, 12, 18, 1, 29, 50)))
        val seamless = machineB.evaluate(activeSettings, LocalDateTime.of(2026, 12, 18, 1, 30, 0), t0.plusSeconds(10))
        assertTrue(seamless.state is SleepGuardState.ScheduledLock)
        assertTrue(seamless.state.isLocked)
        assertFalse(seamless.state.isTestMode)
        assertTrue(seamless.testJustCompleted)
    }
}

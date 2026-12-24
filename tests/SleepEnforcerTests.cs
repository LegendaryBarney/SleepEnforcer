using System;
using System.Drawing;
using System.IO;
using System.Text;

namespace SleepEnforcer.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static int _failed;

        private static int Main()
        {
            RunTest("Schedule: Before 01:30 is not locked", TestScheduleBeforeWindow);
            RunTest("Schedule: Exact 01:30:00 enters lock for 3600s", TestScheduleExactStart);
            RunTest("Schedule: Mid-window reboot recovery calculates exact remaining time", TestScheduleRebootRecovery);
            RunTest("Schedule: Exact 02:30:00 exits lock cleanly", TestScheduleExactEnd);
            RunTest("Schedule: Countdown formatting ceiling, zero floor, and >=100min", TestScheduleCountdownFormatting);
            RunTest("Schedule: Time until next lock wraps across midnight", TestScheduleTimeUntilNextLock);
            RunTest("Schedule: Midnight-crossing window (23:30 for 90 min) locks after midnight", TestScheduleMidnightCrossing);
            RunTest("Schedule: Active days of week filter skips disabled days", TestScheduleActiveDaysFilter);
            RunTest("Schedule: Disabled schedule never locks", TestScheduleDisabledNeverLocks);

            RunTest("Settings: JSON round-trip preserves custom user settings", TestSettingsJsonRoundTrip);
            RunTest("Settings: Out-of-range values sanitize cleanly", TestSettingsSanitize);

            RunTest("Keyboard: Blocks general keys, Win, Esc, Tab, F4", TestKeyboardBlocksGeneralAndSystemKeys);
            RunTest("Keyboard: Blocks Alt+Tab, Alt+F4, Ctrl+W, Ctrl+Shift+Esc", TestKeyboardBlocksSystemCombos);
            RunTest("Keyboard: Blocks standalone Delete key", TestKeyboardBlocksStandaloneDelete);
            RunTest("Keyboard: Allows Ctrl+Alt+Del Secure Attention Sequence", TestKeyboardAllowsCtrlAltDel);
            RunTest("Keyboard: Prevents stuck keys held before lock while blocking Win key-up", TestKeyboardPreHeldKeyUpAndWinKeyUp);

            RunTest("Display: Single monitor primary center & rect", TestDisplaySingleMonitor);
            RunTest("Display: Left secondary monitor negative X offset", TestDisplayNegativeXOffset);
            RunTest("Display: Top-left secondary monitor negative X & Y offsets", TestDisplayNegativeXYOffsets);

            RunTest("TrayIcon: Standby and locked icons generate cleanly", TestTrayIconsGenerateCleanly);

            RunTest("Settings: Audio fields JSON round-trip and Clone preserve values", TestSettingsAudioFieldsRoundTrip);
            RunTest("Settings: Legacy v2.0.0 JSON upgrades losslessly with safe audio defaults", TestSettingsLegacyV2JsonCompatibility);
            RunTest("Settings: Out-of-range volume falls back to 60 and invalid ReminderMode falls back to AudioOnly", TestSettingsAudioValidationAndFallback);
            RunTest("ReminderMode: Dispatch matrix across 3 modes, preWarning, and scheduleEnabled", TestReminderModeDispatchMatrix);
            RunTest("Melody: Primary (11.0s) and FinalOneMinute (5.5s) durations and RIFF/WAVE header", TestMelodySynthesizerDurationsAndWavHeader);
            RunTest("Melody: Zero-endpoint anti-click, no clipping (<=25000), and fade-in/out RMS envelope", TestMelodySynthesizerAntiClickAndEnvelope);
            RunTest("Melody: Volume RMS monotonicity (0 < 10% < 60% < 100%) and out-of-range fallback to 60%", TestMelodySynthesizerVolumeMonotonicityAndNormalization);

            RunTest("MuteGuard: Unmuted -> lock mutes & persists -> unlock restores & clears", TestMuteGuardUnmutedEnterAndExit);
            RunTest("MuteGuard: Already muted -> lock & unlock never unmutes and clears", TestMuteGuardAlreadyMutedNeverUnmutes);
            RunTest("MuteGuard: AutoMuteOnLock disabled never touches audio backend", TestMuteGuardDisabledDoesNotTouchBackend);
            RunTest("MuteGuard: Mid-lock reboot inside active window preserves original PriorMuted", TestMuteGuardRebootStillInLockPreservesPrior);
            RunTest("MuteGuard: Mid-lock reboot after window expired restores immediately & clears", TestMuteGuardRebootExpiredRestoresImmediately);
            RunTest("MuteGuard: Test mode crash reboot restores immediately regardless of active window", TestMuteGuardTestModeCrashAlwaysRestores);
            RunTest("MuteGuard: RestoreOnProcessExit preserves file in scheduled lock, restores otherwise", TestMuteGuardRestoreOnProcessExit);
            RunTest("MuteGuard: FileMuteStateStore disk JSON save/load/corrupt/clear round-trip", TestFileMuteStateStoreRoundTrip);
            RunTest("MuteGuard: Missing audio device degrades safely without throwing or persisting", TestMuteGuardNoAudioDeviceDegradesSafely);

            RunTest("QA: Melody adjacent sample delta anti-click & duration bounds across 10/60/100%", TestQaMelodyAdjacentDeltaAndBounds);
            RunTest("QA: MuteGuard multi-round OnEnterLock/OnExitLock leaves zero stale state", TestQaMuteGuardMultiRoundCleanLifecycle);
            RunTest("QA: MuteGuard recovers safely from corrupt/empty/truncated disk mute-state.json", TestQaMuteGuardCorruptDiskRecovery);
            RunTest("QA: AppSettings.LoadOrDefault upgrades physical legacy v2.0.0 file losslessly", TestQaPhysicalLegacyV2FileUpgrade);
            RunTest("QA: WindowsSleepMelodyPlayer stop/dispose/post-dispose idempotency", TestQaMelodyPlayerSafeLifecycle);

            RunTest("Sedentary Settings: Defaults, JSON round-trip, and deep Clone", TestSedentarySettingsDefaultsAndRoundTrip);
            RunTest("Sedentary Settings: Legacy v2.1.0 JSON upgrades losslessly with safe defaults", TestSedentarySettingsLegacyV210Upgrade);
            RunTest("Sedentary Settings: Out-of-range parameters clamp and invalid work times/days reset", TestSedentarySettingsSanitizeClamping);
            RunTest("Sedentary Settings: Built-in presets and rhythm summary formatting", TestSedentarySettingsPresetsAndSummary);

            RunTest("WorkSchedule: Same-day weekdays window, boundaries, and next start", TestWorkScheduleSameDayAndWeekdays);
            RunTest("WorkSchedule: Cross-midnight shift (22:00-06:00) follows start DayOfWeek", TestWorkScheduleCrossMidnightShift);
            RunTest("WorkSchedule: Start==End, disabled, and no-days safely treated as empty window", TestWorkScheduleStartEqualsEndAndDisabled);

            RunTest("Sedentary SM: Dual-track N=2 with eye-care, 30s pre-warning, dismiss rules, and lock", TestSedentaryStateMachineDualTrackN2WithPreWarningAndDismiss);
            RunTest("Sedentary SM: Multiplier N=1 (DeepFlow) skips eye-care; N=3 runs two eye-cares before lock", TestSedentaryStateMachineMultiplierN1AndN3);
            RunTest("Sedentary SM: Idle timeout resets & latches against unattended re-accumulation; large jump resets", TestSedentaryStateMachineIdleResetAndAntiLoop);
            RunTest("Sedentary SM: Session lock resets work/banners, preserves active break, work-end releases break", TestSedentaryStateMachineSessionLockAndWorkEndExit);
            RunTest("Sedentary SM: Night lock has absolute priority over all workday states incl. preview/test", TestSedentaryStateMachineNightLockHighestPriority);
            RunTest("Sedentary SM: Preview & test modes preserve background accumulation and record outcomes", TestSedentaryStateMachinePreviewAndTestModes);

            RunTest("HoldToUnlock: 1.5s release resets to zero; continuous 3.0s unlocks cleanly", TestHoldToUnlockTrackerAbortAndComplete);
            RunTest("Display: Bottom-center banner stays above taskbar, away from top-right, handles offsets & clamping", TestDisplayBottomCenterBannerLocation);

            RunTest("QA2: AppSettings.LoadOrDefault upgrades physical v2.0.0 & v2.1.0 files and handles empty/corrupt JSON", TestQa2PhysicalSettingsUpgradeAndCorruption);
            RunTest("QA2: Sedentary parameter exact min/max boundaries, extreme ints, and cross-midnight summary", TestQa2SedentaryParameterExactBoundaries);
            RunTest("QA2: WorkSchedulePolicy boundary ticks, 23:59-00:00 shift, null/short days, and invalid time throws", TestQa2WorkScheduleEdgeCases);
            RunTest("QA2: Sedentary SM multiplier N=6 runs 5 eye-care banners before 6th cycle pre-warning & break", TestQa2SedentaryMultiplierN6);
            RunTest("QA2: Sedentary SM night lock preempts all workday states incl. Working, EyeCareBanner, PreBreakWarning", TestQa2NightLockPreemptsAllStates);
            RunTest("QA2: Sedentary SM post-break idle latch, session lock on PreBreakWarning, and preview/test clamping", TestQa2PostBreakIdleSessionLockAndClamping);
            RunTest("QA2: HoldToUnlockTracker strict boundaries (0s, 2.999s, 3.0s, 3.5s, idle Update, re-hold)", TestQa2HoldToUnlockStrictBoundaries);
            RunTest("QA2: DisplayLayoutHelper bottom-center across 1080p, 1366x768, 125/150/200% DPI & top taskbar", TestQa2BannerGeometryAcrossResolutionsAndDpi);
            RunTest("QA2: Red-line audit - sedentary isolation, night-lock zero backdoor, BMP glyphs, zero TabControl", TestQa2RedLineStructuralAudit);

            RunTest("Schedule: FormatCountdownHms always formats HH:MM:SS cleanly", TestScheduleFormatCountdownHms);
            RunTest("Sedentary SM: 15s eye-care & 30s sedentary pre-warning balloons fire once per cycle", TestSedentaryPreWarningBalloonsSingleEdge);
            RunTest("Sedentary SM: Local idle reset event fires once & ApplyRemoteActivityReset respects lock priority", TestSedentaryRemoteAndLocalActivityReset);

            RunTest("Sedentary SM v2.5: Auto-detect weekend/night & dual idle thresholds (40s eye vs 5m full)", TestSedentaryAutoDetectWeekendAndDualIdleThresholds);
            RunTest("DailyHealthStats: Rewards, zero-penalty states, clamping, rollover, 5-tier copy & JSON compat", TestDailyHealthStatsRewardsRolloverAndFiveTiers);
            RunTest("Display v2.5: Draggable banner multi-monitor clamp & out-of-bounds fallback", TestDisplayDraggableBannerClampAndResolve);

            Console.WriteLine();
            Console.WriteLine("Results: {0} passed, {1} failed", _passed, _failed);
            return _failed == 0 ? 0 : 1;
        }

        private static void RunTest(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("[PASS] " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("[FAIL] " + name + " -> " + ex.Message);
            }
        }

        private static void AssertTrue(bool condition, string message)
        {
            if (!condition)
            {
                throw new Exception(message);
            }
        }

        private static void AssertEqual<T>(T expected, T actual, string message)
        {
            if (!Equals(expected, actual))
            {
                throw new Exception(string.Format("{0} (expected: {1}, actual: {2})", message, expected, actual));
            }
        }

        private static void TestScheduleBeforeWindow()
        {
            SchedulePolicy policy = new SchedulePolicy();
            DateTime t = new DateTime(2026, 12, 16, 1, 29, 59, 900);
            AssertTrue(!policy.IsWithinLockWindow(t), "01:29:59.900 should not be locked");
            AssertEqual(TimeSpan.Zero, policy.GetRemainingLockDuration(t), "Remaining duration should be zero");
        }

        private static void TestScheduleExactStart()
        {
            SchedulePolicy policy = new SchedulePolicy();
            DateTime t = new DateTime(2026, 12, 16, 1, 30, 0);
            AssertTrue(policy.IsWithinLockWindow(t), "01:30:00 should be locked");
            AssertEqual(TimeSpan.FromSeconds(3600), policy.GetRemainingLockDuration(t), "Remaining duration should be 3600s");
        }

        private static void TestScheduleRebootRecovery()
        {
            SchedulePolicy policy = new SchedulePolicy();
            DateTime rebootLoginTime = new DateTime(2026, 12, 16, 1, 47, 15);
            AssertTrue(policy.IsWithinLockWindow(rebootLoginTime), "01:47:15 must immediately re-lock");
            AssertEqual(new TimeSpan(0, 42, 45), policy.GetRemainingLockDuration(rebootLoginTime), "Remaining time must be 42m45s");
            AssertEqual("42:45", SchedulePolicy.FormatCountdown(policy.GetRemainingLockDuration(rebootLoginTime)), "Formatted countdown mismatch");
        }

        private static void TestScheduleExactEnd()
        {
            SchedulePolicy policy = new SchedulePolicy();
            DateTime t = new DateTime(2026, 12, 16, 2, 30, 0);
            AssertTrue(!policy.IsWithinLockWindow(t), "02:30:00 must release lock");
            AssertEqual(TimeSpan.Zero, policy.GetRemainingLockDuration(t), "Remaining must be zero at 02:30:00");
        }

        private static void TestScheduleCountdownFormatting()
        {
            AssertEqual("60:00", SchedulePolicy.FormatCountdown(TimeSpan.FromSeconds(3600)), "3600s format");
            AssertEqual("02:00:00", SchedulePolicy.FormatCountdown(TimeSpan.FromMinutes(120)), "120m format");
            AssertEqual("00:01", SchedulePolicy.FormatCountdown(TimeSpan.FromMilliseconds(200)), "200ms should ceil to 00:01");
            AssertEqual("00:00", SchedulePolicy.FormatCountdown(TimeSpan.Zero), "0s format");
            AssertEqual("00:00", SchedulePolicy.FormatCountdown(TimeSpan.FromSeconds(-5)), "Negative format");
        }

        private static void TestScheduleTimeUntilNextLock()
        {
            SchedulePolicy policy = new SchedulePolicy();
            DateTime afternoon = new DateTime(2026, 12, 16, 13, 30, 0);
            AssertEqual(TimeSpan.FromHours(12), policy.GetTimeUntilNextLock(afternoon).Value, "13:30 to next day 01:30 is 12h");

            DateTime earlyMorning = new DateTime(2026, 12, 16, 0, 30, 0);
            AssertEqual(TimeSpan.FromHours(1), policy.GetTimeUntilNextLock(earlyMorning).Value, "00:30 to 01:30 is 1h");
        }

        private static void TestScheduleMidnightCrossing()
        {
            // Monday 23:30 for 90 minutes -> ends Tuesday 01:00
            bool[] mondayOnly = new bool[] { false, true, false, false, false, false, false };
            SchedulePolicy policy = new SchedulePolicy(new TimeSpan(23, 30, 0), TimeSpan.FromMinutes(90), mondayOnly, true);

            // 2026-12-14 is Monday; 2026-12-15 00:15 is Tuesday (still inside Monday's window!)
            DateTime tuesdayEarly = new DateTime(2026, 12, 15, 0, 15, 0);
            AssertTrue(policy.IsWithinLockWindow(tuesdayEarly), "Tuesday 00:15 must remain locked from Monday 23:30");
            AssertEqual(TimeSpan.FromMinutes(45), policy.GetRemainingLockDuration(tuesdayEarly), "Remaining should be 45m");

            // Tuesday 23:45 should NOT be locked since Tuesday is disabled
            DateTime tuesdayLate = new DateTime(2026, 12, 15, 23, 45, 0);
            AssertTrue(!policy.IsWithinLockWindow(tuesdayLate), "Disabled Tuesday 23:45 must not lock");
        }

        private static void TestScheduleActiveDaysFilter()
        {
            // Weekdays only (Mon-Fri)
            bool[] weekdays = new bool[] { false, true, true, true, true, true, false };
            SchedulePolicy policy = new SchedulePolicy(new TimeSpan(1, 30, 0), TimeSpan.FromMinutes(60), weekdays, true);

            // 2026-12-19 is Saturday
            DateTime saturdayLockHour = new DateTime(2026, 12, 19, 1, 45, 0);
            AssertTrue(!policy.IsWithinLockWindow(saturdayLockHour), "Saturday should not lock on weekdays-only schedule");

            DateTime? nextLock = policy.GetNextLockStart(saturdayLockHour);
            AssertTrue(nextLock.HasValue, "Next lock should exist");
            AssertEqual(DayOfWeek.Monday, nextLock.Value.DayOfWeek, "Next lock after Saturday should be Monday");
            AssertEqual(new DateTime(2026, 12, 21, 1, 30, 0), nextLock.Value, "Exact next lock Monday 01:30");
        }

        private static void TestScheduleDisabledNeverLocks()
        {
            SchedulePolicy policy = new SchedulePolicy(new TimeSpan(1, 30, 0), TimeSpan.FromMinutes(60), null, false);
            DateTime t = new DateTime(2026, 12, 16, 1, 45, 0);
            AssertTrue(!policy.IsWithinLockWindow(t), "Disabled schedule must not lock");
            AssertTrue(!policy.GetTimeUntilNextLock(t).HasValue, "Disabled schedule must have no next lock");
        }

        private static void TestSettingsJsonRoundTrip()
        {
            AppSettings original = new AppSettings();
            original.ScheduleEnabled = true;
            original.StartHour = 23;
            original.StartMinute = 45;
            original.DurationMinutes = 90;
            original.EnabledDays = new bool[] { false, true, true, true, true, true, false };
            original.PreWarningMinutes = 10;
            original.ReminderMessage = "明天還要上班，快去睡！";
            original.AutoStartEnabled = false;
            original.BlockControllerApps = true;

            string json = AppSettings.SerializeToJson(original);
            AppSettings restored = AppSettings.DeserializeFromJson(json);

            AssertEqual(23, restored.StartHour, "StartHour");
            AssertEqual(45, restored.StartMinute, "StartMinute");
            AssertEqual(90, restored.DurationMinutes, "DurationMinutes");
            AssertEqual(10, restored.PreWarningMinutes, "PreWarningMinutes");
            AssertEqual("明天還要上班，快去睡！", restored.ReminderMessage, "ReminderMessage");
            AssertEqual(false, restored.AutoStartEnabled, "AutoStartEnabled");
            AssertEqual(false, restored.EnabledDays[0], "Sunday disabled");
            AssertEqual(true, restored.EnabledDays[1], "Monday enabled");
            AssertEqual("23:45 – 01:15", restored.FormatWindowRange(), "Window range format");
        }

        private static void TestSettingsSanitize()
        {
            AppSettings bad = new AppSettings();
            bad.StartHour = 99;
            bad.StartMinute = -5;
            bad.DurationMinutes = 1;
            bad.ReminderMessage = "   ";
            bad.EnabledDays = null;

            bad.Sanitize();

            AssertEqual(1, bad.StartHour, "Fallback StartHour");
            AssertEqual(30, bad.StartMinute, "Fallback StartMinute");
            AssertEqual(AppSettings.MinDurationMinutes, bad.DurationMinutes, "Clamped MinDurationMinutes");
            AssertEqual("該去睡覺了", bad.ReminderMessage, "Fallback ReminderMessage");
            AssertEqual(7, bad.EnabledDays.Length, "Restored 7 EnabledDays");
        }

        private static void TestKeyboardBlocksGeneralAndSystemKeys()
        {
            KeyboardFilterPolicy policy = new KeyboardFilterPolicy();
            int[] blockedKeys = new int[]
            {
                0x41, // A
                0x5B, // LWin
                0x5C, // RWin
                0x1B, // Escape
                0x09, // Tab
                0x73, // F4
                0x20, // Space
                0xA0, // LShift
                0xA1  // RShift
            };

            for (int i = 0; i < blockedKeys.Length; i++)
            {
                int vk = blockedKeys[i];
                AssertTrue(!policy.ShouldAllowKey(vk, false, false, false), "Key should be blocked: 0x" + vk.ToString("X"));
            }
        }

        private static void TestKeyboardBlocksSystemCombos()
        {
            KeyboardFilterPolicy policy = new KeyboardFilterPolicy();

            AssertTrue(policy.ShouldAllowKey(KeyboardFilterPolicy.VK_LMENU, false, false, true), "LAlt down allowed for SAS");
            AssertTrue(!policy.ShouldAllowKey(0x09, false, false, true), "Tab under Alt MUST be blocked (Alt+Tab)");
            AssertTrue(!policy.ShouldAllowKey(0x73, false, false, true), "F4 under Alt MUST be blocked (Alt+F4)");
            AssertTrue(policy.ShouldAllowKey(KeyboardFilterPolicy.VK_LMENU, true, false, false), "LAlt up allowed");

            AssertTrue(policy.ShouldAllowKey(KeyboardFilterPolicy.VK_LCONTROL, false, true, false), "LCtrl down allowed for SAS");
            AssertTrue(!policy.ShouldAllowKey(0x57, false, true, false), "W under Ctrl MUST be blocked (Ctrl+W)");
            AssertTrue(!policy.ShouldAllowKey(0xA0, false, true, false), "Shift under Ctrl MUST be blocked");
            AssertTrue(!policy.ShouldAllowKey(0x1B, false, true, false), "Esc under Ctrl MUST be blocked");
        }

        private static void TestKeyboardBlocksStandaloneDelete()
        {
            KeyboardFilterPolicy policy = new KeyboardFilterPolicy();
            AssertTrue(!policy.ShouldAllowKey(KeyboardFilterPolicy.VK_DELETE, false, false, false), "Standalone Delete must be blocked");
            AssertTrue(!policy.ShouldAllowKey(KeyboardFilterPolicy.VK_DELETE, true, false, false), "Matching blocked Delete key-up must be blocked");
        }

        private static void TestKeyboardAllowsCtrlAltDel()
        {
            KeyboardFilterPolicy policy = new KeyboardFilterPolicy();
            AssertTrue(policy.ShouldAllowKey(KeyboardFilterPolicy.VK_LCONTROL, false, true, false), "LCtrl down allowed");
            AssertTrue(policy.ShouldAllowKey(KeyboardFilterPolicy.VK_LMENU, false, true, true), "LAlt down allowed");
            AssertTrue(policy.ShouldAllowKey(KeyboardFilterPolicy.VK_DELETE, false, true, true), "Delete under Ctrl+Alt MUST be allowed");
            AssertTrue(policy.ShouldAllowKey(KeyboardFilterPolicy.VK_DELETE, true, true, true), "Delete key-up under Ctrl+Alt MUST be allowed");
        }

        private static void TestKeyboardPreHeldKeyUpAndWinKeyUp()
        {
            KeyboardFilterPolicy policy = new KeyboardFilterPolicy();

            AssertTrue(policy.ShouldAllowKey(0x57, true, false, false), "Pre-held key-up should pass to prevent stuck keys");
            AssertTrue(!policy.ShouldAllowKey(0x5B, false, false, false), "LWin down must be blocked");
            AssertTrue(!policy.ShouldAllowKey(0x5B, true, false, false), "LWin up must be blocked");
        }

        private static void TestDisplaySingleMonitor()
        {
            Rectangle primary = new Rectangle(0, 0, 1920, 1080);
            Rectangle virt = new Rectangle(0, 0, 1920, 1080);

            AssertEqual(new Point(960, 540), DisplayLayoutHelper.ComputePrimaryScreenCenter(primary), "Global primary center");
            AssertEqual(new Point(960, 540), DisplayLayoutHelper.ComputePrimaryCenterInOverlay(primary, virt), "Overlay primary center");
            AssertEqual(new Rectangle(0, 0, 1920, 1080), DisplayLayoutHelper.ComputePrimaryRectInOverlay(primary, virt), "Overlay primary rect");
        }

        private static void TestDisplayNegativeXOffset()
        {
            Rectangle primary = new Rectangle(0, 0, 2560, 1440);
            Rectangle virt = new Rectangle(-1920, 0, 4480, 1440);

            AssertEqual(new Point(1280, 720), DisplayLayoutHelper.ComputePrimaryScreenCenter(primary), "Global primary center");
            AssertEqual(new Point(3200, 720), DisplayLayoutHelper.ComputePrimaryCenterInOverlay(primary, virt), "Overlay primary center with negative X");
            AssertEqual(new Rectangle(1920, 0, 2560, 1440), DisplayLayoutHelper.ComputePrimaryRectInOverlay(primary, virt), "Overlay primary rect with negative X");
        }

        private static void TestDisplayNegativeXYOffsets()
        {
            Rectangle primary = new Rectangle(0, 0, 1920, 1080);
            Rectangle virt = new Rectangle(-1280, -1080, 3200, 2160);

            AssertEqual(new Point(960, 540), DisplayLayoutHelper.ComputePrimaryScreenCenter(primary), "Global primary center");
            AssertEqual(new Point(2240, 1620), DisplayLayoutHelper.ComputePrimaryCenterInOverlay(primary, virt), "Overlay primary center with negative X & Y");
            AssertEqual(new Rectangle(1280, 1080, 1920, 1080), DisplayLayoutHelper.ComputePrimaryRectInOverlay(primary, virt), "Overlay primary rect with negative X & Y");
        }

        private static void TestTrayIconsGenerateCleanly()
        {
            using (Icon standby = TrayIconFactory.CreateStatusIcon(false))
            using (Icon locked = TrayIconFactory.CreateStatusIcon(true))
            {
                AssertTrue(standby != null && standby.Width == 32 && standby.Height == 32, "Standby icon must be 32x32");
                AssertTrue(locked != null && locked.Width == 32 && locked.Height == 32, "Locked icon must be 32x32");
            }
        }

        private static void TestSettingsAudioFieldsRoundTrip()
        {
            ReminderMode[] modes = new ReminderMode[]
            {
                ReminderMode.AudioOnly,
                ReminderMode.AudioAndNotification,
                ReminderMode.NotificationOnly
            };
            int[] volumes = new int[] { 10, 60, 100 };
            bool[] autoMuteFlags = new bool[] { true, false, true };

            for (int i = 0; i < modes.Length; i++)
            {
                AppSettings original = new AppSettings();
                original.SetReminderMode(modes[i]);
                original.MusicVolumePercent = volumes[i];
                original.AutoMuteOnLock = autoMuteFlags[i];

                AppSettings cloned = original.Clone();
                AssertEqual(modes[i], cloned.GetReminderMode(), "Cloned ReminderMode");
                AssertEqual(volumes[i], cloned.MusicVolumePercent, "Cloned MusicVolumePercent");
                AssertEqual(autoMuteFlags[i], cloned.AutoMuteOnLock, "Cloned AutoMuteOnLock");

                string json = AppSettings.SerializeToJson(original);
                AppSettings restored = AppSettings.DeserializeFromJson(json);

                AssertEqual(modes[i], restored.GetReminderMode(), "Round-trip ReminderMode");
                AssertEqual(ReminderModePolicy.ToStorageName(modes[i]), restored.ReminderMode, "Round-trip ReminderMode storage string");
                AssertEqual(volumes[i], restored.MusicVolumePercent, "Round-trip MusicVolumePercent");
                AssertEqual(autoMuteFlags[i], restored.AutoMuteOnLock, "Round-trip AutoMuteOnLock");
            }
        }

        private static void TestSettingsLegacyV2JsonCompatibility()
        {
            string legacyV2Json =
                "{" +
                "\"AutoStartEnabled\":false," +
                "\"BlockControllerApps\":false," +
                "\"DurationMinutes\":75," +
                "\"EnabledDays\":[false,true,true,true,true,true,false]," +
                "\"PreWarningMinutes\":10," +
                "\"ReminderMessage\":\"舊版睡前提醒\"," +
                "\"ScheduleEnabled\":true," +
                "\"StartHour\":23," +
                "\"StartMinute\":15" +
                "}";

            AppSettings upgraded = AppSettings.DeserializeFromJson(legacyV2Json);

            AssertEqual(true, upgraded.ScheduleEnabled, "Legacy ScheduleEnabled preserved");
            AssertEqual(23, upgraded.StartHour, "Legacy StartHour preserved");
            AssertEqual(15, upgraded.StartMinute, "Legacy StartMinute preserved");
            AssertEqual(75, upgraded.DurationMinutes, "Legacy DurationMinutes preserved");
            AssertEqual(10, upgraded.PreWarningMinutes, "Legacy PreWarningMinutes preserved");
            AssertEqual("舊版睡前提醒", upgraded.ReminderMessage, "Legacy ReminderMessage preserved");
            AssertEqual(false, upgraded.AutoStartEnabled, "Legacy AutoStartEnabled preserved");
            AssertEqual(false, upgraded.BlockControllerApps, "Legacy BlockControllerApps preserved");
            AssertEqual(false, upgraded.EnabledDays[0], "Legacy Sunday preserved");
            AssertEqual(true, upgraded.EnabledDays[1], "Legacy Monday preserved");
            AssertEqual(false, upgraded.EnabledDays[6], "Legacy Saturday preserved");

            AssertEqual(ReminderMode.AudioOnly, upgraded.GetReminderMode(), "Upgraded default ReminderMode");
            AssertEqual(ReminderModePolicy.AudioOnlyName, upgraded.ReminderMode, "Upgraded default ReminderMode name");
            AssertEqual(AppSettings.DefaultMusicVolumePercent, upgraded.MusicVolumePercent, "Upgraded default MusicVolumePercent");
            AssertEqual(true, upgraded.AutoMuteOnLock, "Upgraded default AutoMuteOnLock must be true");

            string explicitFalseJson =
                "{" +
                "\"AutoMuteOnLock\":false," +
                "\"MusicVolumePercent\":25," +
                "\"ReminderMode\":\"NotificationOnly\"" +
                "}";
            AppSettings explicitFalse = AppSettings.DeserializeFromJson(explicitFalseJson);
            AssertEqual(false, explicitFalse.AutoMuteOnLock, "Explicit false AutoMuteOnLock must not be overwritten");
            AssertEqual(25, explicitFalse.MusicVolumePercent, "Explicit MusicVolumePercent preserved");
            AssertEqual(ReminderMode.NotificationOnly, explicitFalse.GetReminderMode(), "Explicit ReminderMode preserved");
        }

        private static void TestSettingsAudioValidationAndFallback()
        {
            int[] invalidVolumes = new int[] { 0, -10, 9, 101, 999 };
            for (int i = 0; i < invalidVolumes.Length; i++)
            {
                AppSettings s = new AppSettings();
                s.MusicVolumePercent = invalidVolumes[i];
                s.Sanitize();
                AssertEqual(60, s.MusicVolumePercent, "Invalid volume should fall back to 60 for " + invalidVolumes[i]);

                string badVolJson = "{\"MusicVolumePercent\":" + invalidVolumes[i] + "}";
                AppSettings fromJson = AppSettings.DeserializeFromJson(badVolJson);
                AssertEqual(60, fromJson.MusicVolumePercent, "JSON invalid volume should fall back to 60 for " + invalidVolumes[i]);
            }

            AppSettings minVol = new AppSettings();
            minVol.MusicVolumePercent = 10;
            minVol.Sanitize();
            AssertEqual(10, minVol.MusicVolumePercent, "Boundary volume 10 is valid");

            AppSettings maxVol = new AppSettings();
            maxVol.MusicVolumePercent = 100;
            maxVol.Sanitize();
            AssertEqual(100, maxVol.MusicVolumePercent, "Boundary volume 100 is valid");

            string[] invalidModes = new string[] { null, "", "   ", "Bogus", "SoundOnly" };
            for (int i = 0; i < invalidModes.Length; i++)
            {
                AssertEqual(ReminderMode.AudioOnly, ReminderModePolicy.ParseOrDefault(invalidModes[i]), "ParseOrDefault invalid mode");

                AppSettings s = new AppSettings();
                s.ReminderMode = invalidModes[i];
                s.Sanitize();
                AssertEqual(ReminderModePolicy.AudioOnlyName, s.ReminderMode, "Sanitize invalid ReminderMode");
                AssertEqual(ReminderMode.AudioOnly, s.GetReminderMode(), "GetReminderMode invalid fallback");
            }

            AssertEqual(ReminderMode.AudioOnly, ReminderModePolicy.ParseOrDefault("audioonly"), "Case-insensitive AudioOnly");
            AssertEqual(ReminderMode.AudioAndNotification, ReminderModePolicy.ParseOrDefault("  audioAndNotification "), "Case-insensitive AudioAndNotification");
            AssertEqual(ReminderMode.NotificationOnly, ReminderModePolicy.ParseOrDefault("NOTIFICATIONONLY"), "Case-insensitive NotificationOnly");

            AppSettings normalizedCase = AppSettings.DeserializeFromJson("{\"ReminderMode\":\"audioandnotification\"}");
            AssertEqual(ReminderModePolicy.AudioAndNotificationName, normalizedCase.ReminderMode, "Sanitize normalizes ReminderMode casing");
        }

        private static void TestReminderModeDispatchMatrix()
        {
            AssertEqual(true, ReminderModePolicy.PlaysAudio(ReminderMode.AudioOnly), "AudioOnly plays audio");
            AssertEqual(false, ReminderModePolicy.ShowsNotification(ReminderMode.AudioOnly), "AudioOnly hides notification");

            AssertEqual(true, ReminderModePolicy.PlaysAudio(ReminderMode.AudioAndNotification), "AudioAndNotification plays audio");
            AssertEqual(true, ReminderModePolicy.ShowsNotification(ReminderMode.AudioAndNotification), "AudioAndNotification shows notification");

            AssertEqual(false, ReminderModePolicy.PlaysAudio(ReminderMode.NotificationOnly), "NotificationOnly skips audio");
            AssertEqual(true, ReminderModePolicy.ShowsNotification(ReminderMode.NotificationOnly), "NotificationOnly shows notification");

            ReminderMode[] modes = new ReminderMode[]
            {
                ReminderMode.AudioOnly,
                ReminderMode.AudioAndNotification,
                ReminderMode.NotificationOnly
            };
            int[] preWarnings = new int[] { 0, 5 };
            bool[] scheduleFlags = new bool[] { false, true };

            for (int s = 0; s < scheduleFlags.Length; s++)
            {
                bool scheduleEnabled = scheduleFlags[s];
                for (int w = 0; w < preWarnings.Length; w++)
                {
                    int preWarning = preWarnings[w];
                    for (int m = 0; m < modes.Length; m++)
                    {
                        ReminderMode mode = modes[m];
                        bool active = scheduleEnabled && preWarning > 0;
                        bool expectedAudio = active && (mode == ReminderMode.AudioOnly || mode == ReminderMode.AudioAndNotification);
                        bool expectedNotif = active && (mode == ReminderMode.AudioAndNotification || mode == ReminderMode.NotificationOnly);

                        string label = string.Format("sched={0}, pre={1}, mode={2}", scheduleEnabled, preWarning, mode);
                        AssertEqual(expectedAudio, ReminderModePolicy.ShouldPlayAudio(scheduleEnabled, preWarning, mode), "ShouldPlayAudio " + label);
                        AssertEqual(expectedNotif, ReminderModePolicy.ShouldShowNotification(scheduleEnabled, preWarning, mode), "ShouldShowNotification " + label);
                    }
                }
            }
        }

        private static void TestMelodySynthesizerDurationsAndWavHeader()
        {
            VerifyMelodyDurationAndWav(MelodyKind.Primary, 242550, 10.0, 12.0);
            VerifyMelodyDurationAndWav(MelodyKind.FinalOneMinute, 121275, 5.0, 6.0);
        }

        private static void VerifyMelodyDurationAndWav(MelodyKind kind, int expectedSamples, double minSeconds, double maxSeconds)
        {
            short[] pcm = SleepMelodySynthesizer.SynthesizePcm(kind, 60);
            AssertEqual(expectedSamples, pcm.Length, kind + " sample count");

            double durationSec = (double)pcm.Length / SleepMelodySynthesizer.SampleRateHz;
            AssertTrue(durationSec >= minSeconds && durationSec <= maxSeconds,
                string.Format("{0} duration {1:F2}s must be within [{2:F1}s, {3:F1}s]", kind, durationSec, minSeconds, maxSeconds));

            byte[] wav = SleepMelodySynthesizer.BuildWavBytes(kind, 60);
            int expectedDataBytes = pcm.Length * 2;
            AssertEqual(44 + expectedDataBytes, wav.Length, kind + " WAV byte length");

            AssertEqual("RIFF", Encoding.ASCII.GetString(wav, 0, 4), kind + " RIFF tag");
            AssertEqual(36 + expectedDataBytes, ReadInt32LE(wav, 4), kind + " RIFF chunk size");
            AssertEqual("WAVE", Encoding.ASCII.GetString(wav, 8, 4), kind + " WAVE tag");
            AssertEqual("fmt ", Encoding.ASCII.GetString(wav, 12, 4), kind + " fmt tag");
            AssertEqual(16, ReadInt32LE(wav, 16), kind + " PCM fmt size");
            AssertEqual(1, ReadInt16LE(wav, 20), kind + " PCM format code");
            AssertEqual(1, ReadInt16LE(wav, 22), kind + " mono channel");
            AssertEqual(22050, ReadInt32LE(wav, 24), kind + " sample rate");
            AssertEqual(44100, ReadInt32LE(wav, 28), kind + " byte rate");
            AssertEqual(2, ReadInt16LE(wav, 32), kind + " block align");
            AssertEqual(16, ReadInt16LE(wav, 34), kind + " bits per sample");
            AssertEqual("data", Encoding.ASCII.GetString(wav, 36, 4), kind + " data tag");
            AssertEqual(expectedDataBytes, ReadInt32LE(wav, 40), kind + " data chunk size");

            // Verify sample payload Little-Endian encoding at start, middle, and end
            int[] checkIndices = new int[] { 0, pcm.Length / 4, pcm.Length / 2, pcm.Length - 1 };
            for (int c = 0; c < checkIndices.Length; c++)
            {
                int idx = checkIndices[c];
                short decoded = (short)ReadInt16LE(wav, 44 + idx * 2);
                AssertEqual(pcm[idx], decoded, kind + " WAV payload mismatch at sample " + idx);
            }
        }

        private static void TestMelodySynthesizerAntiClickAndEnvelope()
        {
            VerifyAntiClickAndEnvelope(MelodyKind.Primary);
            VerifyAntiClickAndEnvelope(MelodyKind.FinalOneMinute);
        }

        private static void VerifyAntiClickAndEnvelope(MelodyKind kind)
        {
            short[] pcm = SleepMelodySynthesizer.SynthesizePcm(kind, 100);

            AssertEqual((short)0, pcm[0], kind + " first sample must be 0");
            AssertEqual((short)0, pcm[pcm.Length - 1], kind + " last sample must be 0");

            int maxAbs = 0;
            for (int i = 0; i < pcm.Length; i++)
            {
                int abs = pcm[i] == short.MinValue ? 32768 : Math.Abs((int)pcm[i]);
                if (abs > maxAbs)
                {
                    maxAbs = abs;
                }
            }

            AssertTrue(maxAbs <= 25000, kind + " max amplitude must be <= 25000 to avoid clipping, got " + maxAbs);
            AssertTrue(maxAbs > 5000, kind + " max amplitude at 100% should be clearly audible, got " + maxAbs);

            int samples20Ms = (int)Math.Round(0.020 * SleepMelodySynthesizer.SampleRateHz);
            int samples100Ms = (int)Math.Round(0.100 * SleepMelodySynthesizer.SampleRateHz);
            int samples400Ms = (int)Math.Round(0.400 * SleepMelodySynthesizer.SampleRateHz);
            int midStart = pcm.Length / 3;
            int midLength = pcm.Length / 3;

            double head20MsRms = ComputeRms(pcm, 0, samples20Ms);
            double fadeInRms = ComputeRms(pcm, 0, samples400Ms);
            double midRms = ComputeRms(pcm, midStart, midLength);
            double tail100MsRms = ComputeRms(pcm, pcm.Length - samples100Ms, samples100Ms);
            double tail20MsRms = ComputeRms(pcm, pcm.Length - samples20Ms, samples20Ms);

            AssertTrue(midRms > 1000.0, kind + " mid-section RMS should be audible, got " + midRms);
            AssertTrue(head20MsRms < midRms * 0.1, kind + " first 20ms RMS must be much lower than mid-section");
            AssertTrue(fadeInRms < midRms, kind + " fade-in RMS must be lower than mid-section");
            AssertTrue(tail100MsRms < midRms * 0.1, kind + " last 100ms RMS must be much lower than mid-section");
            AssertTrue(tail20MsRms <= tail100MsRms + 1e-6, kind + " last 20ms RMS must converge toward 0");
            AssertTrue(tail20MsRms < 50.0, kind + " last 20ms RMS must be near silence, got " + tail20MsRms);
        }

        private static void TestMelodySynthesizerVolumeMonotonicityAndNormalization()
        {
            MelodyKind[] kinds = new MelodyKind[] { MelodyKind.Primary, MelodyKind.FinalOneMinute };
            for (int k = 0; k < kinds.Length; k++)
            {
                MelodyKind kind = kinds[k];
                short[] pcm10 = SleepMelodySynthesizer.SynthesizePcm(kind, 10);
                short[] pcm60 = SleepMelodySynthesizer.SynthesizePcm(kind, 60);
                short[] pcm100 = SleepMelodySynthesizer.SynthesizePcm(kind, 100);

                double rms10 = ComputeRms(pcm10, 0, pcm10.Length);
                double rms60 = ComputeRms(pcm60, 0, pcm60.Length);
                double rms100 = ComputeRms(pcm100, 0, pcm100.Length);

                AssertTrue(rms10 > 0.0, kind + " RMS(10%) must be > 0");
                AssertTrue(rms10 < rms60, string.Format("{0} RMS(10%)={1:F2} must be < RMS(60%)={2:F2}", kind, rms10, rms60));
                AssertTrue(rms60 < rms100, string.Format("{0} RMS(60%)={1:F2} must be < RMS(100%)={2:F2}", kind, rms60, rms100));

                // Out-of-range volume falls back to 60%
                int[] invalidVolumes = new int[] { -10, 0, 9, 101, 999 };
                for (int i = 0; i < invalidVolumes.Length; i++)
                {
                    short[] fallbackPcm = SleepMelodySynthesizer.SynthesizePcm(kind, invalidVolumes[i]);
                    AssertEqual(pcm60.Length, fallbackPcm.Length, kind + " fallback length");
                    AssertEqual(pcm60[pcm60.Length / 2], fallbackPcm[fallbackPcm.Length / 2],
                        kind + " out-of-range volume " + invalidVolumes[i] + " must match 60% sample");
                }
            }
        }

        private static double ComputeRms(short[] samples, int offset, int count)
        {
            double sumSq = 0.0;
            for (int i = 0; i < count; i++)
            {
                double v = samples[offset + i];
                sumSq += v * v;
            }
            return Math.Sqrt(sumSq / count);
        }

        private static int ReadInt16LE(byte[] buffer, int offset)
        {
            return (short)(buffer[offset] | (buffer[offset + 1] << 8));
        }

        private static int ReadInt32LE(byte[] buffer, int offset)
        {
            return buffer[offset]
                | (buffer[offset + 1] << 8)
                | (buffer[offset + 2] << 16)
                | (buffer[offset + 3] << 24);
        }

        private sealed class FakeSystemAudioMuteBackend : ISystemAudioMuteBackend
        {
            public bool CurrentMuted;
            public bool Available = true;
            public bool SetShouldSucceed = true;
            public int GetCallCount;
            public int SetCallCount;
            public int SetTrueCount;
            public int SetFalseCount;

            public FakeSystemAudioMuteBackend(bool initialMuted)
            {
                CurrentMuted = initialMuted;
            }

            public bool TryGetMasterMute(out bool isMuted)
            {
                GetCallCount++;
                if (!Available)
                {
                    isMuted = false;
                    return false;
                }

                isMuted = CurrentMuted;
                return true;
            }

            public bool TrySetMasterMute(bool mute)
            {
                SetCallCount++;
                if (!Available || !SetShouldSucceed)
                {
                    return false;
                }

                CurrentMuted = mute;
                if (mute)
                {
                    SetTrueCount++;
                }
                else
                {
                    SetFalseCount++;
                }
                return true;
            }
        }

        private sealed class InMemoryMuteStateStore : IMuteStateStore
        {
            public MuteRecoveryState Stored;
            public int SaveCount;
            public int ClearCount;

            public MuteRecoveryState Load()
            {
                return Stored != null ? Stored.Clone() : null;
            }

            public bool Save(MuteRecoveryState state)
            {
                SaveCount++;
                Stored = state != null ? state.Clone() : null;
                return true;
            }

            public void Clear()
            {
                ClearCount++;
                Stored = null;
            }
        }

        private static void TestMuteGuardUnmutedEnterAndExit()
        {
            FakeSystemAudioMuteBackend backend = new FakeSystemAudioMuteBackend(false);
            InMemoryMuteStateStore store = new InMemoryMuteStateStore();
            WindowsMuteGuard guard = new WindowsMuteGuard(backend, store);

            DateTime endUtc = new DateTime(2026, 12, 21, 18, 30, 0, DateTimeKind.Utc);
            guard.OnEnterLock(true, endUtc, false);

            AssertEqual(true, backend.CurrentMuted, "System must be muted on lock entry");
            AssertEqual(1, backend.SetTrueCount, "Should call SetMute(true) once");
            AssertTrue(store.Stored != null && store.Stored.MutedByApp, "Recovery state must be persisted");
            AssertEqual(false, store.Stored.PriorMuted, "PriorMuted must be recorded as false");
            AssertEqual(endUtc.Ticks, store.Stored.LockEndUtcTicks, "LockEndUtcTicks mismatch");
            AssertEqual(false, store.Stored.IsTestMode, "IsTestMode must be false");

            guard.OnExitLock();

            AssertEqual(false, backend.CurrentMuted, "System must be unmuted on lock exit");
            AssertEqual(1, backend.SetFalseCount, "Should call SetMute(false) once");
            AssertTrue(store.Stored == null, "Recovery state must be cleared on exit");
            AssertEqual(false, guard.HasActiveMuteState, "Active mute state must be cleared");
        }

        private static void TestMuteGuardAlreadyMutedNeverUnmutes()
        {
            FakeSystemAudioMuteBackend backend = new FakeSystemAudioMuteBackend(true);
            InMemoryMuteStateStore store = new InMemoryMuteStateStore();
            WindowsMuteGuard guard = new WindowsMuteGuard(backend, store);

            DateTime endUtc = new DateTime(2026, 12, 21, 18, 30, 0, DateTimeKind.Utc);
            guard.OnEnterLock(true, endUtc, false);

            AssertEqual(true, backend.CurrentMuted, "System remains muted");
            AssertEqual(0, backend.SetFalseCount, "Must never call SetMute(false)");
            AssertTrue(store.Stored != null && store.Stored.MutedByApp && store.Stored.PriorMuted,
                "Persisted state must capture PriorMuted=true");

            guard.OnExitLock();

            AssertEqual(true, backend.CurrentMuted, "System must stay muted after unlock");
            AssertEqual(0, backend.SetFalseCount, "Must NEVER unmute a previously muted system");
            AssertTrue(store.Stored == null, "Recovery state must still be cleared on exit");
        }

        private static void TestMuteGuardDisabledDoesNotTouchBackend()
        {
            FakeSystemAudioMuteBackend backend = new FakeSystemAudioMuteBackend(false);
            InMemoryMuteStateStore store = new InMemoryMuteStateStore();
            WindowsMuteGuard guard = new WindowsMuteGuard(backend, store);

            guard.OnEnterLock(false, DateTime.UtcNow.AddMinutes(30), false);
            guard.OnExitLock();

            AssertEqual(0, backend.GetCallCount, "Backend Get must not be called when AutoMuteOnLock=false");
            AssertEqual(0, backend.SetCallCount, "Backend Set must not be called when AutoMuteOnLock=false");
            AssertEqual(0, store.SaveCount, "Store Save must not be called when AutoMuteOnLock=false");
            AssertEqual(false, backend.CurrentMuted, "Mute state remains unchanged");
        }

        private static void TestMuteGuardRebootStillInLockPreservesPrior()
        {
            // Process 1: user had sound ON -> enters scheduled lock -> muted & persisted -> hard reboot!
            FakeSystemAudioMuteBackend backend = new FakeSystemAudioMuteBackend(false);
            InMemoryMuteStateStore sharedStore = new InMemoryMuteStateStore();
            WindowsMuteGuard beforeReboot = new WindowsMuteGuard(backend, sharedStore);

            DateTime endUtc = new DateTime(2026, 12, 21, 18, 30, 0, DateTimeKind.Utc);
            beforeReboot.OnEnterLock(true, endUtc, false);
            AssertEqual(true, backend.CurrentMuted, "Muted before reboot");

            // Process 2 starts after reboot while STILL inside scheduled lock window
            WindowsMuteGuard afterReboot = new WindowsMuteGuard(backend, sharedStore);
            afterReboot.RecoverOnStartup(endUtc.AddMinutes(-20), true);

            AssertEqual(true, backend.CurrentMuted, "Must remain muted during active lock after reboot");
            AssertTrue(sharedStore.Stored != null && !sharedStore.Stored.PriorMuted,
                "Original PriorMuted=false must be preserved after startup recovery");

            // EvaluateState calls OnEnterLock again while system is already muted!
            afterReboot.OnEnterLock(true, endUtc, false);
            AssertTrue(sharedStore.Stored != null && !sharedStore.Stored.PriorMuted,
                "OnEnterLock after reboot must NOT overwrite PriorMuted=false with true");

            // Lock ends -> must restore sound!
            afterReboot.OnExitLock();
            AssertEqual(false, backend.CurrentMuted, "Sound must be restored once lock ends after reboot");
            AssertTrue(sharedStore.Stored == null, "Persisted file cleared on unlock");
        }

        private static void TestMuteGuardRebootExpiredRestoresImmediately()
        {
            FakeSystemAudioMuteBackend backend = new FakeSystemAudioMuteBackend(false);
            InMemoryMuteStateStore sharedStore = new InMemoryMuteStateStore();
            WindowsMuteGuard beforeReboot = new WindowsMuteGuard(backend, sharedStore);

            DateTime endUtc = new DateTime(2026, 12, 21, 18, 30, 0, DateTimeKind.Utc);
            beforeReboot.OnEnterLock(true, endUtc, false);
            AssertEqual(true, backend.CurrentMuted, "Muted before reboot");

            // Reboot completes AFTER lock window ended
            WindowsMuteGuard afterReboot = new WindowsMuteGuard(backend, sharedStore);
            afterReboot.RecoverOnStartup(endUtc.AddMinutes(15), false);

            AssertEqual(false, backend.CurrentMuted, "Expired reboot must restore unmuted state immediately");
            AssertTrue(sharedStore.Stored == null, "Expired reboot must clear persisted state");

            // Also verify already-muted case does NOT unmute on expired reboot
            FakeSystemAudioMuteBackend alreadyMutedBackend = new FakeSystemAudioMuteBackend(true);
            InMemoryMuteStateStore mutedStore = new InMemoryMuteStateStore();
            new WindowsMuteGuard(alreadyMutedBackend, mutedStore).OnEnterLock(true, endUtc, false);
            new WindowsMuteGuard(alreadyMutedBackend, mutedStore).RecoverOnStartup(endUtc.AddMinutes(15), false);

            AssertEqual(true, alreadyMutedBackend.CurrentMuted, "Expired reboot must keep prior muted system muted");
            AssertEqual(0, alreadyMutedBackend.SetFalseCount, "Must never call SetMute(false) when PriorMuted=true");
            AssertTrue(mutedStore.Stored == null, "Persisted state cleared");
        }

        private static void TestMuteGuardTestModeCrashAlwaysRestores()
        {
            DateTime endUtc = DateTime.UtcNow.AddSeconds(15);

            // Case A: inActiveWindow = false
            FakeSystemAudioMuteBackend backendA = new FakeSystemAudioMuteBackend(false);
            InMemoryMuteStateStore storeA = new InMemoryMuteStateStore();
            new WindowsMuteGuard(backendA, storeA).OnEnterLock(true, endUtc, true);
            AssertEqual(true, backendA.CurrentMuted, "Test mode muted system");

            new WindowsMuteGuard(backendA, storeA).RecoverOnStartup(DateTime.UtcNow, false);
            AssertEqual(false, backendA.CurrentMuted, "Test mode crash (inactive window) must restore immediately");
            AssertTrue(storeA.Stored == null, "Store A cleared");

            // Case B: inActiveWindow = true (even if scheduled window happened to start, test marker must restore)
            FakeSystemAudioMuteBackend backendB = new FakeSystemAudioMuteBackend(false);
            InMemoryMuteStateStore storeB = new InMemoryMuteStateStore();
            new WindowsMuteGuard(backendB, storeB).OnEnterLock(true, endUtc, true);
            AssertEqual(true, backendB.CurrentMuted, "Test mode B muted system");

            new WindowsMuteGuard(backendB, storeB).RecoverOnStartup(DateTime.UtcNow, true);
            AssertEqual(false, backendB.CurrentMuted, "Test mode crash (active window) must restore immediately");
            AssertTrue(storeB.Stored == null, "Store B cleared");
        }

        private static void TestMuteGuardRestoreOnProcessExit()
        {
            DateTime endUtc = DateTime.UtcNow.AddMinutes(30);

            // 1. Scheduled lock still active on process exit (e.g. OS reboot) -> preserve file & stay muted
            FakeSystemAudioMuteBackend backendSched = new FakeSystemAudioMuteBackend(false);
            InMemoryMuteStateStore storeSched = new InMemoryMuteStateStore();
            WindowsMuteGuard guardSched = new WindowsMuteGuard(backendSched, storeSched);
            guardSched.OnEnterLock(true, endUtc, false);
            guardSched.RestoreOnProcessExit(true);

            AssertEqual(true, backendSched.CurrentMuted, "Scheduled lock exit during active window keeps mute");
            AssertTrue(storeSched.Stored != null && storeSched.Stored.MutedByApp,
                "Scheduled lock exit during active window preserves recovery file for reboot");

            // 2. Scheduled lock no longer active on process exit -> restore & clear
            guardSched.RestoreOnProcessExit(false);
            AssertEqual(false, backendSched.CurrentMuted, "Process exit outside scheduled lock restores sound");
            AssertTrue(storeSched.Stored == null, "Process exit outside scheduled lock clears file");

            // 3. Test mode on process exit -> always restore & clear even if flag says true
            FakeSystemAudioMuteBackend backendTest = new FakeSystemAudioMuteBackend(false);
            InMemoryMuteStateStore storeTest = new InMemoryMuteStateStore();
            WindowsMuteGuard guardTest = new WindowsMuteGuard(backendTest, storeTest);
            guardTest.OnEnterLock(true, endUtc, true);
            guardTest.RestoreOnProcessExit(true);

            AssertEqual(false, backendTest.CurrentMuted, "Test mode process exit always restores sound");
            AssertTrue(storeTest.Stored == null, "Test mode process exit always clears file");
        }

        private static void TestFileMuteStateStoreRoundTrip()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "SleepEnforcerMuteStoreTest_" + Guid.NewGuid().ToString("N"));
            string statePath = Path.Combine(tempDir, "mute-state.json");

            try
            {
                FileMuteStateStore store = new FileMuteStateStore(statePath);
                AssertTrue(store.Load() == null, "Missing file must load as null");

                MuteRecoveryState state = new MuteRecoveryState();
                state.MutedByApp = true;
                state.PriorMuted = false;
                state.LockEndUtcTicks = new DateTime(2026, 12, 21, 18, 30, 0, DateTimeKind.Utc).Ticks;
                state.IsTestMode = true;

                AssertTrue(store.Save(state), "Initial Save must succeed");
                AssertTrue(File.Exists(statePath), "State file must exist on disk");

                MuteRecoveryState loaded = store.Load();
                AssertTrue(loaded != null, "Loaded state must not be null");
                AssertEqual(true, loaded.MutedByApp, "Loaded MutedByApp");
                AssertEqual(false, loaded.PriorMuted, "Loaded PriorMuted");
                AssertEqual(state.LockEndUtcTicks, loaded.LockEndUtcTicks, "Loaded LockEndUtcTicks");
                AssertEqual(true, loaded.IsTestMode, "Loaded IsTestMode");

                // Overwrite existing file cleanly via atomic temp replacement
                state.PriorMuted = true;
                state.IsTestMode = false;
                AssertTrue(store.Save(state), "Overwrite Save must succeed");
                MuteRecoveryState overwritten = store.Load();
                AssertTrue(overwritten != null && overwritten.PriorMuted && !overwritten.IsTestMode,
                    "Overwritten fields must persist cleanly");

                // Corrupt JSON degrades to null safely
                File.WriteAllText(statePath, "{not-valid-json", Encoding.UTF8);
                AssertTrue(store.Load() == null, "Corrupt JSON must load safely as null");

                store.Clear();
                AssertTrue(!File.Exists(statePath), "Clear must delete file");
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempDir))
                    {
                        Directory.Delete(tempDir, true);
                    }
                }
                catch
                {
                }
            }
        }

        private static void TestMuteGuardNoAudioDeviceDegradesSafely()
        {
            FakeSystemAudioMuteBackend unavailable = new FakeSystemAudioMuteBackend(false);
            unavailable.Available = false;
            InMemoryMuteStateStore store = new InMemoryMuteStateStore();
            WindowsMuteGuard guard = new WindowsMuteGuard(unavailable, store);

            guard.OnEnterLock(true, DateTime.UtcNow.AddMinutes(10), false);
            AssertTrue(store.Stored == null, "Must not persist recovery state when audio endpoint is unavailable");
            AssertEqual(0, store.SaveCount, "Save must not be called when TryGetMasterMute fails");
            AssertEqual(false, guard.HasActiveMuteState, "No active mute state");

            guard.OnExitLock();
            guard.RestoreOnProcessExit(false);
        }

        private static void TestQaMelodyAdjacentDeltaAndBounds()
        {
            MelodyKind[] kinds = new MelodyKind[] { MelodyKind.Primary, MelodyKind.FinalOneMinute };
            int[] volumes = new int[] { 10, 60, 100 };

            for (int k = 0; k < kinds.Length; k++)
            {
                MelodyKind kind = kinds[k];
                double minSec = kind == MelodyKind.Primary ? 10.0 : 5.0;
                double maxSec = kind == MelodyKind.Primary ? 12.0 : 6.0;

                for (int v = 0; v < volumes.Length; v++)
                {
                    int vol = volumes[v];
                    short[] pcm = SleepMelodySynthesizer.SynthesizePcm(kind, vol);
                    double sec = (double)pcm.Length / SleepMelodySynthesizer.SampleRateHz;
                    AssertTrue(sec >= minSec && sec <= maxSec,
                        string.Format("{0}@{1}% duration {2:F2}s out of [{3:F1},{4:F1}]", kind, vol, sec, minSec, maxSec));
                    AssertEqual((short)0, pcm[0], kind + "@" + vol + "% start must be 0");
                    AssertEqual((short)0, pcm[pcm.Length - 1], kind + "@" + vol + "% end must be 0");

                    int maxAbs = 0;
                    int maxDelta = 0;
                    for (int i = 0; i < pcm.Length; i++)
                    {
                        int cur = pcm[i];
                        int absVal = Math.Abs(cur);
                        if (absVal > maxAbs)
                        {
                            maxAbs = absVal;
                        }
                        if (i > 0)
                        {
                            int delta = Math.Abs(cur - (int)pcm[i - 1]);
                            if (delta > maxDelta)
                            {
                                maxDelta = delta;
                            }
                        }
                    }

                    AssertTrue(maxAbs <= 25000, kind + "@" + vol + "% clipping detected: " + maxAbs);
                    AssertTrue(maxDelta < 8000, kind + "@" + vol + "% click/pop step jump detected: " + maxDelta);
                }
            }
        }

        private static void TestQaMuteGuardMultiRoundCleanLifecycle()
        {
            FakeSystemAudioMuteBackend backend = new FakeSystemAudioMuteBackend(false);
            InMemoryMuteStateStore store = new InMemoryMuteStateStore();
            WindowsMuteGuard guard = new WindowsMuteGuard(backend, store);

            DateTime t1 = new DateTime(2026, 12, 21, 18, 0, 0, DateTimeKind.Utc);
            // Round 1: unmuted -> scheduled lock -> unlock
            guard.OnEnterLock(true, t1.AddMinutes(60), false);
            AssertEqual(true, backend.CurrentMuted, "Round 1 muted");
            AssertEqual(true, guard.HasActiveMuteState, "Round 1 active state");
            guard.OnExitLock();
            AssertEqual(false, backend.CurrentMuted, "Round 1 restored unmuted");
            AssertEqual(false, guard.HasActiveMuteState, "Round 1 cleared active state");
            AssertTrue(store.Stored == null, "Round 1 cleared store");

            // Round 2: user manually muted before test lock -> stays muted on exit
            backend.CurrentMuted = true;
            guard.OnEnterLock(true, t1.AddSeconds(15), true);
            guard.OnExitLock();
            AssertEqual(true, backend.CurrentMuted, "Round 2 must remain muted");
            AssertEqual(false, guard.HasActiveMuteState, "Round 2 cleared active state");
            AssertTrue(store.Stored == null, "Round 2 cleared store");

            // Round 3: user unmuted again -> AutoMuteOnLock=false -> backend untouched
            backend.CurrentMuted = false;
            int prevGet = backend.GetCallCount;
            int prevSet = backend.SetCallCount;
            guard.OnEnterLock(false, t1.AddMinutes(30), false);
            guard.OnExitLock();
            AssertEqual(prevGet, backend.GetCallCount, "Round 3 disabled Get count unchanged");
            AssertEqual(prevSet, backend.SetCallCount, "Round 3 disabled Set count unchanged");
            AssertEqual(false, backend.CurrentMuted, "Round 3 remains unmuted");

            // Round 4: unmuted -> test lock -> unlock -> clean restore
            guard.OnEnterLock(true, t1.AddSeconds(10), true);
            AssertEqual(true, backend.CurrentMuted, "Round 4 muted");
            guard.OnExitLock();
            AssertEqual(false, backend.CurrentMuted, "Round 4 restored unmuted");
            AssertEqual(false, guard.HasActiveMuteState, "Round 4 cleared active state");
            AssertTrue(store.Stored == null, "Round 4 cleared store");
        }

        private static void TestQaMuteGuardCorruptDiskRecovery()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "SleepEnforcerQaCorruptMute_" + Guid.NewGuid().ToString("N"));
            string statePath = Path.Combine(tempDir, "mute-state.json");

            try
            {
                Directory.CreateDirectory(tempDir);
                string[] badPayloads = new string[] { "", "   ", "{", "{\"MutedByApp\":", "NOT_JSON_AT_ALL" };
                for (int i = 0; i < badPayloads.Length; i++)
                {
                    File.WriteAllText(statePath, badPayloads[i], Encoding.UTF8);
                    FakeSystemAudioMuteBackend backend = new FakeSystemAudioMuteBackend(false);
                    FileMuteStateStore store = new FileMuteStateStore(statePath);
                    WindowsMuteGuard guard = new WindowsMuteGuard(backend, store);

                    guard.RecoverOnStartup(DateTime.UtcNow, false);
                    AssertEqual(false, backend.CurrentMuted, "Corrupt payload must not mutate audio state");
                    AssertEqual(0, backend.SetCallCount, "Corrupt payload must not call SetMute");
                    AssertEqual(false, guard.HasActiveMuteState, "Corrupt payload leaves no active mute state");

                    // Subsequent valid lock/unlock overwrites corrupt file and cleans up
                    guard.OnEnterLock(true, DateTime.UtcNow.AddMinutes(10), false);
                    AssertEqual(true, backend.CurrentMuted, "Valid lock after corrupt file mutes cleanly");
                    guard.OnExitLock();
                    AssertEqual(false, backend.CurrentMuted, "Valid unlock after corrupt file restores cleanly");
                    AssertTrue(!File.Exists(statePath), "Clean exit deletes state file");
                }
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempDir))
                    {
                        Directory.Delete(tempDir, true);
                    }
                }
                catch
                {
                }
            }
        }

        private static void TestQaPhysicalLegacyV2FileUpgrade()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "SleepEnforcerQaLegacyV2_" + Guid.NewGuid().ToString("N"));
            string settingsPath = Path.Combine(tempDir, "settings.json");

            try
            {
                Directory.CreateDirectory(tempDir);
                string legacyV2Json =
                    "{" +
                    "\"AutoStartEnabled\":false," +
                    "\"BlockControllerApps\":false," +
                    "\"DurationMinutes\":90," +
                    "\"EnabledDays\":[false,true,true,true,true,true,false]," +
                    "\"PreWarningMinutes\":15," +
                    "\"ReminderMessage\":\"舊版 2.0 實體設定檔\"," +
                    "\"ScheduleEnabled\":true," +
                    "\"StartHour\":23," +
                    "\"StartMinute\":30" +
                    "}";
                File.WriteAllText(settingsPath, legacyV2Json, Encoding.UTF8);

                AppSettings loaded = AppSettings.LoadOrDefault(settingsPath);
                AssertEqual(true, loaded.ScheduleEnabled, "Physical v2.0 ScheduleEnabled");
                AssertEqual(23, loaded.StartHour, "Physical v2.0 StartHour");
                AssertEqual(30, loaded.StartMinute, "Physical v2.0 StartMinute");
                AssertEqual(90, loaded.DurationMinutes, "Physical v2.0 DurationMinutes");
                AssertEqual(15, loaded.PreWarningMinutes, "Physical v2.0 PreWarningMinutes");
                AssertEqual("舊版 2.0 實體設定檔", loaded.ReminderMessage, "Physical v2.0 ReminderMessage");
                AssertEqual(false, loaded.AutoStartEnabled, "Physical v2.0 AutoStartEnabled");
                AssertEqual(false, loaded.BlockControllerApps, "Physical v2.0 BlockControllerApps");
                AssertEqual(false, loaded.EnabledDays[0], "Physical v2.0 Sunday");
                AssertEqual(true, loaded.EnabledDays[1], "Physical v2.0 Monday");

                AssertEqual(ReminderMode.AudioOnly, loaded.GetReminderMode(), "Physical v2.0 default ReminderMode");
                AssertEqual(60, loaded.MusicVolumePercent, "Physical v2.0 default MusicVolumePercent");
                AssertEqual(true, loaded.AutoMuteOnLock, "Physical v2.0 default AutoMuteOnLock");

                // Corrupted physical file falls back safely to defaults without throwing
                File.WriteAllText(settingsPath, "{broken-json", Encoding.UTF8);
                AppSettings corruptFallback = AppSettings.LoadOrDefault(settingsPath);
                AssertEqual(ReminderMode.AudioOnly, corruptFallback.GetReminderMode(), "Corrupt settings fallback ReminderMode");
                AssertEqual(60, corruptFallback.MusicVolumePercent, "Corrupt settings fallback Volume");
                AssertEqual(true, corruptFallback.AutoMuteOnLock, "Corrupt settings fallback AutoMuteOnLock");

                // Missing file returns clean defaults
                AppSettings missingFallback = AppSettings.LoadOrDefault(Path.Combine(tempDir, "does-not-exist.json"));
                AssertEqual(ReminderMode.AudioOnly, missingFallback.GetReminderMode(), "Missing file fallback ReminderMode");
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempDir))
                    {
                        Directory.Delete(tempDir, true);
                    }
                }
                catch
                {
                }
            }
        }

        private static void TestQaMelodyPlayerSafeLifecycle()
        {
            WindowsSleepMelodyPlayer player = new WindowsSleepMelodyPlayer();
            AssertEqual(false, player.IsPlaying, "New player must not be playing");
            player.Stop();
            player.Stop();
            AssertEqual(false, player.IsPlaying, "Stop on idle must stay not playing");

            player.Dispose();
            player.Dispose();
            // Post-dispose Play must be a silent no-op and never set IsPlaying=true
            player.Play(MelodyKind.Primary, 60);
            AssertEqual(false, player.IsPlaying, "Play after Dispose must be ignored");
        }

        private static void TestSedentarySettingsDefaultsAndRoundTrip()
        {
            AppSettings defaults = new AppSettings();
            AssertEqual(false, defaults.SedentaryGuardEnabled, "Default SedentaryGuardEnabled must be false");
            AssertEqual(9, defaults.WorkStartHour, "Default WorkStartHour");
            AssertEqual(0, defaults.WorkStartMinute, "Default WorkStartMinute");
            AssertEqual(18, defaults.WorkEndHour, "Default WorkEndHour");
            AssertEqual(0, defaults.WorkEndMinute, "Default WorkEndMinute");
            AssertEqual(7, defaults.WorkEnabledDays.Length, "Default WorkEnabledDays length");
            AssertEqual(false, defaults.WorkEnabledDays[0], "Default Sunday off");
            AssertEqual(true, defaults.WorkEnabledDays[1], "Default Monday on");
            AssertEqual(true, defaults.WorkEnabledDays[5], "Default Friday on");
            AssertEqual(false, defaults.WorkEnabledDays[6], "Default Saturday off");
            AssertEqual(25, defaults.EyeCareIntervalMinutes, "Default EyeCareIntervalMinutes");
            AssertEqual(40, defaults.EyeCareDurationSeconds, "Default EyeCareDurationSeconds");
            AssertEqual(2, defaults.SedentaryMultiplier, "Default SedentaryMultiplier");
            AssertEqual(5, defaults.SedentaryBreakMinutes, "Default SedentaryBreakMinutes");
            AssertEqual(50, defaults.GetSedentaryIntervalMinutes(), "Default sedentary interval 25*2=50");
            AssertEqual("09:00 – 18:00", defaults.FormatWorkWindowRange(), "Default work range");

            AppSettings custom = new AppSettings();
            custom.SedentaryGuardEnabled = true;
            custom.WorkStartHour = 22;
            custom.WorkStartMinute = 30;
            custom.WorkEndHour = 6;
            custom.WorkEndMinute = 15;
            custom.WorkEnabledDays = new bool[] { true, true, false, false, false, true, true };
            custom.EyeCareIntervalMinutes = 30;
            custom.EyeCareDurationSeconds = 50;
            custom.SedentaryMultiplier = 3;
            custom.SedentaryBreakMinutes = 8;

            AppSettings cloned = custom.Clone();
            cloned.WorkEnabledDays[0] = false;
            AssertEqual(true, custom.WorkEnabledDays[0], "Clone must deep-copy WorkEnabledDays");

            string json = AppSettings.SerializeToJson(custom);
            AppSettings restored = AppSettings.DeserializeFromJson(json);

            AssertEqual(true, restored.SedentaryGuardEnabled, "Round-trip SedentaryGuardEnabled");
            AssertEqual(22, restored.WorkStartHour, "Round-trip WorkStartHour");
            AssertEqual(30, restored.WorkStartMinute, "Round-trip WorkStartMinute");
            AssertEqual(6, restored.WorkEndHour, "Round-trip WorkEndHour");
            AssertEqual(15, restored.WorkEndMinute, "Round-trip WorkEndMinute");
            AssertEqual(true, restored.WorkEnabledDays[0], "Round-trip Sunday");
            AssertEqual(false, restored.WorkEnabledDays[2], "Round-trip Tuesday");
            AssertEqual(30, restored.EyeCareIntervalMinutes, "Round-trip EyeCareIntervalMinutes");
            AssertEqual(50, restored.EyeCareDurationSeconds, "Round-trip EyeCareDurationSeconds");
            AssertEqual(3, restored.SedentaryMultiplier, "Round-trip SedentaryMultiplier");
            AssertEqual(8, restored.SedentaryBreakMinutes, "Round-trip SedentaryBreakMinutes");
            AssertEqual("22:30 – 06:15", restored.FormatWorkWindowRange(), "Custom work range");
        }

        private static void TestSedentarySettingsLegacyV210Upgrade()
        {
            string legacyV210Json =
                "{" +
                "\"AutoMuteOnLock\":false," +
                "\"AutoStartEnabled\":false," +
                "\"BlockControllerApps\":true," +
                "\"DurationMinutes\":90," +
                "\"EnabledDays\":[false,true,true,true,true,true,false]," +
                "\"MusicVolumePercent\":75," +
                "\"PreWarningMinutes\":10," +
                "\"ReminderMessage\":\"早睡早起\"," +
                "\"ReminderMode\":\"AudioAndNotification\"," +
                "\"ScheduleEnabled\":true," +
                "\"StartHour\":23," +
                "\"StartMinute\":45" +
                "}";

            AppSettings upgraded = AppSettings.DeserializeFromJson(legacyV210Json);

            // Existing v2.1.0 fields 100% preserved
            AssertEqual(true, upgraded.ScheduleEnabled, "v2.1.0 ScheduleEnabled preserved");
            AssertEqual(23, upgraded.StartHour, "v2.1.0 StartHour preserved");
            AssertEqual(45, upgraded.StartMinute, "v2.1.0 StartMinute preserved");
            AssertEqual(90, upgraded.DurationMinutes, "v2.1.0 DurationMinutes preserved");
            AssertEqual(10, upgraded.PreWarningMinutes, "v2.1.0 PreWarningMinutes preserved");
            AssertEqual("早睡早起", upgraded.ReminderMessage, "v2.1.0 ReminderMessage preserved");
            AssertEqual(false, upgraded.AutoStartEnabled, "v2.1.0 AutoStartEnabled preserved");
            AssertEqual(true, upgraded.BlockControllerApps, "v2.1.0 BlockControllerApps preserved");
            AssertEqual(ReminderMode.AudioAndNotification, upgraded.GetReminderMode(), "v2.1.0 ReminderMode preserved");
            AssertEqual(75, upgraded.MusicVolumePercent, "v2.1.0 MusicVolumePercent preserved");
            AssertEqual(false, upgraded.AutoMuteOnLock, "v2.1.0 AutoMuteOnLock preserved");

            // New sedentary fields initialized safely
            AssertEqual(false, upgraded.SedentaryGuardEnabled, "Upgraded SedentaryGuardEnabled defaults false");
            AssertEqual(9, upgraded.WorkStartHour, "Upgraded WorkStartHour");
            AssertEqual(0, upgraded.WorkStartMinute, "Upgraded WorkStartMinute");
            AssertEqual(18, upgraded.WorkEndHour, "Upgraded WorkEndHour");
            AssertEqual(0, upgraded.WorkEndMinute, "Upgraded WorkEndMinute");
            AssertEqual(false, upgraded.WorkEnabledDays[0], "Upgraded Sunday off");
            AssertEqual(true, upgraded.WorkEnabledDays[1], "Upgraded Monday on");
            AssertEqual(false, upgraded.WorkEnabledDays[6], "Upgraded Saturday off");
            AssertEqual(25, upgraded.EyeCareIntervalMinutes, "Upgraded EyeCareIntervalMinutes");
            AssertEqual(40, upgraded.EyeCareDurationSeconds, "Upgraded EyeCareDurationSeconds");
            AssertEqual(2, upgraded.SedentaryMultiplier, "Upgraded SedentaryMultiplier");
            AssertEqual(5, upgraded.SedentaryBreakMinutes, "Upgraded SedentaryBreakMinutes");

            // Explicit new fields override defaults cleanly
            string explicitV220Json =
                "{" +
                "\"SedentaryGuardEnabled\":true," +
                "\"EyeCareIntervalMinutes\":20," +
                "\"SedentaryMultiplier\":3," +
                "\"WorkEnabledDays\":[true,false,false,false,false,false,true]" +
                "}";
            AppSettings loaded = AppSettings.DeserializeFromJson(explicitV220Json);
            AssertEqual(true, loaded.SedentaryGuardEnabled, "Explicit SedentaryGuardEnabled true");
            AssertEqual(20, loaded.EyeCareIntervalMinutes, "Explicit EyeCareIntervalMinutes");
            AssertEqual(3, loaded.SedentaryMultiplier, "Explicit SedentaryMultiplier");
            AssertEqual(true, loaded.WorkEnabledDays[0], "Explicit Sunday true");
            AssertEqual(false, loaded.WorkEnabledDays[1], "Explicit Monday false");
            AssertEqual(true, loaded.WorkEnabledDays[6], "Explicit Saturday true");
        }

        private static void TestSedentarySettingsSanitizeClamping()
        {
            AppSettings low = new AppSettings();
            low.WorkStartHour = -1;
            low.WorkStartMinute = -10;
            low.WorkEndHour = 24;
            low.WorkEndMinute = 60;
            low.WorkEnabledDays = new bool[] { true, true };
            low.EyeCareIntervalMinutes = 2;
            low.EyeCareDurationSeconds = 5;
            low.SedentaryMultiplier = 0;
            low.SedentaryBreakMinutes = -3;
            low.Sanitize();

            AssertEqual(9, low.WorkStartHour, "Invalid WorkStartHour resets to 9");
            AssertEqual(0, low.WorkStartMinute, "Invalid WorkStartMinute resets to 0");
            AssertEqual(18, low.WorkEndHour, "Invalid WorkEndHour resets to 18");
            AssertEqual(0, low.WorkEndMinute, "Invalid WorkEndMinute resets to 0");
            AssertEqual(7, low.WorkEnabledDays.Length, "Invalid WorkEnabledDays length resets to 7");
            AssertEqual(false, low.WorkEnabledDays[0], "Reset WorkEnabledDays Sunday off");
            AssertEqual(true, low.WorkEnabledDays[1], "Reset WorkEnabledDays Monday on");
            AssertEqual(AppSettings.MinEyeCareIntervalMinutes, low.EyeCareIntervalMinutes, "Clamp min EyeCareIntervalMinutes");
            AssertEqual(AppSettings.MinEyeCareDurationSeconds, low.EyeCareDurationSeconds, "Clamp min EyeCareDurationSeconds");
            AssertEqual(AppSettings.MinSedentaryMultiplier, low.SedentaryMultiplier, "Clamp min SedentaryMultiplier");
            AssertEqual(AppSettings.MinSedentaryBreakMinutes, low.SedentaryBreakMinutes, "Clamp min SedentaryBreakMinutes");

            AppSettings high = new AppSettings();
            high.WorkEnabledDays = null;
            high.EyeCareIntervalMinutes = 999;
            high.EyeCareDurationSeconds = 999;
            high.SedentaryMultiplier = 99;
            high.SedentaryBreakMinutes = 99;
            high.Sanitize();

            AssertEqual(7, high.WorkEnabledDays.Length, "Null WorkEnabledDays resets to 7");
            AssertEqual(AppSettings.MaxEyeCareIntervalMinutes, high.EyeCareIntervalMinutes, "Clamp max EyeCareIntervalMinutes");
            AssertEqual(AppSettings.MaxEyeCareDurationSeconds, high.EyeCareDurationSeconds, "Clamp max EyeCareDurationSeconds");
            AssertEqual(AppSettings.MaxSedentaryMultiplier, high.SedentaryMultiplier, "Clamp max SedentaryMultiplier");
            AssertEqual(AppSettings.MaxSedentaryBreakMinutes, high.SedentaryBreakMinutes, "Clamp max SedentaryBreakMinutes");
        }

        private static void TestSedentarySettingsPresetsAndSummary()
        {
            AppSettings s = new AppSettings();

            s.ApplySedentaryPreset(SedentaryPreset.FlowBalanced);
            AssertEqual(25, s.EyeCareIntervalMinutes, "FlowBalanced interval");
            AssertEqual(40, s.EyeCareDurationSeconds, "FlowBalanced duration");
            AssertEqual(2, s.SedentaryMultiplier, "FlowBalanced multiplier");
            AssertEqual(5, s.SedentaryBreakMinutes, "FlowBalanced break");
            AssertEqual(50, s.GetSedentaryIntervalMinutes(), "FlowBalanced sedentary interval");
            AssertEqual("每 25 分鐘護眼提示 40 秒；每 50 分鐘（×2）強制久坐休息 5 分鐘", s.FormatSedentaryRhythmSummary(), "FlowBalanced summary");

            s.ApplySedentaryPreset(SedentaryPreset.StrictHealth);
            AssertEqual(20, s.EyeCareIntervalMinutes, "StrictHealth interval");
            AssertEqual(40, s.EyeCareDurationSeconds, "StrictHealth duration");
            AssertEqual(3, s.SedentaryMultiplier, "StrictHealth multiplier");
            AssertEqual(5, s.SedentaryBreakMinutes, "StrictHealth break");
            AssertEqual(60, s.GetSedentaryIntervalMinutes(), "StrictHealth sedentary interval");
            AssertEqual("每 20 分鐘護眼提示 40 秒；每 60 分鐘（×3）強制久坐休息 5 分鐘", s.FormatSedentaryRhythmSummary(), "StrictHealth summary");

            s.ApplySedentaryPreset(SedentaryPreset.DeepFlow);
            AssertEqual(50, s.EyeCareIntervalMinutes, "DeepFlow interval");
            AssertEqual(40, s.EyeCareDurationSeconds, "DeepFlow duration");
            AssertEqual(1, s.SedentaryMultiplier, "DeepFlow multiplier");
            AssertEqual(5, s.SedentaryBreakMinutes, "DeepFlow break");
            AssertEqual(50, s.GetSedentaryIntervalMinutes(), "DeepFlow sedentary interval");
            AssertEqual("不插播短護眼；每 50 分鐘直接強制久坐＋護眼大休息 5 分鐘", s.FormatSedentaryRhythmSummary(), "DeepFlow summary");
        }

        private static void TestWorkScheduleSameDayAndWeekdays()
        {
            // 2026-12-21 is Monday
            bool[] weekdays = new bool[] { false, true, true, true, true, true, false };
            WorkSchedulePolicy policy = new WorkSchedulePolicy(new TimeSpan(9, 0, 0), new TimeSpan(18, 0, 0), weekdays, true);

            AssertEqual(false, policy.IsCrossMidnight, "09:00-18:00 is not cross-midnight");
            AssertEqual(true, policy.IsValidWindow, "Valid window");
            AssertEqual(TimeSpan.FromHours(9), policy.WindowDuration, "9h window");

            DateTime monBefore = new DateTime(2026, 12, 21, 8, 59, 59);
            DateTime monStart = new DateTime(2026, 12, 21, 9, 0, 0);
            DateTime monMid = new DateTime(2026, 12, 21, 14, 30, 0);
            DateTime monEnd = new DateTime(2026, 12, 21, 18, 0, 0);

            AssertEqual(false, policy.IsWithinWorkWindow(monBefore), "08:59:59 outside work window");
            AssertEqual(true, policy.IsWithinWorkWindow(monStart), "09:00:00 inside work window");
            AssertEqual(new DateTime(2026, 12, 21, 18, 0, 0), policy.GetCurrentWorkWindowEnd(monMid).Value, "Current window end is 18:00");
            AssertEqual(false, policy.IsWithinWorkWindow(monEnd), "18:00:00 exits work window");

            AssertEqual(monMid, policy.GetNextWorkStart(monMid).Value, "Inside work window returns localNow");
            AssertEqual(monStart, policy.GetNextWorkStart(monBefore).Value, "Before work window returns today 09:00");

            // 2026-12-19 is Saturday
            DateTime saturdayNoon = new DateTime(2026, 12, 19, 12, 0, 0);
            AssertEqual(false, policy.IsWithinWorkWindow(saturdayNoon), "Saturday outside weekdays schedule");
            AssertEqual(new DateTime(2026, 12, 21, 9, 0, 0), policy.GetNextWorkStart(saturdayNoon).Value, "Saturday next work start is Monday 09:00");
        }

        private static void TestWorkScheduleCrossMidnightShift()
        {
            // Monday-only night shift: 22:00 -> Tuesday 06:00 (8 hours)
            bool[] mondayOnly = new bool[] { false, true, false, false, false, false, false };
            WorkSchedulePolicy policy = new WorkSchedulePolicy(new TimeSpan(22, 0, 0), new TimeSpan(6, 0, 0), mondayOnly, true);

            AssertEqual(true, policy.IsCrossMidnight, "22:00-06:00 is cross-midnight");
            AssertEqual(TimeSpan.FromHours(8), policy.WindowDuration, "Cross-midnight duration is 8h");

            // 2026-12-21 is Monday; 2026-12-22 is Tuesday
            DateTime monStart = new DateTime(2026, 12, 21, 22, 0, 0);
            DateTime tueEarly = new DateTime(2026, 12, 22, 3, 30, 0);
            DateTime tueEnd = new DateTime(2026, 12, 22, 6, 0, 0);
            DateTime tueLate = new DateTime(2026, 12, 22, 23, 0, 0);

            AssertEqual(true, policy.IsWithinWorkWindow(monStart), "Monday 22:00 inside shift");
            AssertEqual(tueEnd, policy.GetCurrentWorkWindowEnd(monStart).Value, "Monday shift ends Tuesday 06:00");
            AssertEqual(true, policy.IsWithinWorkWindow(tueEarly), "Tuesday 03:30 inside Monday shift");
            AssertEqual(tueEnd, policy.GetCurrentWorkWindowEnd(tueEarly).Value, "Tuesday 03:30 end is Tuesday 06:00");
            AssertEqual(false, policy.IsWithinWorkWindow(tueEnd), "Tuesday 06:00 exits shift");
            AssertEqual(false, policy.IsWithinWorkWindow(tueLate), "Tuesday 23:00 must NOT activate because Tuesday is disabled");
        }

        private static void TestWorkScheduleStartEqualsEndAndDisabled()
        {
            bool[] allDays = new bool[] { true, true, true, true, true, true, true };
            WorkSchedulePolicy equalWindow = new WorkSchedulePolicy(new TimeSpan(9, 0, 0), new TimeSpan(9, 0, 0), allDays, true);
            DateTime monNoon = new DateTime(2026, 12, 21, 12, 0, 0);

            AssertEqual(false, equalWindow.IsValidWindow, "Start==End must be invalid window");
            AssertEqual(TimeSpan.Zero, equalWindow.WindowDuration, "Start==End duration must be zero");
            AssertEqual(false, equalWindow.IsWithinWorkWindow(monNoon), "Start==End must never activate");
            AssertTrue(!equalWindow.GetNextWorkStart(monNoon).HasValue, "Start==End must have no next start");

            WorkSchedulePolicy disabled = new WorkSchedulePolicy(new TimeSpan(9, 0, 0), new TimeSpan(18, 0, 0), allDays, false);
            AssertEqual(false, disabled.IsWithinWorkWindow(monNoon), "Disabled policy never activates");
            AssertTrue(!disabled.GetNextWorkStart(monNoon).HasValue, "Disabled policy has no next start");

            bool[] noDays = new bool[] { false, false, false, false, false, false, false };
            WorkSchedulePolicy emptyDays = new WorkSchedulePolicy(new TimeSpan(9, 0, 0), new TimeSpan(18, 0, 0), noDays, true);
            AssertEqual(false, emptyDays.IsValidWindow, "No enabled days is invalid");
            AssertEqual(false, emptyDays.IsWithinWorkWindow(monNoon), "No enabled days never activates");
            AssertTrue(!emptyDays.GetNextWorkStart(monNoon).HasValue, "No enabled days has no next start");
        }

        private static SedentaryTickSnapshot AdvanceBySteps(
            SedentaryBreakStateMachine sm,
            ref DateTime localNow,
            ref DateTime utcNow,
            TimeSpan totalDuration,
            TimeSpan stepSize,
            TimeSpan idleDuration,
            bool isNightLockActive)
        {
            SedentaryTickSnapshot snap = null;
            TimeSpan remaining = totalDuration;
            while (remaining > TimeSpan.Zero)
            {
                TimeSpan step = remaining < stepSize ? remaining : stepSize;
                localNow = localNow.Add(step);
                utcNow = utcNow.Add(step);
                snap = sm.Tick(localNow, utcNow, idleDuration, isNightLockActive);
                remaining = remaining - step;
            }
            return snap;
        }

        private static void TestSedentaryStateMachineDualTrackN2WithPreWarningAndDismiss()
        {
            AppSettings settings = new AppSettings();
            settings.SedentaryGuardEnabled = true;
            settings.ApplySedentaryPreset(SedentaryPreset.FlowBalanced); // 25m / 40s / x2 / 5m

            // Start Monday 08:55 (outside legacy 09:00-18:00 work window -> auto-detect enters Working immediately!)
            DateTime localNow = new DateTime(2026, 12, 21, 8, 55, 0);
            DateTime utcNow = new DateTime(2026, 12, 21, 0, 55, 0, DateTimeKind.Utc);
            SedentaryBreakStateMachine sm = new SedentaryBreakStateMachine(settings, localNow, utcNow);
            AssertEqual(SedentaryGuardState.Working, sm.State, "Before 09:00 starts Working in auto-detect mode");

            // Continue at 09:00 (fresh state machine starts cleanly from 00:00)
            localNow = new DateTime(2026, 12, 21, 9, 0, 0);
            utcNow = new DateTime(2026, 12, 21, 1, 0, 0, DateTimeKind.Utc);
            sm = new SedentaryBreakStateMachine(settings, localNow, utcNow);
            SedentaryTickSnapshot snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "09:00 stays Working");
            AssertEqual(TimeSpan.FromMinutes(25), snap.TimeUntilNextCycle, "Initial TimeUntilNextCycle = 25m");
            AssertEqual(TimeSpan.FromMinutes(50), snap.TimeUntilNextSedentaryBreak, "Initial TimeUntilNextSedentaryBreak = 50m");
            AssertEqual(false, snap.IsNextCycleSedentaryBreak, "First cycle is eye-care, not sedentary");

            // Work 10 minutes
            snap = AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "At 10m still Working");
            AssertEqual(TimeSpan.FromMinutes(15), snap.TimeUntilNextCycle, "At 10m -> 15m to eye-care");
            AssertEqual(TimeSpan.FromMinutes(40), snap.TimeUntilNextSedentaryBreak, "At 10m -> 40m to sedentary");

            // Work remaining 15 minutes -> enters EyeCareBanner for 40s
            snap = AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.EyeCareBanner, snap.State, "At 25m enters EyeCareBanner");
            AssertEqual(true, snap.ShouldShowBanner, "EyeCareBanner shows banner");
            AssertEqual(false, snap.ShouldShowOverlay, "EyeCareBanner must NOT show overlay");
            AssertEqual(TimeSpan.FromSeconds(40), snap.PhaseRemaining, "EyeCareBanner remaining = 40s");

            // Complete 40s eye-care naturally -> back to Working with CompletedEyeCycles=1 and EyeCareCompleted event
            snap = AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(10), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "After 40s returns to Working");
            AssertEqual(HealthRewardEvent.EyeCareCompleted, snap.HealthRewardEvent, "EyeCareCompleted emitted on natural finish");
            AssertEqual(1, snap.CompletedEyeCycles, "CompletedEyeCycles incremented to 1");
            AssertEqual(true, snap.IsNextCycleSedentaryBreak, "Second cycle is sedentary break");
            AssertEqual(TimeSpan.FromMinutes(25), snap.TimeUntilNextSedentaryBreak, "25m to sedentary break");

            // Advance 24m30s -> enters PreBreakWarning (30s left)
            snap = AdvanceBySteps(sm, ref localNow, ref utcNow, new TimeSpan(0, 24, 30), TimeSpan.FromSeconds(30), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.PreBreakWarning, snap.State, "At 24:30 enters PreBreakWarning");
            AssertEqual(true, snap.ShouldShowBanner, "PreBreakWarning shows banner initially");
            AssertEqual(TimeSpan.FromSeconds(30), snap.PhaseRemaining, "PreBreakWarning remaining = 30s");

            // Dismissing the 30s warning banner hides banner ONLY, MUST NOT skip sedentary lock and emits NO HP event!
            AssertEqual(HealthRewardEvent.None, sm.DismissCurrentBanner(utcNow), "Dismissing PreBreakWarning gives no HP event");
            localNow = localNow.AddSeconds(10);
            utcNow = utcNow.AddSeconds(10);
            snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.PreBreakWarning, snap.State, "Still in PreBreakWarning after dismiss");
            AssertEqual(true, snap.IsPreBreakBannerDismissed, "IsPreBreakBannerDismissed is true");
            AssertEqual(false, snap.ShouldShowBanner, "Banner hidden after dismiss");
            AssertEqual(TimeSpan.FromSeconds(20), snap.PhaseRemaining, "20s left before lock");

            // Advance final 20s -> enters SedentaryBreakLock for 5 minutes!
            snap = AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(10), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.SedentaryBreakLock, snap.State, "At 25:00 enters SedentaryBreakLock even after dismissing warning");
            AssertEqual(false, snap.ShouldShowBanner, "No banner during overlay");
            AssertEqual(true, snap.ShouldShowOverlay, "Overlay shown during SedentaryBreakLock");
            AssertEqual(TimeSpan.FromMinutes(5), snap.PhaseRemaining, "SedentaryBreakLock remaining = 5m");

            // Complete 5m break -> back to Working with CompletedEyeCycles reset to 0 and SedentaryCompleted event
            snap = AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "After 5m lock returns to Working");
            AssertEqual(HealthRewardEvent.SedentaryCompleted, snap.HealthRewardEvent, "SedentaryCompleted emitted on natural finish");
            AssertEqual(0, snap.CompletedEyeCycles, "CompletedEyeCycles resets to 0");
            AssertEqual(false, snap.ShouldShowOverlay, "Overlay released");

            // Verify manually dismissing EyeCareBanner advances CompletedEyeCycles++ and emits EyeCareSkipped
            snap = AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.EyeCareBanner, snap.State, "Next 25m enters EyeCareBanner");
            AssertEqual(HealthRewardEvent.EyeCareSkipped, sm.DismissCurrentBanner(utcNow), "Dismissing EyeCareBanner emits EyeCareSkipped");
            snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "Dismissing EyeCareBanner returns to Working");
            AssertEqual(1, snap.CompletedEyeCycles, "Dismissing EyeCareBanner increments CompletedEyeCycles");
        }

        private static void TestSedentaryStateMachineMultiplierN1AndN3()
        {
            // N=1 (DeepFlow: 50m / x1 / 5m) -> no EyeCareBanner, goes directly to PreBreakWarning then Lock
            AppSettings n1 = new AppSettings();
            n1.SedentaryGuardEnabled = true;
            n1.ApplySedentaryPreset(SedentaryPreset.DeepFlow);

            DateTime localNow = new DateTime(2026, 12, 21, 9, 0, 0);
            DateTime utcNow = new DateTime(2026, 12, 21, 1, 0, 0, DateTimeKind.Utc);
            SedentaryBreakStateMachine sm1 = new SedentaryBreakStateMachine(n1, localNow, utcNow);

            bool sawEyeCare = false;
            for (int i = 0; i < 99; i++)
            {
                localNow = localNow.AddSeconds(30);
                utcNow = utcNow.AddSeconds(30);
                SedentaryTickSnapshot s = sm1.Tick(localNow, utcNow, TimeSpan.Zero, false);
                if (s.State == SedentaryGuardState.EyeCareBanner) sawEyeCare = true;
            }
            AssertEqual(false, sawEyeCare, "N=1 must never show EyeCareBanner");
            AssertEqual(SedentaryGuardState.PreBreakWarning, sm1.State, "N=1 enters PreBreakWarning at 49:30");

            localNow = localNow.AddSeconds(30);
            utcNow = utcNow.AddSeconds(30);
            SedentaryTickSnapshot lockSnap = sm1.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.SedentaryBreakLock, lockSnap.State, "N=1 enters SedentaryBreakLock at 50:00");

            // N=3 (StrictHealth: 20m / 40s / x3 / 5m) -> 2 EyeCareBanners, 3rd cycle enters PreBreakWarning then Lock
            AppSettings n3 = new AppSettings();
            n3.SedentaryGuardEnabled = true;
            n3.ApplySedentaryPreset(SedentaryPreset.StrictHealth);

            localNow = new DateTime(2026, 12, 21, 9, 0, 0);
            utcNow = new DateTime(2026, 12, 21, 1, 0, 0, DateTimeKind.Utc);
            SedentaryBreakStateMachine sm3 = new SedentaryBreakStateMachine(n3, localNow, utcNow);

            // Cycle 1 -> EyeCareBanner
            SedentaryTickSnapshot snap = AdvanceBySteps(sm3, ref localNow, ref utcNow, TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.EyeCareBanner, snap.State, "N=3 cycle 1 is EyeCareBanner");
            snap = AdvanceBySteps(sm3, ref localNow, ref utcNow, TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(10), TimeSpan.Zero, false);
            AssertEqual(1, snap.CompletedEyeCycles, "N=3 after cycle 1 -> Completed=1");

            // Cycle 2 -> EyeCareBanner
            snap = AdvanceBySteps(sm3, ref localNow, ref utcNow, TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.EyeCareBanner, snap.State, "N=3 cycle 2 is EyeCareBanner");
            snap = AdvanceBySteps(sm3, ref localNow, ref utcNow, TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(10), TimeSpan.Zero, false);
            AssertEqual(2, snap.CompletedEyeCycles, "N=3 after cycle 2 -> Completed=2");
            AssertEqual(true, snap.IsNextCycleSedentaryBreak, "N=3 cycle 3 is sedentary break");

            // Cycle 3 -> PreBreakWarning -> SedentaryBreakLock
            snap = AdvanceBySteps(sm3, ref localNow, ref utcNow, new TimeSpan(0, 19, 30), TimeSpan.FromSeconds(30), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.PreBreakWarning, snap.State, "N=3 cycle 3 enters PreBreakWarning");
            snap = AdvanceBySteps(sm3, ref localNow, ref utcNow, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(15), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.SedentaryBreakLock, snap.State, "N=3 cycle 3 enters SedentaryBreakLock");
        }

        private static void TestSedentaryStateMachineIdleResetAndAntiLoop()
        {
            AppSettings settings = new AppSettings();
            settings.SedentaryGuardEnabled = true;
            settings.ApplySedentaryPreset(SedentaryPreset.FlowBalanced); // 25m / 40s / x2 / 5m

            DateTime localNow = new DateTime(2026, 12, 21, 9, 0, 0);
            DateTime utcNow = new DateTime(2026, 12, 21, 1, 0, 0, DateTimeKind.Utc);
            SedentaryBreakStateMachine sm = new SedentaryBreakStateMachine(settings, localNow, utcNow);

            // Finish 1 eye-care cycle and work 20 more minutes
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(10), TimeSpan.Zero, false);
            SedentaryTickSnapshot snap = AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(1, snap.CompletedEyeCycles, "CompletedEyeCycles=1 before lunch");
            AssertEqual(TimeSpan.FromMinutes(5), snap.TimeUntilNextCycle, "5m remaining before lunch");

            // User steps away for 5m -> resets to 0 and latches _isIdleResting=true
            localNow = localNow.AddMinutes(1);
            utcNow = utcNow.AddMinutes(1);
            snap = sm.Tick(localNow, utcNow, TimeSpan.FromMinutes(5), false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "Idle reset stays Working");
            AssertEqual(0, snap.CompletedEyeCycles, "Idle reset clears CompletedEyeCycles");
            AssertEqual(true, snap.IsIdleResting, "Idle rest latch active");
            AssertEqual(TimeSpan.FromMinutes(25), snap.TimeUntilNextCycle, "WorkElapsed reset to 0");

            // Simulate 60 minutes unattended lunch break -> must NEVER accumulate or lock!
            for (int m = 6; m <= 65; m++)
            {
                localNow = localNow.AddMinutes(1);
                utcNow = utcNow.AddMinutes(1);
                snap = sm.Tick(localNow, utcNow, TimeSpan.FromMinutes(m), false);
                AssertEqual(SedentaryGuardState.Working, snap.State, "Unattended minute " + m + " must remain Working");
                AssertEqual(true, snap.IsIdleResting, "Unattended minute " + m + " must keep IsIdleResting=true");
                AssertEqual(TimeSpan.FromMinutes(25), snap.TimeUntilNextCycle, "Unattended minute " + m + " must stay at 0 elapsed");
            }

            // User returns and moves mouse (idleDuration = 0) -> latch clears, starts fresh from 0
            localNow = localNow.AddMinutes(1);
            utcNow = utcNow.AddMinutes(1);
            snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(false, snap.IsIdleResting, "Returning user clears IsIdleResting");
            AssertEqual(TimeSpan.FromMinutes(25), snap.TimeUntilNextCycle, "Fresh start at 00:00 on return tick");

            // Next 2 minutes accumulate normally
            snap = AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(TimeSpan.FromMinutes(23), snap.TimeUntilNextCycle, "Accumulates 2m cleanly after return");

            // Large wall-clock jump (e.g., sleep/resume without event, delta >= 5m) also resets safely
            localNow = localNow.AddMinutes(10);
            utcNow = utcNow.AddMinutes(10);
            snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "Large jump stays Working without jumping into lock");
            AssertEqual(TimeSpan.FromMinutes(25), snap.TimeUntilNextCycle, "Large jump resets elapsed to 0");
        }

        private static void TestSedentaryStateMachineSessionLockAndWorkEndExit()
        {
            AppSettings settings = new AppSettings();
            settings.SedentaryGuardEnabled = true;
            settings.EyeCareIntervalMinutes = 25;
            settings.EyeCareDurationSeconds = 40;
            settings.SedentaryMultiplier = 2;
            settings.SedentaryBreakMinutes = 5;

            DateTime localNow = new DateTime(2026, 12, 21, 9, 0, 0);
            DateTime utcNow = new DateTime(2026, 12, 21, 1, 0, 0, DateTimeKind.Utc);
            SedentaryBreakStateMachine sm = new SedentaryBreakStateMachine(settings, localNow, utcNow);

            // Reach EyeCareBanner, then simulate Windows lock screen -> banner dismissed & cycles reset
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.EyeCareBanner, sm.State, "In EyeCareBanner before session lock");
            sm.OnSessionLockOrResume(utcNow);
            SedentaryTickSnapshot snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "Session lock dismisses EyeCareBanner to Working");
            AssertEqual(0, snap.CompletedEyeCycles, "Session lock resets CompletedEyeCycles");
            AssertEqual(TimeSpan.FromMinutes(25), snap.TimeUntilNextCycle, "Session lock resets WorkElapsed");

            // Enter SedentaryBreakLock (near end of shift 17:58)
            localNow = new DateTime(2026, 12, 21, 17, 7, 20);
            utcNow = new DateTime(2026, 12, 21, 9, 7, 20, DateTimeKind.Utc);
            sm = new SedentaryBreakStateMachine(settings, localNow, utcNow);
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(10), TimeSpan.Zero, false);
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.SedentaryBreakLock, sm.State, "In SedentaryBreakLock at 17:58");

            // Session lock during SedentaryBreakLock MUST NOT cancel break (anti-bypass)
            sm.OnSessionLockOrResume(utcNow);
            localNow = localNow.AddSeconds(30);
            utcNow = utcNow.AddSeconds(30);
            snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.SedentaryBreakLock, snap.State, "Session lock must NOT bypass active SedentaryBreakLock");

            // Auto-detect mode: crossing legacy 18:00 keeps active SedentaryBreakLock running!
            localNow = new DateTime(2026, 12, 21, 18, 0, 0);
            utcNow = new DateTime(2026, 12, 21, 10, 0, 0, DateTimeKind.Utc);
            snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.SedentaryBreakLock, snap.State, "Crossing legacy 18:00 keeps SedentaryBreakLock in auto-detect mode");
            AssertEqual(true, snap.ShouldShowOverlay, "Overlay stays active past legacy 18:00");

            // Emergency unlock releases SedentaryBreakLock, resets cycle, and emits SedentarySkipped
            localNow = new DateTime(2026, 12, 21, 10, 0, 0);
            utcNow = new DateTime(2026, 12, 21, 2, 0, 0, DateTimeKind.Utc);
            settings.SedentaryMultiplier = 1;
            sm = new SedentaryBreakStateMachine(settings, localNow, utcNow);
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.SedentaryBreakLock, sm.State, "Entered SedentaryBreakLock");
            AssertEqual(HealthRewardEvent.SedentarySkipped, sm.CompleteEmergencyUnlock(utcNow), "Emergency unlock emits SedentarySkipped");
            snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "Emergency unlock returns to Working");
            AssertEqual(TimeSpan.FromMinutes(25), snap.TimeUntilNextCycle, "Emergency unlock restarts cycle at 0");
        }

        private static void TestSedentaryStateMachineNightLockHighestPriority()
        {
            AppSettings settings = new AppSettings();
            settings.SedentaryGuardEnabled = true;
            settings.WorkStartHour = 0;
            settings.WorkStartMinute = 0;
            settings.WorkEndHour = 23;
            settings.WorkEndMinute = 59;
            settings.WorkEnabledDays = new bool[] { true, true, true, true, true, true, true };
            settings.SedentaryMultiplier = 2;
            settings.EyeCareIntervalMinutes = 25;

            DateTime localNow = new DateTime(2026, 12, 21, 1, 0, 0);
            DateTime utcNow = new DateTime(2026, 12, 20, 17, 0, 0, DateTimeKind.Utc);
            SedentaryBreakStateMachine sm = new SedentaryBreakStateMachine(settings, localNow, utcNow);

            // 1) Yield from SedentaryBreakLock
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(10), TimeSpan.Zero, false);
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.SedentaryBreakLock, sm.State, "In SedentaryBreakLock before night lock");

            localNow = localNow.AddSeconds(1);
            utcNow = utcNow.AddSeconds(1);
            SedentaryTickSnapshot snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, true);
            AssertEqual(SedentaryGuardState.YieldedToNightLock, snap.State, "Night lock preempts SedentaryBreakLock immediately");
            AssertEqual(false, snap.ShouldShowBanner, "No banner while yielded");
            AssertEqual(false, snap.ShouldShowOverlay, "No overlay while yielded");
            AssertEqual(0, snap.CompletedEyeCycles, "Cycles cleared while yielded");
            AssertEqual(false, sm.StartEyeCarePreview(utcNow, 10), "Cannot start preview during night lock");
            AssertEqual(false, sm.StartSedentaryBreakTest(utcNow, 15), "Cannot start test during night lock");

            // Night lock ends -> re-evaluates cleanly from zero
            localNow = localNow.AddMinutes(60);
            utcNow = utcNow.AddMinutes(60);
            snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "After night lock returns to Working");
            AssertEqual(TimeSpan.FromMinutes(25), snap.TimeUntilNextCycle, "Starts fresh from 0 after night lock");

            // 2) Yield from PreviewEyeCare
            AssertEqual(true, sm.StartEyeCarePreview(utcNow, 10), "Start preview");
            snap = sm.Tick(localNow.AddSeconds(2), utcNow.AddSeconds(2), TimeSpan.Zero, true);
            AssertEqual(SedentaryGuardState.YieldedToNightLock, snap.State, "Night lock preempts PreviewEyeCare");

            localNow = localNow.AddSeconds(5);
            utcNow = utcNow.AddSeconds(5);
            sm.Tick(localNow, utcNow, TimeSpan.Zero, false);

            // 3) Yield from TestSedentaryBreak
            AssertEqual(true, sm.StartSedentaryBreakTest(utcNow, 15), "Start 15s test");
            snap = sm.Tick(localNow.AddSeconds(2), utcNow.AddSeconds(2), TimeSpan.Zero, true);
            AssertEqual(SedentaryGuardState.YieldedToNightLock, snap.State, "Night lock preempts TestSedentaryBreak");
        }

        private static void TestSedentaryStateMachinePreviewAndTestModes()
        {
            // Preview & test work even when SedentaryGuardEnabled == false
            AppSettings disabled = new AppSettings();
            disabled.SedentaryGuardEnabled = false;
            DateTime localNow = new DateTime(2026, 12, 21, 21, 0, 0);
            DateTime utcNow = new DateTime(2026, 12, 21, 13, 0, 0, DateTimeKind.Utc);
            SedentaryBreakStateMachine smDisabled = new SedentaryBreakStateMachine(disabled, localNow, utcNow);
            AssertEqual(SedentaryGuardState.Disabled, smDisabled.State, "Starts Disabled");

            AssertEqual(true, smDisabled.StartEyeCarePreview(utcNow, 10), "Preview allowed while Disabled");
            SedentaryTickSnapshot snap = smDisabled.Tick(localNow.AddSeconds(4), utcNow.AddSeconds(4), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.PreviewEyeCare, snap.State, "In PreviewEyeCare");
            AssertEqual(true, snap.ShouldShowBanner, "Preview shows banner");
            AssertEqual(true, snap.IsTestOrPreview, "Preview flagged IsTestOrPreview");
            AssertEqual(TimeSpan.FromSeconds(6), snap.PhaseRemaining, "Preview remaining 6s");

            smDisabled.DismissCurrentBanner(utcNow.AddSeconds(4));
            snap = smDisabled.Tick(localNow.AddSeconds(5), utcNow.AddSeconds(5), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.Disabled, snap.State, "Dismissing preview returns to Disabled");

            // Test preserving background accumulation during Working
            AppSettings enabled = new AppSettings();
            enabled.SedentaryGuardEnabled = true;
            enabled.ApplySedentaryPreset(SedentaryPreset.FlowBalanced);
            localNow = new DateTime(2026, 12, 21, 10, 0, 0);
            utcNow = new DateTime(2026, 12, 21, 2, 0, 0, DateTimeKind.Utc);
            SedentaryBreakStateMachine sm = new SedentaryBreakStateMachine(enabled, localNow, utcNow);

            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(12), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);

            // Natural timeout test
            AssertEqual(true, sm.StartSedentaryBreakTest(utcNow, 15), "Start 15s test");
            snap = sm.Tick(localNow.AddSeconds(5), utcNow.AddSeconds(5), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.TestSedentaryBreak, snap.State, "In TestSedentaryBreak");
            AssertEqual(true, snap.ShouldShowOverlay, "Test shows overlay");
            AssertEqual(TimeSpan.FromSeconds(10), snap.PhaseRemaining, "10s left");

            localNow = localNow.AddSeconds(15);
            utcNow = utcNow.AddSeconds(15);
            snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "Test natural timeout returns to Working");
            AssertEqual(SedentaryTestOutcome.NaturalTimeout, sm.LastCompletedTestOutcome, "Recorded NaturalTimeout");
            AssertEqual(TimeSpan.FromMinutes(13), snap.TimeUntilNextCycle, "Background 12m elapsed preserved (13m left)");

            // Emergency unlocked test
            AssertEqual(true, sm.StartSedentaryBreakTest(utcNow, 15), "Start 2nd 15s test");
            localNow = localNow.AddSeconds(4);
            utcNow = utcNow.AddSeconds(4);
            sm.CompleteEmergencyUnlock(utcNow);
            snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "Emergency unlock test returns to Working");
            AssertEqual(SedentaryTestOutcome.EmergencyUnlocked, sm.LastCompletedTestOutcome, "Recorded EmergencyUnlocked");
            AssertEqual(TimeSpan.FromMinutes(13), snap.TimeUntilNextCycle, "Background 12m elapsed still preserved");

            // UpdateSettings: changing unrelated field preserves progress; changing key param resets
            AppSettings minorChange = enabled.Clone();
            minorChange.ReminderMessage = "微調夜間文案";
            sm.UpdateSettings(minorChange, localNow, utcNow);
            snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(TimeSpan.FromMinutes(13), snap.TimeUntilNextCycle, "Unrelated setting update preserves elapsed");

            AppSettings majorChange = enabled.Clone();
            majorChange.EyeCareIntervalMinutes = 20;
            sm.UpdateSettings(majorChange, localNow, utcNow);
            snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(TimeSpan.FromMinutes(20), snap.TimeUntilNextCycle, "Key param change safely resets elapsed");
        }

        private static void TestHoldToUnlockTrackerAbortAndComplete()
        {
            HoldToUnlockTracker tracker = new HoldToUnlockTracker();
            AssertEqual(false, tracker.IsHolding, "Initial IsHolding false");
            AssertEqual(false, tracker.IsUnlocked, "Initial IsUnlocked false");
            AssertEqual(0.0, tracker.Progress, "Initial Progress 0");
            AssertEqual(3.0, tracker.RemainingSeconds, "Initial RemainingSeconds 3.0");

            DateTime t0 = new DateTime(2026, 12, 21, 2, 0, 0, DateTimeKind.Utc);
            tracker.BeginHold(t0);
            AssertEqual(true, tracker.IsHolding, "BeginHold sets IsHolding=true");

            // Clock skew backward safely clamps to 0
            AssertEqual(false, tracker.Update(t0.AddMilliseconds(-500)), "Negative delta does not unlock");
            AssertEqual(0.0, tracker.HoldElapsedSeconds, "Negative delta clamped to 0");

            // Hold 1.5s then release -> resets to 0 and does NOT unlock
            AssertEqual(false, tracker.Update(t0.AddSeconds(1.5)), "1.5s must not unlock");
            AssertTrue(Math.Abs(tracker.Progress - 0.5) < 0.001, "Progress at 1.5s should be 0.5");
            AssertTrue(Math.Abs(tracker.RemainingSeconds - 1.5) < 0.001, "Remaining at 1.5s should be 1.5s");
            AssertEqual(false, tracker.IsUnlocked, "Not unlocked at 1.5s");

            tracker.CancelHold();
            AssertEqual(false, tracker.IsHolding, "CancelHold clears IsHolding");
            AssertEqual(false, tracker.IsUnlocked, "CancelHold keeps IsUnlocked=false");
            AssertEqual(0.0, tracker.Progress, "CancelHold resets Progress to 0");
            AssertEqual(0.0, tracker.HoldElapsedSeconds, "CancelHold resets elapsed to 0");

            // Hold continuously to 3.0s -> unlocks
            DateTime t1 = t0.AddSeconds(5);
            tracker.BeginHold(t1);
            AssertEqual(false, tracker.Update(t1.AddSeconds(2.9)), "2.9s must not unlock yet");
            AssertEqual(true, tracker.Update(t1.AddSeconds(3.0)), "3.0s MUST unlock");
            AssertEqual(true, tracker.IsUnlocked, "IsUnlocked=true after 3.0s");
            AssertEqual(false, tracker.IsHolding, "IsHolding=false after unlock");
            AssertEqual(1.0, tracker.Progress, "Progress=1.0 after unlock");
            AssertEqual(0.0, tracker.RemainingSeconds, "Remaining=0.0 after unlock");

            tracker.Reset();
            AssertEqual(false, tracker.IsUnlocked, "Reset clears IsUnlocked");
            AssertEqual(0.0, tracker.Progress, "Reset clears Progress");
        }

        private static void TestDisplayBottomCenterBannerLocation()
        {
            // Standard 1080p primary working area (40px bottom taskbar)
            Rectangle work1080p = new Rectangle(0, 0, 1920, 1040);
            Size banner = new Size(540, 52);
            Point loc = DisplayLayoutHelper.CalculateBottomCenterBannerLocation(work1080p, banner, 18);

            AssertEqual(new Point(690, 970), loc, "1080p bottom-center banner location");
            AssertTrue(loc.X + banner.Width < work1080p.Right - 400, "Banner right edge must be far from Windows top-right corner");
            AssertTrue(loc.Y > work1080p.Top + (work1080p.Height / 2), "Banner must sit in lower half (above taskbar), never top-right");

            // Negative X & Y working area (secondary/offset display coordinates)
            Rectangle negWork = new Rectangle(-1920, -1080, 1920, 1040);
            Point negLoc = DisplayLayoutHelper.CalculateBottomCenterBannerLocation(negWork, banner, 18);
            AssertEqual(new Point(-1230, -110), negLoc, "Negative coordinate bottom-center location");

            // Left-docked taskbar offset
            Rectangle leftTaskbarWork = new Rectangle(60, 0, 1860, 1080);
            Point leftTbLoc = DisplayLayoutHelper.CalculateBottomCenterBannerLocation(leftTaskbarWork, new Size(560, 52), 18);
            AssertEqual(new Point(710, 1010), leftTbLoc, "Left-taskbar working area bottom-center");

            // Negative margin clamps to 0, oversized banner clamps safely to Left/Top
            Point negMargin = DisplayLayoutHelper.CalculateBottomCenterBannerLocation(work1080p, banner, -20);
            AssertEqual(new Point(690, 988), negMargin, "Negative bottom margin clamps to 0");

            Rectangle tinyScreen = new Rectangle(100, 50, 400, 40);
            Point clamped = DisplayLayoutHelper.CalculateBottomCenterBannerLocation(tinyScreen, banner, 18);
            AssertEqual(new Point(100, 50), clamped, "Oversized banner clamps to working area Left/Top");
        }

        private static string FindRepoRootForAudit()
        {
            string[] starts = new string[]
            {
                Environment.CurrentDirectory,
                AppDomain.CurrentDomain.BaseDirectory
            };

            for (int s = 0; s < starts.Length; s++)
            {
                string current = starts[s];
                for (int depth = 0; depth < 6 && !string.IsNullOrEmpty(current); depth++)
                {
                    if (File.Exists(Path.Combine(Path.Combine(current, "src"), "SedentaryBreakController.cs")))
                    {
                        return current;
                    }
                    DirectoryInfo parent = Directory.GetParent(current);
                    current = parent != null ? parent.FullName : null;
                }
            }

            throw new Exception("Could not locate repository root containing src\\SedentaryBreakController.cs");
        }

        private static void TestQa2PhysicalSettingsUpgradeAndCorruption()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "SleepEnforcerQa2_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                // 1) Physical v2.0.0 JSON (no audio fields, no sedentary fields)
                string v200Path = Path.Combine(tempDir, "settings_v200.json");
                string v200Json =
                    "{" +
                    "\"AutoStartEnabled\":false," +
                    "\"BlockControllerApps\":false," +
                    "\"DurationMinutes\":45," +
                    "\"EnabledDays\":[false,true,true,true,true,true,false]," +
                    "\"PreWarningMinutes\":10," +
                    "\"ReminderMessage\":\"準時休息\"," +
                    "\"ScheduleEnabled\":true," +
                    "\"StartHour\":23," +
                    "\"StartMinute\":50" +
                    "}";
                File.WriteAllText(v200Path, v200Json, Encoding.UTF8);

                AppSettings up200 = AppSettings.LoadOrDefault(v200Path);
                AssertEqual(true, up200.ScheduleEnabled, "v2.0.0 ScheduleEnabled");
                AssertEqual(23, up200.StartHour, "v2.0.0 StartHour");
                AssertEqual(50, up200.StartMinute, "v2.0.0 StartMinute");
                AssertEqual(45, up200.DurationMinutes, "v2.0.0 DurationMinutes");
                AssertEqual("準時休息", up200.ReminderMessage, "v2.0.0 ReminderMessage");
                AssertEqual(ReminderMode.AudioOnly, up200.GetReminderMode(), "v2.0.0 default ReminderMode");
                AssertEqual(60, up200.MusicVolumePercent, "v2.0.0 default MusicVolumePercent");
                AssertEqual(true, up200.AutoMuteOnLock, "v2.0.0 default AutoMuteOnLock");
                AssertEqual(false, up200.SedentaryGuardEnabled, "v2.0.0 default SedentaryGuardEnabled=false");
                AssertEqual(9, up200.WorkStartHour, "v2.0.0 default WorkStartHour=9");
                AssertEqual(18, up200.WorkEndHour, "v2.0.0 default WorkEndHour=18");
                AssertEqual(false, up200.WorkEnabledDays[0], "v2.0.0 default Sunday off");
                AssertEqual(true, up200.WorkEnabledDays[1], "v2.0.0 default Monday on");
                AssertEqual(true, up200.WorkEnabledDays[5], "v2.0.0 default Friday on");
                AssertEqual(false, up200.WorkEnabledDays[6], "v2.0.0 default Saturday off");
                AssertEqual(25, up200.EyeCareIntervalMinutes, "v2.0.0 default EyeCareIntervalMinutes=25");
                AssertEqual(40, up200.EyeCareDurationSeconds, "v2.0.0 default EyeCareDurationSeconds=40");
                AssertEqual(2, up200.SedentaryMultiplier, "v2.0.0 default SedentaryMultiplier=2");
                AssertEqual(5, up200.SedentaryBreakMinutes, "v2.0.0 default SedentaryBreakMinutes=5");

                // 2) Physical v2.1.0 JSON (has audio fields, no sedentary fields)
                string v210Path = Path.Combine(tempDir, "settings_v210.json");
                string v210Json =
                    "{" +
                    "\"AutoMuteOnLock\":false," +
                    "\"AutoStartEnabled\":true," +
                    "\"BlockControllerApps\":true," +
                    "\"DurationMinutes\":120," +
                    "\"EnabledDays\":[true,false,true,false,true,false,true]," +
                    "\"MusicVolumePercent\":85," +
                    "\"PreWarningMinutes\":15," +
                    "\"ReminderMessage\":\"關燈睡覺\"," +
                    "\"ReminderMode\":\"NotificationOnly\"," +
                    "\"ScheduleEnabled\":false," +
                    "\"StartHour\":2," +
                    "\"StartMinute\":15" +
                    "}";
                File.WriteAllText(v210Path, v210Json, Encoding.UTF8);

                AppSettings up210 = AppSettings.LoadOrDefault(v210Path);
                AssertEqual(false, up210.ScheduleEnabled, "v2.1.0 ScheduleEnabled");
                AssertEqual(2, up210.StartHour, "v2.1.0 StartHour");
                AssertEqual(15, up210.StartMinute, "v2.1.0 StartMinute");
                AssertEqual(120, up210.DurationMinutes, "v2.1.0 DurationMinutes");
                AssertEqual(15, up210.PreWarningMinutes, "v2.1.0 PreWarningMinutes");
                AssertEqual("關燈睡覺", up210.ReminderMessage, "v2.1.0 ReminderMessage");
                AssertEqual(ReminderMode.NotificationOnly, up210.GetReminderMode(), "v2.1.0 ReminderMode");
                AssertEqual(85, up210.MusicVolumePercent, "v2.1.0 MusicVolumePercent");
                AssertEqual(false, up210.AutoMuteOnLock, "v2.1.0 AutoMuteOnLock");
                AssertEqual(false, up210.SedentaryGuardEnabled, "v2.1.0 default SedentaryGuardEnabled=false");
                AssertEqual(9, up210.WorkStartHour, "v2.1.0 default WorkStartHour=9");
                AssertEqual(18, up210.WorkEndHour, "v2.1.0 default WorkEndHour=18");
                AssertEqual(25, up210.EyeCareIntervalMinutes, "v2.1.0 default EyeCareIntervalMinutes=25");
                AssertEqual(40, up210.EyeCareDurationSeconds, "v2.1.0 default EyeCareDurationSeconds=40");
                AssertEqual(2, up210.SedentaryMultiplier, "v2.1.0 default SedentaryMultiplier=2");
                AssertEqual(5, up210.SedentaryBreakMinutes, "v2.1.0 default SedentaryBreakMinutes=5");

                // 3) Empty, whitespace, and truncated JSON files fall back cleanly
                string[] badPayloads = new string[]
                {
                    "",
                    "   \r\n\t  ",
                    "{\"SedentaryGuardEnabled\":true,\"EyeCareIntervalMinutes\":",
                    "[1,2,3]"
                };

                for (int i = 0; i < badPayloads.Length; i++)
                {
                    string badPath = Path.Combine(tempDir, "bad_" + i + ".json");
                    File.WriteAllText(badPath, badPayloads[i], Encoding.UTF8);
                    AppSettings fallback = AppSettings.LoadOrDefault(badPath);
                    AssertEqual(false, fallback.SedentaryGuardEnabled, "Bad payload " + i + " defaults SedentaryGuardEnabled=false");
                    AssertEqual(25, fallback.EyeCareIntervalMinutes, "Bad payload " + i + " defaults EyeCareIntervalMinutes=25");
                    AssertEqual(40, fallback.EyeCareDurationSeconds, "Bad payload " + i + " defaults EyeCareDurationSeconds=40");
                    AssertEqual(2, fallback.SedentaryMultiplier, "Bad payload " + i + " defaults SedentaryMultiplier=2");
                    AssertEqual(5, fallback.SedentaryBreakMinutes, "Bad payload " + i + " defaults SedentaryBreakMinutes=5");
                }
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempDir))
                    {
                        Directory.Delete(tempDir, true);
                    }
                }
                catch
                {
                }
            }
        }

        private static void TestQa2SedentaryParameterExactBoundaries()
        {
            AppSettings minOk = new AppSettings();
            minOk.EyeCareIntervalMinutes = 10;
            minOk.EyeCareDurationSeconds = 15;
            minOk.SedentaryMultiplier = 1;
            minOk.SedentaryBreakMinutes = 1;
            minOk.Sanitize();
            AssertEqual(10, minOk.EyeCareIntervalMinutes, "Exact min interval preserved");
            AssertEqual(15, minOk.EyeCareDurationSeconds, "Exact min duration preserved");
            AssertEqual(1, minOk.SedentaryMultiplier, "Exact min multiplier preserved");
            AssertEqual(1, minOk.SedentaryBreakMinutes, "Exact min break preserved");
            AssertEqual(10, minOk.GetSedentaryIntervalMinutes(), "Min sedentary interval = 10");

            AppSettings maxOk = new AppSettings();
            maxOk.EyeCareIntervalMinutes = 120;
            maxOk.EyeCareDurationSeconds = 180;
            maxOk.SedentaryMultiplier = 6;
            maxOk.SedentaryBreakMinutes = 30;
            maxOk.Sanitize();
            AssertEqual(120, maxOk.EyeCareIntervalMinutes, "Exact max interval preserved");
            AssertEqual(180, maxOk.EyeCareDurationSeconds, "Exact max duration preserved");
            AssertEqual(6, maxOk.SedentaryMultiplier, "Exact max multiplier preserved");
            AssertEqual(30, maxOk.SedentaryBreakMinutes, "Exact max break preserved");
            AssertEqual(720, maxOk.GetSedentaryIntervalMinutes(), "Max sedentary interval = 720");
            AssertEqual("每 120 分鐘護眼提示 180 秒；每 720 分鐘（×6）強制久坐休息 30 分鐘", maxOk.FormatSedentaryRhythmSummary(), "Max summary string");

            AppSettings extremeLow = new AppSettings();
            extremeLow.WorkStartHour = int.MinValue;
            extremeLow.WorkStartMinute = int.MinValue;
            extremeLow.WorkEndHour = int.MaxValue;
            extremeLow.WorkEndMinute = int.MaxValue;
            extremeLow.EyeCareIntervalMinutes = int.MinValue;
            extremeLow.EyeCareDurationSeconds = int.MinValue;
            extremeLow.SedentaryMultiplier = int.MinValue;
            extremeLow.SedentaryBreakMinutes = int.MinValue;
            extremeLow.WorkEnabledDays = new bool[0];
            extremeLow.Sanitize();
            AssertEqual(9, extremeLow.WorkStartHour, "int.MinValue WorkStartHour resets");
            AssertEqual(0, extremeLow.WorkStartMinute, "int.MinValue WorkStartMinute resets");
            AssertEqual(18, extremeLow.WorkEndHour, "int.MaxValue WorkEndHour resets");
            AssertEqual(0, extremeLow.WorkEndMinute, "int.MaxValue WorkEndMinute resets");
            AssertEqual(10, extremeLow.EyeCareIntervalMinutes, "int.MinValue interval clamps to 10");
            AssertEqual(15, extremeLow.EyeCareDurationSeconds, "int.MinValue duration clamps to 15");
            AssertEqual(1, extremeLow.SedentaryMultiplier, "int.MinValue multiplier clamps to 1");
            AssertEqual(1, extremeLow.SedentaryBreakMinutes, "int.MinValue break clamps to 1");
            AssertEqual(7, extremeLow.WorkEnabledDays.Length, "Empty WorkEnabledDays resets to 7");
            AssertEqual("09:00 – 18:00", extremeLow.FormatWorkWindowRange(), "Sanitized window format");
        }

        private static void TestQa2WorkScheduleEdgeCases()
        {
            bool[] weekdays = new bool[] { false, true, true, true, true, true, false };

            // Constructor range guards
            bool threwStart = false;
            try
            {
                new WorkSchedulePolicy(TimeSpan.FromHours(24), new TimeSpan(18, 0, 0), weekdays, true);
            }
            catch (ArgumentOutOfRangeException)
            {
                threwStart = true;
            }
            AssertTrue(threwStart, "WorkStartTime == 24:00 must throw ArgumentOutOfRangeException");

            bool threwEnd = false;
            try
            {
                new WorkSchedulePolicy(new TimeSpan(9, 0, 0), TimeSpan.FromMinutes(-1), weekdays, true);
            }
            catch (ArgumentOutOfRangeException)
            {
                threwEnd = true;
            }
            AssertTrue(threwEnd, "Negative WorkEndTime must throw ArgumentOutOfRangeException");

            // Null or malformed enabledDays defaults to Mon-Fri
            WorkSchedulePolicy nullDays = new WorkSchedulePolicy(new TimeSpan(9, 0, 0), new TimeSpan(18, 0, 0), null, true);
            AssertEqual(false, nullDays.IsDayEnabled(DayOfWeek.Sunday), "Null days Sunday off");
            AssertEqual(true, nullDays.IsDayEnabled(DayOfWeek.Monday), "Null days Monday on");
            AssertEqual(true, nullDays.IsDayEnabled(DayOfWeek.Friday), "Null days Friday on");
            AssertEqual(false, nullDays.IsDayEnabled(DayOfWeek.Saturday), "Null days Saturday off");

            // 1-minute cross-midnight shift: 23:59 -> 00:00 (Monday only)
            bool[] monOnly = new bool[] { false, true, false, false, false, false, false };
            WorkSchedulePolicy oneMinShift = new WorkSchedulePolicy(new TimeSpan(23, 59, 0), new TimeSpan(0, 0, 0), monOnly, true);
            AssertEqual(true, oneMinShift.IsCrossMidnight, "23:59-00:00 is cross-midnight");
            AssertEqual(TimeSpan.FromMinutes(1), oneMinShift.WindowDuration, "23:59-00:00 duration is 1m");
            AssertEqual(false, oneMinShift.IsWithinWorkWindow(new DateTime(2026, 12, 21, 23, 58, 59, 999)), "23:58:59.999 outside");
            AssertEqual(true, oneMinShift.IsWithinWorkWindow(new DateTime(2026, 12, 21, 23, 59, 0, 0)), "23:59:00.000 inside");
            AssertEqual(true, oneMinShift.IsWithinWorkWindow(new DateTime(2026, 12, 21, 23, 59, 59, 999)), "23:59:59.999 inside");
            AssertEqual(false, oneMinShift.IsWithinWorkWindow(new DateTime(2026, 12, 22, 0, 0, 0, 0)), "Tuesday 00:00:00.000 outside");

            // Sub-millisecond boundaries on 09:00-18:00
            WorkSchedulePolicy regular = new WorkSchedulePolicy(new TimeSpan(9, 0, 0), new TimeSpan(18, 0, 0), weekdays, true);
            AssertEqual(false, regular.IsWithinWorkWindow(new DateTime(2026, 12, 21, 8, 59, 59, 999)), "08:59:59.999 outside");
            AssertEqual(true, regular.IsWithinWorkWindow(new DateTime(2026, 12, 21, 17, 59, 59, 999)), "17:59:59.999 inside");
            AssertEqual(false, regular.IsWithinWorkWindow(new DateTime(2026, 12, 21, 18, 0, 0, 0)), "18:00:00.000 outside");

            // 00:00-00:00 treated as invalid empty window
            WorkSchedulePolicy midnightEqual = new WorkSchedulePolicy(TimeSpan.Zero, TimeSpan.Zero, weekdays, true);
            AssertEqual(false, midnightEqual.IsValidWindow, "00:00-00:00 invalid");
            AssertEqual(false, midnightEqual.IsWithinWorkWindow(new DateTime(2026, 12, 21, 0, 0, 0)), "00:00-00:00 never activates");
        }

        private static void TestQa2SedentaryMultiplierN6()
        {
            AppSettings s = new AppSettings();
            s.SedentaryGuardEnabled = true;
            s.WorkEnabledDays = new bool[] { true, true, true, true, true, true, true };
            s.WorkStartHour = 0;
            s.WorkStartMinute = 0;
            s.WorkEndHour = 23;
            s.WorkEndMinute = 59;
            s.EyeCareIntervalMinutes = 10;
            s.EyeCareDurationSeconds = 15;
            s.SedentaryMultiplier = 6;
            s.SedentaryBreakMinutes = 5;

            DateTime localNow = new DateTime(2026, 12, 21, 9, 0, 0);
            DateTime utcNow = new DateTime(2026, 12, 21, 1, 0, 0, DateTimeKind.Utc);
            SedentaryBreakStateMachine sm = new SedentaryBreakStateMachine(s, localNow, utcNow);

            int eyeCareCount = 0;
            for (int cycle = 1; cycle <= 5; cycle++)
            {
                SedentaryTickSnapshot snap = AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(30), TimeSpan.Zero, false);
                AssertEqual(SedentaryGuardState.EyeCareBanner, snap.State, "N=6 cycle " + cycle + " must enter EyeCareBanner");
                eyeCareCount++;
                snap = AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(5), TimeSpan.Zero, false);
                AssertEqual(SedentaryGuardState.Working, snap.State, "N=6 cycle " + cycle + " returns to Working");
                AssertEqual(cycle, snap.CompletedEyeCycles, "N=6 completed cycles = " + cycle);
            }
            AssertEqual(5, eyeCareCount, "N=6 must trigger exactly 5 eye-care banners");

            SedentaryTickSnapshot warnSnap = AdvanceBySteps(sm, ref localNow, ref utcNow, new TimeSpan(0, 9, 30), TimeSpan.FromSeconds(30), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.PreBreakWarning, warnSnap.State, "N=6 cycle 6 enters 30s PreBreakWarning");
            SedentaryTickSnapshot lockSnap = AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(10), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.SedentaryBreakLock, lockSnap.State, "N=6 cycle 6 enters SedentaryBreakLock");
        }

        private static void TestQa2NightLockPreemptsAllStates()
        {
            AppSettings s = new AppSettings();
            s.SedentaryGuardEnabled = true;
            s.WorkStartHour = 0;
            s.WorkStartMinute = 0;
            s.WorkEndHour = 23;
            s.WorkEndMinute = 59;
            s.WorkEnabledDays = new bool[] { true, true, true, true, true, true, true };
            s.EyeCareIntervalMinutes = 10;
            s.EyeCareDurationSeconds = 20;
            s.SedentaryMultiplier = 2;
            s.SedentaryBreakMinutes = 5;

            DateTime localNow = new DateTime(2026, 12, 21, 1, 0, 0);
            DateTime utcNow = new DateTime(2026, 12, 20, 17, 0, 0, DateTimeKind.Utc);

            // 1) Preempt Working
            SedentaryBreakStateMachine sm = new SedentaryBreakStateMachine(s, localNow, utcNow);
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.Working, sm.State, "Working before night lock");
            SedentaryTickSnapshot snap = sm.Tick(localNow.AddSeconds(1), utcNow.AddSeconds(1), TimeSpan.Zero, true);
            AssertEqual(SedentaryGuardState.YieldedToNightLock, snap.State, "Night lock preempts Working");

            // 2) Preempt EyeCareBanner
            localNow = new DateTime(2026, 12, 21, 1, 0, 0);
            utcNow = new DateTime(2026, 12, 20, 17, 0, 0, DateTimeKind.Utc);
            sm = new SedentaryBreakStateMachine(s, localNow, utcNow);
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.EyeCareBanner, sm.State, "EyeCareBanner before night lock");
            snap = sm.Tick(localNow.AddSeconds(1), utcNow.AddSeconds(1), TimeSpan.Zero, true);
            AssertEqual(SedentaryGuardState.YieldedToNightLock, snap.State, "Night lock preempts EyeCareBanner");
            AssertEqual(false, snap.ShouldShowBanner, "Banner suppressed under night lock");

            // 3) Preempt PreBreakWarning
            localNow = new DateTime(2026, 12, 21, 1, 0, 0);
            utcNow = new DateTime(2026, 12, 20, 17, 0, 0, DateTimeKind.Utc);
            sm = new SedentaryBreakStateMachine(s, localNow, utcNow);
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(5), TimeSpan.Zero, false);
            AdvanceBySteps(sm, ref localNow, ref utcNow, new TimeSpan(0, 9, 30), TimeSpan.FromSeconds(30), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.PreBreakWarning, sm.State, "PreBreakWarning before night lock");
            snap = sm.Tick(localNow.AddSeconds(1), utcNow.AddSeconds(1), TimeSpan.Zero, true);
            AssertEqual(SedentaryGuardState.YieldedToNightLock, snap.State, "Night lock preempts PreBreakWarning");
            AssertEqual(false, snap.ShouldShowBanner, "Warning banner suppressed under night lock");
        }

        private static void TestQa2PostBreakIdleSessionLockAndClamping()
        {
            AppSettings s = new AppSettings();
            s.SedentaryGuardEnabled = true;
            s.EyeCareIntervalMinutes = 10;
            s.EyeCareDurationSeconds = 15;
            s.SedentaryMultiplier = 1;
            s.SedentaryBreakMinutes = 5;

            DateTime localNow = new DateTime(2026, 12, 21, 10, 0, 0);
            DateTime utcNow = new DateTime(2026, 12, 21, 2, 0, 0, DateTimeKind.Utc);
            SedentaryBreakStateMachine sm = new SedentaryBreakStateMachine(s, localNow, utcNow);

            // Enter PreBreakWarning -> OnSessionLockOrResume resets cleanly to Working at 0
            AdvanceBySteps(sm, ref localNow, ref utcNow, new TimeSpan(0, 9, 30), TimeSpan.FromSeconds(30), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.PreBreakWarning, sm.State, "In PreBreakWarning");
            sm.OnSessionLockOrResume(utcNow);
            SedentaryTickSnapshot snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "Session lock resets PreBreakWarning to Working");
            AssertEqual(TimeSpan.FromMinutes(10), snap.TimeUntilNextCycle, "WorkElapsed reset after session lock in PreBreakWarning");

            // Preview/Test clamping: below 5 -> 5, above 60 -> 60
            AssertEqual(true, sm.StartEyeCarePreview(utcNow, 1), "Start preview with 1s");
            snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(TimeSpan.FromSeconds(5), snap.PhaseRemaining, "Preview clamped min to 5s");
            sm.DismissCurrentBanner(utcNow);

            AssertEqual(true, sm.StartSedentaryBreakTest(utcNow, 999), "Start test with 999s");
            snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(TimeSpan.FromSeconds(60), snap.PhaseRemaining, "Test clamped max to 60s");
            sm.CompleteEmergencyUnlock(utcNow);

            // Natural break ending while user is still idle >= threshold latches IsIdleResting=true
            sm = new SedentaryBreakStateMachine(s, localNow, utcNow);
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.SedentaryBreakLock, sm.State, "Entered SedentaryBreakLock");
            AssertEqual(false, sm.StartEyeCarePreview(utcNow, 10), "Preview disallowed during SedentaryBreakLock");
            AssertEqual(false, sm.StartSedentaryBreakTest(utcNow, 15), "Test disallowed during SedentaryBreakLock");

            localNow = localNow.AddMinutes(5);
            utcNow = utcNow.AddMinutes(5);
            snap = sm.Tick(localNow, utcNow, TimeSpan.FromMinutes(5), false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "Break ends cleanly");
            AssertEqual(true, snap.IsIdleResting, "Still-idle user after break latches IsIdleResting=true");
        }

        private static void TestQa2HoldToUnlockStrictBoundaries()
        {
            HoldToUnlockTracker tracker = new HoldToUnlockTracker();
            DateTime t0 = new DateTime(2026, 12, 21, 5, 0, 0, DateTimeKind.Utc);

            // Update without BeginHold must never unlock
            AssertEqual(false, tracker.Update(t0.AddSeconds(10)), "Update while not holding returns false");
            AssertEqual(false, tracker.IsUnlocked, "Still not unlocked");

            tracker.BeginHold(t0);
            AssertEqual(false, tracker.Update(t0), "0.0s does not unlock");
            AssertEqual(false, tracker.Update(t0.AddSeconds(2.999)), "2.999s must NOT unlock");
            AssertEqual(false, tracker.IsUnlocked, "IsUnlocked false at 2.999s");
            AssertEqual(true, tracker.Update(t0.AddSeconds(3.0)), "3.000s unlocks");
            AssertEqual(true, tracker.IsUnlocked, "IsUnlocked true at 3.000s");

            // Jump straight past 3.0s to 3.5s
            tracker.BeginHold(t0.AddSeconds(10));
            AssertEqual(false, tracker.IsUnlocked, "New BeginHold resets IsUnlocked");
            AssertEqual(true, tracker.Update(t0.AddSeconds(13.5)), "3.5s continuous hold unlocks");
            AssertEqual(1.0, tracker.Progress, "Progress clamped to 1.0");
            AssertEqual(0.0, tracker.RemainingSeconds, "Remaining clamped to 0.0");
        }

        private static void TestQa2BannerGeometryAcrossResolutionsAndDpi()
        {
            Rectangle[] workAreas = new Rectangle[]
            {
                new Rectangle(0, 0, 1920, 1040),       // 1080p standard bottom taskbar
                new Rectangle(0, 0, 1366, 728),        // 1366x768 laptop bottom taskbar
                new Rectangle(0, 40, 1920, 1040),      // 1080p top-docked taskbar
                new Rectangle(-1920, 0, 1920, 1040)    // Left secondary monitor
            };
            Size[] bannerSizes = new Size[]
            {
                new Size(560, 52),   // 100% DPI
                new Size(700, 65),   // 125% DPI
                new Size(840, 78),   // 150% DPI
                new Size(1120, 104)  // 200% DPI
            };

            for (int w = 0; w < workAreas.Length; w++)
            {
                Rectangle wa = workAreas[w];
                for (int b = 0; b < bannerSizes.Length; b++)
                {
                    Size sz = bannerSizes[b];
                    int margin = (int)Math.Round(18.0 * (sz.Height / 52.0));
                    Point loc = DisplayLayoutHelper.CalculateBottomCenterBannerLocation(wa, sz, margin);

                    AssertTrue(loc.X >= wa.Left, "Banner X >= Left for wa=" + wa + " sz=" + sz);
                    AssertTrue(loc.Y >= wa.Top, "Banner Y >= Top for wa=" + wa + " sz=" + sz);
                    AssertTrue(loc.Y + sz.Height <= wa.Bottom, "Banner above taskbar bottom for wa=" + wa + " sz=" + sz);

                    int expectedCenterX = wa.Left + (wa.Width / 2);
                    int actualCenterX = loc.X + (sz.Width / 2);
                    AssertTrue(Math.Abs(expectedCenterX - actualCenterX) <= 1, "Banner horizontally centered");

                    // Strictly forbidden: Windows top-right window controls corner
                    bool inTopRightCorner = (loc.Y < wa.Top + 120) && (loc.X + sz.Width > wa.Right - 200);
                    AssertEqual(false, inTopRightCorner, "Banner MUST NEVER occupy Windows top-right corner");
                }
            }
        }

        private static void TestQa2RedLineStructuralAudit()
        {
            string repoRoot = FindRepoRootForAudit();
            string srcDir = Path.Combine(repoRoot, "src");

            // 1. Sedentary subsystem must never reference ProcessBlocker, WindowsMuteGuard, MouseLocker, or cursor hiding/clipping
            string[] sedentaryFiles = new string[]
            {
                "SedentaryBreakController.cs",
                "SedentaryBreakOverlayForm.cs",
                "SedentaryBreakStateMachine.cs",
                "FloatingCareBannerForm.cs",
                "HoldToUnlockTracker.cs",
                "WorkSchedulePolicy.cs"
            };
            string[] forbiddenSedentaryTokens = new string[]
            {
                "ProcessBlocker",
                "WindowsMuteGuard",
                "MouseLocker",
                "ClipCursor",
                "SetCursorPos",
                "Cursor.Hide",
                "Cursor.Clip"
            };
            for (int i = 0; i < sedentaryFiles.Length; i++)
            {
                string content = File.ReadAllText(Path.Combine(srcDir, sedentaryFiles[i]), Encoding.UTF8);
                for (int j = 0; j < forbiddenSedentaryTokens.Length; j++)
                {
                    AssertEqual(
                        false,
                        content.Contains(forbiddenSedentaryTokens[j]),
                        sedentaryFiles[i] + " must not reference " + forbiddenSedentaryTokens[j]);
                }
            }

            // 2. Night sleep lock must remain strictly free of any emergency unlock backdoor
            string[] nightFiles = new string[] { "LockOverlayForm.cs", "LockSessionController.cs" };
            string[] forbiddenNightTokens = new string[] { "HoldToUnlock", "EmergencyUnlock", "緊急解鎖", "Button" };
            for (int i = 0; i < nightFiles.Length; i++)
            {
                string content = File.ReadAllText(Path.Combine(srcDir, nightFiles[i]), Encoding.UTF8);
                for (int j = 0; j < forbiddenNightTokens.Length; j++)
                {
                    AssertEqual(
                        false,
                        content.Contains(forbiddenNightTokens[j]),
                        nightFiles[i] + " must not contain " + forbiddenNightTokens[j]);
                }
            }

            // 3. No non-BMP surrogate pairs or U+FE0F variation selectors anywhere in src/*.cs
            string[] allSrc = Directory.GetFiles(srcDir, "*.cs");
            for (int i = 0; i < allSrc.Length; i++)
            {
                string content = File.ReadAllText(allSrc[i], Encoding.UTF8);
                for (int c = 0; c < content.Length; c++)
                {
                    int code = (int)content[c];
                    AssertEqual(
                        false,
                        code >= 0xD800 && code <= 0xDFFF,
                        Path.GetFileName(allSrc[i]) + " must not contain UTF-16 surrogate pair");
                    AssertEqual(
                        false,
                        code == 0xFE0F,
                        Path.GetFileName(allSrc[i]) + " must not contain U+FE0F variation selector");
                }
            }

            // 4. SettingsForm must not instantiate WinForms TabControl
            string settingsSrc = File.ReadAllText(Path.Combine(srcDir, "SettingsForm.cs"), Encoding.UTF8);
            AssertEqual(false, settingsSrc.Contains("new TabControl"), "SettingsForm must not instantiate TabControl");
        }

        private static void TestScheduleFormatCountdownHms()
        {
            AssertEqual("00:00:00", SchedulePolicy.FormatCountdownHms(TimeSpan.Zero), "Zero");
            AssertEqual("00:00:00", SchedulePolicy.FormatCountdownHms(TimeSpan.FromSeconds(-5)), "Negative clamped");
            AssertEqual("00:00:01", SchedulePolicy.FormatCountdownHms(TimeSpan.FromMilliseconds(100)), "Sub-second rounds up");
            AssertEqual("00:59:59", SchedulePolicy.FormatCountdownHms(TimeSpan.FromSeconds(3599)), "59m59s");
            AssertEqual("01:00:00", SchedulePolicy.FormatCountdownHms(TimeSpan.FromSeconds(3600)), "Exact 1h");
            AssertEqual("01:05:09", SchedulePolicy.FormatCountdownHms(new TimeSpan(1, 5, 9)), "1h05m09s");
            AssertEqual("12:34:56", SchedulePolicy.FormatCountdownHms(new TimeSpan(12, 34, 56)), "12h34m56s");
        }

        private static void TestSedentaryPreWarningBalloonsSingleEdge()
        {
            AppSettings s = new AppSettings();
            s.SedentaryGuardEnabled = true;
            s.WorkStartHour = 9;
            s.WorkStartMinute = 0;
            s.WorkEndHour = 18;
            s.WorkEndMinute = 0;
            s.EyeCareIntervalMinutes = 10;
            s.EyeCareDurationSeconds = 40;
            s.SedentaryMultiplier = 2;
            s.SedentaryBreakMinutes = 5;

            DateTime localNow = new DateTime(2026, 12, 21, 9, 0, 0); // Monday
            DateTime utcNow = new DateTime(2026, 12, 21, 1, 0, 0, DateTimeKind.Utc);
            SedentaryBreakStateMachine sm = new SedentaryBreakStateMachine(s, localNow, utcNow);

            // Advance to 16s before cycle 1 eye-care banner: no balloon yet
            SedentaryTickSnapshot snap = AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromSeconds(584), TimeSpan.FromSeconds(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "Still working at 16s left");
            AssertEqual(false, snap.ShouldEmitEyeCarePreWarningBalloon, "No eye-care balloon at 16s left");
            AssertEqual(false, snap.ShouldEmitSedentaryPreBreakBalloon, "No sedentary balloon at 16s left");

            // At 15s left: emits eye-care balloon ONCE
            localNow = localNow.AddSeconds(1); utcNow = utcNow.AddSeconds(1);
            snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "State remains Working");
            AssertEqual(true, snap.ShouldEmitEyeCarePreWarningBalloon, "Eye-care balloon fires at 15s left");

            // At 14s left: must NOT repeat
            localNow = localNow.AddSeconds(1); utcNow = utcNow.AddSeconds(1);
            snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(false, snap.ShouldEmitEyeCarePreWarningBalloon, "Eye-care balloon does not repeat at 14s left");

            // Complete eye-care banner into cycle 2 (big break cycle)
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromSeconds(14), TimeSpan.FromSeconds(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.EyeCareBanner, sm.State, "Entered EyeCareBanner");
            sm.DismissCurrentBanner(utcNow);
            AssertEqual(SedentaryGuardState.Working, sm.State, "Entered cycle 2 Working");

            // Advance to 31s before big break: no balloon yet
            snap = AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromSeconds(569), TimeSpan.FromSeconds(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "Still Working at 31s before big break");
            AssertEqual(false, snap.ShouldEmitSedentaryPreBreakBalloon, "No sedentary balloon at 31s left");

            // At 30s left: enters PreBreakWarning & emits sedentary balloon ONCE
            localNow = localNow.AddSeconds(1); utcNow = utcNow.AddSeconds(1);
            snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.PreBreakWarning, snap.State, "Entered PreBreakWarning");
            AssertEqual(true, snap.ShouldEmitSedentaryPreBreakBalloon, "Sedentary balloon fires at 30s left");
            AssertEqual(false, snap.ShouldEmitEyeCarePreWarningBalloon, "Eye-care balloon never fires on big-break cycle");

            // At 15s left in PreBreakWarning: neither balloon repeats
            snap = AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.PreBreakWarning, snap.State, "Still in PreBreakWarning at 15s left");
            AssertEqual(false, snap.ShouldEmitSedentaryPreBreakBalloon, "Sedentary balloon does not repeat");
            AssertEqual(false, snap.ShouldEmitEyeCarePreWarningBalloon, "Eye-care balloon does not fire in PreBreakWarning");
        }

        private static void TestSedentaryRemoteAndLocalActivityReset()
        {
            AppSettings s = new AppSettings();
            s.SedentaryGuardEnabled = true;
            s.WorkStartHour = 9;
            s.WorkStartMinute = 0;
            s.WorkEndHour = 18;
            s.WorkEndMinute = 0;
            s.EyeCareIntervalMinutes = 10;
            s.EyeCareDurationSeconds = 40;
            s.SedentaryMultiplier = 2;
            s.SedentaryBreakMinutes = 5;

            DateTime localNow = new DateTime(2026, 12, 21, 9, 0, 0);
            DateTime utcNow = new DateTime(2026, 12, 21, 1, 0, 0, DateTimeKind.Utc);
            SedentaryBreakStateMachine sm = new SedentaryBreakStateMachine(s, localNow, utcNow);

            // Local idle reset emits single-edge event
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            localNow = localNow.AddSeconds(1); utcNow = utcNow.AddSeconds(1);
            SedentaryTickSnapshot snap = sm.Tick(localNow, utcNow, TimeSpan.FromMinutes(5), false);
            AssertEqual(true, snap.ShouldEmitLocalIdleResetEvent, "Local idle reset emits once");

            localNow = localNow.AddSeconds(1); utcNow = utcNow.AddSeconds(1);
            snap = sm.Tick(localNow, utcNow, TimeSpan.FromMinutes(6), false);
            AssertEqual(false, snap.ShouldEmitLocalIdleResetEvent, "Local idle reset does not repeat while still idle");

            // Remote reset clears PreBreakWarning and sets 60s indicator
            localNow = localNow.AddSeconds(1); utcNow = utcNow.AddSeconds(1);
            sm.Tick(localNow, utcNow, TimeSpan.Zero, false); // clear idle latch
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.EyeCareBanner, sm.State, "Reached EyeCareBanner");
            AssertEqual(true, sm.ApplyRemoteActivityReset(utcNow), "Remote reset cancels EyeCareBanner");
            AssertEqual(SedentaryGuardState.Working, sm.State, "Returned to Working from EyeCareBanner");

            sm = new SedentaryBreakStateMachine(s, localNow, utcNow);
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.EyeCareBanner, sm.State, "Reached EyeCareBanner");
            sm.DismissCurrentBanner(utcNow);
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromSeconds(580), TimeSpan.FromSeconds(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.PreBreakWarning, sm.State, "Reached PreBreakWarning");

            AssertEqual(true, sm.ApplyRemoteActivityReset(utcNow), "Remote reset cancels PreBreakWarning");
            AssertEqual(SedentaryGuardState.Working, sm.State, "Returned to Working");
            localNow = localNow.AddSeconds(5); utcNow = utcNow.AddSeconds(5);
            snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(true, snap.IsRecentlyResetByRemote, "Remote reset flag visible within 60s");
            AssertEqual(0, snap.CompletedEyeCycles, "CompletedEyeCycles reset to 0");

            localNow = localNow.AddSeconds(56); utcNow = utcNow.AddSeconds(56);
            snap = sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            AssertEqual(false, snap.IsRecentlyResetByRemote, "Remote reset flag expires after 60s");

            // Remote reset must NOT cancel TestSedentaryBreak
            AssertEqual(true, sm.StartSedentaryBreakTest(utcNow, 15), "Start test break");
            AssertEqual(false, sm.ApplyRemoteActivityReset(utcNow), "Remote reset ignored during TestSedentaryBreak");
            AssertEqual(SedentaryGuardState.TestSedentaryBreak, sm.State, "TestSedentaryBreak preserved");

            // Remote reset must NOT cancel SedentaryBreakLock
            localNow = localNow.AddSeconds(16); utcNow = utcNow.AddSeconds(16);
            sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            sm = new SedentaryBreakStateMachine(s, localNow, utcNow);
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            sm.DismissCurrentBanner(utcNow);
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.SedentaryBreakLock, sm.State, "Entered SedentaryBreakLock");
            AssertEqual(false, sm.ApplyRemoteActivityReset(utcNow), "Remote reset ignored during SedentaryBreakLock");
            AssertEqual(SedentaryGuardState.SedentaryBreakLock, sm.State, "SedentaryBreakLock preserved");

            // Remote reset must NOT cancel YieldedToNightLock
            localNow = localNow.AddSeconds(1); utcNow = utcNow.AddSeconds(1);
            sm.Tick(localNow, utcNow, TimeSpan.Zero, true);
            AssertEqual(SedentaryGuardState.YieldedToNightLock, sm.State, "Entered YieldedToNightLock");
            AssertEqual(false, sm.ApplyRemoteActivityReset(utcNow), "Remote reset ignored during YieldedToNightLock");
        }

        private static void TestSedentaryAutoDetectWeekendAndDualIdleThresholds()
        {
            AppSettings s = new AppSettings();
            s.SedentaryGuardEnabled = true;
            s.ApplySedentaryPreset(SedentaryPreset.FlowBalanced); // 25m / 40s / x2 / 5m

            // Sunday 23:00 (outside legacy weekday 09:00-18:00) immediately enters Working!
            DateTime localNow = new DateTime(2026, 12, 20, 23, 0, 0); // Sunday
            DateTime utcNow = new DateTime(2026, 12, 20, 15, 0, 0, DateTimeKind.Utc);
            SedentaryBreakStateMachine sm = new SedentaryBreakStateMachine(s, localNow, utcNow);
            AssertEqual(SedentaryGuardState.Working, sm.State, "Sunday 23:00 starts Working in auto-detect mode");

            // Complete eye-care cycle 1 while user looks away for exact 40s (idleDuration == 40s at finish!)
            SedentaryTickSnapshot snap = AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.EyeCareBanner, snap.State, "Entered EyeCareBanner");
            localNow = localNow.AddSeconds(39); utcNow = utcNow.AddSeconds(39);
            snap = sm.Tick(localNow, utcNow, TimeSpan.FromSeconds(39), false);
            AssertEqual(SedentaryGuardState.EyeCareBanner, snap.State, "Still EyeCareBanner at 39s");
            localNow = localNow.AddSeconds(1); utcNow = utcNow.AddSeconds(1);
            snap = sm.Tick(localNow, utcNow, TimeSpan.FromSeconds(40), false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "Finished EyeCareBanner at 40s");
            AssertEqual(HealthRewardEvent.EyeCareCompleted, snap.HealthRewardEvent, "Still awards EyeCareCompleted when looking away for full 40s");
            AssertEqual(1, snap.CompletedEyeCycles, "CompletedEyeCycles == 1");

            // Resume working (idle == 0), work 10m, then step away 45s (>=40s eye pause, <5m full reset)
            localNow = localNow.AddSeconds(1); utcNow = utcNow.AddSeconds(1);
            sm.Tick(localNow, utcNow, TimeSpan.Zero, false);
            snap = AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(TimeSpan.FromMinutes(15), snap.TimeUntilNextCycle, "10m elapsed into cycle 2");

            localNow = localNow.AddSeconds(1); utcNow = utcNow.AddSeconds(1);
            snap = sm.Tick(localNow, utcNow, TimeSpan.FromSeconds(45), false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "45s short idle pauses in Working");
            AssertEqual(HealthRewardEvent.None, snap.HealthRewardEvent, "45s short idle gives zero HP penalty");
            AssertEqual(TimeSpan.FromMinutes(25), snap.TimeUntilNextCycle, "45s short idle resets eye elapsed to 0");
            AssertEqual(1, snap.CompletedEyeCycles, "45s short idle MUST preserve CompletedEyeCycles");
            AssertEqual(false, snap.ShouldEmitLocalIdleResetEvent, "45s short idle must NOT emit pc_idle sync reset");
            AssertEqual(false, snap.IsIdleResting, "45s short idle does not latch full IsIdleResting");

            // While still paused at 60s, time does not accumulate
            localNow = localNow.AddSeconds(15); utcNow = utcNow.AddSeconds(15);
            snap = sm.Tick(localNow, utcNow, TimeSpan.FromSeconds(60), false);
            AssertEqual(TimeSpan.FromMinutes(25), snap.TimeUntilNextCycle, "Paused at 60s does not accumulate");
            AssertEqual(1, snap.CompletedEyeCycles, "CompletedEyeCycles still preserved at 60s");

            // Reach 5m full idle reset -> clears CompletedEyeCycles and emits pc_idle once
            localNow = localNow.AddMinutes(4); utcNow = utcNow.AddMinutes(4);
            snap = sm.Tick(localNow, utcNow, TimeSpan.FromMinutes(5), false);
            AssertEqual(0, snap.CompletedEyeCycles, "5m idle resets CompletedEyeCycles");
            AssertEqual(true, snap.IsIdleResting, "5m idle sets IsIdleResting");
            AssertEqual(true, snap.ShouldEmitLocalIdleResetEvent, "5m idle emits pc_idle once");

            // EyeCareBanner interrupted early by short idle (user was already idle 30s before banner began) -> NO penalty, preserves cycle
            sm = new SedentaryBreakStateMachine(s, localNow, utcNow);
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(10), TimeSpan.Zero, false); // CompletedEyeCycles=1
            AssertEqual(1, sm.Tick(localNow, utcNow, TimeSpan.Zero, false).CompletedEyeCycles, "Cycle 1 complete");
            // Reach PreBreakWarning then pause 40s -> returns to Working with NO penalty and preserves cycle 1
            AdvanceBySteps(sm, ref localNow, ref utcNow, new TimeSpan(0, 24, 30), TimeSpan.FromSeconds(30), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.PreBreakWarning, sm.State, "In PreBreakWarning");
            localNow = localNow.AddSeconds(1); utcNow = utcNow.AddSeconds(1);
            snap = sm.Tick(localNow, utcNow, TimeSpan.FromSeconds(40), false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "PreBreakWarning exits on 40s short idle");
            AssertEqual(HealthRewardEvent.None, snap.HealthRewardEvent, "PreBreakWarning short idle gives no penalty");
            AssertEqual(1, snap.CompletedEyeCycles, "CompletedEyeCycles preserved after PreBreakWarning short idle");

            // EyeCareBanner early idle exit (before countdown finishes) -> NO penalty
            s.SedentaryMultiplier = 2;
            sm = new SedentaryBreakStateMachine(s, localNow, utcNow);
            AdvanceBySteps(sm, ref localNow, ref utcNow, TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.EyeCareBanner, sm.State, "In EyeCareBanner");
            localNow = localNow.AddSeconds(10); utcNow = utcNow.AddSeconds(10);
            snap = sm.Tick(localNow, utcNow, TimeSpan.FromSeconds(40), false);
            AssertEqual(SedentaryGuardState.Working, snap.State, "EyeCareBanner pauses smoothly on early 40s idle");
            AssertEqual(HealthRewardEvent.None, snap.HealthRewardEvent, "Early 40s idle in EyeCareBanner gives NO HP penalty");
        }

        private static void TestDailyHealthStatsRewardsRolloverAndFiveTiers()
        {
            // 1. Defaults and v2.4.0 JSON upgrade (missing HP & banner pos fields)
            string v240Json = "{\"ScheduleEnabled\":true,\"StartHour\":1,\"StartMinute\":30,\"DurationMinutes\":60,\"SedentaryGuardEnabled\":true}";
            AppSettings upgraded = AppSettings.DeserializeFromJson(v240Json);
            AssertEqual(60, upgraded.EyeHp, "Legacy upgrade defaults EyeHp=60");
            AssertEqual(60, upgraded.SedentaryHp, "Legacy upgrade defaults SedentaryHp=60");
            AssertEqual(0, upgraded.EyeRemindedCount, "Legacy upgrade defaults EyeRemindedCount=0");
            AssertEqual(0, upgraded.SedentaryCompletedCount, "Legacy upgrade defaults SedentaryCompletedCount=0");
            AssertEqual(false, upgraded.HasCustomEyeCareBannerPos, "Legacy upgrade defaults HasCustomEyeCareBannerPos=false");
            AssertEqual(0, upgraded.EyeCareBannerX, "Legacy upgrade defaults X=0");
            AssertEqual(0, upgraded.EyeCareBannerY, "Legacy upgrade defaults Y=0");

            // 2. Rollover + rewards + clamping 0..100
            string today = "2026-12-24";
            DailyHealthStats.RolloverIfNewDay(upgraded, today);
            AssertEqual(today, upgraded.HealthStatsDate, "Date initialized");
            AssertEqual(60, upgraded.EyeHp, "Initial EyeHp=60");

            DailyHealthStats.ApplyRewardEvent(upgraded, HealthRewardEvent.EyeCareCompleted, today);
            AssertEqual(1, upgraded.EyeRemindedCount, "Eye rem 1");
            AssertEqual(1, upgraded.EyeCompletedCount, "Eye comp 1");
            AssertEqual(70, upgraded.EyeHp, "Eye +10 -> 70");

            DailyHealthStats.ApplyRewardEvent(upgraded, HealthRewardEvent.EyeCareSkipped, today);
            AssertEqual(2, upgraded.EyeRemindedCount, "Eye rem 2");
            AssertEqual(1, upgraded.EyeCompletedCount, "Eye comp stays 1");
            AssertEqual(55, upgraded.EyeHp, "Eye -15 -> 55");

            for (int i = 0; i < 10; i++) DailyHealthStats.ApplyRewardEvent(upgraded, HealthRewardEvent.EyeCareSkipped, today);
            AssertEqual(0, upgraded.EyeHp, "Eye clamped at 0");

            for (int i = 0; i < 15; i++) DailyHealthStats.ApplyRewardEvent(upgraded, HealthRewardEvent.EyeCareCompleted, today);
            AssertEqual(100, upgraded.EyeHp, "Eye clamped at 100");

            DailyHealthStats.ApplyRewardEvent(upgraded, HealthRewardEvent.SedentaryCompleted, today);
            AssertEqual(75, upgraded.SedentaryHp, "Sedentary +15 -> 75");
            DailyHealthStats.ApplyRewardEvent(upgraded, HealthRewardEvent.SedentarySkipped, today);
            AssertEqual(55, upgraded.SedentaryHp, "Sedentary -20 -> 55");
            AssertEqual(2, upgraded.SedentaryRemindedCount, "Sedentary rem 2");
            AssertEqual(1, upgraded.SedentaryCompletedCount, "Sedentary comp 1");
            AssertEqual("今日提醒 2 次 · 完成 1 次", DailyHealthStats.FormatDailySummaryText(2, 1), "Summary text exact");

            // 3. Explicit 0 HP survives JSON round-trip (does NOT reset to 60)
            upgraded.EyeHp = 0;
            upgraded.HasCustomEyeCareBannerPos = true;
            upgraded.EyeCareBannerX = -500;
            upgraded.EyeCareBannerY = 300;
            AppSettings roundTrip = AppSettings.DeserializeFromJson(AppSettings.SerializeToJson(upgraded));
            AssertEqual(0, roundTrip.EyeHp, "Explicit EyeHp=0 preserved across JSON round-trip");
            AssertEqual(true, roundTrip.HasCustomEyeCareBannerPos, "HasCustomEyeCareBannerPos round-trips");
            AssertEqual(-500, roundTrip.EyeCareBannerX, "Negative EyeCareBannerX round-trips");
            AssertEqual(300, roundTrip.EyeCareBannerY, "EyeCareBannerY round-trips");

            // 4. Midnight rollover resets both HP to 60 and counts to 0
            AssertEqual(true, DailyHealthStats.RolloverIfNewDay(roundTrip, "2026-12-25"), "New day triggers rollover");
            AssertEqual("2026-12-25", roundTrip.HealthStatsDate, "Date updated");
            AssertEqual(60, roundTrip.EyeHp, "EyeHp reset to 60");
            AssertEqual(60, roundTrip.SedentaryHp, "SedentaryHp reset to 60");
            AssertEqual(0, roundTrip.EyeRemindedCount, "EyeRemindedCount reset to 0");
            AssertEqual(0, roundTrip.SedentaryRemindedCount, "SedentaryRemindedCount reset to 0");
            AssertEqual(false, DailyHealthStats.RolloverIfNewDay(roundTrip, "2026-12-25"), "Same day does not rollover");

            // 5. Preview, Test, and Night-Lock preemption NEVER emit HP events
            AppSettings g = new AppSettings();
            g.SedentaryGuardEnabled = true;
            DateTime ln = new DateTime(2026, 12, 24, 14, 0, 0);
            DateTime un = new DateTime(2026, 12, 24, 6, 0, 0, DateTimeKind.Utc);
            SedentaryBreakStateMachine sm = new SedentaryBreakStateMachine(g, ln, un);

            sm.StartEyeCarePreview(un, 5);
            AssertEqual(HealthRewardEvent.None, sm.DismissCurrentBanner(un.AddSeconds(1)), "Preview dismiss gives None");
            sm.StartEyeCarePreview(un, 5);
            AssertEqual(HealthRewardEvent.None, sm.Tick(ln.AddSeconds(6), un.AddSeconds(6), TimeSpan.Zero, false).HealthRewardEvent, "Preview timeout gives None");

            sm.StartSedentaryBreakTest(un.AddSeconds(10), 5);
            AssertEqual(HealthRewardEvent.None, sm.CompleteEmergencyUnlock(un.AddSeconds(12)), "Test unlock gives None");
            sm.StartSedentaryBreakTest(un.AddSeconds(20), 5);
            AssertEqual(HealthRewardEvent.None, sm.Tick(ln.AddSeconds(26), un.AddSeconds(26), TimeSpan.Zero, false).HealthRewardEvent, "Test timeout gives None");

            ln = ln.AddSeconds(30); un = un.AddSeconds(30);
            AdvanceBySteps(sm, ref ln, ref un, TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(1), TimeSpan.Zero, false);
            AssertEqual(SedentaryGuardState.EyeCareBanner, sm.State, "In EyeCareBanner");
            AssertEqual(HealthRewardEvent.None, sm.Tick(ln.AddSeconds(1), un.AddSeconds(1), TimeSpan.Zero, true).HealthRewardEvent, "Night lock preempt gives None");

            // 6. Exact 5-tier color & Traditional Chinese copy check
            HealthTierInfo eyeLow = DailyHealthStats.GetTierColorAndMessage(39, 3, false);
            AssertEqual("#FB7185", eyeLow.ColorHex, "Low hex");
            AssertEqual("不要太辛苦了，還是要顧一下眼睛", eyeLow.Message, "Eye low copy");

            HealthTierInfo sedLow = DailyHealthStats.GetTierColorAndMessage(0, 2, true);
            AssertEqual("#FB7185", sedLow.ColorHex, "Low 0 hex");
            AssertEqual("不要太辛苦了，記得起來走一走", sedLow.Message, "Sedentary low copy");

            HealthTierInfo mid0 = DailyHealthStats.GetTierColorAndMessage(60, 0, false);
            AssertEqual("#38BDF8", mid0.ColorHex, "Mid hex");
            AssertEqual("今天剛起步，保持好節奏", mid0.Message, "Mid 0-reminded copy");

            HealthTierInfo midPos = DailyHealthStats.GetTierColorAndMessage(69, 2, true);
            AssertEqual("還不錯，再多休息一下會更穩", midPos.Message, "Mid >0-reminded copy");

            HealthTierInfo good = DailyHealthStats.GetTierColorAndMessage(70, 1, false);
            AssertEqual("#4ADE80", good.ColorHex, "Good hex");
            AssertEqual("很棒！", good.Message, "Good copy");

            HealthTierInfo great = DailyHealthStats.GetTierColorAndMessage(85, 2, false);
            AssertEqual("#34D399", great.ColorHex, "Great hex");
            AssertEqual("超棒！", great.Message, "Great copy");

            HealthTierInfo full = DailyHealthStats.GetTierColorAndMessage(95, 4, true);
            AssertEqual("#22C55E", full.ColorHex, "Perfect start hex");
            AssertEqual("#7DD3FC", full.GradientEndHex, "Perfect end hex");
            AssertEqual("超完美！", full.Message, "Perfect copy");
        }

        private static void TestDisplayDraggableBannerClampAndResolve()
        {
            Rectangle primary = new Rectangle(0, 0, 1920, 1040);
            Rectangle leftSecondary = new Rectangle(-1920, 0, 1920, 1040);
            Rectangle[] dual = new Rectangle[] { primary, leftSecondary };
            Size banner = new Size(560, 52);

            // Clamp outside top-right of primary
            Point clampedTr = DisplayLayoutHelper.ClampBannerLocationToWorkingAreas(new Point(2500, -100), banner, dual);
            AssertEqual(new Point(1360, 0), clampedTr, "Clamped to primary top-right bound");

            // Clamp outside bottom-left of left negative-X secondary monitor
            Point clampedBl = DisplayLayoutHelper.ClampBannerLocationToWorkingAreas(new Point(-2400, 1500), banner, dual);
            AssertEqual(new Point(-1920, 988), clampedBl, "Clamped to left secondary bottom-left bound");

            // Valid drag inside secondary monitor stays untouched
            Point validLeft = DisplayLayoutHelper.ClampBannerLocationToWorkingAreas(new Point(-1200, 200), banner, dual);
            AssertEqual(new Point(-1200, 200), validLeft, "Valid location inside left monitor unchanged");

            // Resolve: no custom pos -> primary bottom-center
            Point expectedDefault = DisplayLayoutHelper.CalculateBottomCenterBannerLocation(primary, banner, 18);
            AssertEqual(
                expectedDefault,
                DisplayLayoutHelper.ResolveEyeCareBannerLocation(false, -1200, 200, banner, primary, dual, 18),
                "No custom pos falls back to primary bottom-center");

            // Resolve: custom pos inside secondary -> restored verbatim
            AssertEqual(
                new Point(-1200, 200),
                DisplayLayoutHelper.ResolveEyeCareBannerLocation(true, -1200, 200, banner, primary, dual, 18),
                "Valid custom pos on secondary monitor restored");

            // Resolve: secondary monitor unplugged -> falls back to primary bottom-center
            AssertEqual(
                expectedDefault,
                DisplayLayoutHelper.ResolveEyeCareBannerLocation(true, -1200, 200, banner, primary, new Rectangle[] { primary }, 18),
                "Disconnected monitor custom pos falls back to primary bottom-center");

            // Resolve: partially outside screen edge -> falls back to primary bottom-center
            AssertEqual(
                expectedDefault,
                DisplayLayoutHelper.ResolveEyeCareBannerLocation(true, 1700, 200, banner, primary, new Rectangle[] { primary }, 18),
                "Partially out-of-bounds custom pos falls back to primary bottom-center");
        }
    }
}

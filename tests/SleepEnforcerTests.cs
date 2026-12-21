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
    }
}

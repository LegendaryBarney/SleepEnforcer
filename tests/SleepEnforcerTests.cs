using System;
using System.Drawing;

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
    }
}

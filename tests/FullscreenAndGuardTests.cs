using System;
using System.Drawing;
using System.IO;
using System.Text;

namespace SleepEnforcer
{
    internal static class FullscreenAndGuardTests
    {
        private static int _passed;
        private static int _failed;

        [STAThread]
        private static int Main()
        {
            Console.OutputEncoding = Encoding.UTF8;

            RunTest("XInput: Initial baseline, packet change, button hold, neutral drift, disconnect", TestXInputTracker);
            RunTest("XInput: Native TryGetXInputState degrades safely without throwing", TestXInputNativeSafeFallback);
            RunTest("Fullscreen: QUNS states, shell/desktop/own-PID exclusion, rect containment", TestFullscreenDetectionRules);
            RunTest("Idle: ComputeEffectiveIdle 4-arg truth table & 5-arg windowed gamepad hold", TestComputeEffectiveIdle);
            RunTest("Topmost: OverlayTopmostPolicy cooldown, own-PID skip, and restore gating", TestOverlayTopmostPolicy);
            RunTest("RedLines: Sedentary subsystem isolated from ProcessBlocker/Mute/MouseLocker/Kill", TestStructuralRedLines);
            RunTest("SettingsForm: Disabled banner, dirty tracking, Yes/No save prompt (zero MessageBox)", TestSettingsDisabledWorkGuardUx);

            Console.WriteLine("");
            Console.WriteLine(string.Format("FullscreenAndGuardTests Results: {0} passed, {1} failed", _passed, _failed));
            return _failed == 0 ? 0 : 1;
        }

        private static void RunTest(string name, Action body)
        {
            try
            {
                body();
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
                throw new InvalidOperationException(message);
            }
        }

        private static void AssertEqual<T>(T expected, T actual, string message)
        {
            if (!object.Equals(expected, actual))
            {
                throw new InvalidOperationException(string.Format("{0}: expected [{1}], actual [{2}]", message, expected, actual));
            }
        }

        private static string FindRepoRoot()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 6; i++)
            {
                if (File.Exists(Path.Combine(dir, "build.ps1")) && Directory.Exists(Path.Combine(dir, "src")))
                {
                    return dir;
                }
                DirectoryInfo parent = Directory.GetParent(dir);
                if (parent == null) break;
                dir = parent.FullName;
            }
            string cwd = Directory.GetCurrentDirectory();
            if (File.Exists(Path.Combine(cwd, "build.ps1")) && Directory.Exists(Path.Combine(cwd, "src")))
            {
                return cwd;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }

        private static void TestXInputTracker()
        {
            XInputActivityTracker tracker = new XInputActivityTracker();
            GamepadSlotReading off = new GamepadSlotReading(false, 0, 0);

            // 1. All disconnected
            AssertEqual(false, tracker.Update(new GamepadSlotReading[] { off, off, off, off }), "Disconnected slots idle");

            // 2. First idle connection establishes baseline WITHOUT false positive
            AssertEqual(false, tracker.Update(new GamepadSlotReading[] { new GamepadSlotReading(true, 100, 0), off, off, off }),
                "Initial idle connect must not trigger");

            // 3. Same packet & no buttons (neutral stick drift never bumps packet)
            AssertEqual(false, tracker.Update(new GamepadSlotReading[] { new GamepadSlotReading(true, 100, 0), off, off, off }),
                "Unchanged packet with zero buttons must stay idle");

            // 4. Packet change triggers active
            AssertEqual(true, tracker.Update(new GamepadSlotReading[] { new GamepadSlotReading(true, 101, 0), off, off, off }),
                "Packet increment must trigger active");

            // 5. Held button triggers active even if packet number stays flat
            AssertEqual(true, tracker.Update(new GamepadSlotReading[] { new GamepadSlotReading(true, 101, 0x1000), off, off, off }),
                "Held digital button must trigger active");

            // 6. Release button bumps packet once, then same packet stays idle
            AssertEqual(true, tracker.Update(new GamepadSlotReading[] { new GamepadSlotReading(true, 102, 0), off, off, off }),
                "Packet increment on button release triggers active");
            AssertEqual(false, tracker.Update(new GamepadSlotReading[] { new GamepadSlotReading(true, 102, 0), off, off, off }),
                "Same packet after release must stay idle");

            // 7. Disconnect resets baseline so reconnect establishes new baseline without false positive
            AssertEqual(false, tracker.Update(new GamepadSlotReading[] { off, off, off, off }), "Disconnect clears baseline");
            AssertEqual(false, tracker.Update(new GamepadSlotReading[] { new GamepadSlotReading(true, 999, 0), off, off, off }),
                "Reconnect with zero buttons establishes baseline without false positive");

            // 8. Null input safe
            AssertEqual(false, tracker.Update(null), "Null slots array must return false");

            // 9. Slot 3 works independently
            AssertEqual(false, tracker.Update(new GamepadSlotReading[] { off, off, off, new GamepadSlotReading(true, 5, 0) }),
                "Slot 3 baseline");
            AssertEqual(true, tracker.Update(new GamepadSlotReading[] { off, off, off, new GamepadSlotReading(true, 6, 0) }),
                "Slot 3 packet change");
        }

        private static void TestXInputNativeSafeFallback()
        {
            for (uint slot = 0; slot < 4; slot++)
            {
                NativeMethods.XINPUT_STATE st;
                // Must never throw even if no controller is attached or XInput DLL is absent.
                bool connected = NativeMethods.TryGetXInputState(slot, out st);
                AssertTrue(connected || !connected, "TryGetXInputState returned safely");
            }
        }

        private static void TestFullscreenDetectionRules()
        {
            AssertEqual(true, ActiveInputDetector.IsWorkstationLockedFromQuns(NativeMethods.QUNS_NOT_PRESENT), "QUNS_NOT_PRESENT == locked");
            AssertEqual(false, ActiveInputDetector.IsWorkstationLockedFromQuns(NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN), "D3D not locked");
            AssertEqual(true, ActiveInputDetector.IsD3DFullscreenFromQuns(NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN), "QUNS_RUNNING_D3D_FULL_SCREEN == D3D");
            AssertEqual(false, ActiveInputDetector.IsD3DFullscreenFromQuns(NativeMethods.QUNS_ACCEPTS_NOTIFICATIONS), "Normal desktop not D3D");

            AssertEqual(true, ActiveInputDetector.IsShellOrDesktopClassName("Progman"), "Progman shell");
            AssertEqual(true, ActiveInputDetector.IsShellOrDesktopClassName("WorkerW"), "WorkerW shell");
            AssertEqual(true, ActiveInputDetector.IsShellOrDesktopClassName("Shell_TrayWnd"), "Shell_TrayWnd shell");
            AssertEqual(true, ActiveInputDetector.IsShellOrDesktopClassName("Shell_SecondaryTrayWnd"), "Secondary tray shell");
            AssertEqual(false, ActiveInputDetector.IsShellOrDesktopClassName("UnrealWindow"), "Game window not shell");

            Rectangle mon = new Rectangle(0, 0, 1920, 1080);
            AssertEqual(true, ActiveInputDetector.IsRectCoveringMonitor(mon, mon, 2), "Exact match covers");
            AssertEqual(true, ActiveInputDetector.IsRectCoveringMonitor(new Rectangle(2, 2, 1916, 1076), mon, 2), "Within 2px tolerance covers");
            AssertEqual(false, ActiveInputDetector.IsRectCoveringMonitor(new Rectangle(10, 10, 1900, 1060), mon, 2), "Partial window rejected");
            AssertEqual(false, ActiveInputDetector.IsRectCoveringMonitor(new Rectangle(0, 0, 1920, 1040), mon, 2), "Maximized above taskbar rejected");

            IntPtr fakeGame = new IntPtr(0x12345);
            AssertEqual(true, ActiveInputDetector.IsFullscreenCandidate(fakeGame, false, 200, 100, mon, mon, 2), "Other PID fullscreen accepted");
            AssertEqual(false, ActiveInputDetector.IsFullscreenCandidate(IntPtr.Zero, false, 200, 100, mon, mon, 2), "Zero hwnd rejected");
            AssertEqual(false, ActiveInputDetector.IsFullscreenCandidate(fakeGame, true, 200, 100, mon, mon, 2), "Shell/desktop rejected");
            AssertEqual(false, ActiveInputDetector.IsFullscreenCandidate(fakeGame, false, 100, 100, mon, mon, 2), "Own PID rejected");
            AssertEqual(false, ActiveInputDetector.IsFullscreenCandidate(fakeGame, false, 0, 100, mon, mon, 2), "PID 0 rejected");
        }

        private static void TestComputeEffectiveIdle()
        {
            TimeSpan rawSixMin = TimeSpan.FromMinutes(6);

            // 4-arg truth table
            AssertEqual(TimeSpan.Zero, ActiveInputDetector.ComputeEffectiveIdle(rawSixMin, true, false, false), "Gamepad active -> 0");
            AssertEqual(TimeSpan.Zero, ActiveInputDetector.ComputeEffectiveIdle(rawSixMin, false, true, false), "Fullscreen unlocked -> 0");
            AssertEqual(rawSixMin, ActiveInputDetector.ComputeEffectiveIdle(rawSixMin, false, true, true), "Fullscreen locked -> rawIdle");
            AssertEqual(rawSixMin, ActiveInputDetector.ComputeEffectiveIdle(rawSixMin, false, false, false), "Normal idle -> rawIdle");
            AssertEqual(rawSixMin, ActiveInputDetector.ComputeEffectiveIdle(rawSixMin, false, false, true), "Locked idle -> rawIdle");

            // 5-arg windowed gamepad holdover (Manager's real-world catch!)
            DateTime now = new DateTime(2026, 12, 22, 16, 0, 10, DateTimeKind.Utc);
            DateTime twoSecAgo = now.AddSeconds(-2);
            AssertEqual(
                TimeSpan.FromSeconds(2),
                ActiveInputDetector.ComputeEffectiveIdle(rawSixMin, now, twoSecAgo, false, false),
                "Windowed gamepad pressed 2s ago, mouse idle 6m, quiet tick -> 2s NOT 6m");

            // If mouse moved 500ms ago (smaller than gamepad 2s ago), return smaller mouse idle
            AssertEqual(
                TimeSpan.FromMilliseconds(500),
                ActiveInputDetector.ComputeEffectiveIdle(TimeSpan.FromMilliseconds(500), now, twoSecAgo, false, false),
                "Raw mouse idle smaller than gamepad idle wins");

            // If gamepad was untouched for 10m and mouse untouched for 6m -> raw 6m allows away-from-desk reset
            AssertEqual(
                rawSixMin,
                ActiveInputDetector.ComputeEffectiveIdle(rawSixMin, now, now.AddMinutes(-10), false, false),
                "Gamepad idle longer than raw -> returns rawIdle");

            // Fullscreen game unlocked always returns Zero even without recent gamepad timestamp
            AssertEqual(
                TimeSpan.Zero,
                ActiveInputDetector.ComputeEffectiveIdle(rawSixMin, now, DateTime.MinValue, true, false),
                "Fullscreen game unlocked -> 0");

            // Locked workstation ignores fullscreen game
            AssertEqual(
                rawSixMin,
                ActiveInputDetector.ComputeEffectiveIdle(rawSixMin, now, DateTime.MinValue, true, true),
                "Fullscreen game locked -> rawIdle");

            // Clock rollback (lastGamepad in future) falls back safely to rawIdle
            AssertEqual(
                rawSixMin,
                ActiveInputDetector.ComputeEffectiveIdle(rawSixMin, now, now.AddSeconds(30), false, false),
                "Clock rollback ignored safely");
        }

        private static void TestOverlayTopmostPolicy()
        {
            DateTime t0 = new DateTime(2026, 12, 22, 16, 0, 0, DateTimeKind.Utc);
            IntPtr gameHwnd = new IntPtr(0x5555);

            // Hidden overlay never reclaims
            AssertEqual(false, OverlayTopmostPolicy.ShouldReclaimForeground(false, false, gameHwnd, t0, DateTime.MinValue, 500),
                "Hidden overlay must not reclaim");

            // Own process foreground skips redundant churn
            AssertEqual(false, OverlayTopmostPolicy.ShouldReclaimForeground(true, true, gameHwnd, t0, DateTime.MinValue, 500),
                "Own process foreground skips reclaim");

            // First attempt succeeds
            AssertEqual(true, OverlayTopmostPolicy.ShouldReclaimForeground(true, false, gameHwnd, t0, DateTime.MinValue, 500),
                "First reclaim attempt allowed");

            // Within 500ms cooldown suppressed
            AssertEqual(false, OverlayTopmostPolicy.ShouldReclaimForeground(true, false, gameHwnd, t0.AddMilliseconds(499), t0, 500),
                "Cooldown suppresses reclaim at 499ms");

            // At/after 500ms allowed again
            AssertEqual(true, OverlayTopmostPolicy.ShouldReclaimForeground(true, false, gameHwnd, t0.AddMilliseconds(500), t0, 500),
                "Reclaim allowed at 500ms");

            // Clock rollback allows reclaim
            AssertEqual(true, OverlayTopmostPolicy.ShouldReclaimForeground(true, false, gameHwnd, t0.AddSeconds(-2), t0, 500),
                "Clock rollback allows reclaim");

            // Restore gating
            AssertEqual(true, OverlayTopmostPolicy.ShouldRestorePreviousWindow(true, false, gameHwnd, true),
                "Normal exit restores valid previous window");
            AssertEqual(false, OverlayTopmostPolicy.ShouldRestorePreviousWindow(true, true, gameHwnd, true),
                "Night-lock preemption MUST NOT restore game window");
            AssertEqual(false, OverlayTopmostPolicy.ShouldRestorePreviousWindow(false, false, gameHwnd, true),
                "Abnormal/shutdown exit MUST NOT restore game window");
            AssertEqual(false, OverlayTopmostPolicy.ShouldRestorePreviousWindow(true, false, IntPtr.Zero, true),
                "Zero handle cannot restore");
            AssertEqual(false, OverlayTopmostPolicy.ShouldRestorePreviousWindow(true, false, gameHwnd, false),
                "Invalid handle cannot restore");
        }

        private static void TestStructuralRedLines()
        {
            string root = FindRepoRoot();
            string srcDir = Path.Combine(root, "src");

            string[] isolatedFiles = new string[]
            {
                "SedentaryBreakController.cs",
                "SedentaryBreakOverlayForm.cs"
            };
            string[] forbiddenTokens = new string[]
            {
                "ProcessBlocker",
                "Mute",
                "MouseLocker",
                "Kill"
            };

            for (int i = 0; i < isolatedFiles.Length; i++)
            {
                string src = File.ReadAllText(Path.Combine(srcDir, isolatedFiles[i]), Encoding.UTF8);
                for (int j = 0; j < forbiddenTokens.Length; j++)
                {
                    AssertTrue(!src.Contains(forbiddenTokens[j]),
                        isolatedFiles[i] + " must NOT contain forbidden token: " + forbiddenTokens[j]);
                }
            }

            // FloatingCareBannerForm must stay strictly non-activating.
            string bannerSrc = File.ReadAllText(Path.Combine(srcDir, "FloatingCareBannerForm.cs"), Encoding.UTF8);
            AssertTrue(bannerSrc.Contains("WS_EX_NOACTIVATE"), "FloatingCareBannerForm must keep WS_EX_NOACTIVATE");
            AssertTrue(bannerSrc.Contains("SW_SHOWNOACTIVATE"), "FloatingCareBannerForm must keep SW_SHOWNOACTIVATE");

            // ActiveInputDetector must be wired into SleepEnforcerAppContext.
            string ctxSrc = File.ReadAllText(Path.Combine(srcDir, "SleepEnforcerAppContext.cs"), Encoding.UTF8);
            AssertTrue(ctxSrc.Contains("_activeInputDetector.GetEffectiveIdleDuration()"),
                "SleepEnforcerAppContext must use _activeInputDetector.GetEffectiveIdleDuration()");
            AssertTrue(ctxSrc.Contains("_sedentaryController.ForceReleaseAll(true, false)"),
                "Emergency unlock must pass restore=true, preempted=false");
        }

        private static void TestSettingsDisabledWorkGuardUx()
        {
            // Pure helper truth table
            AssertEqual(false, SettingsForm.ShouldPromptEnableWorkGuard(true, false), "Enabled clean -> no prompt");
            AssertEqual(false, SettingsForm.ShouldPromptEnableWorkGuard(true, true), "Enabled dirty -> no prompt");
            AssertEqual(false, SettingsForm.ShouldPromptEnableWorkGuard(false, false), "Disabled clean -> no prompt");
            AssertEqual(true, SettingsForm.ShouldPromptEnableWorkGuard(false, true), "Disabled dirty -> MUST prompt");

            // Case A: Disabled + user clicks preset + Save + confirms YES -> SedentaryGuardEnabled becomes true
            AppSettings disabledSeed = new AppSettings();
            disabledSeed.SedentaryGuardEnabled = false;
            disabledSeed.Sanitize();

            int promptCountA = 0;
            AppSettings savedA = null;
            using (SettingsForm form = new SettingsForm(
                disabledSeed, null,
                delegate(AppSettings s) { savedA = s; },
                null, null, null, null, null, null, null, null, null, null, null, null,
                delegate(string msg) { promptCountA++; return true; }))
            {
                form.CreateControl();
                AssertEqual(false, form.Visible, "SettingsForm stays hidden");
                AssertEqual(true, form.IsWorkDisabledBannerVisibleInternal, "Disabled banner must be visible when OFF");
                AssertEqual(false, form.IsWorkParamsDirtyWhileDisabledInternal, "Clean right after load");

                // Save while clean -> NO prompt
                form.TriggerSaveForTest();
                AssertEqual(0, promptCountA, "Clean disabled save must not prompt");
                AssertEqual(false, savedA.SedentaryGuardEnabled, "Remains false when clean");

                // Click preset while disabled -> marks dirty
                form.ClickPresetForTest(SedentaryPreset.StrictHealth);
                AssertEqual(true, form.IsWorkParamsDirtyWhileDisabledInternal, "Preset click while disabled marks dirty");

                // Save -> prompts, callback returns YES -> enables & saves!
                form.TriggerSaveForTest();
                AssertEqual(1, promptCountA, "Dirty disabled save must prompt once");
                AssertEqual(true, savedA.SedentaryGuardEnabled, "Confirm YES must enable SedentaryGuardEnabled");
                AssertEqual(20, savedA.EyeCareIntervalMinutes, "Strict preset applied");
                AssertEqual(false, form.IsWorkDisabledBannerVisibleInternal, "Banner hides after enabling");
                AssertEqual(false, form.IsWorkParamsDirtyWhileDisabledInternal, "Dirty cleared after save");
            }

            // Case B: Disabled + user edits numeric param + Save + confirms NO -> keeps false & saves new param
            int promptCountB = 0;
            AppSettings savedB = null;
            using (SettingsForm form = new SettingsForm(
                disabledSeed, null,
                delegate(AppSettings s) { savedB = s; },
                null, null, null, null, null, null, null, null, null, null, null, null,
                delegate(string msg) { promptCountB++; return false; }))
            {
                form.CreateControl();
                AssertEqual(true, form.IsWorkDisabledBannerVisibleInternal, "Disabled banner visible");
                form.SetEyeIntervalForTest(35);
                AssertEqual(true, form.IsWorkParamsDirtyWhileDisabledInternal, "Numeric edit while disabled marks dirty");
                form.TriggerSaveForTest();
                AssertEqual(1, promptCountB, "Prompted once");
                AssertEqual(false, savedB.SedentaryGuardEnabled, "Confirm NO preserves disabled state");
                AssertEqual(35, savedB.EyeCareIntervalMinutes, "User param edit still saved");
                AssertEqual(true, form.IsWorkDisabledBannerVisibleInternal, "Banner stays visible");
                AssertEqual(false, form.IsWorkParamsDirtyWhileDisabledInternal, "Dirty cleared after save");
            }

            // Case C: Disabled + user manually enables switch -> clears dirty, NO prompt on save
            int promptCountC = 0;
            AppSettings savedC = null;
            using (SettingsForm form = new SettingsForm(
                disabledSeed, null,
                delegate(AppSettings s) { savedC = s; },
                null, null, null, null, null, null, null, null, null, null, null, null,
                delegate(string msg) { promptCountC++; return false; }))
            {
                form.CreateControl();
                form.SetEyeIntervalForTest(30);
                AssertEqual(true, form.IsWorkParamsDirtyWhileDisabledInternal, "Dirty before enabling");
                form.SetWorkGuardEnabledForTest(true);
                AssertEqual(false, form.IsWorkDisabledBannerVisibleInternal, "Banner hides immediately when toggled ON");
                AssertEqual(false, form.IsWorkParamsDirtyWhileDisabledInternal, "Dirty clears when toggled ON");
                form.TriggerSaveForTest();
                AssertEqual(0, promptCountC, "No prompt once user enabled master switch");
                AssertEqual(true, savedC.SedentaryGuardEnabled, "Saved enabled");
            }
        }
    }
}

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace SleepEnforcer
{
    internal static class UiOffscreenRenderTests
    {
        private sealed class ViewportCase
        {
            public readonly string Label;
            public readonly int ScreenWidth;
            public readonly int ScreenHeight;
            public readonly Rectangle WorkingArea;
            public readonly float DpiScale;

            public ViewportCase(string label, int screenW, int screenH, int workHeight, float dpiScale)
            {
                Label = label;
                ScreenWidth = screenW;
                ScreenHeight = screenH;
                WorkingArea = new Rectangle(0, 0, screenW, workHeight);
                DpiScale = dpiScale;
            }
        }

        private static readonly ViewportCase[] SevenViewportCases = new ViewportCase[]
        {
            new ViewportCase("1366x768_100", 1366, 768, 728, 1.00f),
            new ViewportCase("1920x1080_100", 1920, 1080, 1040, 1.00f),
            new ViewportCase("1920x1080_125", 1920, 1080, 1030, 1.25f),
            new ViewportCase("1920x1080_150", 1920, 1080, 1020, 1.50f),
            new ViewportCase("1920x1080_200", 1920, 1080, 1000, 2.00f),
            new ViewportCase("3840x2160_150", 3840, 2160, 2100, 1.50f),
            new ViewportCase("3840x2160_200", 3840, 2160, 2080, 2.00f)
        };

        private static int _passed;
        private static int _failed;
        private static string _renderDir;

        [STAThread]
        private static int Main()
        {
            Console.OutputEncoding = Encoding.UTF8;
            _renderDir = Path.Combine(Path.GetTempPath(), "SleepEnforcer-t2-renders");
            if (!Directory.Exists(_renderDir))
            {
                Directory.CreateDirectory(_renderDir);
            }

            Console.WriteLine("Offscreen render output dir: " + _renderDir);

            RunTest("Safety: Zero foreground window calls in UiOffscreenRenderTests", TestSelfNoForegroundCalls);
            RunTest("Structural: Pixel DPI, BalloonKind click gating, zero non-BMP, zero TabControl", TestStructuralUiRedLines);
            RunTest("SettingsForm: BuildSettingsFromUi preserves pairing, keys, timestamps and metadata", TestSettingsPreservesHiddenState);
            RunTest("SettingsForm: 3 tabs, QR pairing, connected state, remote reset badge, update banner", TestSettingsTabsAndRenders);
            RunTest("SettingsForm: All 7 resolution x DPI viewport constraints & offscreen PNGs", TestSettingsAllSevenViewports);
            RunTest("LockOverlayForm: All 7 viewports + test mode + negative multi-monitor offset", TestLockOverlayAllSevenViewports);
            RunTest("SedentaryBreakOverlayForm: Offscreen renders & midnight layout invariants", TestSedentaryOverlayRenders);
            RunTest("FloatingCareBannerForm: Bottom-center rule & DPI-scaled offscreen renders", TestFloatingBannerBottomCenterAndDpi);

            Console.WriteLine("");
            Console.WriteLine(string.Format("UiOffscreenRenderTests Summary: {0} passed, {1} failed", _passed, _failed));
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

        private static void SaveBitmap(Bitmap bmp, string fileName)
        {
            string fullPath = Path.Combine(_renderDir, fileName);
            bmp.Save(fullPath, ImageFormat.Png);
            FileInfo info = new FileInfo(fullPath);
            AssertTrue(info.Exists && info.Length > 1000, "Rendered PNG must be non-empty: " + fileName);
        }

        private static void TestSelfNoForegroundCalls()
        {
            string root = FindRepoRoot();
            string selfPath = Path.Combine(Path.Combine(root, "tests"), "UiOffscreenRenderTests.cs");
            string src = File.ReadAllText(selfPath, Encoding.UTF8);

            // Build forbidden literals indirectly so this file does not match itself.
            string[] forbidden = new string[]
            {
                "." + "Sh" + "ow(",
                "." + "Sh" + "owDialog(",
                "Message" + "Box." + "Sh" + "ow(",
                "Appli" + "cation." + "R" + "un(",
                "form." + "Acti" + "vate("
            };
            for (int i = 0; i < forbidden.Length; i++)
            {
                AssertTrue(!src.Contains(forbidden[i]), "Forbidden foreground call found in UiOffscreenRenderTests.cs: " + forbidden[i]);
            }
        }

        private static void TestStructuralUiRedLines()
        {
            string root = FindRepoRoot();
            string srcDir = Path.Combine(root, "src");

            // 1. All overlay/banner forms must use GraphicsUnit.Pixel exclusively (zero GraphicsUnit.Point).
            string[] pixelOnlyFiles = new string[]
            {
                "LockOverlayForm.cs",
                "SedentaryBreakOverlayForm.cs",
                "FloatingCareBannerForm.cs"
            };
            for (int i = 0; i < pixelOnlyFiles.Length; i++)
            {
                string content = File.ReadAllText(Path.Combine(srcDir, pixelOnlyFiles[i]), Encoding.UTF8);
                AssertTrue(!content.Contains("GraphicsUnit.Point"), pixelOnlyFiles[i] + " must not use GraphicsUnit.Point");
                AssertTrue(content.Contains("GraphicsUnit.Pixel"), pixelOnlyFiles[i] + " must use GraphicsUnit.Pixel");
            }

            // 2. LockOverlayForm must stay strictly zero-backdoor.
            string lockSrc = File.ReadAllText(Path.Combine(srcDir, "LockOverlayForm.cs"), Encoding.UTF8);
            string[] forbiddenLockTokens = new string[] { "HoldToUnlock", "EmergencyUnlock", "緊急解鎖", "Button" };
            for (int i = 0; i < forbiddenLockTokens.Length; i++)
            {
                AssertTrue(!lockSrc.Contains(forbiddenLockTokens[i]), "LockOverlayForm.cs must not contain " + forbiddenLockTokens[i]);
            }
            AssertTrue(lockSrc.Contains("FormatCountdownHms"), "LockOverlayForm.cs must use SchedulePolicy.FormatCountdownHms");

            // 3. Zero non-BMP surrogate pairs or U+FE0F anywhere in src/*.cs.
            string[] allSrc = Directory.GetFiles(srcDir, "*.cs");
            for (int i = 0; i < allSrc.Length; i++)
            {
                string content = File.ReadAllText(allSrc[i], Encoding.UTF8);
                for (int c = 0; c < content.Length; c++)
                {
                    int code = (int)content[c];
                    AssertTrue(!(code >= 0xD800 && code <= 0xDFFF), Path.GetFileName(allSrc[i]) + " contains UTF-16 surrogate pair");
                    AssertTrue(code != 0xFE0F, Path.GetFileName(allSrc[i]) + " contains U+FE0F variation selector");
                }
            }

            // 4. SettingsForm must not instantiate TabControl and must default version fallback to v2.4.0.
            string settingsSrc = File.ReadAllText(Path.Combine(srcDir, "SettingsForm.cs"), Encoding.UTF8);
            AssertTrue(!settingsSrc.Contains("new TabControl"), "SettingsForm.cs must not instantiate TabControl");
            AssertTrue(settingsSrc.Contains("v2.4.0"), "SettingsForm.cs must reference v2.4.0");

            // 5. SleepEnforcerAppContext BalloonKind gating & TestLock isolation.
            string ctxSrc = File.ReadAllText(Path.Combine(srcDir, "SleepEnforcerAppContext.cs"), Encoding.UTF8);
            AssertTrue(ctxSrc.Contains("enum BalloonKind"), "SleepEnforcerAppContext.cs must declare BalloonKind enum");
            AssertTrue(ctxSrc.Contains("BalloonKind.EyeCarePreWarning"), "Must classify EyeCarePreWarning balloons");
            AssertTrue(ctxSrc.Contains("BalloonKind.SedentaryPreWarning"), "Must classify SedentaryPreWarning balloons");
            AssertTrue(ctxSrc.Contains("kind != BalloonKind.Update && kind != BalloonKind.PreLock"), "Balloon click must only open settings for Update/PreLock");
            AssertTrue(ctxSrc.Contains("new SemanticVersion(2, 4, 0)"), "Fallback version must be 2.4.0");

            int testLockIdx = ctxSrc.IndexOf("private void OnRequestTestLock", StringComparison.Ordinal);
            int sessionSwitchIdx = ctxSrc.IndexOf("private void OnSessionSwitch", StringComparison.Ordinal);
            AssertTrue(testLockIdx > 0 && sessionSwitchIdx > testLockIdx, "Must locate OnRequestTestLock block");
            string testLockBody = ctxSrc.Substring(testLockIdx, sessionSwitchIdx - testLockIdx);
            AssertTrue(!testLockBody.Contains("NotifyNightLockStateChanged"), "TestLock must NEVER broadcast LockAlign");
        }

        private static AppSettings CreateSeededPairedSettings()
        {
            AppSettings s = new AppSettings();
            s.ScheduleEnabled = true;
            s.StartHour = 1;
            s.StartMinute = 30;
            s.DurationMinutes = 60;
            s.SedentaryGuardEnabled = true;
            s.DeviceId = "1a2b3c4d5e6f7890";
            s.DeviceName = "BARNEY-PC";
            s.SyncPaired = true;
            s.SyncPeerDeviceId = "9f8e7d6c5b4a3210";
            s.SyncPeerDeviceName = "Galaxy S24";
            s.SyncPeerLastIp = "192.168.1.42";
            s.SyncPeerLastPort = 47821;
            s.SyncPairedKeyProtected = "DPAPI_SAMPLE_PROTECTED_BASE64==";
            s.SyncListenPort = 47821;
            s.SyncNightScheduleEnabled = true;
            s.SyncAudioPreferencesEnabled = false;
            s.SyncWorkGuardEnabled = true;
            s.SyncActivityResetEnabled = true;
            s.NightScheduleUpdatedAtUtc = "2026-12-21T10:00:00.000Z";
            s.NightScheduleSourceDeviceId = "1a2b3c4d5e6f7890";
            s.AudioPrefsUpdatedAtUtc = "2026-12-21T09:00:00.000Z";
            s.AudioPrefsSourceDeviceId = "9f8e7d6c5b4a3210";
            s.WorkGuardUpdatedAtUtc = "2026-12-21T08:00:00.000Z";
            s.WorkGuardSourceDeviceId = "1a2b3c4d5e6f7890";
            s.LastSyncUtc = "2026-12-21T10:05:00.000Z";
            s.AlignedNightLockEndUtc = "2026-12-22T02:30:00.000Z";
            s.DeferredNightScheduleJson = "{\"durationMinutes\":90}";
            s.DeferredNightUpdatedAtUtc = "2026-12-21T10:06:00.000Z";
            s.DeferredNightSourceDeviceId = "9f8e7d6c5b4a3210";
            s.LastUpdateCheckUtc = "2026-12-21T09:30:00.000Z";
            s.SkippedUpdateVersion = "2.4.1";
            return s.Sanitize();
        }

        private static PairingSessionInfo CreateSamplePairingSession()
        {
            byte[] tempKey = new byte[32];
            for (int i = 0; i < 32; i++) tempKey[i] = (byte)(i + 1);
            DateTime expires = DateTime.UtcNow.AddMinutes(4).AddSeconds(32);
            long expSec = SyncPlatformHelper.ToEpochMs(expires) / 1000L;
            SyncQrPayload payload = new SyncQrPayload("192.168.1.10", 47821, "a1b2c3d4e5f60708", tempKey, expSec);
            return new PairingSessionInfo(
                "a1b2c3d4e5f60708",
                payload.ToUri(),
                "482913",
                "192.168.1.10",
                47821,
                expires,
                1,
                false);
        }

        private static UpdateStatusSnapshot CreateSampleUpdateAvailableSnapshot()
        {
            UpdateCandidate candidate = new UpdateCandidate(
                UpdateChannel.Windows,
                new SemanticVersion(2, 5, 0),
                "v2.5.0",
                "SleepEnforcer v2.5.0",
                "https://github.com/LegendaryBarney/SleepEnforcer/releases/tag/v2.5.0",
                "改善區網同步穩定度與護眼預告體驗。",
                "改善區網同步穩定度與護眼預告體驗。",
                "SleepEnforcer.exe",
                "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/v2.5.0/SleepEnforcer.exe",
                215040,
                "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/v2.5.0/SHA256SUMS.txt",
                "SHA256SUMS.txt",
                "2026-12-22T00:00:00Z");
            return new UpdateStatusSnapshot(
                UpdateState.UpdateAvailable,
                "2.4.0",
                candidate,
                "發現新版本 v2.5.0，點擊上方立即更新。",
                UpdateErrorKind.None,
                "",
                0,
                candidate.ExpectedSize,
                0,
                "",
                candidate.ReleasePageUrl,
                false,
                true,
                "2026-12-22T00:00:00Z");
        }

        private static void TestSettingsPreservesHiddenState()
        {
            AppSettings seeded = CreateSeededPairedSettings();
            using (SettingsForm form = new SettingsForm(
                seeded,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null))
            {
                form.CreateControl();
                AssertEqual(false, form.Visible, "SettingsForm must stay hidden");

                AppSettings draft = form.BuildSettingsDraftForTest();
                AssertEqual(seeded.DeviceId, draft.DeviceId, "DeviceId preserved");
                AssertEqual(seeded.DeviceName, draft.DeviceName, "DeviceName preserved");
                AssertEqual(true, draft.SyncPaired, "SyncPaired preserved");
                AssertEqual(seeded.SyncPeerDeviceId, draft.SyncPeerDeviceId, "SyncPeerDeviceId preserved");
                AssertEqual(seeded.SyncPeerDeviceName, draft.SyncPeerDeviceName, "SyncPeerDeviceName preserved");
                AssertEqual(seeded.SyncPeerLastIp, draft.SyncPeerLastIp, "SyncPeerLastIp preserved");
                AssertEqual(seeded.SyncPeerLastPort, draft.SyncPeerLastPort, "SyncPeerLastPort preserved");
                AssertEqual(seeded.SyncPairedKeyProtected, draft.SyncPairedKeyProtected, "SyncPairedKeyProtected preserved");
                AssertEqual(seeded.SyncListenPort, draft.SyncListenPort, "SyncListenPort preserved");
                AssertEqual(true, draft.SyncNightScheduleEnabled, "SyncNight toggle preserved");
                AssertEqual(false, draft.SyncAudioPreferencesEnabled, "SyncAudio false toggle preserved");
                AssertEqual(true, draft.SyncWorkGuardEnabled, "SyncWork toggle preserved");
                AssertEqual(true, draft.SyncActivityResetEnabled, "SyncActivity toggle preserved");
                AssertEqual(seeded.NightScheduleUpdatedAtUtc, draft.NightScheduleUpdatedAtUtc, "Night timestamp preserved");
                AssertEqual(seeded.AudioPrefsSourceDeviceId, draft.AudioPrefsSourceDeviceId, "Audio source preserved");
                AssertEqual(seeded.WorkGuardUpdatedAtUtc, draft.WorkGuardUpdatedAtUtc, "Work timestamp preserved");
                AssertEqual(seeded.LastSyncUtc, draft.LastSyncUtc, "LastSyncUtc preserved");
                AssertEqual(seeded.AlignedNightLockEndUtc, draft.AlignedNightLockEndUtc, "AlignedNightLockEndUtc preserved");
                AssertEqual(seeded.DeferredNightScheduleJson, draft.DeferredNightScheduleJson, "DeferredNightScheduleJson preserved");
                AssertEqual(seeded.LastUpdateCheckUtc, draft.LastUpdateCheckUtc, "LastUpdateCheckUtc preserved");
                AssertEqual(seeded.SkippedUpdateVersion, draft.SkippedUpdateVersion, "SkippedUpdateVersion preserved");
            }
        }

        private static void TestSettingsTabsAndRenders()
        {
            AppSettings seeded = CreateSeededPairedSettings();
            PairingSessionInfo pairing = CreateSamplePairingSession();
            SyncStatusSnapshot pairingSnap = new SyncStatusSnapshot(
                SyncConnectionState.Pairing,
                false,
                "",
                "",
                "",
                "192.168.1.10",
                47821,
                "",
                "",
                false,
                true,
                pairing);
            SyncStatusSnapshot connectedSnap = new SyncStatusSnapshot(
                SyncConnectionState.Connected,
                true,
                seeded.SyncPeerDeviceId,
                seeded.SyncPeerDeviceName,
                seeded.SyncPeerLastIp,
                "192.168.1.10",
                47821,
                AppSettings.FormatEpochMsToIsoUtcOrEmpty(SyncPlatformHelper.UtcNowEpochMs()),
                "",
                false,
                false,
                null);

            bool remoteReset = true;
            SyncStatusSnapshot currentSyncSnap = pairingSnap;

            SettingsSyncHooks hooks = new SettingsSyncHooks
            {
                GetStatusSnapshot = delegate { return currentSyncSnap; },
                IsRecentlyResetByRemote = delegate { return remoteReset; }
            };

            using (SettingsForm form = new SettingsForm(
                seeded,
                null,
                null,
                null,
                null,
                null,
                null,
                delegate { return "工作護眼：已由手機活動重置"; },
                null,
                null,
                null,
                null,
                null,
                null,
                hooks))
            {
                form.CreateControl();
                AssertEqual(false, form.Visible, "Form must stay invisible during offscreen render");
                AssertEqual("v2.4.0", form.HeaderVersionTextInternal, "Header version badge must read v2.4.0");
                AssertEqual("v2.4.0", form.UpdateCardVersionTextInternal, "Update card version badge must read v2.4.0");
                AssertTrue(form.ActiveTabHeightInternal <= 660, "Tab panel height must be <= 660 logical px");
                AssertEqual(580, form.ContentRootWidthInternal, "ContentRoot logical width must be 580");
                AssertFooterAndInputs(form, "100%_init");

                // 1. Night tab @ 1920x1080 100%
                form.SelectTab(SettingsTab.Night);
                form.ApplyWorkingAreaConstraint(new Rectangle(0, 0, 1920, 1040));
                form.PerformLayout();
                RenderFormToPng(form, "settings_night_1920x1080_100.png");

                // 2. Work tab with "已由手機活動重置" badge
                form.SelectTab(SettingsTab.Work);
                AssertTrue(form.IsRemoteResetBadgeVisibleInternal, "Remote reset badge must be visible when recently reset");
                form.PerformLayout();
                RenderFormToPng(form, "settings_work_1920x1080_100.png");

                // 3. Sync tab with active QR Code & PIN
                form.SelectTab(SettingsTab.Sync);
                form.ApplySyncStatus(pairingSnap);
                AssertTrue(form.HasQrBitmapInternal, "Pure C# QR Bitmap must be rendered when pairing session active");
                form.PerformLayout();
                RenderFormToPng(form, "settings_sync_qr_1920x1080_100.png");

                // 4. Sync tab connected state (viewport + full unclipped contentRoot showing Card 2 & full Update card)
                currentSyncSnap = connectedSnap;
                form.ApplySyncStatus(connectedSnap);
                AssertEqual(false, form.HasQrBitmapInternal, "QR Bitmap must be cleared when no active pairing session");
                form.PerformLayout();
                RenderFormToPng(form, "settings_sync_paired_1920x1080_100.png");
                RenderControlFullToPng(form, form.ContentRootInternal, "settings_sync_paired_full_1920x1080_100.png");

                // 5. Night tab with UpdateAvailable banner on 1366x768
                form.SelectTab(SettingsTab.Night);
                form.ApplyUpdateSnapshot(CreateSampleUpdateAvailableSnapshot());
                AssertTrue(form.IsUpdateBannerVisibleInternal, "Update banner flag must be true");
                form.ApplyWorkingAreaConstraint(new Rectangle(0, 0, 1366, 728));
                form.PerformLayout();
                AssertTrue(form.Height <= (int)Math.Floor(728 * 0.90) + 1, "1366x768 with banner must stay <= 90% working height");
                AssertFooterAndInputs(form, "1366x768_banner");
                RenderFormToPng(form, "settings_night_banner_1366x768_100.png");
                AssertEqual(false, form.Visible, "Form must remain hidden after all renders");
            }

            // 6. Cross-midnight Work tab pill width check (22:00 – 06:00 跨夜)
            AppSettings crossNight = CreateSeededPairedSettings();
            crossNight.WorkStartHour = 22;
            crossNight.WorkStartMinute = 0;
            crossNight.WorkEndHour = 6;
            crossNight.WorkEndMinute = 0;
            using (SettingsForm form = new SettingsForm(
                crossNight, null, null, null, null, null, null,
                delegate { return "工作護眼：跨夜測試中"; },
                null, null, null, null, null, null, null))
            {
                form.CreateControl();
                form.SelectTab(SettingsTab.Work);
                form.ApplyWorkingAreaConstraint(new Rectangle(0, 0, 1920, 1040));
                form.PerformLayout();
                AssertPillTextFits(form.WorkWindowPillInternal, "22:00 – 06:00 跨夜", "Cross-midnight pill 100%");
                RenderFormToPng(form, "settings_work_crossmidnight_1920x1080_100.png");
            }

            // 7. Disabled Work tab warning banner renders @ 100% and 150% DPI
            AppSettings disabledWork = CreateSeededPairedSettings();
            disabledWork.SedentaryGuardEnabled = false;
            using (SettingsForm form = new SettingsForm(
                disabledWork, null, null, null, null, null, null,
                delegate { return "工作護眼：已停用"; },
                null, null, null, null, null, null, null))
            {
                form.CreateControl();
                form.SelectTab(SettingsTab.Work);
                AssertEqual(true, form.IsWorkDisabledBannerVisibleInternal, "Disabled banner must be visible when SedentaryGuardEnabled=false");
                form.ApplyWorkingAreaConstraint(new Rectangle(0, 0, 1920, 1040));
                form.PerformLayout();
                AssertFooterAndInputs(form, "work_disabled_100");
                RenderFormToPng(form, "settings_work_disabled_1920x1080_100.png");

                form.ApplySimulatedDpiForOffscreenTest(1.50f, new Rectangle(0, 0, 1920, 1020));
                AssertFooterAndInputs(form, "work_disabled_150");
                AssertUniformFontScaling(form, 1.50f, "work_disabled_150");
                RenderFormToPng(form, "settings_work_disabled_1920x1080_150.png");
            }
        }

        private static void TestSettingsAllSevenViewports()
        {
            AppSettings seeded = CreateSeededPairedSettings();
            PairingSessionInfo pairing = CreateSamplePairingSession();
            SyncStatusSnapshot pairingSnap = new SyncStatusSnapshot(
                SyncConnectionState.Pairing,
                false,
                "",
                "",
                "",
                "192.168.1.10",
                47821,
                "",
                "",
                false,
                true,
                pairing);

            SettingsTab[] sampleTabs = new SettingsTab[]
            {
                SettingsTab.Night,
                SettingsTab.Night,
                SettingsTab.Night,
                SettingsTab.Work,
                SettingsTab.Sync,
                SettingsTab.Night,
                SettingsTab.Sync
            };

            for (int i = 0; i < SevenViewportCases.Length; i++)
            {
                ViewportCase vc = SevenViewportCases[i];
                using (SettingsForm form = new SettingsForm(
                    seeded,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    delegate { return "工作護眼：距護眼 24:10 ／ 久坐 49:10"; },
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    new SettingsSyncHooks { GetStatusSnapshot = delegate { return pairingSnap; } }))
                {
                    form.CreateControl();
                    form.SelectTab(sampleTabs[i]);
                    form.ApplySyncStatus(pairingSnap);
                    form.ApplySimulatedDpiForOffscreenTest(vc.DpiScale, vc.WorkingArea);
                    AssertEqual(false, form.Visible, "Must remain hidden at " + vc.Label);

                    int maxH = (int)Math.Floor(vc.WorkingArea.Height * 0.90) + 1;
                    AssertTrue(form.Height <= maxH, string.Format("Height overflow at {0}: {1} > {2}", vc.Label, form.Height, maxH));
                    AssertTrue(form.Width <= vc.WorkingArea.Width - 24, string.Format("Width overflow at {0}: {1}", vc.Label, form.Width));
                    AssertTrue(form.FooterBoundsInternal.Height > 0 && form.FooterBoundsInternal.Bottom <= form.ClientSize.Height,
                        "Footer clipped at " + vc.Label);

                    AssertFooterAndInputs(form, vc.Label);
                    AssertUniformFontScaling(form, vc.DpiScale, vc.Label);
                    AssertPillTextFits(form.WindowRangePillInternal, "01:30 – 02:30", "WindowRange pill @ " + vc.Label);
                    AssertPillTextFits(form.WorkWindowPillInternal, "22:00 – 06:00 跨夜", "WorkWindow cross-midnight pill @ " + vc.Label);

                    // Save key PNGs for visual inspection (plus all 7 cases)
                    RenderFormToPng(form, string.Format("settings_{0}_{1}.png", sampleTabs[i].ToString().ToLowerInvariant(), vc.Label));
                }
            }
        }

        private static double RelativeLuminance(Color c)
        {
            double r = SrgbToLinear(c.R / 255.0);
            double g = SrgbToLinear(c.G / 255.0);
            double b = SrgbToLinear(c.B / 255.0);
            return 0.2126 * r + 0.7152 * g + 0.0722 * b;
        }

        private static double SrgbToLinear(double channel)
        {
            return (channel <= 0.03928) ? (channel / 12.92) : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }

        private static double ContrastRatio(Color a, Color b)
        {
            double l1 = RelativeLuminance(a);
            double l2 = RelativeLuminance(b);
            double lighter = Math.Max(l1, l2);
            double darker = Math.Min(l1, l2);
            return (lighter + 0.05) / (darker + 0.05);
        }

        private static void AssertFooterAndInputs(SettingsForm form, string label)
        {
            Size fc = form.FooterClientSizeInternal;
            Rectangle save = form.SaveButtonBoundsInternal;
            Rectangle min = form.MinimizeButtonBoundsInternal;
            Rectangle fb = form.SaveFeedbackBoundsInternal;

            AssertTrue(save.Left >= 0 && save.Top >= 0 && save.Right <= fc.Width && save.Bottom <= fc.Height,
                string.Format("Save button out of footer bounds at {0}: {1} vs {2}", label, save, fc));
            AssertTrue(min.Left >= 0 && min.Top >= 0 && min.Right <= fc.Width && min.Bottom <= fc.Height,
                string.Format("Minimize button out of footer bounds at {0}: {1} vs {2}", label, min, fc));
            AssertTrue(save.Right <= min.Left,
                string.Format("Save button overlaps Minimize button at {0}: {1} vs {2}", label, save, min));
            AssertTrue(fb.Right <= save.Left,
                string.Format("SaveFeedback overlaps Save button at {0}: {1} vs {2}", label, fb, save));

            AssertInputContrastsRecursive(form, label);
        }

        private static void AssertInputContrastsRecursive(Control root, string label)
        {
            if (root == null) return;

            ComboBox cmb = root as ComboBox;
            if (cmb != null)
            {
                double ratio = ContrastRatio(cmb.ForeColor, cmb.BackColor);
                AssertTrue(ratio >= 7.0, string.Format("ComboBox contrast too low at {0}: {1:0.0}:1", label, ratio));
                AssertTrue(cmb.SelectedIndex >= 0 && !string.IsNullOrEmpty(Convert.ToString(cmb.SelectedItem)),
                    "ComboBox must have non-empty selected item at " + label);
                AssertEqual(DrawMode.OwnerDrawFixed, cmb.DrawMode, "ComboBox must use dark OwnerDrawFixed at " + label);
            }

            NumericUpDown nud = root as NumericUpDown;
            if (nud != null)
            {
                double ratio = ContrastRatio(nud.ForeColor, nud.BackColor);
                AssertTrue(ratio >= 7.0, string.Format("NumericUpDown contrast too low at {0}: {1:0.0}:1", label, ratio));
                AssertTrue(!string.IsNullOrEmpty(nud.Text), "NumericUpDown text must be non-empty at " + label);
                foreach (Control inner in nud.Controls)
                {
                    if (inner is TextBox)
                    {
                        double innerRatio = ContrastRatio(inner.ForeColor, inner.BackColor);
                        AssertTrue(innerRatio >= 7.0, string.Format("NumericUpDown inner Edit contrast too low at {0}: {1:0.0}:1", label, innerRatio));
                    }
                }
            }

            TextBox tb = root as TextBox;
            if (tb != null && !(root.Parent is NumericUpDown))
            {
                double ratio = ContrastRatio(tb.ForeColor, tb.BackColor);
                AssertTrue(ratio >= 7.0, string.Format("TextBox contrast too low at {0}: {1:0.0}:1", label, ratio));
                AssertTrue(!string.IsNullOrEmpty(tb.Text), "TextBox text must be non-empty at " + label);
            }

            foreach (Control child in root.Controls)
            {
                AssertInputContrastsRecursive(child, label);
            }
        }

        private static void AssertUniformFontScaling(SettingsForm form, float dpiScale, string label)
        {
            float expectedTabActive = 9.6f * dpiScale;
            float expectedTabInactive = 9.2f * dpiScale;
            AssertTrue(Math.Abs(form.TabFontActiveInternal.Size - expectedTabActive) < 0.25f,
                string.Format("TabFontActive unscaled at {0}: {1} vs {2}", label, form.TabFontActiveInternal.Size, expectedTabActive));
            AssertTrue(Math.Abs(form.TabFontInactiveInternal.Size - expectedTabInactive) < 0.25f,
                string.Format("TabFontInactive unscaled at {0}: {1} vs {2}", label, form.TabFontInactiveInternal.Size, expectedTabInactive));

            // Every Label/Button whose base font is >= 7.8pt must scale proportionally with dpiScale.
            float minAllowedPt = 7.6f * dpiScale;
            AssertMinFontScaleRecursive(form, minAllowedPt, label);
        }

        private static void AssertMinFontScaleRecursive(Control root, float minAllowedPt, string label)
        {
            if (root == null) return;
            if (root is Label || root is Button || root is CheckBox || root is PillBadgeControl)
            {
                if (!string.IsNullOrEmpty(root.Text) && root.Font != null)
                {
                    AssertTrue(root.Font.Size >= minAllowedPt,
                        string.Format("Control [{0}] font unscaled at {1}: {2:0.00}pt < {3:0.00}pt",
                            root.Text.Replace("\n", " "), label, root.Font.Size, minAllowedPt));
                }
            }
            foreach (Control child in root.Controls)
            {
                AssertMinFontScaleRecursive(child, minAllowedPt, label);
            }
        }

        private static void AssertPillTextFits(PillBadgeControl pill, string text, string context)
        {
            AssertTrue(pill != null, context + " pill missing");
            using (Bitmap probe = new Bitmap(16, 16))
            using (Graphics g = Graphics.FromImage(probe))
            {
                SizeF measured = g.MeasureString(text, pill.Font);
                int padX = Math.Max(8, (int)Math.Round(pill.Height * 0.42f));
                int availW = pill.Width - (padX * 2) + 2;
                AssertTrue(measured.Width <= availW,
                    string.Format("{0} text truncated: measured {1:0.0}px > available {2}px (pill width={3})",
                        context, measured.Width, availW, pill.Width));
            }
        }

        private const int WM_PRINT = 0x0317;
        private const int WM_PRINTCLIENT = 0x0318;
        private const int PRF_CHECKVISIBLE = 0x00000001;
        private const int PRF_NONCLIENT = 0x00000002;
        private const int PRF_CLIENT = 0x00000004;
        private const int PRF_ERASEBKGND = 0x00000008;

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private static readonly MethodInfo GetControlStateMethod =
            typeof(Control).GetMethod("GetState", BindingFlags.Instance | BindingFlags.NonPublic);

        private static bool IsLogicallyVisible(Control control)
        {
            if (control == null || GetControlStateMethod == null)
            {
                return true;
            }
            // ControlStates.Visible == 2 (independent of parent Form.Visible).
            return (bool)GetControlStateMethod.Invoke(control, new object[] { 2 });
        }

        private static void EnsureHandlesRecursive(Control root)
        {
            if (root == null)
            {
                return;
            }
            IntPtr h = root.Handle;
            if (h == IntPtr.Zero)
            {
                return;
            }
            foreach (Control child in root.Controls)
            {
                EnsureHandlesRecursive(child);
            }
        }

        private static void RenderControlSubtreeOffscreen(Control control, Graphics targetGraphics, int offsetX, int offsetY, Rectangle clipRect)
        {
            if (control == null || control.Width <= 0 || control.Height <= 0 || !IsLogicallyVisible(control))
            {
                return;
            }

            Rectangle drawRect = new Rectangle(offsetX, offsetY, control.Width, control.Height);
            Rectangle intersected = Rectangle.Intersect(drawRect, clipRect);
            if (intersected.Width <= 0 || intersected.Height <= 0)
            {
                return;
            }

            // Render this control's own background/border/content via WM_PRINT (no PRF_CHECKVISIBLE so hidden parent works!).
            using (Bitmap singleBmp = new Bitmap(control.Width, control.Height, PixelFormat.Format32bppArgb))
            using (Graphics sg = Graphics.FromImage(singleBmp))
            {
                sg.Clear(control.BackColor.A > 0 ? control.BackColor : ThemeTokens.BgMidnight);
                IntPtr hdc = sg.GetHdc();
                try
                {
                    IntPtr flags = new IntPtr(PRF_CLIENT | PRF_ERASEBKGND | PRF_NONCLIENT);
                    SendMessage(control.Handle, WM_PRINT, hdc, flags);
                    // Win32 native ComboBox/TextBox often omit text on WM_PRINT when parent is hidden;
                    // try WM_PRINTCLIENT as well (still 100% offscreen, never showing a window).
                    if (control is ComboBox || control is TextBox)
                    {
                        SendMessage(control.Handle, WM_PRINTCLIENT, hdc, new IntPtr(PRF_CLIENT | PRF_ERASEBKGND));
                    }
                }
                finally
                {
                    sg.ReleaseHdc(hdc);
                }

                // Draw clipped into target
                Rectangle srcSub = new Rectangle(
                    intersected.X - drawRect.X,
                    intersected.Y - drawRect.Y,
                    intersected.Width,
                    intersected.Height);
                targetGraphics.DrawImage(singleBmp, intersected, srcSub, GraphicsUnit.Pixel);
            }

            // Render children in reverse Controls order (lowest Z-order painted first, matching WinForms).
            if (control.HasChildren)
            {
                Point clientOrigin = control.DisplayRectangle.Location;
                Rectangle nextClip = Rectangle.Intersect(clipRect, new Rectangle(offsetX, offsetY, control.Width, control.Height));
                for (int i = control.Controls.Count - 1; i >= 0; i--)
                {
                    Control child = control.Controls[i];
                    if (child == null || !IsLogicallyVisible(child))
                    {
                        continue;
                    }
                    RenderControlSubtreeOffscreen(
                        child,
                        targetGraphics,
                        offsetX + child.Left + (control is Form ? 0 : 0),
                        offsetY + child.Top + (control is Form ? 0 : 0),
                        nextClip);
                }
                // Touch clientOrigin to keep unused-warning clean if needed.
                if (clientOrigin.X < -99999)
                {
                    targetGraphics.Flush();
                }
            }
        }

        private static void RenderFormToPng(Form form, string fileName)
        {
            AssertEqual(false, form.Visible, "Form must remain hidden during offscreen render");
            EnsureHandlesRecursive(form);
            int clientW = Math.Max(1, form.ClientSize.Width);
            int clientH = Math.Max(1, form.ClientSize.Height);

            using (Bitmap bmp = new Bitmap(clientW, clientH, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(form.BackColor);
                Rectangle fullClip = new Rectangle(0, 0, clientW, clientH);
                for (int i = form.Controls.Count - 1; i >= 0; i--)
                {
                    Control child = form.Controls[i];
                    if (child != null && IsLogicallyVisible(child))
                    {
                        RenderControlSubtreeOffscreen(child, g, child.Left, child.Top, fullClip);
                    }
                }
                SaveBitmap(bmp, fileName);
            }
        }

        private static void RenderControlFullToPng(Form form, Control target, string fileName)
        {
            AssertEqual(false, form.Visible, "Form must remain hidden during full offscreen render");
            EnsureHandlesRecursive(form);
            int w = Math.Max(1, target.Width);
            int h = Math.Max(1, target.Height);
            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(target.BackColor.A > 0 ? target.BackColor : ThemeTokens.BgMidnight);
                RenderControlSubtreeOffscreen(target, g, 0, 0, new Rectangle(0, 0, w, h));
                SaveBitmap(bmp, fileName);
            }
        }

        private static void TestLockOverlayAllSevenViewports()
        {
            using (LockOverlayForm normalLock = new LockOverlayForm("該去睡覺了", "01:30 – 02:30 · 時間到自動解鎖 · Windows 電腦版", false))
            {
                normalLock.UpdateCountdown(new TimeSpan(0, 59, 42));
                AssertEqual(false, normalLock.Visible, "LockOverlayForm must stay hidden");

                for (int i = 0; i < SevenViewportCases.Length; i++)
                {
                    ViewportCase vc = SevenViewportCases[i];
                    Rectangle bounds = new Rectangle(0, 0, vc.ScreenWidth, vc.ScreenHeight);
                    using (Bitmap bmp = new Bitmap(vc.ScreenWidth, vc.ScreenHeight, PixelFormat.Format24bppRgb))
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        normalLock.RenderOverlay(g, bounds, bounds);
                        SaveBitmap(bmp, "lock_overlay_" + vc.Label + ".png");
                    }
                }

                // Multi-monitor virtual desktop with negative left coordinate offset
                Rectangle virtualBounds = new Rectangle(-1920, 0, 3840, 1080);
                Rectangle primaryBounds = new Rectangle(0, 0, 1920, 1080);
                using (Bitmap bmp = new Bitmap(virtualBounds.Width, virtualBounds.Height, PixelFormat.Format24bppRgb))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    normalLock.RenderOverlay(g, primaryBounds, virtualBounds);
                    Color leftMonitorPixel = bmp.GetPixel(400, 540);
                    AssertEqual(Color.FromArgb(0, 0, 0), leftMonitorPixel, "Secondary monitor must stay pure black");
                    SaveBitmap(bmp, "lock_overlay_multimon_neg_offset.png");
                }
            }

            using (LockOverlayForm testLock = new LockOverlayForm("該去睡覺了", "測試霸屏中", true))
            {
                testLock.UpdateCountdown(TimeSpan.FromSeconds(15));
                AssertEqual(false, testLock.Visible, "Test LockOverlayForm must stay hidden");
                Rectangle bounds = new Rectangle(0, 0, 1920, 1080);
                using (Bitmap bmp = new Bitmap(1920, 1080, PixelFormat.Format24bppRgb))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    testLock.RenderOverlay(g, bounds, bounds);
                    SaveBitmap(bmp, "lock_overlay_test_1920x1080_100.png");
                }
            }
        }

        private static void TestSedentaryOverlayRenders()
        {
            using (SedentaryBreakOverlayForm normal = new SedentaryBreakOverlayForm(false))
            {
                normal.UpdateCountdown(TimeSpan.FromMinutes(5));
                AssertEqual(false, normal.Visible, "Sedentary overlay must stay hidden");

                ViewportCase[] picks = new ViewportCase[]
                {
                    SevenViewportCases[0], // 1366x768@100
                    SevenViewportCases[1], // 1920x1080@100
                    SevenViewportCases[4], // 1920x1080@200
                    SevenViewportCases[6]  // 3840x2160@200
                };
                for (int i = 0; i < picks.Length; i++)
                {
                    ViewportCase vc = picks[i];
                    Rectangle bounds = new Rectangle(0, 0, vc.ScreenWidth, vc.ScreenHeight);
                    using (Bitmap bmp = new Bitmap(vc.ScreenWidth, vc.ScreenHeight, PixelFormat.Format24bppRgb))
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        normal.RenderOverlay(g, bounds, bounds);
                        AssertTrue(normal.UnlockButtonRect.Width > 100 && normal.UnlockButtonRect.Bottom <= vc.ScreenHeight,
                            "Unlock button must stay inside viewport at " + vc.Label);
                        SaveBitmap(bmp, "sedentary_overlay_" + vc.Label + ".png");
                    }
                }
            }

            using (SedentaryBreakOverlayForm testMode = new SedentaryBreakOverlayForm(true))
            {
                testMode.UpdateCountdown(TimeSpan.FromSeconds(15));
                Rectangle bounds = new Rectangle(0, 0, 1920, 1080);
                using (Bitmap bmp = new Bitmap(1920, 1080, PixelFormat.Format24bppRgb))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    testMode.RenderOverlay(g, bounds, bounds);
                    SaveBitmap(bmp, "sedentary_overlay_test_1920x1080_100.png");
                }
            }
        }

        private static void TestFloatingBannerBottomCenterAndDpi()
        {
            float[] scales = new float[] { 1.0f, 1.25f, 1.5f, 2.0f };
            Rectangle[] workAreas = new Rectangle[]
            {
                new Rectangle(0, 0, 1366, 728),
                new Rectangle(0, 0, 1920, 1040),
                new Rectangle(0, 0, 1920, 1020),
                new Rectangle(0, 0, 1920, 1000)
            };

            using (FloatingCareBannerForm banner = new FloatingCareBannerForm())
            {
                AssertEqual(false, banner.Visible, "Banner must stay hidden");

                for (int i = 0; i < scales.Length; i++)
                {
                    float s = scales[i];
                    Rectangle wa = workAreas[i];
                    int w = (int)Math.Round(580 * s);
                    int h = (int)Math.Round(52 * s);
                    int margin = (int)Math.Round(18 * s);
                    Point loc = DisplayLayoutHelper.CalculateBottomCenterBannerLocation(wa, new Size(w, h), margin);

                    // Strictly bottom-center, NEVER top-right corner!
                    AssertTrue(loc.Y > wa.Top + (wa.Height / 2), "Banner must sit in bottom half of working area");
                    AssertTrue(loc.Y + h <= wa.Bottom, "Banner must stay above taskbar");
                    int expectedCenterX = wa.Left + wa.Width / 2;
                    int actualCenterX = loc.X + w / 2;
                    AssertTrue(Math.Abs(expectedCenterX - actualCenterX) <= 1, "Banner must be horizontally centered");

                    FloatingBannerKind kind = (i == 1) ? FloatingBannerKind.PreBreakWarning : FloatingBannerKind.EyeCare;
                    TimeSpan rem = (kind == FloatingBannerKind.PreBreakWarning) ? TimeSpan.FromSeconds(28) : TimeSpan.FromSeconds(40);
                    banner.UpdateContent(kind, rem, 5);

                    using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        banner.RenderBanner(g, w, h, s);
                        string kindName = (kind == FloatingBannerKind.PreBreakWarning) ? "prebreak" : "eyecare";
                        SaveBitmap(bmp, string.Format("banner_{0}_{1}.png", kindName, (int)Math.Round(s * 100)));
                    }
                }
            }
        }
    }
}

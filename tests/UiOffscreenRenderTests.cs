using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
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
            _renderDir = Path.Combine(Path.GetTempPath(), "SleepEnforcer-v251-renders");
            if (!Directory.Exists(_renderDir))
            {
                Directory.CreateDirectory(_renderDir);
            }

            Console.WriteLine("Offscreen render output dir: " + _renderDir);

            RunTest("Safety: Zero foreground window calls in UiOffscreenRenderTests", TestSelfNoForegroundCalls);
            RunTest("Structural: Pixel DPI, BalloonKind click gating, zero non-BMP, zero TabControl, v2.5.1", TestStructuralUiRedLines);
            RunTest("Typography: WrappedTextLabel DPI-aware height measurement (96 vs 120 vs 144 DPI)", TestWrappedTextLabelDpiMeasurement);
            RunTest("SettingsForm: BuildSettingsFromUi preserves pairing, keys, timestamps, HP, banner pos", TestSettingsPreservesHiddenState);
            RunTest("SettingsForm: Bug 3 hidden refresh, dirty protection, pre-warning toggle, queued sync msg", TestHiddenRefreshAndDirtyProtection);
            RunTest("SettingsForm: Slim collapsible 3 tabs, paired summary, compact update bar, 1366x768 fit", TestSettingsTabsCollapsibleAndRenders);
            RunTest("SettingsForm: Bug #47 full-state multi-DPI geometry, both orderings & firewall hint PNGs", TestV251FullStateMultiDpiMatrix);
            RunTest("HealthBarControl: All 5 HP tiers, exact messages & offscreen gauge render", TestHealthBarFiveTiersAndRender);
            RunTest("SettingsForm: All 7 resolution x DPI viewport constraints & offscreen PNGs", TestSettingsAllSevenViewports);
            RunTest("LockOverlayForm: All 7 viewports + test mode + negative multi-monitor offset", TestLockOverlayAllSevenViewports);
            RunTest("SedentaryBreakOverlayForm: Offscreen renders & midnight layout invariants", TestSedentaryOverlayRenders);
            RunTest("FloatingCareBannerForm: Bottom-center, drag threshold, multi-mon clamp, x-click guard, DPI PNGs", TestFloatingBannerDragAndDpi);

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
            AssertTrue(info.Exists && info.Length > 800, "Rendered PNG must be non-empty: " + fileName);
        }

        private static void TestSelfNoForegroundCalls()
        {
            string root = FindRepoRoot();
            string selfPath = Path.Combine(Path.Combine(root, "tests"), "UiOffscreenRenderTests.cs");
            string src = File.ReadAllText(selfPath, Encoding.UTF8);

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

            string lockSrc = File.ReadAllText(Path.Combine(srcDir, "LockOverlayForm.cs"), Encoding.UTF8);
            string[] forbiddenLockTokens = new string[] { "HoldToUnlock", "EmergencyUnlock", "緊急解鎖", "Button" };
            for (int i = 0; i < forbiddenLockTokens.Length; i++)
            {
                AssertTrue(!lockSrc.Contains(forbiddenLockTokens[i]), "LockOverlayForm.cs must not contain " + forbiddenLockTokens[i]);
            }
            AssertTrue(lockSrc.Contains("FormatCountdownHms"), "LockOverlayForm.cs must use SchedulePolicy.FormatCountdownHms");

            // Zero non-BMP surrogate pairs or U+FE0F anywhere in src/*.cs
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

            string settingsSrc = File.ReadAllText(Path.Combine(srcDir, "SettingsForm.cs"), Encoding.UTF8);
            AssertTrue(!settingsSrc.Contains("new TabControl"), "SettingsForm.cs must not instantiate TabControl");
            AssertTrue(settingsSrc.Contains("v2.5.1"), "SettingsForm.cs must reference v2.5.1");
            AssertTrue(!settingsSrc.Contains("peerInset.Width -"), "SettingsForm.cs must not read peerInset.Width during Build");
            AssertTrue(!settingsSrc.Contains("parent.Width - 84"), "SettingsForm.cs must not read parent.Width in AddWorkRuleRow");
            AssertTrue(!settingsSrc.Contains("_dtpStartTime.Width + 4"), "SettingsForm.cs must not read _dtpStartTime.Width during Build");

            string ctxSrc = File.ReadAllText(Path.Combine(srcDir, "SleepEnforcerAppContext.cs"), Encoding.UTF8);
            AssertTrue(ctxSrc.Contains("enum BalloonKind"), "SleepEnforcerAppContext.cs must declare BalloonKind enum");
            AssertTrue(ctxSrc.Contains("BalloonKind.EyeCarePreWarning"), "Must classify EyeCarePreWarning balloons");
            AssertTrue(ctxSrc.Contains("BalloonKind.SedentaryPreWarning"), "Must classify SedentaryPreWarning balloons");
            AssertTrue(ctxSrc.Contains("kind != BalloonKind.Update && kind != BalloonKind.PreLock"), "Balloon click must only open settings for Update/PreLock");
            AssertTrue(ctxSrc.Contains("new SemanticVersion(2, 5, 1)"), "Fallback version must be 2.5.1");
            AssertTrue(ctxSrc.Contains("RefreshSettingsFormAfterExternalChange"), "Must use unified external change refresh helper");
            AssertTrue(ctxSrc.Contains("LastSyncUtcUpdated += OnSyncLastSyncUtcUpdated"), "Must subscribe to LastSyncUtcUpdated");

            int testLockIdx = ctxSrc.IndexOf("private void OnRequestTestLock", StringComparison.Ordinal);
            int sessionSwitchIdx = ctxSrc.IndexOf("private void OnSessionSwitch", StringComparison.Ordinal);
            AssertTrue(testLockIdx > 0 && sessionSwitchIdx > testLockIdx, "Must locate OnRequestTestLock block");
            string testLockBody = ctxSrc.Substring(testLockIdx, sessionSwitchIdx - testLockIdx);
            AssertTrue(!testLockBody.Contains("NotifyNightLockStateChanged"), "TestLock must NEVER broadcast LockAlign");

            int didWorkIdx = ctxSrc.IndexOf("private static bool DidWorkCategoryChange", StringComparison.Ordinal);
            int getAlignIdx = ctxSrc.IndexOf("private long GetAlignedNightLockEndMsLocked", StringComparison.Ordinal);
            AssertTrue(didWorkIdx > 0 && getAlignIdx > didWorkIdx, "Must locate DidWorkCategoryChange block");
            string didWorkBody = ctxSrc.Substring(didWorkIdx, getAlignIdx - didWorkIdx);
            AssertTrue(!didWorkBody.Contains("WorkStartHour"), "DidWorkCategoryChange must ignore legacy WorkStartHour");
            AssertTrue(!didWorkBody.Contains("WorkEnabledDays"), "DidWorkCategoryChange must ignore legacy WorkEnabledDays");

            string bannerSrc = File.ReadAllText(Path.Combine(srcDir, "FloatingCareBannerForm.cs"), Encoding.UTF8);
            AssertTrue(!bannerSrc.Contains(".Activate("), "FloatingCareBannerForm must never call Activate()");
            AssertTrue(!bannerSrc.Contains(".Focus("), "FloatingCareBannerForm must never call Focus()");
        }

        private static void TestWrappedTextLabelDpiMeasurement()
        {
            using (WrappedTextLabel lbl = new WrappedTextLabel())
            {
                lbl.Text = SyncConstants.FirewallHintMessage;
                lbl.Font = new Font(ThemeTokens.UiFontFamily, 8.4f, FontStyle.Regular);
                lbl.SingleLine = false;
                lbl.WordWrap = true;

                int h96 = lbl.MeasureRequiredHeight(516, 96f, 96f);
                int h120 = lbl.MeasureRequiredHeight(516, 120f, 120f);
                int h144 = lbl.MeasureRequiredHeight(516, 144f, 144f);
                int h120Wide = lbl.MeasureRequiredHeight(645, 120f, 120f);

                AssertTrue(h96 >= 14, "96 DPI height must be positive");
                AssertTrue(h120 > h96, string.Format("120 DPI unscaled-pt height ({0}) must exceed 96 DPI ({1})", h120, h96));
                AssertTrue(h144 > h120, string.Format("144 DPI unscaled-pt height ({0}) must exceed 120 DPI ({1})", h144, h120));
                AssertTrue(h120Wide >= 18, "120 DPI wide height must be >= 18");
            }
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
            s.SkippedUpdateVersion = "2.5.1";
            s.HealthStatsDate = DailyHealthStats.FormatLocalDate(DateTime.Now);
            s.EyeRemindedCount = 4;
            s.EyeCompletedCount = 3;
            s.EyeHp = 75;
            s.SedentaryRemindedCount = 2;
            s.SedentaryCompletedCount = 2;
            s.SedentaryHp = 90;
            s.HasCustomEyeCareBannerPos = true;
            s.EyeCareBannerX = 120;
            s.EyeCareBannerY = 240;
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

        private static UpdateStatusSnapshot CreateSampleUpdateSnapshot(UpdateState state)
        {
            UpdateCandidate candidate = new UpdateCandidate(
                UpdateChannel.Windows,
                new SemanticVersion(2, 6, 0),
                "v2.6.0",
                "SleepEnforcer v2.6.0",
                "https://github.com/LegendaryBarney/SleepEnforcer/releases/tag/v2.6.0",
                "同步穩定度與護眼體驗持續進化。",
                "同步穩定度與護眼體驗持續進化。",
                "SleepEnforcer.exe",
                "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/v2.6.0/SleepEnforcer.exe",
                368640,
                "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/v2.6.0/SHA256SUMS.txt",
                "SHA256SUMS.txt",
                "2026-12-24T00:00:00Z");
            return new UpdateStatusSnapshot(
                state,
                "2.5.1",
                (state == UpdateState.Idle || state == UpdateState.UpToDate || state == UpdateState.Checking) ? null : candidate,
                state == UpdateState.UpdateAvailable ? "發現新版本 v2.6.0，點擊上方立即更新。" : "目前已是最新版本",
                state == UpdateState.Error ? UpdateErrorKind.Timeout : UpdateErrorKind.None,
                state == UpdateState.Error ? "連線逾時，請稍後重試。" : "",
                state == UpdateState.Downloading ? 191692 : 0,
                candidate.ExpectedSize,
                state == UpdateState.Downloading ? 52 : 0,
                "",
                candidate.ReleasePageUrl,
                false,
                true,
                "2026-12-24T00:00:00Z");
        }

        private static void TestSettingsPreservesHiddenState()
        {
            AppSettings seeded = CreateSeededPairedSettings();
            using (SettingsForm form = new SettingsForm(
                seeded, null, null, null, null, null, null, null,
                null, null, null, null, null, null, null))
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
                AssertEqual(seeded.EyeHp, draft.EyeHp, "EyeHp preserved");
                AssertEqual(seeded.SedentaryHp, draft.SedentaryHp, "SedentaryHp preserved");
                AssertEqual(true, draft.HasCustomEyeCareBannerPos, "Banner pos flag preserved");
                AssertEqual(120, draft.EyeCareBannerX, "Banner X preserved");
                AssertEqual(240, draft.EyeCareBannerY, "Banner Y preserved");
            }
        }

        private static void TestHiddenRefreshAndDirtyProtection()
        {
            AppSettings initial = new AppSettings();
            initial.StartHour = 2;
            initial.StartMinute = 0;
            initial.DurationMinutes = 60;
            initial.EyeCareIntervalMinutes = 25;
            initial.PreWarningMinutes = 5;
            initial.MusicVolumePercent = 70;
            initial.HealthStatsDate = DailyHealthStats.FormatLocalDate(DateTime.Now);
            initial.Sanitize();

            SyncStatusSnapshot connectedSnap = new SyncStatusSnapshot(
                SyncConnectionState.Connected, true, "peer1", "Galaxy S24", "192.168.1.42",
                "192.168.1.10", 47821, AppSettings.FormatEpochMsToIsoUtcOrEmpty(SyncPlatformHelper.UtcNowEpochMs()),
                "", false, false, null);

            SettingsSyncHooks hooks = new SettingsSyncHooks
            {
                GetStatusSnapshot = delegate { return connectedSnap; },
                TriggerImmediateSync = delegate { return false; }
            };

            using (SettingsForm form = new SettingsForm(
                initial, null, null, null, null, null, null, null,
                null, null, null, null, null, null, hooks))
            {
                form.CreateControl();
                AssertEqual(false, form.Visible, "Must remain hidden");
                AssertEqual("02:00", form.NightStartTimeTextForTest, "Initial start 02:00");
                AssertEqual(25, form.EyeIntervalForTest, "Initial eye interval 25");
                AssertEqual(false, form.HasUnsavedChangesForTest, "Clean after load");

                // Simulate Bug 3: remote update arrives while hidden in system tray!
                AppSettings remote = initial.Clone();
                remote.StartHour = 1;
                remote.StartMinute = 30;
                remote.DurationMinutes = 90;
                remote.EyeCareIntervalMinutes = 30;
                remote.EyeHp = 85;
                remote.EyeRemindedCount = 3;
                remote.EyeCompletedCount = 3;
                form.RefreshFromSettings(remote);

                AssertEqual(false, form.Visible, "Must remain hidden after refresh");
                AssertEqual("01:30", form.NightStartTimeTextForTest, "Hidden form MUST immediately refresh start time to 01:30");
                AssertEqual(90, form.NightDurationForTest, "Hidden form MUST refresh duration to 90");
                AssertEqual(30, form.EyeIntervalForTest, "Hidden form MUST immediately refresh eye interval to 30");
                AssertEqual(85, form.EyeHpValueForTest, "Hidden form MUST refresh Eye HP");
                AssertEqual(false, form.HasUnsavedChangesForTest, "Refresh clears dirty flag");

                // Single pre-warning checkbox toggle preserves audio params
                form.SetMusicVolumeForTest(75);
                AssertEqual(true, form.HasUnsavedChangesForTest, "Edit marks dirty");
                form.SetEnablePreWarningForTest(false);
                AppSettings draftOff = form.BuildSettingsDraftForTest();
                AssertEqual(0, draftOff.PreWarningMinutes, "Unchecked pre-warning sets PreWarningMinutes = 0");
                AssertEqual(75, draftOff.MusicVolumePercent, "Volume preserved while unchecked");
                form.SetEnablePreWarningForTest(true);
                AssertEqual(5, form.BuildSettingsDraftForTest().PreWarningMinutes, "Re-check restores prior minutes");
                AssertEqual(75, form.MusicVolumeForTest, "Volume remains preserved");

                // Dirty notification message
                form.NotifyRemoteUpdateWhileDirty();
                AssertEqual("收到遠端新設定，儲存或重新開啟將套用", form.SaveFeedbackTextInternal, "Dirty notification text");

                // Connected queued sync message when short-lived transport returns false
                form.ApplySyncStatus(connectedSnap);
                form.TriggerSyncNowForTest();
                AssertEqual("已排入同步，將於 5 秒內與手機對齊", form.SaveFeedbackTextInternal, "Queued sync message when Connected");

                // Save clears dirty flag
                form.TriggerSaveForTest();
                AssertEqual(false, form.HasUnsavedChangesForTest, "Save clears dirty flag");
            }
        }

        private static void TestSettingsTabsCollapsibleAndRenders()
        {
            AppSettings seeded = CreateSeededPairedSettings();
            PairingSessionInfo pairing = CreateSamplePairingSession();
            SyncStatusSnapshot pairingSnap = new SyncStatusSnapshot(
                SyncConnectionState.Pairing, false, "", "", "", "192.168.1.10", 47821,
                "", "", false, true, pairing);
            SyncStatusSnapshot connectedSnap = new SyncStatusSnapshot(
                SyncConnectionState.Connected, true, seeded.SyncPeerDeviceId, seeded.SyncPeerDeviceName,
                seeded.SyncPeerLastIp, "192.168.1.10", 47821,
                AppSettings.FormatEpochMsToIsoUtcOrEmpty(SyncPlatformHelper.UtcNowEpochMs()),
                "", false, false, null);

            bool remoteReset = true;
            SyncStatusSnapshot currentSyncSnap = connectedSnap;

            SettingsSyncHooks hooks = new SettingsSyncHooks
            {
                GetStatusSnapshot = delegate { return currentSyncSnap; },
                IsRecentlyResetByRemote = delegate { return remoteReset; }
            };

            using (SettingsForm form = new SettingsForm(
                seeded, null, null, null, null, null, null,
                delegate { return "工作護眼：已由手機活動重置"; },
                null, null, null, null, null, null, hooks))
            {
                form.CreateControl();
                AssertEqual(false, form.Visible, "Form must stay invisible");
                AssertEqual("v2.5.1", form.HeaderVersionTextInternal, "Header version badge must read v2.5.1");
                AssertEqual("v2.5.1", form.UpdateCardVersionTextInternal, "Update bar version badge must read v2.5.1");
                AssertEqual(580, form.ContentRootWidthInternal, "ContentRoot logical width must be 580");
                AssertEqual(true, form.AreAllSectionsCollapsedInternal, "All collapsible sections MUST default collapsed");
                AssertEqual(false, form.HasAnyWorkWindowControlsForTest, "Work tab MUST have zero work-window controls");
                AssertEqual(false, form.IsUpdateCardExpandedInternal, "Update bar must start collapsed");
                AssertEqual(38, form.UpdateCardHeightInternal, "Compact update bar must be 38px logical");

                // Compact update bar state matrix
                form.ApplyUpdateSnapshot(CreateSampleUpdateSnapshot(UpdateState.UpToDate));
                AssertEqual(false, form.IsUpdateCardExpandedInternal, "UpToDate keeps update bar collapsed");
                form.ApplyUpdateSnapshot(CreateSampleUpdateSnapshot(UpdateState.Checking));
                AssertEqual(false, form.IsUpdateCardExpandedInternal, "Checking keeps update bar collapsed");
                form.ApplyUpdateSnapshot(CreateSampleUpdateSnapshot(UpdateState.Error));
                AssertEqual(true, form.IsUpdateCardExpandedInternal, "Error auto-expands update bar");
                form.ApplyUpdateSnapshot(CreateSampleUpdateSnapshot(UpdateState.ReadyToInstall));
                AssertEqual(true, form.IsUpdateCardExpandedInternal, "ReadyToInstall auto-expands update bar");
                form.ApplyUpdateSnapshot(CreateSampleUpdateSnapshot(UpdateState.UpToDate));
                AssertEqual(false, form.IsUpdateCardExpandedInternal, "Back to UpToDate collapses bar");

                // 1. Collapsed default 1366x768@100% ALL 3 tabs fit without clipping!
                Rectangle wa768 = new Rectangle(0, 0, 1366, 728);
                int max768 = (int)Math.Floor(728 * 0.90) + 1;

                form.SelectTab(SettingsTab.Night);
                form.ApplyWorkingAreaConstraint(wa768);
                AssertTrue(form.Height <= max768, "Night 1366x768 height overflow: " + form.Height);
                AssertFooterAndInputs(form, "night_1366x768_collapsed");
                RenderFormToPng(form, "settings_night_collapsed_1366x768_100.png");

                form.SelectTab(SettingsTab.Work);
                form.ApplyWorkingAreaConstraint(wa768);
                AssertTrue(form.Height <= max768, "Work 1366x768 height overflow: " + form.Height);
                AssertTrue(form.IsRemoteResetBadgeVisibleInternal, "Remote reset badge visible");
                AssertFooterAndInputs(form, "work_1366x768_collapsed");
                RenderFormToPng(form, "settings_work_collapsed_1366x768_100.png");

                form.SelectTab(SettingsTab.Sync);
                form.ApplySyncStatus(connectedSnap);
                form.ApplyWorkingAreaConstraint(wa768);
                AssertTrue(form.IsPairedSummaryVisibleInternal, "Paired summary card MUST be visible when paired");
                AssertEqual(false, form.IsQrCardVisibleInternal, "QR card MUST be hidden when paired & not pairing");
                AssertEqual(false, form.HasQrBitmapInternal, "QR bitmap cleared when paired");
                AssertTrue(form.Height <= max768, "Sync paired 1366x768 height overflow: " + form.Height);
                AssertFooterAndInputs(form, "sync_paired_1366x768_collapsed");
                RenderFormToPng(form, "settings_sync_paired_collapsed_1366x768_100.png");

                // 2. Expanded states @ 1920x1080@100%
                Rectangle wa1080 = new Rectangle(0, 0, 1920, 1040);
                form.SelectTab(SettingsTab.Night);
                form.SetSectionExpandedForTest(SettingsTab.Night, 0, true);
                form.SetSectionExpandedForTest(SettingsTab.Night, 1, true);
                form.ApplyWorkingAreaConstraint(wa1080);
                AssertFooterAndInputs(form, "night_expanded_1080");
                RenderFormToPng(form, "settings_night_expanded_1920x1080_100.png");

                form.SelectTab(SettingsTab.Work);
                form.SetSectionExpandedForTest(SettingsTab.Work, 0, true);
                form.ApplyWorkingAreaConstraint(wa1080);
                AssertFooterAndInputs(form, "work_expanded_1080");
                RenderFormToPng(form, "settings_work_expanded_1920x1080_100.png");

                form.SelectTab(SettingsTab.Sync);
                currentSyncSnap = pairingSnap;
                form.ApplySyncStatus(pairingSnap);
                form.SetSectionExpandedForTest(SettingsTab.Sync, 0, true);
                form.ApplyWorkingAreaConstraint(wa1080);
                AssertTrue(form.HasQrBitmapInternal, "QR Bitmap rendered when pairing active");
                AssertTrue(form.IsQrCardVisibleInternal, "QR card visible when pairing active");
                AssertPinBoxGeometry(form, "sync_qr_expanded_1080");
                AssertFooterAndInputs(form, "sync_qr_expanded_1080");
                RenderFormToPng(form, "settings_sync_qr_expanded_1920x1080_100.png");

                // 3. Auto-expanded update banner + Downloading progress bar
                form.SetSectionExpandedForTest(SettingsTab.Night, 0, false);
                form.SetSectionExpandedForTest(SettingsTab.Night, 1, false);
                form.SelectTab(SettingsTab.Night);
                form.ApplyUpdateSnapshot(CreateSampleUpdateSnapshot(UpdateState.UpdateAvailable));
                AssertTrue(form.IsUpdateBannerVisibleInternal, "Update banner visible");
                AssertTrue(form.IsUpdateCardExpandedInternal, "Update card auto-expanded");
                form.ApplyWorkingAreaConstraint(wa1080);
                RenderFormToPng(form, "settings_night_update_available_1920x1080_100.png");

                form.ApplyUpdateSnapshot(CreateSampleUpdateSnapshot(UpdateState.Downloading));
                AssertTrue(form.IsUpdateCardExpandedInternal, "Downloading expands update card");
                form.ApplyWorkingAreaConstraint(wa1080);
                RenderFormToPng(form, "settings_night_downloading_1920x1080_100.png");
                AssertEqual(false, form.Visible, "Form stays hidden after all renders");
            }

            // 4. Disabled Work tab amber banner @ 100%
            AppSettings disabledWork = CreateSeededPairedSettings();
            disabledWork.SedentaryGuardEnabled = false;
            using (SettingsForm form = new SettingsForm(
                disabledWork, null, null, null, null, null, null,
                delegate { return "工作護眼：已停用"; },
                null, null, null, null, null, null, null))
            {
                form.CreateControl();
                form.SelectTab(SettingsTab.Work);
                AssertEqual(true, form.IsWorkDisabledBannerVisibleInternal, "Disabled banner visible");
                form.ApplyWorkingAreaConstraint(new Rectangle(0, 0, 1920, 1040));
                AssertFooterAndInputs(form, "work_disabled_100");
                RenderFormToPng(form, "settings_work_disabled_1920x1080_100.png");
            }
        }

        private static SyncStatusSnapshot CreatePairedFirewallHintSnapshot(SyncConnectionState state)
        {
            return new SyncStatusSnapshot(
                state,
                true,
                "9f8e7d6c5b4a3210",
                "SM-S9210",
                "10.0.4.24",
                "10.0.4.103",
                6110,
                AppSettings.FormatEpochMsToIsoUtcOrEmpty(SyncPlatformHelper.UtcNowEpochMs() - (8L * 60L * 1000L)),
                "",
                false,
                true,
                null);
        }

        private static void TestV251FullStateMultiDpiMatrix()
        {
            AppSettings pairedSettings = CreateSeededPairedSettings();
            pairedSettings.SyncPeerDeviceName = "SM-S9210";
            pairedSettings.SyncPeerLastIp = "10.0.4.24";
            pairedSettings.SyncPeerLastPort = 6110;
            pairedSettings.SyncListenPort = 6110;

            AppSettings unpairedSettings = CreateSeededPairedSettings();
            unpairedSettings.SyncPaired = false;
            unpairedSettings.SyncPeerDeviceId = "";
            unpairedSettings.SyncPeerDeviceName = "";
            unpairedSettings.SyncPeerLastIp = "";

            SyncStatusSnapshot pairedSearchingFw = CreatePairedFirewallHintSnapshot(SyncConnectionState.Searching);
            SyncStatusSnapshot unpairedSnap = new SyncStatusSnapshot(
                SyncConnectionState.Unpaired, false, "", "", "", "10.0.4.103", 6110,
                "", "", false, false, null);
            PairingSessionInfo pairingInfo = CreateSamplePairingSession();
            SyncStatusSnapshot pairingSnap = new SyncStatusSnapshot(
                SyncConnectionState.Pairing, false, "", "", "", "10.0.4.103", 6110,
                "", "", false, true, pairingInfo);

            Rectangle wa1080 = new Rectangle(0, 0, 1920, 1040);
            Rectangle wa1440 = new Rectangle(0, 0, 2560, 1400);
            Rectangle wa4k = new Rectangle(0, 0, 3840, 2100);

            // 1. Night tab: collapsed (100%), expanded (100/125/150%), update available (100%), downloading (100%)
            RenderNightMatrixCase(pairedSettings, pairedSearchingFw, false, 1.00f, wa1080, null, "night_collapsed_100.png");
            RenderNightMatrixCase(pairedSettings, pairedSearchingFw, true, 1.00f, wa1080, null, "night_expanded_100.png");
            RenderNightMatrixCase(pairedSettings, pairedSearchingFw, true, 1.25f, wa1440, null, "night_expanded_125.png");
            RenderNightMatrixCase(pairedSettings, pairedSearchingFw, true, 1.50f, wa4k, null, "night_expanded_150.png");
            RenderNightMatrixCase(pairedSettings, pairedSearchingFw, false, 1.00f, wa1080, UpdateState.UpdateAvailable, "night_update_available_100.png");
            RenderNightMatrixCase(pairedSettings, pairedSearchingFw, false, 1.00f, wa1080, UpdateState.Downloading, "night_downloading_100.png");

            // 2. Work tab: collapsed (100%), expanded (100/125/150%), disabled amber banner (100%)
            RenderWorkMatrixCase(pairedSettings, pairedSearchingFw, false, 1.00f, wa1080, "work_collapsed_100.png");
            RenderWorkMatrixCase(pairedSettings, pairedSearchingFw, true, 1.00f, wa1080, "work_expanded_100.png");
            RenderWorkMatrixCase(pairedSettings, pairedSearchingFw, true, 1.25f, wa1440, "work_expanded_125.png");
            RenderWorkMatrixCase(pairedSettings, pairedSearchingFw, true, 1.50f, wa4k, "work_expanded_150.png");

            AppSettings disabledWork = pairedSettings.Clone();
            disabledWork.SedentaryGuardEnabled = false;
            RenderWorkMatrixCase(disabledWork, pairedSearchingFw, false, 1.00f, wa1080, "work_disabled_100.png");

            // 3. Sync tab: unpaired (100%), pairing QR (100/125%)
            RenderSyncMatrixCase(unpairedSettings, unpairedSnap, false, 1.00f, wa1080, false, false, "sync_unpaired_100.png");
            RenderSyncMatrixCase(unpairedSettings, pairingSnap, false, 1.00f, wa1080, false, false, "sync_pairing_qr_100.png");
            RenderSyncMatrixCase(unpairedSettings, pairingSnap, false, 1.25f, wa1440, false, false, "sync_pairing_qr_125.png");

            // 4. Sync tab Paired collapsed (100/125/150%) — ORDER A (DPI while hidden/unpaired -> then paired!)
            RenderSyncMatrixCase(unpairedSettings, pairedSearchingFw, false, 1.00f, wa1080, true, true, "sync_paired_collapsed_100.png");
            RenderSyncMatrixCase(unpairedSettings, pairedSearchingFw, false, 1.25f, wa1440, true, true, "sync_paired_collapsed_125.png");
            RenderSyncMatrixCase(unpairedSettings, pairedSearchingFw, false, 1.50f, wa4k, true, true, "sync_paired_collapsed_150.png");

            // 5. Sync tab Paired + Advanced expanded + FirewallHint=true (100/125/150/200%)
            // Test BOTH Order A (DPI first on hidden/unpaired -> switch to paired + expand)
            // and Order B (paired + expand first -> apply DPI)!
            RenderSyncMatrixCase(unpairedSettings, pairedSearchingFw, true, 1.00f, wa1080, true, true, "sync_paired_advanced_fw_100.png");
            RenderSyncMatrixCase(unpairedSettings, pairedSearchingFw, true, 1.25f, wa1440, true, true, "sync_paired_advanced_fw_125.png");
            RenderSyncMatrixCase(unpairedSettings, pairedSearchingFw, true, 1.50f, wa4k, true, true, "sync_paired_advanced_fw_150.png");
            RenderSyncMatrixCase(unpairedSettings, pairedSearchingFw, true, 2.00f, wa4k, true, true, "sync_paired_advanced_fw_200.png");

            // Order B verification (no duplicate PNG needed, strict assertions)
            float[] orderBScales = new float[] { 1.25f, 1.50f, 2.00f };
            Rectangle[] orderBWas = new Rectangle[] { wa1440, wa4k, wa4k };
            for (int i = 0; i < orderBScales.Length; i++)
            {
                RenderSyncMatrixCase(pairedSettings, pairedSearchingFw, true, orderBScales[i], orderBWas[i], true, false, null);
            }
        }

        private static void RenderNightMatrixCase(
            AppSettings seed,
            SyncStatusSnapshot syncSnap,
            bool expanded,
            float dpiScale,
            Rectangle workingArea,
            UpdateState? updateState,
            string fileName)
        {
            using (SettingsForm form = new SettingsForm(
                seed, null, null, null, null, null, null, null,
                null, null, null, null, null, null,
                new SettingsSyncHooks { GetStatusSnapshot = delegate { return syncSnap; } }))
            {
                form.CreateControl();
                form.SelectTab(SettingsTab.Night);
                form.SetSectionExpandedForTest(SettingsTab.Night, 0, expanded);
                form.SetSectionExpandedForTest(SettingsTab.Night, 1, expanded);
                if (updateState.HasValue)
                {
                    form.ApplyUpdateSnapshot(CreateSampleUpdateSnapshot(updateState.Value));
                }
                form.ApplySimulatedDpiForOffscreenTest(dpiScale, workingArea);
                form.PerformLayout();
                AssertEqual(false, form.Visible, "Must remain hidden: " + fileName);
                if (updateState.HasValue && updateState.Value == UpdateState.Downloading)
                {
                    AssertTrue(form.ProgressFillWidthInternal > 10,
                        string.Format("[{0}] _progressFill.Width must be > 10 during Downloading, actual={1}", fileName, form.ProgressFillWidthInternal));
                }
                AssertFooterAndInputs(form, fileName);
                AssertRecursiveGeometry(form, fileName);
                RenderFormToPng(form, fileName);
            }
        }

        private static void RenderWorkMatrixCase(
            AppSettings seed,
            SyncStatusSnapshot syncSnap,
            bool expanded,
            float dpiScale,
            Rectangle workingArea,
            string fileName)
        {
            using (SettingsForm form = new SettingsForm(
                seed, null, null, null, null, null, null,
                delegate { return "工作護眼：距護眼 24:10 ／ 久坐 49:10"; },
                null, null, null, null, null, null,
                new SettingsSyncHooks { GetStatusSnapshot = delegate { return syncSnap; } }))
            {
                form.CreateControl();
                form.SelectTab(SettingsTab.Work);
                form.SetSectionExpandedForTest(SettingsTab.Work, 0, expanded);
                form.ApplySimulatedDpiForOffscreenTest(dpiScale, workingArea);
                form.PerformLayout();
                AssertEqual(false, form.Visible, "Must remain hidden: " + fileName);
                AssertFooterAndInputs(form, fileName);
                AssertRecursiveGeometry(form, fileName);
                RenderFormToPng(form, fileName);
            }
        }

        private static void RenderSyncMatrixCase(
            AppSettings seed,
            SyncStatusSnapshot targetSnap,
            bool expanded,
            float dpiScale,
            Rectangle workingArea,
            bool expectPaired,
            bool dpiBeforePaired,
            string fileName)
        {
            SyncStatusSnapshot current = dpiBeforePaired ? null : targetSnap;
            using (SettingsForm form = new SettingsForm(
                seed, null, null, null, null, null, null, null,
                null, null, null, null, null, null,
                new SettingsSyncHooks { GetStatusSnapshot = delegate { return current; } }))
            {
                form.CreateControl();
                form.SelectTab(SettingsTab.Sync);
                if (dpiBeforePaired)
                {
                    form.ApplySimulatedDpiForOffscreenTest(dpiScale, workingArea);
                    current = targetSnap;
                    form.ApplySyncStatus(targetSnap);
                    form.SetSectionExpandedForTest(SettingsTab.Sync, 0, expanded);
                    form.ApplyWorkingAreaConstraint(workingArea);
                }
                else
                {
                    current = targetSnap;
                    form.ApplySyncStatus(targetSnap);
                    form.SetSectionExpandedForTest(SettingsTab.Sync, 0, expanded);
                    form.ApplySimulatedDpiForOffscreenTest(dpiScale, workingArea);
                }
                form.PerformLayout();

                string ctx = fileName ?? string.Format("sync_orderB_{0}", (int)Math.Round(dpiScale * 100));
                AssertEqual(false, form.Visible, "Must remain hidden: " + ctx);
                AssertFooterAndInputs(form, ctx);
                AssertRecursiveGeometry(form, ctx);
                if (expectPaired)
                {
                    AssertPairedPeerSummaryGeometry(form, ctx);
                }
                else
                {
                    AssertPinBoxGeometry(form, ctx);
                }
                if (expanded)
                {
                    AssertSyncAdvancedExpandedGeometry(form, ctx);
                }
                if (form.Height < form.IdealWindowHeightInternal)
                {
                    AssertTrue(form.IsScrollHostAutoScrollInternal,
                        string.Format("[{0}] _scrollHost.AutoScroll must be true when Height ({1}) < idealHeight ({2})",
                            ctx, form.Height, form.IdealWindowHeightInternal));
                }
                if (!string.IsNullOrEmpty(fileName))
                {
                    RenderFormToPng(form, fileName);
                }
            }
        }

        private static void TestHealthBarFiveTiersAndRender()
        {
            int[] hps = new int[] { 25, 60, 60, 75, 90, 100 };
            int[] reminded = new int[] { 4, 0, 2, 4, 3, 5 };
            int[] completed = new int[] { 1, 0, 1, 3, 3, 5 };
            bool[] isSed = new bool[] { false, false, true, false, true, false };
            string[] expectedMsgs = new string[]
            {
                "不要太辛苦了，還是要顧一下眼睛",
                "今天剛起步，保持好節奏",
                "還不錯，再多休息一下會更穩",
                "很棒！",
                "超棒！",
                "超完美！"
            };

            using (Bitmap sheet = new Bitmap(560, 340, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(sheet))
            {
                g.Clear(ThemeTokens.CardSurface);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

                for (int i = 0; i < hps.Length; i++)
                {
                    HealthTierInfo info = DailyHealthStats.GetTierColorAndMessage(hps[i], reminded[i], isSed[i]);
                    AssertEqual(expectedMsgs[i], info.Message, "HP tier message mismatch at " + hps[i]);

                    using (HealthBarControl bar = new HealthBarControl())
                    {
                        bar.TitleText = isSed[i] ? "久坐 HP" : "護眼 HP";
                        bar.Font = new Font(ThemeTokens.UiFontFamily, 8.8f, FontStyle.Bold);
                        bar.Size = new Size(516, 46);
                        bar.ApplyStats(hps[i], reminded[i], completed[i], isSed[i]);
                        AssertEqual(expectedMsgs[i], bar.CurrentTierMessageInternal, "Control message mismatch");

                        using (Bitmap rowBmp = new Bitmap(bar.Width, bar.Height, PixelFormat.Format32bppArgb))
                        {
                            bar.DrawToBitmap(rowBmp, new Rectangle(0, 0, bar.Width, bar.Height));
                            g.DrawImage(rowBmp, 22, 16 + i * 52);
                        }
                    }
                }
                SaveBitmap(sheet, "health_bars_5tiers.png");
            }
        }

        private static void TestSettingsAllSevenViewports()
        {
            AppSettings seeded = CreateSeededPairedSettings();
            PairingSessionInfo pairing = CreateSamplePairingSession();
            SyncStatusSnapshot pairingSnap = new SyncStatusSnapshot(
                SyncConnectionState.Pairing, false, "", "", "", "192.168.1.10", 47821,
                "", "", false, true, pairing);
            SyncStatusSnapshot connectedSnap = new SyncStatusSnapshot(
                SyncConnectionState.Connected, true, seeded.SyncPeerDeviceId, seeded.SyncPeerDeviceName,
                seeded.SyncPeerLastIp, "192.168.1.10", 47821,
                AppSettings.FormatEpochMsToIsoUtcOrEmpty(SyncPlatformHelper.UtcNowEpochMs()),
                "", false, false, null);

            SettingsTab[] sampleTabs = new SettingsTab[]
            {
                SettingsTab.Night,
                SettingsTab.Night,
                SettingsTab.Work,
                SettingsTab.Work,
                SettingsTab.Sync,
                SettingsTab.Night,
                SettingsTab.Sync
            };

            for (int i = 0; i < SevenViewportCases.Length; i++)
            {
                ViewportCase vc = SevenViewportCases[i];
                SyncStatusSnapshot snap = (vc.Label == "1920x1080_200") ? pairingSnap : connectedSnap;
                using (SettingsForm form = new SettingsForm(
                    seeded, null, null, null, null, null, null,
                    delegate { return "工作護眼：距護眼 24:10 ／ 久坐 49:10"; },
                    null, null, null, null, null, null,
                    new SettingsSyncHooks { GetStatusSnapshot = delegate { return snap; } }))
                {
                    form.CreateControl();
                    form.SelectTab(sampleTabs[i]);
                    form.ApplySyncStatus(snap);
                    form.ApplySimulatedDpiForOffscreenTest(vc.DpiScale, vc.WorkingArea);
                    AssertEqual(false, form.Visible, "Must remain hidden at " + vc.Label);

                    int maxH = (int)Math.Floor(vc.WorkingArea.Height * 0.90) + 1;
                    AssertTrue(form.Height <= maxH, string.Format("Height overflow at {0}: {1} > {2}", vc.Label, form.Height, maxH));
                    AssertTrue(form.Width <= vc.WorkingArea.Width - 24, string.Format("Width overflow at {0}: {1}", vc.Label, form.Width));
                    AssertTrue(form.FooterBoundsInternal.Height > 0 && form.FooterBoundsInternal.Bottom <= form.ClientSize.Height,
                        "Footer clipped at " + vc.Label);

                    AssertFooterAndInputs(form, vc.Label);
                    AssertRecursiveGeometry(form, vc.Label);
                    AssertUniformFontScaling(form, vc.DpiScale, vc.Label);
                    AssertPillTextFits(form.WindowRangePillInternal, "01:30 – 02:30", "WindowRange pill @ " + vc.Label);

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
            float expectedTabActive = 9.4f * dpiScale;
            float expectedTabInactive = 9.0f * dpiScale;
            AssertTrue(Math.Abs(form.TabFontActiveInternal.Size - expectedTabActive) < 0.25f,
                string.Format("TabFontActive unscaled at {0}: {1} vs {2}", label, form.TabFontActiveInternal.Size, expectedTabActive));
            AssertTrue(Math.Abs(form.TabFontInactiveInternal.Size - expectedTabInactive) < 0.25f,
                string.Format("TabFontInactive unscaled at {0}: {1} vs {2}", label, form.TabFontInactiveInternal.Size, expectedTabInactive));

            float minAllowedPt = 7.6f * dpiScale;
            AssertMinFontScaleRecursive(form, minAllowedPt, label);
        }

        private static void AssertRecursiveGeometry(Control root, string context)
        {
            if (root == null) return;
            EnsureHandlesRecursive(root);
            AssertRecursiveGeometryWalk(root, root, context);
        }

        private static void AssertRecursiveGeometryWalk(Control parent, Control formRoot, string context)
        {
            if (parent == null || !IsLogicallyVisible(parent)) return;
            if (parent is NumericUpDown || parent is DateTimePicker || parent is ComboBox || parent is TrackBar)
            {
                // Skip WinForms native compound control internals (up/down buttons, inner edit boxes).
                return;
            }

            Size client = parent.ClientSize;
            bool isScrollHost = (parent.Parent == formRoot && parent is Panel && ((Panel)parent).Dock == DockStyle.Fill);

            Control[] visibleChildren = new Control[parent.Controls.Count];
            int count = 0;
            for (int i = 0; i < parent.Controls.Count; i++)
            {
                Control c = parent.Controls[i];
                if (c == null || !IsLogicallyVisible(c)) continue;
                visibleChildren[count++] = c;

                Rectangle b = c.Bounds;
                AssertTrue(b.Width > 0 && b.Height > 0,
                    string.Format("[{0}] Visible child [{1}] has empty size {2} in [{3}]", context, DescribeControl(c), b, DescribeControl(parent)));
                AssertTrue(b.Left >= 0 && b.Top >= 0,
                    string.Format("[{0}] Child [{1}] negative origin {2} in [{3}]", context, DescribeControl(c), b, DescribeControl(parent)));
                AssertTrue(b.Right <= client.Width,
                    string.Format("[{0}] Child [{1}] overflows RIGHT edge: right={2} > parentClientW={3} (parent=[{4}])",
                        context, DescribeControl(c), b.Right, client.Width, DescribeControl(parent)));
                if (!isScrollHost)
                {
                    AssertTrue(b.Bottom <= client.Height,
                        string.Format("[{0}] Child [{1}] overflows BOTTOM edge: bottom={2} > parentClientH={3} (parent=[{4}])",
                            context, DescribeControl(c), b.Bottom, client.Height, DescribeControl(parent)));
                }
            }

            for (int i = 0; i < count; i++)
            {
                for (int j = i + 1; j < count; j++)
                {
                    Control a = visibleChildren[i];
                    Control b = visibleChildren[j];
                    Rectangle inter = Rectangle.Intersect(a.Bounds, b.Bounds);
                    if (inter.Width > 0 && inter.Height > 0)
                    {
                        throw new InvalidOperationException(string.Format(
                            "[{0}] Sibling overlap in [{1}]: [{2}] {3} overlaps [{4}] {5} (area={6})",
                            context, DescribeControl(parent), DescribeControl(a), a.Bounds, DescribeControl(b), b.Bounds, inter));
                    }
                }
            }

            for (int i = 0; i < count; i++)
            {
                Control c = visibleChildren[i];
                if (c.HasChildren)
                {
                    AssertRecursiveGeometryWalk(c, formRoot, context);
                }
            }
        }

        private static string DescribeControl(Control c)
        {
            if (c == null) return "<null>";
            string txt = (c.Text ?? "").Replace("\n", " ").Replace("\r", "");
            if (txt.Length > 24) txt = txt.Substring(0, 24) + "...";
            return string.IsNullOrEmpty(txt) ? c.GetType().Name : string.Format("{0}(\"{1}\")", c.GetType().Name, txt);
        }

        private static void AssertPinBoxGeometry(SettingsForm form, string context)
        {
            Control pinTitleCtrl = form.PinTitleLabelInternal;
            WrappedTextLabel pinTitle = pinTitleCtrl as WrappedTextLabel;
            WrappedTextLabel pinMeta = form.PinMetaLabelInternal;

            AssertTrue(pinTitleCtrl is WrappedTextLabel && pinTitle != null,
                "[" + context + "] _lblPinTitle must be a WrappedTextLabel");
            AssertTrue(pinMeta != null, "[" + context + "] _lblPinMeta must not be null");
            AssertTrue(IsLogicallyVisible(pinTitle), "[" + context + "] _lblPinTitle must be visible");
            AssertTrue(IsLogicallyVisible(pinMeta), "[" + context + "] _lblPinMeta must be visible");
            AssertTrue(pinTitle.Parent != null && pinTitle.Parent == pinMeta.Parent,
                "[" + context + "] _lblPinTitle and _lblPinMeta must share _pinBox parent");

            Rectangle cr = pinTitle.Parent.ClientRectangle;
            AssertTrue(cr.Contains(pinTitle.Bounds),
                string.Format("[{0}] _lblPinTitle {1} outside _pinBox {2}", context, pinTitle.Bounds, cr));
            AssertTrue(cr.Contains(pinMeta.Bounds),
                string.Format("[{0}] _lblPinMeta {1} outside _pinBox {2}", context, pinMeta.Bounds, cr));

            Rectangle inter = Rectangle.Intersect(pinTitle.Bounds, pinMeta.Bounds);
            AssertTrue(inter.Width <= 0 || inter.Height <= 0,
                string.Format("[{0}] _lblPinTitle {1} overlaps _lblPinMeta {2}", context, pinTitle.Bounds, pinMeta.Bounds));
            AssertTrue(pinTitle.Right <= pinMeta.Left,
                string.Format("[{0}] _lblPinTitle Right {1} must sit strictly left of _lblPinMeta Left {2}", context, pinTitle.Right, pinMeta.Left));

            int titleReqW = pinTitle.MeasureNaturalSingleLineWidth();
            int titleReqH = pinTitle.MeasureRequiredHeight(pinTitle.Width);
            int metaReqW = pinMeta.MeasureNaturalSingleLineWidth();
            int metaReqH = pinMeta.MeasureRequiredHeight(pinMeta.Width);

            AssertTrue(pinTitle.Width >= titleReqW,
                string.Format("[{0}] _lblPinTitle width {1} < natural {2}", context, pinTitle.Width, titleReqW));
            AssertTrue(pinTitle.Height >= titleReqH,
                string.Format("[{0}] _lblPinTitle height {1} < measured {2}", context, pinTitle.Height, titleReqH));
            AssertTrue(pinMeta.Width >= metaReqW,
                string.Format("[{0}] _lblPinMeta width {1} < natural {2}", context, pinMeta.Width, metaReqW));
            AssertTrue(pinMeta.Height >= metaReqH,
                string.Format("[{0}] _lblPinMeta height {1} < measured {2}", context, pinMeta.Height, metaReqH));
            AssertEqual(FontStyle.Regular, pinMeta.Font.Style, "[" + context + "] _lblPinMeta must use Regular font style");
            AssertEqual(pinTitle.Font.FontFamily.Name, pinMeta.Font.FontFamily.Name,
                "[" + context + "] _lblPinMeta must use same UI font family as _lblPinTitle");
        }

        private static void AssertPairedPeerSummaryGeometry(SettingsForm form, string context)
        {
            Control inset = form.PeerInsetInternal;
            RoundedButton btnSync = form.SyncNowButtonInternal;
            RoundedButton btnRepair = form.RepairButtonInternal;
            WrappedTextLabel lblName = form.PairedNameLabelInternal;
            WrappedTextLabel lblMeta = form.PairedMetaLabelInternal;

            AssertTrue(inset != null && IsLogicallyVisible(inset), "[" + context + "] peerInset must be visible");
            AssertTrue(btnSync != null && IsLogicallyVisible(btnSync), "[" + context + "] _btnSyncNow MUST be visible");
            AssertTrue(btnRepair != null && IsLogicallyVisible(btnRepair), "[" + context + "] _btnRepair MUST be visible");
            AssertTrue(lblName != null && IsLogicallyVisible(lblName), "[" + context + "] _lblPairedName MUST be visible");
            AssertTrue(lblMeta != null && IsLogicallyVisible(lblMeta), "[" + context + "] _lblPairedMeta MUST be visible");

            Rectangle cr = inset.ClientRectangle;
            Control[] items = new Control[] { lblName, lblMeta, btnSync, btnRepair };
            for (int i = 0; i < items.Length; i++)
            {
                Rectangle b = items[i].Bounds;
                AssertTrue(cr.Contains(b),
                    string.Format("[{0}] [{1}] bounds {2} outside peerInset {3}", context, DescribeControl(items[i]), b, cr));
            }
            for (int i = 0; i < items.Length; i++)
            {
                for (int j = i + 1; j < items.Length; j++)
                {
                    Rectangle inter = Rectangle.Intersect(items[i].Bounds, items[j].Bounds);
                    AssertTrue(inter.Width <= 0 || inter.Height <= 0,
                        string.Format("[{0}] peerInset overlap: [{1}] {2} vs [{3}] {4}",
                            context, DescribeControl(items[i]), items[i].Bounds, DescribeControl(items[j]), items[j].Bounds));
                }
            }
            AssertTrue(btnSync.Right < btnRepair.Left, "[" + context + "] _btnSyncNow must sit strictly left of _btnRepair");
            int syncTextW = ThemeTokens.MeasureSingleLineTextWidth(btnSync.Text, btnSync.Font, btnSync);
            int repairTextW = ThemeTokens.MeasureSingleLineTextWidth(btnRepair.Text, btnRepair.Font, btnRepair);
            AssertTrue(btnSync.Width >= syncTextW + 8,
                string.Format("[{0}] _btnSyncNow too narrow: {1} < {2}+8", context, btnSync.Width, syncTextW));
            AssertTrue(btnRepair.Width >= repairTextW + 8,
                string.Format("[{0}] _btnRepair too narrow: {1} < {2}+8", context, btnRepair.Width, repairTextW));
        }

        private static void AssertSyncAdvancedExpandedGeometry(SettingsForm form, string context)
        {
            RoundedCardPanel body = form.SyncAdvancedBodyInternal;
            WrappedTextLabel ep = form.LocalEndpointLabelInternal;
            WrappedTextLabel fw = form.FirewallHintLabelInternal;
            WrappedTextLabel s1 = form.SyncSec1LabelInternal;
            WrappedTextLabel s2 = form.SyncSec2LabelInternal;
            RoundedButton unpair = form.UnpairButtonInternal;

            AssertTrue(body != null && IsLogicallyVisible(body), "[" + context + "] _bodySyncAdvanced must be visible");
            Rectangle cr = body.ClientRectangle;
            WrappedTextLabel[] labels = new WrappedTextLabel[] { ep, fw, s1, s2 };
            for (int i = 0; i < labels.Length; i++)
            {
                WrappedTextLabel l = labels[i];
                AssertTrue(l != null && IsLogicallyVisible(l), "[" + context + "] advanced label missing");
                AssertTrue(cr.Contains(l.Bounds),
                    string.Format("[{0}] [{1}] bounds {2} outside _bodySyncAdvanced {3}", context, DescribeControl(l), l.Bounds, cr));
                int reqH = l.MeasureRequiredHeight(l.Width);
                AssertTrue(l.Height >= reqH,
                    string.Format("[{0}] [{1}] height {2} < measured {3}", context, DescribeControl(l), l.Height, reqH));
            }
            AssertTrue(fw.ForeColor == ThemeTokens.PillWarnText, "[" + context + "] Firewall hint must render in amber warning color");
            AssertTrue(unpair != null && IsLogicallyVisible(unpair), "[" + context + "] _btnUnpair must be logically visible when paired");
            AssertTrue(cr.Contains(unpair.Bounds),
                string.Format("[{0}] _btnUnpair {1} outside _bodySyncAdvanced {2}", context, unpair.Bounds, cr));
            AssertTrue(unpair.Top >= s2.Bottom,
                string.Format("[{0}] _btnUnpair Top {1} overlaps _lblSyncSec2 Bottom {2}", context, unpair.Top, s2.Bottom));
        }

        private static void AssertMinFontScaleRecursive(Control root, float minAllowedPt, string label)
        {
            if (root == null) return;
            if (root is Label || root is WrappedTextLabel || root is Button || root is CheckBox || root is PillBadgeControl
                || root is CollapsibleHeaderControl || root is HealthBarControl)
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
            return (bool)GetControlStateMethod.Invoke(control, new object[] { 2 });
        }

        private static void EnsureHandlesRecursive(Control root)
        {
            if (root == null) return;
            IntPtr h = root.Handle;
            if (h == IntPtr.Zero) return;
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

            using (Bitmap singleBmp = new Bitmap(control.Width, control.Height, PixelFormat.Format32bppArgb))
            using (Graphics sg = Graphics.FromImage(singleBmp))
            {
                sg.Clear(control.BackColor.A > 0 ? control.BackColor : ThemeTokens.BgMidnight);
                IntPtr hdc = sg.GetHdc();
                try
                {
                    IntPtr flags = new IntPtr(PRF_CLIENT | PRF_ERASEBKGND | PRF_NONCLIENT);
                    SendMessage(control.Handle, WM_PRINT, hdc, flags);
                    if (control is ComboBox || control is TextBox)
                    {
                        SendMessage(control.Handle, WM_PRINTCLIENT, hdc, new IntPtr(PRF_CLIENT | PRF_ERASEBKGND));
                    }
                }
                finally
                {
                    sg.ReleaseHdc(hdc);
                }

                Rectangle srcSub = new Rectangle(
                    intersected.X - drawRect.X,
                    intersected.Y - drawRect.Y,
                    intersected.Width,
                    intersected.Height);
                targetGraphics.DrawImage(singleBmp, intersected, srcSub, GraphicsUnit.Pixel);
            }

            if (control.HasChildren)
            {
                Rectangle nextClip = Rectangle.Intersect(clipRect, new Rectangle(offsetX, offsetY, control.Width, control.Height));
                for (int i = control.Controls.Count - 1; i >= 0; i--)
                {
                    Control child = control.Controls[i];
                    if (child == null || !IsLogicallyVisible(child)) continue;
                    RenderControlSubtreeOffscreen(child, targetGraphics, offsetX + child.Left, offsetY + child.Top, nextClip);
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
        }

        private static void TestSedentaryOverlayRenders()
        {
            using (SedentaryBreakOverlayForm normal = new SedentaryBreakOverlayForm(false))
            {
                normal.UpdateCountdown(TimeSpan.FromMinutes(5));
                AssertEqual(false, normal.Visible, "Sedentary overlay must stay hidden");

                ViewportCase[] picks = new ViewportCase[]
                {
                    SevenViewportCases[0],
                    SevenViewportCases[1],
                    SevenViewportCases[4],
                    SevenViewportCases[6]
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
        }

        private static void TestFloatingBannerDragAndDpi()
        {
            Rectangle primaryWa = new Rectangle(0, 0, 1920, 1040);
            Rectangle leftWa = new Rectangle(-1920, 0, 1920, 1040);
            Rectangle[] twoMonitors = new Rectangle[] { leftWa, primaryWa };

            using (FloatingCareBannerForm banner = new FloatingCareBannerForm())
            {
                AssertEqual(false, banner.Visible, "Banner must stay hidden");
                banner.Size = new Size(580, 52);
                Point start = DisplayLayoutHelper.CalculateBottomCenterBannerLocation(primaryWa, banner.Size, 18);
                banner.Location = start;

                int dismissCount = 0;
                int posChangedCount = 0;
                Point lastPos = Point.Empty;
                banner.DismissRequested += delegate { dismissCount++; };
                banner.BannerPositionChanged += delegate(Point p) { posChangedCount++; lastPos = p; };

                // 1. Sub-threshold move (<= 4px): no move, no events
                Point res1 = banner.SimulateDragForTest(new Point(40, 26), new Point(44, 26), new Point(44, 26), twoMonitors);
                AssertEqual(start, res1, "dx=4 must NOT trigger drag");
                AssertEqual(0, posChangedCount, "No position event on <=4px");
                AssertEqual(0, dismissCount, "No dismiss event on <=4px");

                // 2. Valid drag (> 4px): moves & fires BannerPositionChanged once
                Point res2 = banner.SimulateDragForTest(new Point(40, 26), new Point(160, -54), new Point(160, -54), twoMonitors);
                AssertEqual(new Point(start.X + 120, start.Y - 80), res2, "Drag moved by delta");
                AssertEqual(1, posChangedCount, "BannerPositionChanged fired once");
                AssertEqual(res2, lastPos, "Event reports final location");
                AssertEqual(0, dismissCount, "Drag does not dismiss");

                // 3. Drag starting on body & releasing directly over 'x' MUST NOT dismiss!
                Point closeCenter = new Point(banner.Width - 25, banner.Height / 2);
                Point res3 = banner.SimulateDragForTest(new Point(40, 26), closeCenter, closeCenter, twoMonitors);
                AssertTrue(res3 != res2, "Drag toward 'x' moved banner");
                AssertEqual(2, posChangedCount, "Position event fired");
                AssertEqual(0, dismissCount, "Releasing drag over 'x' MUST NOT fire DismissRequested");

                // 4. Drag into negative left secondary monitor & clamp to left edge
                banner.Location = new Point(-200, 100);
                Point res4 = banner.SimulateDragForTest(new Point(40, 26), new Point(-2200, -500), new Point(-2200, -500), twoMonitors);
                AssertEqual(leftWa.Left, res4.X, "Clamped to left edge of negative secondary monitor");
                AssertEqual(leftWa.Top, res4.Y, "Clamped to top edge of negative secondary monitor");

                // 5. Normal click directly on 'x' fires DismissRequested
                int prevPosCount = posChangedCount;
                banner.SimulateDragForTest(closeCenter, closeCenter, closeCenter, twoMonitors);
                AssertEqual(1, dismissCount, "Normal click on 'x' MUST fire DismissRequested");
                AssertEqual(prevPosCount, posChangedCount, "Normal click on 'x' must NOT emit position change");

                // 6. Unplugged monitor fallback to bottom-center
                Point fallback = DisplayLayoutHelper.ResolveEyeCareBannerLocation(
                    true, -1200, 200, banner.Size, primaryWa, new Rectangle[] { primaryWa }, 18);
                AssertEqual(start, fallback, "Unplugged monitor must fall back to primary bottom-center");

                // 7. DPI-scaled offscreen renders showing subtle drag grip
                float[] scales = new float[] { 1.0f, 1.25f, 1.5f, 2.0f };
                for (int i = 0; i < scales.Length; i++)
                {
                    float s = scales[i];
                    int w = (int)Math.Round(580 * s);
                    int h = (int)Math.Round(52 * s);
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

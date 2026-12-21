using System;
using System.ComponentModel;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SleepEnforcer
{
    /// <summary>
    /// Headless Windows Forms ApplicationContext:
    /// - Resides silently in the Windows System Tray (no console window, no exit menu item).
    /// - Provides a clean WinForms Settings GUI (double-click tray icon or right-click -> 開啟設定視窗).
    /// - Checks lock schedule immediately on launch (for reboot persistence during active window).
    /// - Supports pre-lock save-work notifications and safe short-duration test locks.
    /// </summary>
    public sealed class SleepEnforcerAppContext : ApplicationContext
    {
        private readonly string _settingsPath;
        private AppSettings _settings;
        private SchedulePolicy _schedulePolicy;
        private readonly LockSessionController _lockController;
        private readonly ISleepMelodyPlayer _melodyPlayer;
        private readonly WindowsMuteGuard _muteGuard;
        private readonly NotifyIcon _notifyIcon;
        private readonly ContextMenuStrip _trayMenu;
        private readonly ToolStripMenuItem _openSettingsMenuItem;
        private readonly ToolStripMenuItem _scheduleMenuItem;
        private readonly ToolStripMenuItem _statusMenuItem;
        private readonly ToolStripMenuItem _autoStartMenuItem;
        private readonly Icon _standbyIcon;
        private readonly Icon _lockedIcon;
        private readonly System.Windows.Forms.Timer _pollTimer;
        private readonly SynchronizationContext _uiContext;
        private readonly EventWaitHandle _showSettingsSignal;
        private readonly RegisteredWaitHandle _signalRegistration;

        private SettingsForm _settingsForm;
        private DateTime? _testLockEndUtc;
        private DateTime _lastPrimaryWarningForStart = DateTime.MinValue;
        private DateTime _lastOneMinuteWarningForStart = DateTime.MinValue;
        private bool _disposed;

        public SleepEnforcerAppContext(
            AppSettings initialSettings,
            string settingsPath,
            bool openSettingsOnLaunch,
            EventWaitHandle showSettingsSignal)
        {
            _settingsPath = settingsPath;
            _settings = initialSettings.Clone();
            _schedulePolicy = _settings.ToSchedulePolicy();
            _lockController = new LockSessionController();
            _melodyPlayer = new WindowsSleepMelodyPlayer();
            _muteGuard = new WindowsMuteGuard();
            _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            _showSettingsSignal = showSettingsSignal;

            _standbyIcon = TrayIconFactory.CreateStatusIcon(false);
            _lockedIcon = TrayIconFactory.CreateStatusIcon(true);

            // Sync auto-start registry entry with saved setting.
            bool autoStartOk = AutoStartManager.SetEnabled(_settings.AutoStartEnabled);

            // Tray menu: provides GUI Settings access, strictly NO Exit/Unlock backdoor per SRS.
            _trayMenu = new ContextMenuStrip();

            ToolStripMenuItem headerItem = new ToolStripMenuItem("SleepEnforcer 強制睡眠守護");
            headerItem.Enabled = false;

            _openSettingsMenuItem = new ToolStripMenuItem("開啟設定與測試視窗...");
            _openSettingsMenuItem.Font = new Font(_openSettingsMenuItem.Font, FontStyle.Bold);
            _openSettingsMenuItem.Click += delegate { ShowSettingsWindow(); };

            _scheduleMenuItem = new ToolStripMenuItem();
            _scheduleMenuItem.Enabled = false;

            _statusMenuItem = new ToolStripMenuItem("狀態：初始化中...");
            _statusMenuItem.Enabled = false;

            _autoStartMenuItem = new ToolStripMenuItem();
            _autoStartMenuItem.Enabled = false;
            UpdateAutoStartMenuLabel(autoStartOk);

            _trayMenu.Items.Add(headerItem);
            _trayMenu.Items.Add(_openSettingsMenuItem);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(_scheduleMenuItem);
            _trayMenu.Items.Add(_statusMenuItem);
            _trayMenu.Items.Add(_autoStartMenuItem);
            _trayMenu.Opening += OnTrayMenuOpening;

            _notifyIcon = new NotifyIcon();
            _notifyIcon.Icon = _standbyIcon;
            _notifyIcon.ContextMenuStrip = _trayMenu;
            _notifyIcon.DoubleClick += delegate { ShowSettingsWindow(); };
            _notifyIcon.Visible = true;

            UpdateTrayVisuals(false);

            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            AppDomain.CurrentDomain.ProcessExit += OnProcessExit;

            if (_showSettingsSignal != null)
            {
                _signalRegistration = ThreadPool.RegisterWaitForSingleObject(
                    _showSettingsSignal,
                    OnExternalShowSettingsSignal,
                    null,
                    -1,
                    false);
            }

            // Recover persisted auto-mute state before evaluating schedule.
            bool inActiveWindow = _schedulePolicy.GetRemainingLockDuration(DateTime.Now) > TimeSpan.Zero;
            _muteGuard.RecoverOnStartup(DateTime.UtcNow, inActiveWindow);

            // Immediately check schedule on startup (cross-reboot protection during active window).
            EvaluateState();

            if (openSettingsOnLaunch && !_lockController.IsLocked)
            {
                ShowSettingsWindow();
            }

            _pollTimer = new System.Windows.Forms.Timer();
            _pollTimer.Interval = 250;
            _pollTimer.Tick += delegate { EvaluateState(); };
            _pollTimer.Start();
        }

        private void OnExternalShowSettingsSignal(object state, bool timedOut)
        {
            if (_disposed || timedOut)
            {
                return;
            }

            _uiContext.Post(delegate
            {
                if (!_disposed)
                {
                    ShowSettingsWindow();
                }
            }, null);
        }

        private void ShowSettingsWindow()
        {
            if (_lockController.IsLocked)
            {
                return;
            }

            if (_settingsForm == null || _settingsForm.IsDisposed)
            {
                _settingsForm = new SettingsForm(
                    _settings,
                    _standbyIcon,
                    OnSettingsSaved,
                    OnRequestTestLock,
                    _melodyPlayer);
            }
            else
            {
                _settingsForm.RefreshFromSettings(_settings);
            }

            if (!_settingsForm.Visible)
            {
                _settingsForm.Show();
            }

            if (_settingsForm.WindowState == FormWindowState.Minimized)
            {
                _settingsForm.WindowState = FormWindowState.Normal;
            }

            _settingsForm.BringToFront();
            _settingsForm.Activate();
        }

        private void OnSettingsSaved(AppSettings updated)
        {
            _settings = updated.Clone();
            _schedulePolicy = _settings.ToSchedulePolicy();
            AppSettings.Save(_settings, _settingsPath);

            bool autoStartOk = AutoStartManager.SetEnabled(_settings.AutoStartEnabled);
            UpdateAutoStartMenuLabel(autoStartOk);
            UpdateTrayVisuals(_lockController.IsLocked);

            // Reset warning memory when schedule changes
            _lastPrimaryWarningForStart = DateTime.MinValue;
            _lastOneMinuteWarningForStart = DateTime.MinValue;

            EvaluateState();
        }

        private void OnRequestTestLock(int durationSeconds, AppSettings previewSettings)
        {
            if (_lockController.IsLocked)
            {
                return;
            }

            if (_settingsForm != null && !_settingsForm.IsDisposed && _settingsForm.Visible)
            {
                _settingsForm.Hide();
            }

            _melodyPlayer.Stop();

            TimeSpan duration = TimeSpan.FromSeconds(Math.Max(5, Math.Min(60, durationSeconds)));
            DateTime testEndUtc = DateTime.UtcNow.Add(duration);
            _testLockEndUtc = testEndUtc;

            string headline = (previewSettings == null || string.IsNullOrWhiteSpace(previewSettings.ReminderMessage))
                ? "該去睡覺了"
                : previewSettings.ReminderMessage;

            bool autoMute = previewSettings != null ? previewSettings.AutoMuteOnLock : _settings.AutoMuteOnLock;

            _lockController.EnterLockMode(
                duration,
                headline,
                "測試霸屏中 — 倒數結束後將自動完整恢復滑鼠、鍵盤與桌面控制權",
                true,
                false); // Do not kill Steam during a short test run

            _muteGuard.OnEnterLock(autoMute, testEndUtc, true);

            UpdateTrayVisuals(true);
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            EvaluateState();
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                EvaluateState();
            }
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            EvaluateState();
        }

        private void OnTrayMenuOpening(object sender, CancelEventArgs e)
        {
            _openSettingsMenuItem.Enabled = !_lockController.IsLocked;
            _scheduleMenuItem.Text = _settings.ScheduleEnabled
                ? "排程：" + _settings.FormatWindowRange() + "（" + _settings.DurationMinutes + " 分鐘）"
                : "排程：已暫停";

            if (_testLockEndUtc.HasValue)
            {
                TimeSpan testRem = _testLockEndUtc.Value - DateTime.UtcNow;
                _statusMenuItem.Text = "狀態：霸屏測試中（剩餘 " + SchedulePolicy.FormatCountdown(testRem) + "）";
                return;
            }

            DateTime now = DateTime.Now;
            TimeSpan remaining = _schedulePolicy.GetRemainingLockDuration(now);
            if (remaining > TimeSpan.Zero)
            {
                _statusMenuItem.Text = "狀態：鎖定中（剩餘 " + SchedulePolicy.FormatCountdown(remaining) + "）";
            }
            else if (!_settings.ScheduleEnabled)
            {
                _statusMenuItem.Text = "狀態：排程已停用";
            }
            else
            {
                TimeSpan? untilNext = _schedulePolicy.GetTimeUntilNextLock(now);
                if (untilNext.HasValue)
                {
                    _statusMenuItem.Text = string.Format(
                        "狀態：待命中（距離下次鎖定 {0} 小時 {1} 分）",
                        (int)untilNext.Value.TotalHours,
                        untilNext.Value.Minutes);
                }
                else
                {
                    _statusMenuItem.Text = "狀態：尚未勾選啟用星期";
                }
            }
        }

        private void EvaluateState()
        {
            // 1. Handle active short-duration Test Lock first
            if (_testLockEndUtc.HasValue)
            {
                TimeSpan testRemaining = _testLockEndUtc.Value - DateTime.UtcNow;
                if (testRemaining > TimeSpan.Zero)
                {
                    _lockController.TickWhileLocked(testRemaining);
                    return;
                }

                // Test lock finished -> release completely and notify user!
                _testLockEndUtc = null;
                _lockController.ExitLockMode();
                _muteGuard.OnExitLock();
                UpdateTrayVisuals(false);

                ShowSettingsWindow();
                MessageBox.Show(
                    _settingsForm,
                    "霸屏測試已結束！\n\n滑鼠游標、低階鍵盤與多螢幕控制權皆已完整歸還；若已開啟鎖屏自動靜音，系統音量亦已自動恢復原狀態，請確認操作是否一切正常。",
                    "SleepEnforcer 測試完成",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            // 2. Evaluate real scheduled lock window
            DateTime now = DateTime.Now;
            TimeSpan remaining = _schedulePolicy.GetRemainingLockDuration(now);

            if (remaining > TimeSpan.Zero)
            {
                if (!_lockController.IsLocked)
                {
                    if (_settingsForm != null && !_settingsForm.IsDisposed && _settingsForm.Visible)
                    {
                        _settingsForm.Hide();
                    }

                    _melodyPlayer.Stop();

                    string subtitle = string.Format(
                        "強制睡眠守護中（{0}）  時間結束後將自動完整恢復系統控制權",
                        _settings.FormatWindowRange());

                    _lockController.EnterLockMode(
                        remaining,
                        _settings.ReminderMessage,
                        subtitle,
                        false,
                        _settings.BlockControllerApps);

                    _muteGuard.OnEnterLock(_settings.AutoMuteOnLock, DateTime.UtcNow.Add(remaining), false);

                    UpdateTrayVisuals(true);
                }
                else
                {
                    _lockController.TickWhileLocked(remaining);
                }
            }
            else
            {
                if (_lockController.IsLocked)
                {
                    _lockController.ExitLockMode();
                    _muteGuard.OnExitLock();
                    UpdateTrayVisuals(false);
                }

                CheckPreLockNotifications(now);
            }
        }

        private void CheckPreLockNotifications(DateTime now)
        {
            ReminderMode mode = _settings.GetReminderMode();
            bool shouldPlayAudio = ReminderModePolicy.ShouldPlayAudio(
                _settings.ScheduleEnabled,
                _settings.PreWarningMinutes,
                mode);
            bool shouldShowNotification = ReminderModePolicy.ShouldShowNotification(
                _settings.ScheduleEnabled,
                _settings.PreWarningMinutes,
                mode);

            if (!shouldPlayAudio && !shouldShowNotification)
            {
                return;
            }

            DateTime? nextStart = _schedulePolicy.GetNextLockStart(now);
            if (!nextStart.HasValue)
            {
                return;
            }

            TimeSpan until = nextStart.Value - now;

            // Primary warning (e.g. 5 / 10 / 15 minutes before)
            if (until.TotalMinutes <= _settings.PreWarningMinutes &&
                until.TotalMinutes > 1.0 &&
                _lastPrimaryWarningForStart != nextStart.Value)
            {
                _lastPrimaryWarningForStart = nextStart.Value;

                if (shouldPlayAudio)
                {
                    _melodyPlayer.Play(MelodyKind.Primary, _settings.MusicVolumePercent);
                }

                if (shouldShowNotification)
                {
                    int mins = Math.Max(1, (int)Math.Ceiling(until.TotalMinutes));
                    _notifyIcon.ShowBalloonTip(
                        6000,
                        "SleepEnforcer 睡前提醒",
                        string.Format("距離強制睡眠鎖定還有約 {0} 分鐘，請記得儲存手邊資料並準備就寢。", mins),
                        ToolTipIcon.Info);
                }
            }
            // Final 1-minute warning
            else if (until.TotalSeconds <= 60 &&
                     until.TotalSeconds > 5 &&
                     _lastOneMinuteWarningForStart != nextStart.Value)
            {
                _lastOneMinuteWarningForStart = nextStart.Value;

                if (shouldPlayAudio)
                {
                    _melodyPlayer.Play(MelodyKind.FinalOneMinute, _settings.MusicVolumePercent);
                }

                if (shouldShowNotification)
                {
                    _notifyIcon.ShowBalloonTip(
                        6000,
                        "SleepEnforcer 最後 1 分鐘提醒",
                        "即將在 1 分鐘內鎖定螢幕與鍵鼠，請立即存檔！",
                        ToolTipIcon.Warning);
                }
            }
        }

        private void UpdateAutoStartMenuLabel(bool succeeded)
        {
            if (!_settings.AutoStartEnabled)
            {
                _autoStartMenuItem.Text = "開機自動啟動：已關閉";
            }
            else
            {
                _autoStartMenuItem.Text = succeeded ? "開機自動啟動：已啟用" : "開機自動啟動：註冊失敗";
            }
        }

        private void UpdateTrayVisuals(bool isLocked)
        {
            _notifyIcon.Icon = isLocked ? _lockedIcon : _standbyIcon;

            string tooltip;
            if (isLocked)
            {
                tooltip = _testLockEndUtc.HasValue
                    ? "SleepEnforcer — 霸屏測試中"
                    : "SleepEnforcer — 鎖定中 (" + _settings.FormatWindowRange() + ")";
            }
            else if (!_settings.ScheduleEnabled)
            {
                tooltip = "SleepEnforcer — 排程已暫停（雙擊開啟設定）";
            }
            else
            {
                tooltip = "SleepEnforcer — 待命中 (" + _settings.FormatWindowRange() + ")";
            }

            // NotifyIcon.Text must be <= 63 chars on Windows
            if (tooltip.Length > 63)
            {
                tooltip = tooltip.Substring(0, 63);
            }
            _notifyIcon.Text = tooltip;
        }

        private bool IsCurrentlyInScheduledLock()
        {
            try
            {
                return _schedulePolicy != null && _schedulePolicy.GetRemainingLockDuration(DateTime.Now) > TimeSpan.Zero;
            }
            catch
            {
                return false;
            }
        }

        private void OnProcessExit(object sender, EventArgs e)
        {
            try
            {
                _melodyPlayer.Stop();
            }
            catch
            {
            }

            try
            {
                _muteGuard.RestoreOnProcessExit(IsCurrentlyInScheduledLock());
            }
            catch
            {
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                _disposed = true;
                if (disposing)
                {
                    if (_signalRegistration != null)
                    {
                        _signalRegistration.Unregister(null);
                    }

                    SystemEvents.SessionSwitch -= OnSessionSwitch;
                    SystemEvents.PowerModeChanged -= OnPowerModeChanged;
                    SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
                    AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;

                    if (_pollTimer != null)
                    {
                        _pollTimer.Stop();
                        _pollTimer.Dispose();
                    }

                    _melodyPlayer.Stop();
                    _melodyPlayer.Dispose();

                    _lockController.Dispose();
                    _muteGuard.RestoreOnProcessExit(IsCurrentlyInScheduledLock());

                    if (_settingsForm != null && !_settingsForm.IsDisposed)
                    {
                        _settingsForm.ForceClose();
                        _settingsForm.Dispose();
                    }

                    if (_notifyIcon != null)
                    {
                        _notifyIcon.Visible = false;
                        _notifyIcon.Dispose();
                    }

                    if (_trayMenu != null)
                    {
                        _trayMenu.Dispose();
                    }

                    if (_standbyIcon != null)
                    {
                        _standbyIcon.Dispose();
                    }

                    if (_lockedIcon != null)
                    {
                        _lockedIcon.Dispose();
                    }
                }
            }
            base.Dispose(disposing);
        }
    }
}

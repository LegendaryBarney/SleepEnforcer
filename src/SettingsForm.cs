using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Reflection;
using System.Windows.Forms;

namespace SleepEnforcer
{
    public enum SettingsTab
    {
        Night = 0,
        Work = 1,
        Sync = 2
    }

    /// <summary>
    /// Delegate bundle wiring LAN device sync actions and live status into SettingsForm.
    /// Keeps SettingsForm decoupled from sockets, cryptography, and background threads.
    /// </summary>
    public sealed class SettingsSyncHooks
    {
        public Func<SyncStatusSnapshot> GetStatusSnapshot { get; set; }
        public Func<PairingSessionInfo> StartPairingSession { get; set; }
        public Action CancelPairingSession { get; set; }
        public Func<bool> TriggerImmediateSync { get; set; }
        public Action Unpair { get; set; }
        public Func<bool> IsRecentlyResetByRemote { get; set; }
    }

    /// <summary>
    /// Midnight-indigo three-tab Windows GUI aligned with BarneyDevSocial/assets/sleep-enforcer/ig-card-1..4.png:
    /// 1. Night Sleep Guard (schedule, bedtime melody, auto-mute, controller guard, safe test lock)
    /// 2. Workday Sedentary & Eye-Care Guard (work window, presets, 15s/30s pre-warning balloons, preview & test)
    /// 3. LAN Device Sync (pure C# QR code, 6-digit PIN backup, 4 independent category toggles, firewall hint)
    /// Uses custom segmented rounded tab buttons and zero native white-bordered tab strips.
    /// </summary>
    public sealed class SettingsForm : Form
    {
        private const int LogicalRootWidth = 580;
        private const int LogicalMargin = 18;
        private const int LogicalCardWidth = LogicalRootWidth - (LogicalMargin * 2); // 544
        private const int LogicalTabHeight = 650; // <= 660 per design.md section 3.3
        private const int LogicalTabBtnWidth = 178;
        private const int LogicalTabBtnGap = 5; // 178*3 + 5*2 = 544
        private const int LogicalTabBtnHeight = 38;
        private const int LogicalFooterHeight = 52;
        private const int LogicalUpdateCardHeight = 88;
        private const int LogicalUpdateBannerHeight = 74;

        private readonly Action<AppSettings> _onSaveSettings;
        private readonly Action<int, AppSettings> _onRequestTestLock;
        private readonly ISleepMelodyPlayer _melodyPlayer;
        private readonly Action _onRequestPreviewEyeCare;
        private readonly Action<int> _onRequestTestSedentaryBreak;
        private readonly Func<string> _getWorkStatusSummary;
        private readonly Func<UpdateStatusSnapshot> _getUpdateSnapshot;
        private readonly Action _onRequestCheckUpdate;
        private readonly Action _onRequestStartOrApplyUpdate;
        private readonly Action _onRequestCancelUpdate;
        private readonly Action _onRequestSnoozeUpdate;
        private readonly Action _onRequestSkipUpdate;
        private readonly SettingsSyncHooks _syncHooks;
        private readonly Func<string, bool> _confirmEnableWorkGuard;

        // Cached baseline preserves non-UI fields (device identity, pairing keys, timestamps, metadata)
        private AppSettings _baseSettings;

        // Scrollable body + fixed footer shell (avoids WinForms AutoScroll displacement)
        private Panel _scrollHost;
        private Panel _contentRoot;
        private Panel _footerBar;
        private float _dpiScale = 1.0f;

        // Shared header & 3-tab bar
        private PillBadgeControl _pillBrand;
        private PillBadgeControl _pillHeaderVersion;
        private PillBadgeControl _statusPill;
        private RoundedButton _btnTabNight;
        private RoundedButton _btnTabWork;
        private RoundedButton _btnTabSync;
        private Panel _panelNightTab;
        private Panel _panelWorkTab;
        private Panel _panelSyncTab;
        private SettingsTab _activeTab = SettingsTab.Night;

        // Dynamic update banner (hidden unless UpdateAvailable / ReadyToInstall)
        private RoundedCardPanel _updateBannerPanel;
        private bool _isUpdateBannerVisible;
        private Label _lblUpdateBannerTitle;
        private Label _lblUpdateBannerSummary;
        private RoundedButton _btnViewReleaseNotes;
        private RoundedButton _btnBannerUpdateNow;
        private RoundedButton _btnBannerSnooze;
        private RoundedButton _btnBannerSkip;
        private ToolTip _toolTip;

        // Shared App Update card (below active tab)
        private RoundedCardPanel _cardAppUpdate;
        private PillBadgeControl _lblAppVersionTag;
        private CheckBox _chkAutoCheckUpdates;
        private RoundedButton _btnCheckUpdate;
        private Panel _panelUpdateStatusRow;
        private Label _lblUpdateStatus;
        private RoundedButton _btnUpdateAction;
        private Panel _panelUpdateProgressRow;
        private RoundedCardPanel _progressTrack;
        private Panel _progressFill;
        private Label _lblDownloadProgress;
        private RoundedButton _btnCancelUpdate;

        // Update state cache
        private UpdateStatusSnapshot _lastUpdateSnapshot;
        private string _hiddenBannerVersion = "";
        private string _currentVersionText = "v2.4.0";
        private bool _isActionButtonWebFallback;

        // Night tab controls
        private CheckBox _chkScheduleEnabled;
        private DateTimePicker _dtpStartTime;
        private NumericUpDown _nudDuration;
        private PillBadgeControl _pillWindowRange;
        private Label _lblWindowPreview;
        private readonly CheckBox[] _dayCheckBoxes = new CheckBox[7];
        private ComboBox _cmbPreWarning;
        private ComboBox _cmbReminderMode;
        private TrackBar _trkMusicVolume;
        private Label _lblMusicVolumeValue;
        private RoundedButton _btnPreviewMelody;
        private TextBox _txtReminderMessage;
        private CheckBox _chkAutoMuteOnLock;
        private CheckBox _chkAutoStart;
        private CheckBox _chkBlockControllers;
        private ComboBox _cmbTestSeconds;
        private RoundedButton _btnRunTest;

        // Work sedentary/eye-care tab controls
        private RoundedCardPanel _workDisabledBanner;
        private bool _isWorkDisabledBannerVisible;
        private bool _workParamsDirtyWhileDisabled;
        private RoundedCardPanel _cardWorkWindow;
        private RoundedCardPanel _cardWorkRhythm;
        private RoundedCardPanel _cardWorkTest;
        private CheckBox _chkSedentaryEnabled;
        private DateTimePicker _dtpWorkStart;
        private DateTimePicker _dtpWorkEnd;
        private PillBadgeControl _pillWorkWindow;
        private readonly CheckBox[] _workDayCheckBoxes = new CheckBox[7];
        private PillBadgeControl _pillRemoteReset;
        private bool _isRemoteResetBadgeVisible;
        private Label _lblWorkDayNote;
        private NumericUpDown _nudEyeInterval;
        private NumericUpDown _nudEyeDuration;
        private NumericUpDown _nudSedentaryMultiplier;
        private NumericUpDown _nudSedentaryBreakMinutes;
        private Label _lblSedentarySummary;
        private RoundedButton _btnPreviewEyeCare;
        private RoundedButton _btnTestSedentaryBreak;

        // Device sync tab controls
        private PillBadgeControl _pillSyncState;
        private RoundedCardPanel _qrOuterCard;
        private PictureBox _picQrCode;
        private Label _lblQrPlaceholder;
        private Label _lblPeerInfo;
        private Label _lblPinValue;
        private Label _lblPinMeta;
        private Label _lblLocalEndpoint;
        private Label _lblLastSync;
        private Label _lblSyncError;
        private RoundedButton _btnStartPairing;
        private RoundedButton _btnCancelPairing;
        private RoundedButton _btnUnpair;
        private RoundedButton _btnSyncNow;
        private Label _lblFirewallHint;
        private CheckBox _chkSyncNight;
        private CheckBox _chkSyncAudio;
        private CheckBox _chkSyncWork;
        private CheckBox _chkSyncActivity;
        private SyncStatusSnapshot _lastSyncSnapshot;
        private string _renderedQrUri = "";
        private int _renderedQrModulePx;

        // Shared footer
        private RoundedButton _btnSave;
        private RoundedButton _btnMinimize;
        private Label _lblSaveFeedback;
        private Timer _statusRefreshTimer;

        private bool _forceRealClose;
        private bool _isLoadingSettings;
        private Font _tabFontActive;
        private Font _tabFontInactive;

        // Display order: Mon(1), Tue(2), Wed(3), Thu(4), Fri(5), Sat(6), Sun(0)
        private static readonly int[] DayDisplayOrder = new int[] { 1, 2, 3, 4, 5, 6, 0 };
        private static readonly string[] DayLabels = new string[] { "日", "一", "二", "三", "四", "五", "六" };
        private static readonly int[] PreWarningValues = new int[] { 0, 5, 10, 15 };
        private static readonly ReminderMode[] ReminderModeValues = new ReminderMode[]
        {
            ReminderMode.AudioOnly,
            ReminderMode.AudioAndNotification,
            ReminderMode.NotificationOnly
        };
        private static readonly int[] TestSecondValues = new int[] { 10, 15, 30 };

        public SettingsTab ActiveTab
        {
            get { return _activeTab; }
        }

        internal bool IsUpdateBannerVisibleInternal
        {
            get { return _isUpdateBannerVisible; }
        }

        internal int ContentRootWidthInternal
        {
            get { return _contentRoot != null ? _contentRoot.Width : 0; }
        }

        internal int ActiveTabHeightInternal
        {
            get { return _panelNightTab != null ? _panelNightTab.Height : 0; }
        }

        internal Rectangle FooterBoundsInternal
        {
            get { return _footerBar != null ? _footerBar.Bounds : Rectangle.Empty; }
        }

        internal bool IsRemoteResetBadgeVisibleInternal
        {
            get { return _isRemoteResetBadgeVisible; }
        }

        internal bool HasQrBitmapInternal
        {
            get { return _picQrCode != null && _picQrCode.Image != null; }
        }

        internal bool IsWorkDisabledBannerVisibleInternal
        {
            get { return _isWorkDisabledBannerVisible; }
        }

        internal bool IsWorkParamsDirtyWhileDisabledInternal
        {
            get { return _workParamsDirtyWhileDisabled; }
        }

        public static bool ShouldPromptEnableWorkGuard(bool currentEnabled, bool workParamsDirtyWhileDisabled)
        {
            return !currentEnabled && workParamsDirtyWhileDisabled;
        }

        public SettingsForm(
            AppSettings initialSettings,
            Icon windowIcon,
            Action<AppSettings> onSaveSettings,
            Action<int, AppSettings> onRequestTestLock,
            ISleepMelodyPlayer melodyPlayer,
            Action onRequestPreviewEyeCare,
            Action<int> onRequestTestSedentaryBreak,
            Func<string> getWorkStatusSummary)
            : this(
                initialSettings,
                windowIcon,
                onSaveSettings,
                onRequestTestLock,
                melodyPlayer,
                onRequestPreviewEyeCare,
                onRequestTestSedentaryBreak,
                getWorkStatusSummary,
                null,
                null,
                null,
                null,
                null,
                null,
                null)
        {
        }

        public SettingsForm(
            AppSettings initialSettings,
            Icon windowIcon,
            Action<AppSettings> onSaveSettings,
            Action<int, AppSettings> onRequestTestLock,
            ISleepMelodyPlayer melodyPlayer,
            Action onRequestPreviewEyeCare,
            Action<int> onRequestTestSedentaryBreak,
            Func<string> getWorkStatusSummary,
            Func<UpdateStatusSnapshot> getUpdateSnapshot,
            Action onRequestCheckUpdate,
            Action onRequestStartOrApplyUpdate,
            Action onRequestCancelUpdate,
            Action onRequestSnoozeUpdate,
            Action onRequestSkipUpdate)
            : this(
                initialSettings,
                windowIcon,
                onSaveSettings,
                onRequestTestLock,
                melodyPlayer,
                onRequestPreviewEyeCare,
                onRequestTestSedentaryBreak,
                getWorkStatusSummary,
                getUpdateSnapshot,
                onRequestCheckUpdate,
                onRequestStartOrApplyUpdate,
                onRequestCancelUpdate,
                onRequestSnoozeUpdate,
                onRequestSkipUpdate,
                null)
        {
        }

        public SettingsForm(
            AppSettings initialSettings,
            Icon windowIcon,
            Action<AppSettings> onSaveSettings,
            Action<int, AppSettings> onRequestTestLock,
            ISleepMelodyPlayer melodyPlayer,
            Action onRequestPreviewEyeCare,
            Action<int> onRequestTestSedentaryBreak,
            Func<string> getWorkStatusSummary,
            Func<UpdateStatusSnapshot> getUpdateSnapshot,
            Action onRequestCheckUpdate,
            Action onRequestStartOrApplyUpdate,
            Action onRequestCancelUpdate,
            Action onRequestSnoozeUpdate,
            Action onRequestSkipUpdate,
            SettingsSyncHooks syncHooks)
            : this(
                initialSettings,
                windowIcon,
                onSaveSettings,
                onRequestTestLock,
                melodyPlayer,
                onRequestPreviewEyeCare,
                onRequestTestSedentaryBreak,
                getWorkStatusSummary,
                getUpdateSnapshot,
                onRequestCheckUpdate,
                onRequestStartOrApplyUpdate,
                onRequestCancelUpdate,
                onRequestSnoozeUpdate,
                onRequestSkipUpdate,
                syncHooks,
                null)
        {
        }

        public SettingsForm(
            AppSettings initialSettings,
            Icon windowIcon,
            Action<AppSettings> onSaveSettings,
            Action<int, AppSettings> onRequestTestLock,
            ISleepMelodyPlayer melodyPlayer,
            Action onRequestPreviewEyeCare,
            Action<int> onRequestTestSedentaryBreak,
            Func<string> getWorkStatusSummary,
            Func<UpdateStatusSnapshot> getUpdateSnapshot,
            Action onRequestCheckUpdate,
            Action onRequestStartOrApplyUpdate,
            Action onRequestCancelUpdate,
            Action onRequestSnoozeUpdate,
            Action onRequestSkipUpdate,
            SettingsSyncHooks syncHooks,
            Func<string, bool> confirmEnableWorkGuard)
        {
            _onSaveSettings = onSaveSettings;
            _onRequestTestLock = onRequestTestLock;
            _melodyPlayer = melodyPlayer;
            _onRequestPreviewEyeCare = onRequestPreviewEyeCare;
            _onRequestTestSedentaryBreak = onRequestTestSedentaryBreak;
            _getWorkStatusSummary = getWorkStatusSummary;
            _getUpdateSnapshot = getUpdateSnapshot;
            _onRequestCheckUpdate = onRequestCheckUpdate;
            _onRequestStartOrApplyUpdate = onRequestStartOrApplyUpdate;
            _onRequestCancelUpdate = onRequestCancelUpdate;
            _onRequestSnoozeUpdate = onRequestSnoozeUpdate;
            _onRequestSkipUpdate = onRequestSkipUpdate;
            _syncHooks = syncHooks;
            _confirmEnableWorkGuard = confirmEnableWorkGuard;
            _currentVersionText = ResolveDisplayVersion();
            _baseSettings = (initialSettings != null ? initialSettings.Clone() : new AppSettings());

            SuspendLayout();

            Text = "SleepEnforcer — 全天候健康守護設定";
            Icon = windowIcon;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = ThemeTokens.BgMidnight;
            ForeColor = ThemeTokens.TextPrimary;
            Font = new Font(ThemeTokens.UiFontFamily, 9.2f, FontStyle.Regular);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(LogicalRootWidth, 956);

            _tabFontActive = new Font(ThemeTokens.UiFontFamily, 9.6f, FontStyle.Bold);
            _tabFontInactive = new Font(ThemeTokens.UiFontFamily, 9.2f, FontStyle.Regular);
            _toolTip = new ToolTip();

            BuildLayout();
            ResumeLayout(true);

            _dpiScale = CurrentAutoScaleDimensions.Width / 96f;
            if (_dpiScale <= 0f) _dpiScale = 1.0f;

            LoadFromSettings(_baseSettings);
            SelectTab(SettingsTab.Night);
            ReflowVerticalLayout();

            if (_getUpdateSnapshot != null)
            {
                ApplyUpdateSnapshot(_getUpdateSnapshot());
            }
            else
            {
                ApplyUpdateSnapshot(null);
            }

            if (_syncHooks != null && _syncHooks.GetStatusSnapshot != null)
            {
                ApplySyncStatus(_syncHooks.GetStatusSnapshot());
            }
            else
            {
                ApplySyncStatus(null);
            }

            if (_melodyPlayer != null)
            {
                _melodyPlayer.PlaybackStateChanged += OnMelodyPlaybackStateChanged;
                UpdatePreviewButtonState(_melodyPlayer.IsPlaying);
            }
            else
            {
                _btnPreviewMelody.Enabled = false;
            }

            _statusRefreshTimer = new Timer();
            _statusRefreshTimer.Interval = 1000;
            _statusRefreshTimer.Tick += OnStatusRefreshTick;
            _statusRefreshTimer.Start();
        }

        private static string ResolveDisplayVersion()
        {
            try
            {
                Version v = Assembly.GetExecutingAssembly().GetName().Version;
                if (v != null)
                {
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "v{0}.{1}.{2}",
                        Math.Max(0, v.Major),
                        Math.Max(0, v.Minor),
                        Math.Max(0, v.Build));
                }
            }
            catch
            {
            }
            return "v2.4.0";
        }

        public void SelectTab(bool workTab)
        {
            SelectTab(workTab ? SettingsTab.Work : SettingsTab.Night);
        }

        public void SelectTab(SettingsTab tab)
        {
            _activeTab = tab;
            bool isNight = (tab == SettingsTab.Night);
            bool isWork = (tab == SettingsTab.Work);
            bool isSync = (tab == SettingsTab.Sync);

            _panelNightTab.Visible = isNight;
            _panelWorkTab.Visible = isWork;
            _panelSyncTab.Visible = isSync;

            StyleTabButton(_btnTabNight, isNight, ThemeTokens.IceBlue);
            StyleTabButton(_btnTabWork, isWork, ThemeTokens.IceBlueLight);
            StyleTabButton(_btnTabSync, isSync, ThemeTokens.Lavender);

            UpdateWindowPreview();
            if (isSync && _syncHooks != null && _syncHooks.GetStatusSnapshot != null)
            {
                ApplySyncStatusUi(_syncHooks.GetStatusSnapshot());
            }
        }

        public void ForceClose()
        {
            StopMelodyPreview();
            _forceRealClose = true;
            Close();
        }

        public void RefreshFromSettings(AppSettings settings)
        {
            _baseSettings = (settings != null ? settings.Clone() : new AppSettings());
            LoadFromSettings(_baseSettings);
            UpdateWindowPreview();
            if (_melodyPlayer != null)
            {
                UpdatePreviewButtonState(_melodyPlayer.IsPlaying);
            }
        }

        public void UpdateBaseSettings(AppSettings settings)
        {
            if (settings != null)
            {
                _baseSettings = settings.Clone();
            }
        }

        private sealed class FontReferenceComparer : System.Collections.Generic.IEqualityComparer<Font>
        {
            public bool Equals(Font x, Font y)
            {
                return object.ReferenceEquals(x, y);
            }

            public int GetHashCode(Font obj)
            {
                return obj != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj) : 0;
            }
        }

        internal AppSettings BuildSettingsDraftForTest()
        {
            return BuildSettingsFromUi();
        }

        internal Control ContentRootInternal
        {
            get { return _contentRoot; }
        }

        internal string HeaderVersionTextInternal
        {
            get { return _pillHeaderVersion != null ? _pillHeaderVersion.Text : ""; }
        }

        internal string UpdateCardVersionTextInternal
        {
            get { return _lblAppVersionTag != null ? _lblAppVersionTag.Text : ""; }
        }

        internal Size FooterClientSizeInternal
        {
            get { return _footerBar != null ? _footerBar.ClientSize : Size.Empty; }
        }

        internal Rectangle SaveButtonBoundsInternal
        {
            get { return _btnSave != null ? _btnSave.Bounds : Rectangle.Empty; }
        }

        internal Rectangle MinimizeButtonBoundsInternal
        {
            get { return _btnMinimize != null ? _btnMinimize.Bounds : Rectangle.Empty; }
        }

        internal Rectangle SaveFeedbackBoundsInternal
        {
            get { return _lblSaveFeedback != null ? _lblSaveFeedback.Bounds : Rectangle.Empty; }
        }

        internal PillBadgeControl WindowRangePillInternal
        {
            get { return _pillWindowRange; }
        }

        internal PillBadgeControl WorkWindowPillInternal
        {
            get { return _pillWorkWindow; }
        }

        internal Font TabFontActiveInternal
        {
            get { return _tabFontActive; }
        }

        internal Font TabFontInactiveInternal
        {
            get { return _tabFontInactive; }
        }

        internal void ClickPresetForTest(SedentaryPreset preset)
        {
            ApplyPresetToUi(preset);
        }

        internal void SetWorkGuardEnabledForTest(bool enabled)
        {
            _chkSedentaryEnabled.Checked = enabled;
        }

        internal void SetEyeIntervalForTest(int minutes)
        {
            _nudEyeInterval.Value = minutes;
        }

        internal void TriggerSaveForTest()
        {
            OnSaveClick(this, EventArgs.Empty);
        }

        internal void ApplySimulatedDpiForOffscreenTest(float targetDpiScale, Rectangle workingArea)
        {
            float clamped = ThemeTokens.Clamp(targetDpiScale, 0.75f, 2.5f);
            float factor = clamped / _dpiScale;
            if (Math.Abs(factor - 1.0f) > 0.001f)
            {
                Scale(new SizeF(factor, factor));

                // Use reference equality (NOT Font.Equals value equality) so distinct Font instances
                // sharing identical (Family, Size, Style, Unit) are every single one scaled cleanly.
                FontReferenceComparer refComparer = new FontReferenceComparer();
                System.Collections.Generic.Dictionary<Font, Font> fontMap =
                    new System.Collections.Generic.Dictionary<Font, Font>(refComparer);
                System.Collections.Generic.HashSet<Font> scaledOutputs =
                    new System.Collections.Generic.HashSet<Font>(refComparer);

                ScaleFontsOnceRecursive(this, factor, fontMap, scaledOutputs);

                Font oldActive = _tabFontActive;
                if (oldActive != null)
                {
                    Font mappedActive;
                    if (!fontMap.TryGetValue(oldActive, out mappedActive))
                    {
                        mappedActive = new Font(
                            oldActive.FontFamily,
                            Math.Max(6f, oldActive.Size * factor),
                            oldActive.Style,
                            oldActive.Unit);
                    }
                    _tabFontActive = mappedActive;
                }

                Font oldInactive = _tabFontInactive;
                if (oldInactive != null)
                {
                    Font mappedInactive;
                    if (!fontMap.TryGetValue(oldInactive, out mappedInactive))
                    {
                        mappedInactive = new Font(
                            oldInactive.FontFamily,
                            Math.Max(6f, oldInactive.Size * factor),
                            oldInactive.Style,
                            oldInactive.Unit);
                    }
                    _tabFontInactive = mappedInactive;
                }

                _dpiScale = clamped;
                StyleTabButton(_btnTabNight, _activeTab == SettingsTab.Night, ThemeTokens.IceBlue);
                StyleTabButton(_btnTabWork, _activeTab == SettingsTab.Work, ThemeTokens.IceBlueLight);
                StyleTabButton(_btnTabSync, _activeTab == SettingsTab.Sync, ThemeTokens.Lavender);

                if (oldActive != null && !object.ReferenceEquals(oldActive, _tabFontActive))
                {
                    oldActive.Dispose();
                }
                if (oldInactive != null && !object.ReferenceEquals(oldInactive, _tabFontInactive))
                {
                    oldInactive.Dispose();
                }

                UpdateDarkComboBoxMetrics();
                RefreshQrBitmapIfNeeded();
            }
            ReflowVerticalLayout();
            ApplyWorkingAreaConstraint(workingArea, false);
            LayoutFooterControls();
            PerformLayout();
        }

        private static void ScaleFontsOnceRecursive(
            Control control,
            float factor,
            System.Collections.Generic.Dictionary<Font, Font> fontMap,
            System.Collections.Generic.HashSet<Font> scaledOutputs)
        {
            if (control == null) return;
            Font current = control.Font;
            if (current != null && !scaledOutputs.Contains(current))
            {
                Font scaled;
                if (!fontMap.TryGetValue(current, out scaled))
                {
                    float newSize = Math.Max(6f, current.Size * factor);
                    scaled = new Font(current.FontFamily, newSize, current.Style, current.Unit);
                    fontMap[current] = scaled;
                    scaledOutputs.Add(scaled);
                }
                control.Font = scaled;
            }
            foreach (Control child in control.Controls)
            {
                ScaleFontsOnceRecursive(child, factor, fontMap, scaledOutputs);
            }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            UpdateDpiScaleFromDevice();
            UpdateDarkComboBoxMetrics();
            ReflowVerticalLayout();
            EnsureFitsWithinWorkingArea();
        }

        private void UpdateDpiScaleFromDevice()
        {
            try
            {
                using (Graphics g = CreateGraphics())
                {
                    if (g.DpiX > 0f)
                    {
                        _dpiScale = g.DpiX / 96f;
                    }
                }
            }
            catch
            {
                _dpiScale = 1.0f;
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            StopMelodyPreview();

            if (!_forceRealClose && e.CloseReason == CloseReason.UserClosing)
            {
                // Keep daemon alive in the System Tray when the user clicks the X button.
                e.Cancel = true;
                Hide();
                return;
            }

            if (_melodyPlayer != null)
            {
                _melodyPlayer.PlaybackStateChanged -= OnMelodyPlaybackStateChanged;
            }

            if (_statusRefreshTimer != null)
            {
                _statusRefreshTimer.Stop();
                _statusRefreshTimer.Dispose();
                _statusRefreshTimer = null;
            }

            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _melodyPlayer != null)
            {
                _melodyPlayer.PlaybackStateChanged -= OnMelodyPlaybackStateChanged;
            }
            base.Dispose(disposing);
            if (disposing)
            {
                ClearQrImage();
                if (_tabFontActive != null)
                {
                    _tabFontActive.Dispose();
                    _tabFontActive = null;
                }
                if (_tabFontInactive != null)
                {
                    _tabFontInactive.Dispose();
                    _tabFontInactive = null;
                }
                if (_toolTip != null)
                {
                    _toolTip.Dispose();
                    _toolTip = null;
                }
            }
        }

        private void EnsureFitsWithinWorkingArea()
        {
            EnsureFitsWithinWorkingArea(true);
        }

        private void EnsureFitsWithinWorkingArea(bool recenter)
        {
            Rectangle workingArea = Screen.FromControl(this).WorkingArea;
            ApplyWorkingAreaConstraint(workingArea, recenter);
        }

        public void ApplyWorkingAreaConstraint(Rectangle workingArea)
        {
            ApplyWorkingAreaConstraint(workingArea, true);
        }

        private void ApplyWorkingAreaConstraint(Rectangle workingArea, bool recenter)
        {
            int autoScrollMarginW = _scrollHost != null ? _scrollHost.AutoScrollMargin.Width : 0;
            int autoScrollMarginH = _scrollHost != null ? _scrollHost.AutoScrollMargin.Height : 0;
            int nonClientHeight = Math.Max(0, Height - ClientSize.Height);
            int nonClientWidth = Math.Max(0, Width - ClientSize.Width);
            int idealHeight = _contentRoot.Height + autoScrollMarginH + _footerBar.Height + nonClientHeight;
            int maxAllowedHeight = Math.Max(420, (int)Math.Floor(workingArea.Height * 0.90));
            int scrollBarWidth = SystemInformation.VerticalScrollBarWidth + 4;
            bool needsScroll = idealHeight > maxAllowedHeight;

            int targetHeight = needsScroll ? maxAllowedHeight : idealHeight;
            int desiredWidth = _contentRoot.Width + autoScrollMarginW + nonClientWidth + (needsScroll ? scrollBarWidth : 0);
            int targetWidth = Math.Min(Math.Max(320, workingArea.Width - 24), desiredWidth);

            if (_scrollHost != null)
            {
                _scrollHost.AutoScrollPosition = Point.Empty;
                // Disable AutoScroll before resizing to prevent WinForms scrollbar hysteresis deadlocks.
                _scrollHost.AutoScroll = false;
            }

            Size = new Size(targetWidth, targetHeight);

            if (_scrollHost != null)
            {
                _scrollHost.AutoScroll = needsScroll;
                _scrollHost.PerformLayout();
            }

            CenterContentRootHorizontally();

            if (recenter)
            {
                int left = workingArea.Left + Math.Max(0, (workingArea.Width - Width) / 2);
                int top = workingArea.Top + Math.Max(0, (workingArea.Height - Height) / 2);
                Location = new Point(left, top);
            }
            else
            {
                int maxLeft = Math.Max(workingArea.Left, workingArea.Right - Width);
                int maxTop = Math.Max(workingArea.Top, workingArea.Bottom - Height);
                int clampedLeft = Math.Min(Math.Max(workingArea.Left, Left), maxLeft);
                int clampedTop = Math.Min(Math.Max(workingArea.Top, Top), maxTop);
                if (clampedLeft != Left || clampedTop != Top)
                {
                    Location = new Point(clampedLeft, clampedTop);
                }
            }
        }

        private void LayoutFooterControls()
        {
            if (_footerBar == null || _btnSave == null || _btnMinimize == null || _lblSaveFeedback == null)
            {
                return;
            }

            int padRight = Math.Max(10, (int)Math.Round(LogicalMargin * _dpiScale));
            int padLeft = padRight;
            int gap = Math.Max(6, (int)Math.Round(8 * _dpiScale));
            int top = Math.Max(4, (_footerBar.ClientSize.Height - _btnMinimize.Height) / 2);

            _btnMinimize.Location = new Point(Math.Max(padLeft, _footerBar.ClientSize.Width - padRight - _btnMinimize.Width), top);
            _btnSave.Location = new Point(Math.Max(padLeft, _btnMinimize.Left - gap - _btnSave.Width), top);

            int feedbackWidth = Math.Max(80, _btnSave.Left - padLeft - gap);
            _lblSaveFeedback.Location = new Point(padLeft, Math.Max(4, (_footerBar.ClientSize.Height - _lblSaveFeedback.Height) / 2));
            _lblSaveFeedback.Width = feedbackWidth;
        }

        private void CenterContentRootHorizontally()
        {
            if (_scrollHost == null || _contentRoot == null)
            {
                return;
            }
            int centeredX = Math.Max(0, (_scrollHost.ClientSize.Width - _contentRoot.Width) / 2);
            if (_contentRoot.Left != centeredX)
            {
                _contentRoot.Left = centeredX;
            }
            LayoutFooterControls();
        }

        private void ReflowVerticalLayout()
        {
            if (_scrollHost == null || _contentRoot == null || _btnTabNight == null
                || _panelNightTab == null || _panelWorkTab == null || _panelSyncTab == null || _cardAppUpdate == null)
            {
                return;
            }

            // Always reset scroll offset before shifting child Tops to avoid WinForms AutoScroll displacement.
            _scrollHost.AutoScrollPosition = Point.Empty;

            ReflowWorkTabLayout();

            int gap = Math.Max(4, (int)Math.Round(8.0 * _dpiScale));
            int y = _btnTabNight.Bottom + gap;

            if (_updateBannerPanel != null && _isUpdateBannerVisible)
            {
                _updateBannerPanel.Top = y;
                y = _updateBannerPanel.Bottom + gap;
            }

            _panelNightTab.Top = y;
            _panelWorkTab.Top = y;
            _panelSyncTab.Top = y;
            y = _panelNightTab.Bottom + gap;

            _cardAppUpdate.Top = y;
            y = _cardAppUpdate.Bottom + gap;

            _contentRoot.Height = y;
            CenterContentRootHorizontally();
        }

        private void BuildLayout()
        {
            int margin = LogicalMargin;
            int rootWidth = LogicalRootWidth;
            int cardWidth = LogicalCardWidth;

            // Scrollable body host + fixed bottom footer bar
            _scrollHost = new Panel();
            _scrollHost.Dock = DockStyle.Fill;
            _scrollHost.AutoScroll = true;
            _scrollHost.AutoScrollMargin = Size.Empty;
            _scrollHost.BackColor = ThemeTokens.BgMidnight;
            _scrollHost.Resize += delegate { CenterContentRootHorizontally(); };

            _contentRoot = new Panel();
            _contentRoot.BackColor = ThemeTokens.BgMidnight;
            _contentRoot.Location = new Point(0, 0);
            _contentRoot.Size = new Size(rootWidth, 904);
            _scrollHost.Controls.Add(_contentRoot);

            _footerBar = new Panel();
            _footerBar.Dock = DockStyle.Bottom;
            _footerBar.Height = LogicalFooterHeight;
            _footerBar.BackColor = ThemeTokens.BgMidnight;

            Panel footerDivider = new Panel();
            footerDivider.Dock = DockStyle.Top;
            footerDivider.Height = 1;
            footerDivider.BackColor = ThemeTokens.Divider;
            _footerBar.Controls.Add(footerDivider);

            // Add Fill host FIRST and Bottom footer SECOND so Bottom docks first along window edge.
            Controls.Add(_scrollHost);
            Controls.Add(_footerBar);

            // Header (y = 12..98)
            _pillBrand = new PillBadgeControl();
            _pillBrand.ApplyTone(PillTone.Info, "SLEEPENFORCER", true);
            _pillBrand.Font = new Font(ThemeTokens.MonoFontFamily, 8.2f, FontStyle.Bold);
            _pillBrand.Size = new Size(134, 22);
            _pillBrand.Location = new Point(margin, 12);
            _contentRoot.Controls.Add(_pillBrand);

            _pillHeaderVersion = new PillBadgeControl();
            _pillHeaderVersion.ApplyTone(PillTone.Neutral, _currentVersionText, false);
            _pillHeaderVersion.CenterAlign = true;
            _pillHeaderVersion.Font = new Font(ThemeTokens.MonoFontFamily, 8.5f, FontStyle.Bold);
            _pillHeaderVersion.Size = new Size(74, 22);
            _pillHeaderVersion.Location = new Point(margin + cardWidth - 74, 12);
            _contentRoot.Controls.Add(_pillHeaderVersion);

            Label lblTitle = new Label();
            lblTitle.Text = "SleepEnforcer 全天候健康守護";
            lblTitle.Font = new Font(ThemeTokens.UiFontFamily, 14f, FontStyle.Bold);
            lblTitle.ForeColor = ThemeTokens.TextPrimary;
            lblTitle.BackColor = ThemeTokens.BgMidnight;
            lblTitle.AutoSize = true;
            lblTitle.Location = new Point(margin, 38);
            _contentRoot.Controls.Add(lblTitle);

            _statusPill = new PillBadgeControl();
            _statusPill.ApplyTone(PillTone.Active, "夜間守護待命中", true);
            _statusPill.Font = new Font(ThemeTokens.UiFontFamily, 8.8f, FontStyle.Bold);
            _statusPill.Size = new Size(cardWidth, 26);
            _statusPill.Location = new Point(margin, 70);
            _contentRoot.Controls.Add(_statusPill);

            // 3-Tab Segmented Bar (y = 104..142, w=178, gap=5, h=38)
            int tabY = 104;
            _btnTabNight = CreateTabButton("☾ 夜間守護", margin, tabY, LogicalTabBtnWidth, LogicalTabBtnHeight);
            _btnTabNight.Click += delegate { SelectTab(SettingsTab.Night); };
            _contentRoot.Controls.Add(_btnTabNight);

            _btnTabWork = CreateTabButton("☀ 久坐護眼", margin + LogicalTabBtnWidth + LogicalTabBtnGap, tabY, LogicalTabBtnWidth, LogicalTabBtnHeight);
            _btnTabWork.Click += delegate { SelectTab(SettingsTab.Work); };
            _contentRoot.Controls.Add(_btnTabWork);

            _btnTabSync = CreateTabButton("⇄ 裝置同步", margin + (LogicalTabBtnWidth + LogicalTabBtnGap) * 2, tabY, LogicalTabBtnWidth, LogicalTabBtnHeight);
            _btnTabSync.Click += delegate { SelectTab(SettingsTab.Sync); };
            _contentRoot.Controls.Add(_btnTabSync);

            // Dynamic Update Banner (y = 150, h = 74; hidden when no update available)
            BuildUpdateBanner(margin, 150, cardWidth);
            _contentRoot.Controls.Add(_updateBannerPanel);

            // Tab Content Containers (height = 650; Top positioned dynamically by ReflowVerticalLayout)
            _panelNightTab = CreateTabContainer(margin, 150, cardWidth, LogicalTabHeight, true);
            _panelWorkTab = CreateTabContainer(margin, 150, cardWidth, LogicalTabHeight, false);
            _panelSyncTab = CreateTabContainer(margin, 150, cardWidth, LogicalTabHeight, false);
            _contentRoot.Controls.Add(_panelNightTab);
            _contentRoot.Controls.Add(_panelWorkTab);
            _contentRoot.Controls.Add(_panelSyncTab);

            BuildNightTabContent(_panelNightTab, cardWidth);
            BuildWorkTabContent(_panelWorkTab, cardWidth);
            BuildSyncTabContent(_panelSyncTab, cardWidth);

            // Shared App Update Card (height = 88; positioned below active tab by ReflowVerticalLayout)
            BuildAppUpdateCard(margin, 808, cardWidth);
            _contentRoot.Controls.Add(_cardAppUpdate);

            // Fixed Bottom Footer Bar (always visible without scrolling)
            _lblSaveFeedback = new Label();
            _lblSaveFeedback.Text = "關閉視窗將縮小至右下角系統匣背景守護";
            _lblSaveFeedback.Font = new Font(ThemeTokens.UiFontFamily, 8.4f, FontStyle.Regular);
            _lblSaveFeedback.ForeColor = ThemeTokens.TextMuted;
            _lblSaveFeedback.BackColor = ThemeTokens.BgMidnight;
            _lblSaveFeedback.AutoSize = false;
            _lblSaveFeedback.Size = new Size(292, 34);
            _lblSaveFeedback.TextAlign = ContentAlignment.MiddleLeft;
            _lblSaveFeedback.Location = new Point(margin, 9);
            _footerBar.Controls.Add(_lblSaveFeedback);

            // Keep footer buttons unanchored and positioned explicitly inside LayoutFooterControls()
            // so panel width changes at startup or high DPI never push them off the right edge.
            _btnSave = CreatePrimaryButton("儲存設定", 318, 9, 114, 34);
            _btnSave.Click += OnSaveClick;
            _footerBar.Controls.Add(_btnSave);

            _btnMinimize = CreateSecondaryButton("縮小至系統匣", 440, 9, 122, 34);
            _btnMinimize.Font = new Font(ThemeTokens.UiFontFamily, 9.0f, FontStyle.Regular);
            _btnMinimize.Click += delegate
            {
                StopMelodyPreview();
                Hide();
            };
            _footerBar.Controls.Add(_btnMinimize);
            _footerBar.Resize += delegate { LayoutFooterControls(); };
            LayoutFooterControls();
        }

        private static Panel CreateTabContainer(int x, int y, int width, int height, bool visible)
        {
            Panel p = new Panel();
            p.BackColor = ThemeTokens.BgMidnight;
            p.Location = new Point(x, y);
            p.Size = new Size(width, height);
            p.Visible = visible;
            return p;
        }

        private void BuildUpdateBanner(int x, int y, int cardWidth)
        {
            _updateBannerPanel = new RoundedCardPanel();
            _updateBannerPanel.FillColor = ThemeTokens.CardElevated;
            _updateBannerPanel.BorderColor = ThemeTokens.CardBorderAccent;
            _updateBannerPanel.AccentStripeColor = ThemeTokens.IceBlue;
            _updateBannerPanel.AccentStripeWidth = 4;
            _updateBannerPanel.CornerRadius = 10;
            _updateBannerPanel.Location = new Point(x, y);
            _updateBannerPanel.Size = new Size(cardWidth, LogicalUpdateBannerHeight);
            _isUpdateBannerVisible = false;
            _updateBannerPanel.Visible = false;

            _lblUpdateBannerTitle = new Label();
            _lblUpdateBannerTitle.Text = "★ 發現新版本";
            _lblUpdateBannerTitle.Font = new Font(ThemeTokens.UiFontFamily, 9.5f, FontStyle.Bold);
            _lblUpdateBannerTitle.ForeColor = ThemeTokens.IceBlueLight;
            _lblUpdateBannerTitle.BackColor = ThemeTokens.CardElevated;
            _lblUpdateBannerTitle.AutoSize = false;
            _lblUpdateBannerTitle.Size = new Size(406, 22);
            _lblUpdateBannerTitle.Location = new Point(14, 8);
            _updateBannerPanel.Controls.Add(_lblUpdateBannerTitle);

            _btnViewReleaseNotes = new RoundedButton();
            _btnViewReleaseNotes.Text = "更新說明";
            _btnViewReleaseNotes.FillColor = ThemeTokens.CardElevated;
            _btnViewReleaseNotes.HoverColor = ThemeTokens.SecondaryBtnHover;
            _btnViewReleaseNotes.BorderColor = Color.Empty;
            _btnViewReleaseNotes.BorderWidth = 0f;
            _btnViewReleaseNotes.IsUnderlineLink = true;
            _btnViewReleaseNotes.ForeColor = ThemeTokens.IceBlueLight;
            _btnViewReleaseNotes.Font = new Font(ThemeTokens.UiFontFamily, 8.5f, FontStyle.Underline);
            _btnViewReleaseNotes.Size = new Size(88, 22);
            _btnViewReleaseNotes.Location = new Point(cardWidth - 100, 6);
            _btnViewReleaseNotes.Click += OnViewReleaseNotesClick;
            _updateBannerPanel.Controls.Add(_btnViewReleaseNotes);

            _lblUpdateBannerSummary = new Label();
            _lblUpdateBannerSummary.Text = "";
            _lblUpdateBannerSummary.Font = new Font(ThemeTokens.UiFontFamily, 8.4f, FontStyle.Regular);
            _lblUpdateBannerSummary.ForeColor = ThemeTokens.TextSecondary;
            _lblUpdateBannerSummary.BackColor = ThemeTokens.CardElevated;
            _lblUpdateBannerSummary.AutoSize = false;
            _lblUpdateBannerSummary.AutoEllipsis = true;
            _lblUpdateBannerSummary.Size = new Size(268, 36);
            _lblUpdateBannerSummary.Location = new Point(14, 32);
            _updateBannerPanel.Controls.Add(_lblUpdateBannerSummary);

            _btnBannerUpdateNow = CreatePrimaryButton("立即更新", 288, 34, 82, 28);
            _btnBannerUpdateNow.Font = new Font(ThemeTokens.UiFontFamily, 8.5f, FontStyle.Bold);
            _btnBannerUpdateNow.Click += OnBannerUpdateNowClick;
            _updateBannerPanel.Controls.Add(_btnBannerUpdateNow);

            _btnBannerSnooze = CreateSmallButton("稍後提醒", 376, 34, 76, 28);
            _btnBannerSnooze.Click += OnBannerSnoozeClick;
            _updateBannerPanel.Controls.Add(_btnBannerSnooze);

            _btnBannerSkip = CreateSmallButton("略過此版", 458, 34, 74, 28);
            _btnBannerSkip.Click += OnBannerSkipClick;
            _updateBannerPanel.Controls.Add(_btnBannerSkip);
        }

        private void BuildAppUpdateCard(int x, int y, int cardWidth)
        {
            _cardAppUpdate = CreateCard(x, y, cardWidth, LogicalUpdateCardHeight, false);

            Label lblTitle = CreateSectionTitle("版本與更新", 14, 12, ThemeTokens.CardSurface);
            _cardAppUpdate.Controls.Add(lblTitle);

            _lblAppVersionTag = new PillBadgeControl();
            _lblAppVersionTag.ApplyTone(PillTone.Info, _currentVersionText, false);
            _lblAppVersionTag.CenterAlign = true;
            _lblAppVersionTag.Font = new Font(ThemeTokens.MonoFontFamily, 8.3f, FontStyle.Bold);
            _lblAppVersionTag.Size = new Size(68, 21);
            _lblAppVersionTag.Location = new Point(108, 12);
            _cardAppUpdate.Controls.Add(_lblAppVersionTag);

            _chkAutoCheckUpdates = new CheckBox();
            _chkAutoCheckUpdates.Text = "自動檢查更新";
            _chkAutoCheckUpdates.AutoSize = true;
            _chkAutoCheckUpdates.ForeColor = ThemeTokens.TextPrimary;
            _chkAutoCheckUpdates.BackColor = ThemeTokens.CardSurface;
            _chkAutoCheckUpdates.Location = new Point(196, 12);
            _chkAutoCheckUpdates.CheckedChanged += delegate { ClearSaveFeedback(); };
            _cardAppUpdate.Controls.Add(_chkAutoCheckUpdates);

            _btnCheckUpdate = CreateSmallButton("↻ 檢查更新", cardWidth - 140, 9, 126, 28);
            _btnCheckUpdate.Font = new Font(ThemeTokens.UiFontFamily, 8.8f, FontStyle.Bold);
            _btnCheckUpdate.Click += OnCheckUpdateClick;
            _cardAppUpdate.Controls.Add(_btnCheckUpdate);

            int rowWidth = cardWidth - 28; // 516

            // Row 2A: Status + optional contextual button
            _panelUpdateStatusRow = new Panel();
            _panelUpdateStatusRow.BackColor = ThemeTokens.CardSurface;
            _panelUpdateStatusRow.Location = new Point(14, 44);
            _panelUpdateStatusRow.Size = new Size(rowWidth, 36);
            _cardAppUpdate.Controls.Add(_panelUpdateStatusRow);

            _lblUpdateStatus = new Label();
            _lblUpdateStatus.Text = "目前版本：" + _currentVersionText;
            _lblUpdateStatus.Font = new Font(ThemeTokens.UiFontFamily, 8.5f, FontStyle.Regular);
            _lblUpdateStatus.ForeColor = ThemeTokens.TextSecondary;
            _lblUpdateStatus.BackColor = ThemeTokens.CardSurface;
            _lblUpdateStatus.AutoSize = false;
            _lblUpdateStatus.AutoEllipsis = true;
            _lblUpdateStatus.Size = new Size(rowWidth, 34);
            _lblUpdateStatus.Location = new Point(0, 1);
            _lblUpdateStatus.TextAlign = ContentAlignment.MiddleLeft;
            _panelUpdateStatusRow.Controls.Add(_lblUpdateStatus);

            _btnUpdateAction = CreateSecondaryButton("網頁查看", rowWidth - 118, 4, 118, 28);
            _btnUpdateAction.Font = new Font(ThemeTokens.UiFontFamily, 8.5f, FontStyle.Bold);
            _btnUpdateAction.Visible = false;
            _btnUpdateAction.Click += OnUpdateActionClick;
            _panelUpdateStatusRow.Controls.Add(_btnUpdateAction);

            // Row 2B: Dark rounded progress track + MB text + cancel button
            _panelUpdateProgressRow = new Panel();
            _panelUpdateProgressRow.BackColor = ThemeTokens.CardSurface;
            _panelUpdateProgressRow.Location = new Point(14, 48);
            _panelUpdateProgressRow.Size = new Size(rowWidth, 28);
            _panelUpdateProgressRow.Visible = false;
            _cardAppUpdate.Controls.Add(_panelUpdateProgressRow);

            _progressTrack = new RoundedCardPanel();
            _progressTrack.FillColor = ThemeTokens.InputSurface;
            _progressTrack.BorderColor = ThemeTokens.CardBorder;
            _progressTrack.CornerRadius = 6;
            _progressTrack.Location = new Point(0, 7);
            _progressTrack.Size = new Size(288, 14);
            _panelUpdateProgressRow.Controls.Add(_progressTrack);

            _progressFill = new Panel();
            _progressFill.BackColor = ThemeTokens.IceBlue;
            _progressFill.Location = new Point(1, 1);
            _progressFill.Size = new Size(0, 12);
            _progressTrack.Controls.Add(_progressFill);

            _lblDownloadProgress = new Label();
            _lblDownloadProgress.Text = "0% (0.00/0.00 MB)";
            _lblDownloadProgress.Font = new Font(ThemeTokens.MonoFontFamily, 8.4f, FontStyle.Regular);
            _lblDownloadProgress.ForeColor = ThemeTokens.IceBlueLight;
            _lblDownloadProgress.BackColor = ThemeTokens.CardSurface;
            _lblDownloadProgress.AutoSize = false;
            _lblDownloadProgress.Size = new Size(138, 22);
            _lblDownloadProgress.Location = new Point(296, 3);
            _lblDownloadProgress.TextAlign = ContentAlignment.MiddleLeft;
            _panelUpdateProgressRow.Controls.Add(_lblDownloadProgress);

            _btnCancelUpdate = CreateSmallButton("取消", rowWidth - 74, 1, 74, 26);
            _btnCancelUpdate.Click += OnCancelUpdateClick;
            _panelUpdateProgressRow.Controls.Add(_btnCancelUpdate);
        }

        private void BuildNightTabContent(Panel container, int cardWidth)
        {
            // Card 1: Schedule settings (y = 0, h = 210)
            RoundedCardPanel cardSchedule = CreateCard(0, 0, cardWidth, 210, false);
            container.Controls.Add(cardSchedule);

            cardSchedule.Controls.Add(CreateSectionTitle("1. 睡眠鎖定排程", 14, 12, ThemeTokens.CardSurface));

            _chkScheduleEnabled = CreateStyledCheckBox("啟用每日強制睡眠排程", 336, 12, ThemeTokens.CardSurface);
            _chkScheduleEnabled.CheckedChanged += delegate { UpdateWindowPreview(); ClearSaveFeedback(); };
            cardSchedule.Controls.Add(_chkScheduleEnabled);

            cardSchedule.Controls.Add(CreateBodyLabel("開始鎖定時間：", 14, 48, ThemeTokens.CardSurface));

            _dtpStartTime = new DateTimePicker();
            _dtpStartTime.Format = DateTimePickerFormat.Custom;
            _dtpStartTime.CustomFormat = "HH:mm";
            _dtpStartTime.ShowUpDown = true;
            _dtpStartTime.Width = 86;
            _dtpStartTime.Location = new Point(116, 44);
            _dtpStartTime.Font = new Font(ThemeTokens.MonoFontFamily, 10.5f, FontStyle.Bold);
            _dtpStartTime.ValueChanged += delegate { UpdateWindowPreview(); ClearSaveFeedback(); };
            cardSchedule.Controls.Add(_dtpStartTime);

            cardSchedule.Controls.Add(CreateBodyLabel("持續：", 214, 48, ThemeTokens.CardSurface));

            _nudDuration = new NumericUpDown();
            _nudDuration.Minimum = AppSettings.MinDurationMinutes;
            _nudDuration.Maximum = AppSettings.MaxDurationMinutes;
            _nudDuration.Increment = 5;
            _nudDuration.Width = 72;
            _nudDuration.Location = new Point(260, 44);
            _nudDuration.Font = new Font(ThemeTokens.MonoFontFamily, 10.5f, FontStyle.Bold);
            _nudDuration.BackColor = ThemeTokens.InputSurface;
            _nudDuration.ForeColor = ThemeTokens.TextPrimary;
            _nudDuration.ValueChanged += delegate { UpdateWindowPreview(); ClearSaveFeedback(); };
            cardSchedule.Controls.Add(_nudDuration);

            cardSchedule.Controls.Add(CreateBodyLabel("分鐘", 338, 48, ThemeTokens.CardSurface));

            _pillWindowRange = new PillBadgeControl();
            _pillWindowRange.ApplyTone(PillTone.Info, "01:30 – 02:30", false);
            _pillWindowRange.CenterAlign = true;
            _pillWindowRange.Font = new Font(ThemeTokens.MonoFontFamily, 8.6f, FontStyle.Bold);
            _pillWindowRange.ForeColor = ThemeTokens.IceBlueLight;
            _pillWindowRange.Size = new Size(146, 26);
            _pillWindowRange.Location = new Point(cardWidth - 160, 44);
            cardSchedule.Controls.Add(_pillWindowRange);

            cardSchedule.Controls.Add(CreateBodyLabel("快速選擇：", 14, 86, ThemeTokens.CardSurface));

            int[] presets = new int[] { 30, 60, 90, 120 };
            for (int i = 0; i < presets.Length; i++)
            {
                int minutes = presets[i];
                RoundedButton btnPreset = CreateSmallButton(minutes + " 分", 122 + (i * 68), 81, 60, 26);
                btnPreset.Font = new Font(ThemeTokens.MonoFontFamily, 8.4f, FontStyle.Bold);
                btnPreset.Click += delegate
                {
                    _nudDuration.Value = minutes;
                    UpdateWindowPreview();
                    ClearSaveFeedback();
                };
                cardSchedule.Controls.Add(btnPreset);
            }

            cardSchedule.Controls.Add(CreateBodyLabel("啟用星期：", 14, 122, ThemeTokens.CardSurface));

            for (int i = 0; i < DayDisplayOrder.Length; i++)
            {
                int dayIndex = DayDisplayOrder[i];
                CheckBox chk = CreateStyledCheckBox(DayLabels[dayIndex], 102 + (i * 44), 120, ThemeTokens.CardSurface);
                chk.CheckedChanged += delegate { UpdateWindowPreview(); ClearSaveFeedback(); };
                _dayCheckBoxes[dayIndex] = chk;
                cardSchedule.Controls.Add(chk);
            }

            RoundedButton btnAllDays = CreateSmallButton("每天", 418, 117, 52, 26);
            btnAllDays.Click += delegate
            {
                for (int d = 0; d < 7; d++) _dayCheckBoxes[d].Checked = true;
            };
            cardSchedule.Controls.Add(btnAllDays);

            RoundedButton btnWeekdays = CreateSmallButton("平日", 476, 117, 52, 26);
            btnWeekdays.Click += delegate
            {
                for (int d = 0; d < 7; d++) _dayCheckBoxes[d].Checked = (d >= 1 && d <= 5);
            };
            cardSchedule.Controls.Add(btnWeekdays);

            RoundedCardPanel nightCallout = CreateCalloutCard(14, 154, cardWidth - 28, 44, ThemeTokens.IceBlue);
            cardSchedule.Controls.Add(nightCallout);

            _lblWindowPreview = new Label();
            _lblWindowPreview.Font = new Font(ThemeTokens.UiFontFamily, 8.6f, FontStyle.Bold);
            _lblWindowPreview.ForeColor = ThemeTokens.IceBlueLight;
            _lblWindowPreview.BackColor = ThemeTokens.CalloutBg;
            _lblWindowPreview.AutoSize = false;
            _lblWindowPreview.Size = new Size(cardWidth - 52, 18);
            _lblWindowPreview.Location = new Point(12, 5);
            nightCallout.Controls.Add(_lblWindowPreview);

            Label lblDayHint = new Label();
            lblDayHint.Text = "註：若鎖定時間為凌晨 01:30，請依實際凌晨所屬星期勾選（預設每天啟用）。";
            lblDayHint.Font = new Font(ThemeTokens.UiFontFamily, 8.0f, FontStyle.Regular);
            lblDayHint.ForeColor = ThemeTokens.TextSecondary;
            lblDayHint.BackColor = ThemeTokens.CalloutBg;
            lblDayHint.AutoSize = false;
            lblDayHint.Size = new Size(cardWidth - 52, 17);
            lblDayHint.Location = new Point(12, 23);
            nightCallout.Controls.Add(lblDayHint);

            // Card 2: Reminders, Bedtime Melody & Protections (y = 220, h = 294)
            RoundedCardPanel cardOptions = CreateCard(0, 220, cardWidth, 294, false);
            container.Controls.Add(cardOptions);

            cardOptions.Controls.Add(CreateSectionTitle("2. 提醒、舒眠音樂與防繞過保護", 14, 12, ThemeTokens.CardSurface));

            cardOptions.Controls.Add(CreateBodyLabel("睡前預警時機：", 14, 44, ThemeTokens.CardSurface));

            _cmbPreWarning = CreateDarkComboBox(124, 40, 404);
            _cmbPreWarning.Items.Add("關閉睡前提醒");
            _cmbPreWarning.Items.Add("鎖定前 5 分鐘與 1 分鐘（推薦）");
            _cmbPreWarning.Items.Add("鎖定前 10 分鐘與 1 分鐘");
            _cmbPreWarning.Items.Add("鎖定前 15 分鐘與 1 分鐘");
            _cmbPreWarning.SelectedIndexChanged += delegate { ClearSaveFeedback(); };
            cardOptions.Controls.Add(_cmbPreWarning);

            cardOptions.Controls.Add(CreateBodyLabel("睡前提醒方式：", 14, 78, ThemeTokens.CardSurface));

            _cmbReminderMode = CreateDarkComboBox(124, 74, 404);
            _cmbReminderMode.Items.Add("僅播放舒眠音樂（不彈畫面通知，預設）");
            _cmbReminderMode.Items.Add("舒眠音樂 ＋ 畫面通知");
            _cmbReminderMode.Items.Add("僅畫面通知");
            _cmbReminderMode.SelectedIndexChanged += delegate { ClearSaveFeedback(); };
            cardOptions.Controls.Add(_cmbReminderMode);

            cardOptions.Controls.Add(CreateBodyLabel("舒眠音樂音量：", 14, 116, ThemeTokens.CardSurface));

            _trkMusicVolume = new TrackBar();
            _trkMusicVolume.AutoSize = false;
            _trkMusicVolume.Minimum = AppSettings.MinMusicVolumePercent;
            _trkMusicVolume.Maximum = AppSettings.MaxMusicVolumePercent;
            _trkMusicVolume.TickFrequency = 10;
            _trkMusicVolume.SmallChange = 5;
            _trkMusicVolume.LargeChange = 10;
            _trkMusicVolume.TickStyle = TickStyle.BottomRight;
            _trkMusicVolume.BackColor = ThemeTokens.CardSurface;
            _trkMusicVolume.Size = new Size(204, 34);
            _trkMusicVolume.Location = new Point(120, 110);
            _trkMusicVolume.ValueChanged += delegate
            {
                _lblMusicVolumeValue.Text = _trkMusicVolume.Value + "%";
                ClearSaveFeedback();
            };
            cardOptions.Controls.Add(_trkMusicVolume);

            _lblMusicVolumeValue = new Label();
            _lblMusicVolumeValue.Text = AppSettings.DefaultMusicVolumePercent + "%";
            _lblMusicVolumeValue.Font = new Font(ThemeTokens.MonoFontFamily, 10f, FontStyle.Bold);
            _lblMusicVolumeValue.ForeColor = ThemeTokens.IceBlueLight;
            _lblMusicVolumeValue.BackColor = ThemeTokens.CardSurface;
            _lblMusicVolumeValue.AutoSize = false;
            _lblMusicVolumeValue.TextAlign = ContentAlignment.MiddleRight;
            _lblMusicVolumeValue.Size = new Size(48, 22);
            _lblMusicVolumeValue.Location = new Point(328, 115);
            cardOptions.Controls.Add(_lblMusicVolumeValue);

            _btnPreviewMelody = CreateSecondaryButton("♪ 試聽舒眠音樂", 384, 110, 144, 30);
            _btnPreviewMelody.Font = new Font(ThemeTokens.UiFontFamily, 8.8f, FontStyle.Bold);
            _btnPreviewMelody.Click += OnPreviewMelodyClick;
            cardOptions.Controls.Add(_btnPreviewMelody);

            cardOptions.Controls.Add(CreateBodyLabel("霸屏顯示標語：", 14, 156, ThemeTokens.CardSurface));

            _txtReminderMessage = new TextBox();
            _txtReminderMessage.MaxLength = 40;
            _txtReminderMessage.Width = 404;
            _txtReminderMessage.Location = new Point(124, 152);
            _txtReminderMessage.BackColor = ThemeTokens.InputSurface;
            _txtReminderMessage.ForeColor = ThemeTokens.TextPrimary;
            _txtReminderMessage.BorderStyle = BorderStyle.FixedSingle;
            _txtReminderMessage.TextChanged += delegate { ClearSaveFeedback(); };
            cardOptions.Controls.Add(_txtReminderMessage);

            _chkAutoMuteOnLock = CreateStyledCheckBox("鎖定時自動靜音系統主音量，結束後自動恢復原狀態", 14, 194, ThemeTokens.CardSurface);
            _chkAutoMuteOnLock.CheckedChanged += delegate { ClearSaveFeedback(); };
            cardOptions.Controls.Add(_chkAutoMuteOnLock);

            _chkAutoStart = CreateStyledCheckBox("開機自動啟動（僅本機，重開機若仍在鎖定時段內會立即接續鎖定）", 14, 225, ThemeTokens.CardSurface);
            _chkAutoStart.CheckedChanged += delegate { ClearSaveFeedback(); };
            cardOptions.Controls.Add(_chkAutoStart);

            _chkBlockControllers = CreateStyledCheckBox("鎖定時自動關閉手把桌面對應程式（僅本機，如 Steam、DS4Windows）", 14, 256, ThemeTokens.CardSurface);
            _chkBlockControllers.CheckedChanged += delegate { ClearSaveFeedback(); };
            cardOptions.Controls.Add(_chkBlockControllers);

            // Card 3: Instant Safe Night Test Mode (y = 524, h = 122)
            RoundedCardPanel cardTest = CreateCard(0, 524, cardWidth, 122, true);
            container.Controls.Add(cardTest);

            cardTest.Controls.Add(CreateSectionTitle("3. 立即測試睡眠霸屏（無需等待半夜）", 14, 12, ThemeTokens.CardElevated));

            PillBadgeControl pillSafeCap = new PillBadgeControl();
            pillSafeCap.ApplyTone(PillTone.Warn, "安全上限 60 秒", false);
            pillSafeCap.CenterAlign = true;
            pillSafeCap.Font = new Font(ThemeTokens.UiFontFamily, 8.0f, FontStyle.Bold);
            pillSafeCap.Size = new Size(106, 22);
            pillSafeCap.Location = new Point(cardWidth - 120, 10);
            cardTest.Controls.Add(pillSafeCap);

            Label lblTestDesc = new Label();
            lblTestDesc.Text = "驗證多螢幕黑屏覆蓋、游標釘選與鍵盤攔截；若已開啟自動靜音，將一併驗證靜音與倒數結束恢復原音量（不會關閉 Steam）。";
            lblTestDesc.Font = new Font(ThemeTokens.UiFontFamily, 8.4f, FontStyle.Regular);
            lblTestDesc.ForeColor = ThemeTokens.TextSecondary;
            lblTestDesc.BackColor = ThemeTokens.CardElevated;
            lblTestDesc.AutoSize = false;
            lblTestDesc.Size = new Size(cardWidth - 28, 36);
            lblTestDesc.Location = new Point(14, 38);
            cardTest.Controls.Add(lblTestDesc);

            cardTest.Controls.Add(CreateBodyLabel("測試秒數：", 14, 84, ThemeTokens.CardElevated));

            _cmbTestSeconds = CreateDarkComboBox(92, 80, 148);
            _cmbTestSeconds.Items.Add("10 秒");
            _cmbTestSeconds.Items.Add("15 秒（推薦）");
            _cmbTestSeconds.Items.Add("30 秒");
            _cmbTestSeconds.SelectedIndex = 1;
            cardTest.Controls.Add(_cmbTestSeconds);

            _btnRunTest = CreateAmberButton("▶ 立即測試霸屏", 358, 77, 170, 32);
            _btnRunTest.Click += OnRunTestClick;
            cardTest.Controls.Add(_btnRunTest);
        }

        private void ReflowWorkTabLayout()
        {
            if (_panelWorkTab == null || _workDisabledBanner == null || _cardWorkWindow == null
                || _cardWorkRhythm == null || _cardWorkTest == null)
            {
                return;
            }

            int bannerGap = Math.Max(4, (int)Math.Round(6.0 * _dpiScale));
            int cardGap = Math.Max(4, (int)Math.Round(8.0 * _dpiScale));
            int y = 0;

            if (_isWorkDisabledBannerVisible)
            {
                _workDisabledBanner.Top = y;
                y = _workDisabledBanner.Bottom + bannerGap;
            }

            _cardWorkWindow.Top = y;
            y = _cardWorkWindow.Bottom + cardGap;

            _cardWorkRhythm.Top = y;
            y = _cardWorkRhythm.Bottom + cardGap;

            _cardWorkTest.Top = y;

            int baseHeight = (int)Math.Round(LogicalTabHeight * _dpiScale);
            int neededHeight = _cardWorkTest.Bottom + Math.Max(4, (int)Math.Round(8.0 * _dpiScale));
            _panelWorkTab.Height = Math.Max(baseHeight, neededHeight);
        }

        private void MarkWorkParamsDirtyIfDisabled()
        {
            if (!_isLoadingSettings && _chkSedentaryEnabled != null && !_chkSedentaryEnabled.Checked)
            {
                _workParamsDirtyWhileDisabled = true;
            }
        }

        private void UpdateWorkDisabledBannerState()
        {
            if (_workDisabledBanner == null || _chkSedentaryEnabled == null)
            {
                return;
            }

            bool show = !_chkSedentaryEnabled.Checked;
            if (_isWorkDisabledBannerVisible == show && _workDisabledBanner.Visible == show)
            {
                return;
            }

            _isWorkDisabledBannerVisible = show;
            _workDisabledBanner.Visible = show;
            ReflowWorkTabLayout();
        }

        private void BuildWorkTabContent(Panel container, int cardWidth)
        {
            // Amber warning banner shown at top of Tab 2 while SedentaryGuardEnabled == false
            _workDisabledBanner = new RoundedCardPanel();
            _workDisabledBanner.FillColor = ThemeTokens.PillWarnBg;
            _workDisabledBanner.BorderColor = ThemeTokens.PillWarnBorder;
            _workDisabledBanner.AccentStripeColor = ThemeTokens.PillWarnText;
            _workDisabledBanner.AccentStripeWidth = 4;
            _workDisabledBanner.CornerRadius = 9;
            _workDisabledBanner.Location = new Point(0, 0);
            _workDisabledBanner.Size = new Size(cardWidth, 34);
            _workDisabledBanner.Visible = false;
            _isWorkDisabledBannerVisible = false;
            container.Controls.Add(_workDisabledBanner);

            Label lblDisabledBanner = new Label();
            lblDisabledBanner.Text = "● 目前為關閉狀態（不會觸發護眼提醒與久坐霸屏）";
            lblDisabledBanner.Font = new Font(ThemeTokens.UiFontFamily, 8.6f, FontStyle.Bold);
            lblDisabledBanner.ForeColor = ThemeTokens.PillWarnText;
            lblDisabledBanner.BackColor = ThemeTokens.PillWarnBg;
            lblDisabledBanner.AutoSize = false;
            lblDisabledBanner.AutoEllipsis = true;
            lblDisabledBanner.Size = new Size(cardWidth - 26, 26);
            lblDisabledBanner.Location = new Point(14, 4);
            lblDisabledBanner.TextAlign = ContentAlignment.MiddleLeft;
            _workDisabledBanner.Controls.Add(lblDisabledBanner);

            // Card A: Work Window (h = 150)
            _cardWorkWindow = CreateCard(0, 0, cardWidth, 150, false);
            container.Controls.Add(_cardWorkWindow);

            _cardWorkWindow.Controls.Add(CreateSectionTitle("1. 工作時間區間", 14, 10, ThemeTokens.CardSurface));

            _chkSedentaryEnabled = CreateStyledCheckBox("啟用工作時段久坐與護眼守護", 296, 10, ThemeTokens.CardSurface);
            _chkSedentaryEnabled.CheckedChanged += delegate
            {
                if (!_isLoadingSettings && _chkSedentaryEnabled.Checked)
                {
                    _workParamsDirtyWhileDisabled = false;
                }
                UpdateWorkDisabledBannerState();
                UpdateWindowPreview();
                ClearSaveFeedback();
            };
            _cardWorkWindow.Controls.Add(_chkSedentaryEnabled);

            _cardWorkWindow.Controls.Add(CreateBodyLabel("開始工作：", 14, 46, ThemeTokens.CardSurface));

            _dtpWorkStart = new DateTimePicker();
            _dtpWorkStart.Format = DateTimePickerFormat.Custom;
            _dtpWorkStart.CustomFormat = "HH:mm";
            _dtpWorkStart.ShowUpDown = true;
            _dtpWorkStart.Width = 80;
            _dtpWorkStart.Location = new Point(82, 42);
            _dtpWorkStart.Font = new Font(ThemeTokens.MonoFontFamily, 10.5f, FontStyle.Bold);
            _dtpWorkStart.ValueChanged += delegate { MarkWorkParamsDirtyIfDisabled(); UpdateWindowPreview(); ClearSaveFeedback(); };
            _cardWorkWindow.Controls.Add(_dtpWorkStart);

            _cardWorkWindow.Controls.Add(CreateBodyLabel("～ 結束工作：", 168, 46, ThemeTokens.CardSurface));

            _dtpWorkEnd = new DateTimePicker();
            _dtpWorkEnd.Format = DateTimePickerFormat.Custom;
            _dtpWorkEnd.CustomFormat = "HH:mm";
            _dtpWorkEnd.ShowUpDown = true;
            _dtpWorkEnd.Width = 80;
            _dtpWorkEnd.Location = new Point(256, 42);
            _dtpWorkEnd.Font = new Font(ThemeTokens.MonoFontFamily, 10.5f, FontStyle.Bold);
            _dtpWorkEnd.ValueChanged += delegate { MarkWorkParamsDirtyIfDisabled(); UpdateWindowPreview(); ClearSaveFeedback(); };
            _cardWorkWindow.Controls.Add(_dtpWorkEnd);

            _pillWorkWindow = new PillBadgeControl();
            _pillWorkWindow.ApplyTone(PillTone.Info, "09:00 – 18:00", false);
            _pillWorkWindow.CenterAlign = true;
            _pillWorkWindow.Font = new Font(ThemeTokens.MonoFontFamily, 8.4f, FontStyle.Bold);
            _pillWorkWindow.ForeColor = ThemeTokens.IceBlueLight;
            _pillWorkWindow.Size = new Size(176, 26);
            _pillWorkWindow.Location = new Point(cardWidth - 190, 42);
            _cardWorkWindow.Controls.Add(_pillWorkWindow);

            _cardWorkWindow.Controls.Add(CreateBodyLabel("啟用星期：", 14, 82, ThemeTokens.CardSurface));

            for (int i = 0; i < DayDisplayOrder.Length; i++)
            {
                int dayIndex = DayDisplayOrder[i];
                CheckBox chk = CreateStyledCheckBox(DayLabels[dayIndex], 102 + (i * 44), 80, ThemeTokens.CardSurface);
                chk.CheckedChanged += delegate { MarkWorkParamsDirtyIfDisabled(); UpdateWindowPreview(); ClearSaveFeedback(); };
                _workDayCheckBoxes[dayIndex] = chk;
                _cardWorkWindow.Controls.Add(chk);
            }

            RoundedButton btnWorkWeekdays = CreateSmallButton("平日", 418, 77, 52, 26);
            btnWorkWeekdays.Click += delegate
            {
                for (int d = 0; d < 7; d++) _workDayCheckBoxes[d].Checked = (d >= 1 && d <= 5);
                MarkWorkParamsDirtyIfDisabled();
            };
            _cardWorkWindow.Controls.Add(btnWorkWeekdays);

            RoundedButton btnWorkAllDays = CreateSmallButton("每天", 476, 77, 52, 26);
            btnWorkAllDays.Click += delegate
            {
                for (int d = 0; d < 7; d++) _workDayCheckBoxes[d].Checked = true;
                MarkWorkParamsDirtyIfDisabled();
            };
            _cardWorkWindow.Controls.Add(btnWorkAllDays);

            _pillRemoteReset = new PillBadgeControl();
            _pillRemoteReset.ApplyTone(PillTone.Active, "已由手機活動重置", true);
            _pillRemoteReset.Font = new Font(ThemeTokens.UiFontFamily, 8.0f, FontStyle.Bold);
            _pillRemoteReset.Size = new Size(140, 22);
            _pillRemoteReset.Location = new Point(14, 114);
            _pillRemoteReset.Visible = false;
            _cardWorkWindow.Controls.Add(_pillRemoteReset);

            _lblWorkDayNote = new Label();
            _lblWorkDayNote.Text = "支援跨午夜班表（例 22:00 – 06:00），依開始工作時所屬星期判定。";
            _lblWorkDayNote.Font = new Font(ThemeTokens.UiFontFamily, 8.1f, FontStyle.Regular);
            _lblWorkDayNote.ForeColor = ThemeTokens.TextSecondary;
            _lblWorkDayNote.BackColor = ThemeTokens.CardSurface;
            _lblWorkDayNote.AutoSize = false;
            _lblWorkDayNote.AutoEllipsis = true;
            _lblWorkDayNote.Size = new Size(cardWidth - 28, 22);
            _lblWorkDayNote.TextAlign = ContentAlignment.MiddleLeft;
            _lblWorkDayNote.Location = new Point(14, 114);
            _cardWorkWindow.Controls.Add(_lblWorkDayNote);

            // Card B: Dual-track rhythm, callout & 15s/30s pre-warning notes (h = 304)
            _cardWorkRhythm = CreateCard(0, 158, cardWidth, 304, false);
            container.Controls.Add(_cardWorkRhythm);

            _cardWorkRhythm.Controls.Add(CreateSectionTitle("2. 雙軌休息節奏與預告提示", 14, 10, ThemeTokens.CardSurface));

            _cardWorkRhythm.Controls.Add(CreateBodyLabel("推薦：", 14, 43, ThemeTokens.CardSurface));

            RoundedButton btnFlowBalanced = CreateSmallButton("心流平衡 (25/×2)", 68, 38, 148, 28);
            btnFlowBalanced.Click += delegate { ApplyPresetToUi(SedentaryPreset.FlowBalanced); };
            _cardWorkRhythm.Controls.Add(btnFlowBalanced);

            RoundedButton btnStrictHealth = CreateSmallButton("嚴格衛教 (20/×3)", 224, 38, 148, 28);
            btnStrictHealth.Click += delegate { ApplyPresetToUi(SedentaryPreset.StrictHealth); };
            _cardWorkRhythm.Controls.Add(btnStrictHealth);

            RoundedButton btnDeepFlow = CreateSmallButton("深度心流 (50/×1)", 380, 38, 148, 28);
            btnDeepFlow.Click += delegate { ApplyPresetToUi(SedentaryPreset.DeepFlow); };
            _cardWorkRhythm.Controls.Add(btnDeepFlow);

            // 2x2 parameter grid
            _cardWorkRhythm.Controls.Add(CreateBodyLabel("護眼間隔：", 14, 80, ThemeTokens.CardSurface));
            _nudEyeInterval = CreateParamNumericUpDown(AppSettings.MinEyeCareIntervalMinutes, AppSettings.MaxEyeCareIntervalMinutes, 5, 92, 76);
            _cardWorkRhythm.Controls.Add(_nudEyeInterval);
            _cardWorkRhythm.Controls.Add(CreateBodyLabel("分鐘 (10–120)", 164, 80, ThemeTokens.CardSurface));

            _cardWorkRhythm.Controls.Add(CreateBodyLabel("護眼時長：", 282, 80, ThemeTokens.CardSurface));
            _nudEyeDuration = CreateParamNumericUpDown(AppSettings.MinEyeCareDurationSeconds, AppSettings.MaxEyeCareDurationSeconds, 5, 360, 76);
            _cardWorkRhythm.Controls.Add(_nudEyeDuration);
            _cardWorkRhythm.Controls.Add(CreateBodyLabel("秒 (15–180)", 432, 80, ThemeTokens.CardSurface));

            _cardWorkRhythm.Controls.Add(CreateBodyLabel("久坐倍率：", 14, 118, ThemeTokens.CardSurface));
            _nudSedentaryMultiplier = CreateParamNumericUpDown(AppSettings.MinSedentaryMultiplier, AppSettings.MaxSedentaryMultiplier, 1, 92, 114);
            _cardWorkRhythm.Controls.Add(_nudSedentaryMultiplier);
            _cardWorkRhythm.Controls.Add(CreateBodyLabel("倍 (每第 N 次)", 164, 118, ThemeTokens.CardSurface));

            _cardWorkRhythm.Controls.Add(CreateBodyLabel("久坐休息：", 282, 118, ThemeTokens.CardSurface));
            _nudSedentaryBreakMinutes = CreateParamNumericUpDown(AppSettings.MinSedentaryBreakMinutes, AppSettings.MaxSedentaryBreakMinutes, 1, 360, 114);
            _cardWorkRhythm.Controls.Add(_nudSedentaryBreakMinutes);
            _cardWorkRhythm.Controls.Add(CreateBodyLabel("分鐘 (1–30)", 432, 118, ThemeTokens.CardSurface));

            // Left-stripe callout summary box (ig-card-2 style)
            RoundedCardPanel summaryBox = CreateCalloutCard(14, 154, cardWidth - 28, 44, ThemeTokens.IceBlue);
            _cardWorkRhythm.Controls.Add(summaryBox);

            _lblSedentarySummary = new Label();
            _lblSedentarySummary.Font = new Font(ThemeTokens.UiFontFamily, 9.2f, FontStyle.Bold);
            _lblSedentarySummary.ForeColor = ThemeTokens.IceBlueLight;
            _lblSedentarySummary.BackColor = ThemeTokens.CalloutBg;
            _lblSedentarySummary.AutoSize = false;
            _lblSedentarySummary.Size = new Size(cardWidth - 52, 32);
            _lblSedentarySummary.Location = new Point(12, 6);
            _lblSedentarySummary.TextAlign = ContentAlignment.MiddleLeft;
            summaryBox.Controls.Add(_lblSedentarySummary);

            // Structured rule notes with monospace pills
            AddWorkRuleRow(_cardWorkRhythm, 210, "15s", PillTone.Warn, "護眼微休息前 15 秒先於 Windows 右下角冒出通知預告（不搶焦點）。");
            AddWorkRuleRow(_cardWorkRhythm, 238, "30s", PillTone.Warn, "久坐大休息前 30 秒先於右下角通知存檔或暫停遊戲，避免突然切出。");
            AddWorkRuleRow(_cardWorkRhythm, 266, "●", PillTone.Info, "離座超時、鎖屏休眠或手機起身達標皆重置計時；夜間鎖優先權最高。");

            // Card C: Instant preview & safe test (h = 124)
            _cardWorkTest = CreateCard(0, 470, cardWidth, 124, true);
            container.Controls.Add(_cardWorkTest);

            _cardWorkTest.Controls.Add(CreateSectionTitle("3. 即時預覽與安全測試（免等 50 分鐘）", 14, 10, ThemeTokens.CardElevated));

            Label lblWorkTestDesc = new Label();
            lblWorkTestDesc.Text = "立即驗證護眼懸浮條底部正中央位置與不搶焦點效果，或啟動 15 秒久坐霸屏實測「長按 3 秒緊急解鎖」（絕不關閉任何背景程式、不動系統音量）。";
            lblWorkTestDesc.Font = new Font(ThemeTokens.UiFontFamily, 8.4f, FontStyle.Regular);
            lblWorkTestDesc.ForeColor = ThemeTokens.TextSecondary;
            lblWorkTestDesc.BackColor = ThemeTokens.CardElevated;
            lblWorkTestDesc.AutoSize = false;
            lblWorkTestDesc.Size = new Size(cardWidth - 28, 36);
            lblWorkTestDesc.Location = new Point(14, 34);
            _cardWorkTest.Controls.Add(lblWorkTestDesc);

            _btnPreviewEyeCare = CreatePrimaryButton("◉ 預覽護眼懸浮條（10 秒）", 14, 78, 250, 34);
            _btnPreviewEyeCare.Font = new Font(ThemeTokens.UiFontFamily, 9.1f, FontStyle.Bold);
            _btnPreviewEyeCare.Click += OnPreviewEyeCareClick;
            _cardWorkTest.Controls.Add(_btnPreviewEyeCare);

            _btnTestSedentaryBreak = CreateAmberButton("▶ 立即測試久坐霸屏（15 秒）", 278, 78, 250, 34);
            _btnTestSedentaryBreak.Font = new Font(ThemeTokens.UiFontFamily, 9.1f, FontStyle.Bold);
            _btnTestSedentaryBreak.Click += OnTestSedentaryBreakClick;
            _cardWorkTest.Controls.Add(_btnTestSedentaryBreak);

            ReflowWorkTabLayout();
        }

        private static void AddWorkRuleRow(RoundedCardPanel parent, int y, string badgeText, PillTone tone, string text)
        {
            PillBadgeControl badge = new PillBadgeControl();
            badge.ApplyTone(tone, badgeText, false);
            badge.CenterAlign = true;
            badge.Font = new Font(ThemeTokens.MonoFontFamily, 7.8f, FontStyle.Bold);
            badge.Size = new Size(40, 20);
            badge.Location = new Point(14, y);
            parent.Controls.Add(badge);

            Label lbl = new Label();
            lbl.Text = text;
            lbl.Font = new Font(ThemeTokens.UiFontFamily, 8.2f, FontStyle.Regular);
            lbl.ForeColor = ThemeTokens.TextSecondary;
            lbl.BackColor = ThemeTokens.CardSurface;
            lbl.AutoSize = false;
            lbl.AutoEllipsis = true;
            lbl.Size = new Size(parent.Width - 76, 22);
            lbl.TextAlign = ContentAlignment.MiddleLeft;
            lbl.Location = new Point(62, y - 1);
            parent.Controls.Add(lbl);
        }

        private void BuildSyncTabContent(Panel container, int cardWidth)
        {
            // Card 1: Pairing QR Code, 6-digit PIN & Connection Status (y = 0, h = 320)
            RoundedCardPanel cardPairing = CreateCard(0, 0, cardWidth, 320, true);
            container.Controls.Add(cardPairing);

            cardPairing.Controls.Add(CreateSectionTitle("1. 同區網（Wi-Fi）加密配對", 14, 12, ThemeTokens.CardElevated));

            _pillSyncState = new PillBadgeControl();
            _pillSyncState.ApplyTone(PillTone.Neutral, "未配對", true);
            _pillSyncState.CenterAlign = true;
            _pillSyncState.Font = new Font(ThemeTokens.UiFontFamily, 8.2f, FontStyle.Bold);
            _pillSyncState.Size = new Size(108, 24);
            _pillSyncState.Location = new Point(cardWidth - 122, 10);
            cardPairing.Controls.Add(_pillSyncState);

            // Left column: QR Code container (204 x 204)
            _qrOuterCard = new RoundedCardPanel();
            _qrOuterCard.FillColor = ThemeTokens.InputSurface;
            _qrOuterCard.BorderColor = ThemeTokens.CardBorderAccent;
            _qrOuterCard.CornerRadius = 12;
            _qrOuterCard.Location = new Point(14, 44);
            _qrOuterCard.Size = new Size(204, 204);
            cardPairing.Controls.Add(_qrOuterCard);

            _picQrCode = new PictureBox();
            _picQrCode.SizeMode = PictureBoxSizeMode.Zoom;
            _picQrCode.BackColor = Color.White;
            _picQrCode.Location = new Point(4, 4);
            _picQrCode.Size = new Size(196, 196);
            _picQrCode.Visible = false;
            _qrOuterCard.Controls.Add(_picQrCode);

            _lblQrPlaceholder = new Label();
            _lblQrPlaceholder.Text = "點擊右側「產生配對碼」\n建立一次性配對 QR Code\n（有效期限 5 分鐘）";
            _lblQrPlaceholder.Font = new Font(ThemeTokens.UiFontFamily, 8.6f, FontStyle.Regular);
            _lblQrPlaceholder.ForeColor = ThemeTokens.TextMuted;
            _lblQrPlaceholder.BackColor = ThemeTokens.InputSurface;
            _lblQrPlaceholder.AutoSize = false;
            _lblQrPlaceholder.Size = new Size(184, 184);
            _lblQrPlaceholder.Location = new Point(10, 10);
            _lblQrPlaceholder.TextAlign = ContentAlignment.MiddleCenter;
            _qrOuterCard.Controls.Add(_lblQrPlaceholder);

            // Right column: Device / PIN / Endpoint / Buttons
            int rx = 232;
            int rw = cardWidth - rx - 14; // 298

            _lblPeerInfo = new Label();
            _lblPeerInfo.Text = "本機裝置：" + _baseSettings.DeviceName;
            _lblPeerInfo.Font = new Font(ThemeTokens.UiFontFamily, 9.2f, FontStyle.Bold);
            _lblPeerInfo.ForeColor = ThemeTokens.TextPrimary;
            _lblPeerInfo.BackColor = ThemeTokens.CardElevated;
            _lblPeerInfo.AutoSize = false;
            _lblPeerInfo.AutoEllipsis = true;
            _lblPeerInfo.Size = new Size(rw, 22);
            _lblPeerInfo.Location = new Point(rx, 44);
            cardPairing.Controls.Add(_lblPeerInfo);

            RoundedCardPanel pinBox = new RoundedCardPanel();
            pinBox.FillColor = ThemeTokens.InputSurface;
            pinBox.BorderColor = ThemeTokens.CardBorder;
            pinBox.CornerRadius = 10;
            pinBox.Location = new Point(rx, 70);
            pinBox.Size = new Size(rw, 58);
            cardPairing.Controls.Add(pinBox);

            Label lblPinTitle = new Label();
            lblPinTitle.Text = "6 位數備援配對碼";
            lblPinTitle.Font = new Font(ThemeTokens.UiFontFamily, 7.8f, FontStyle.Regular);
            lblPinTitle.ForeColor = ThemeTokens.TextMuted;
            lblPinTitle.BackColor = ThemeTokens.InputSurface;
            lblPinTitle.AutoSize = true;
            lblPinTitle.Location = new Point(10, 6);
            pinBox.Controls.Add(lblPinTitle);

            _lblPinMeta = new Label();
            _lblPinMeta.Text = "未啟用";
            _lblPinMeta.Font = new Font(ThemeTokens.MonoFontFamily, 7.8f, FontStyle.Bold);
            _lblPinMeta.ForeColor = ThemeTokens.TextMuted;
            _lblPinMeta.BackColor = ThemeTokens.InputSurface;
            _lblPinMeta.AutoSize = false;
            _lblPinMeta.Size = new Size(164, 18);
            _lblPinMeta.Location = new Point(rw - 174, 5);
            _lblPinMeta.TextAlign = ContentAlignment.MiddleRight;
            pinBox.Controls.Add(_lblPinMeta);

            _lblPinValue = new Label();
            _lblPinValue.Text = "--- ---";
            _lblPinValue.Font = new Font(ThemeTokens.MonoFontFamily, 17f, FontStyle.Bold);
            _lblPinValue.ForeColor = ThemeTokens.IceBlueLight;
            _lblPinValue.BackColor = ThemeTokens.InputSurface;
            _lblPinValue.AutoSize = false;
            _lblPinValue.Size = new Size(rw - 20, 30);
            _lblPinValue.Location = new Point(10, 24);
            _lblPinValue.TextAlign = ContentAlignment.MiddleLeft;
            pinBox.Controls.Add(_lblPinValue);

            _lblLocalEndpoint = new Label();
            _lblLocalEndpoint.Text = "區網位置：偵測中 : " + _baseSettings.SyncListenPort;
            _lblLocalEndpoint.Font = new Font(ThemeTokens.MonoFontFamily, 8.2f, FontStyle.Regular);
            _lblLocalEndpoint.ForeColor = ThemeTokens.TextSecondary;
            _lblLocalEndpoint.BackColor = ThemeTokens.CardElevated;
            _lblLocalEndpoint.AutoSize = false;
            _lblLocalEndpoint.Size = new Size(rw, 19);
            _lblLocalEndpoint.Location = new Point(rx, 134);
            cardPairing.Controls.Add(_lblLocalEndpoint);

            _lblLastSync = new Label();
            _lblLastSync.Text = "上次同步：尚未配對";
            _lblLastSync.Font = new Font(ThemeTokens.UiFontFamily, 8.1f, FontStyle.Regular);
            _lblLastSync.ForeColor = ThemeTokens.TextMuted;
            _lblLastSync.BackColor = ThemeTokens.CardElevated;
            _lblLastSync.AutoSize = false;
            _lblLastSync.Size = new Size(rw, 18);
            _lblLastSync.Location = new Point(rx, 154);
            cardPairing.Controls.Add(_lblLastSync);

            _lblSyncError = new Label();
            _lblSyncError.Text = "";
            _lblSyncError.Font = new Font(ThemeTokens.UiFontFamily, 7.9f, FontStyle.Regular);
            _lblSyncError.ForeColor = ThemeTokens.PillLockText;
            _lblSyncError.BackColor = ThemeTokens.CardElevated;
            _lblSyncError.AutoSize = false;
            _lblSyncError.AutoEllipsis = true;
            _lblSyncError.Size = new Size(rw, 18);
            _lblSyncError.Location = new Point(rx, 172);
            cardPairing.Controls.Add(_lblSyncError);

            _btnStartPairing = CreatePrimaryButton("產生配對碼", rx, 194, 146, 26);
            _btnStartPairing.Font = new Font(ThemeTokens.UiFontFamily, 8.6f, FontStyle.Bold);
            _btnStartPairing.Click += OnStartPairingClick;
            cardPairing.Controls.Add(_btnStartPairing);

            _btnCancelPairing = CreateSecondaryButton("取消配對碼", rx + 152, 194, 146, 26);
            _btnCancelPairing.Font = new Font(ThemeTokens.UiFontFamily, 8.5f, FontStyle.Regular);
            _btnCancelPairing.Visible = false;
            _btnCancelPairing.Click += OnCancelPairingClick;
            cardPairing.Controls.Add(_btnCancelPairing);

            _btnUnpair = CreateDangerButton("解除配對", rx + 152, 194, 146, 26);
            _btnUnpair.Font = new Font(ThemeTokens.UiFontFamily, 8.5f, FontStyle.Bold);
            _btnUnpair.Visible = false;
            _btnUnpair.Click += OnUnpairClick;
            cardPairing.Controls.Add(_btnUnpair);

            _btnSyncNow = CreateSecondaryButton("↻ 立即同步", rx, 224, rw, 26);
            _btnSyncNow.Font = new Font(ThemeTokens.UiFontFamily, 8.6f, FontStyle.Bold);
            _btnSyncNow.Enabled = false;
            _btnSyncNow.Click += OnSyncNowClick;
            cardPairing.Controls.Add(_btnSyncNow);

            // Bottom callout: Firewall / manual input guide
            RoundedCardPanel firewallCallout = CreateCalloutCard(14, 260, cardWidth - 28, 48, ThemeTokens.Lavender);
            cardPairing.Controls.Add(firewallCallout);

            _lblFirewallHint = new Label();
            _lblFirewallHint.Text = SyncConstants.FirewallHintMessage;
            _lblFirewallHint.Font = new Font(ThemeTokens.UiFontFamily, 8.0f, FontStyle.Regular);
            _lblFirewallHint.ForeColor = ThemeTokens.TextSecondary;
            _lblFirewallHint.BackColor = ThemeTokens.CalloutBg;
            _lblFirewallHint.AutoSize = false;
            _lblFirewallHint.Size = new Size(cardWidth - 52, 36);
            _lblFirewallHint.Location = new Point(12, 6);
            _lblFirewallHint.TextAlign = ContentAlignment.MiddleLeft;
            firewallCallout.Controls.Add(_lblFirewallHint);

            // Card 2: 4 Independent Sync Category Toggles (y = 330, h = 238)
            RoundedCardPanel cardToggles = CreateCard(0, 330, cardWidth, 238, false);
            container.Controls.Add(cardToggles);

            cardToggles.Controls.Add(CreateSectionTitle("2. 自選同步數據", 14, 12, ThemeTokens.CardSurface));

            PillBadgeControl pillIntersect = new PillBadgeControl();
            pillIntersect.ApplyTone(PillTone.Info, "交集原則：兩端皆勾選才生效", false);
            pillIntersect.CenterAlign = true;
            pillIntersect.Font = new Font(ThemeTokens.UiFontFamily, 7.9f, FontStyle.Bold);
            pillIntersect.Size = new Size(192, 22);
            pillIntersect.Location = new Point(cardWidth - 206, 10);
            cardToggles.Controls.Add(pillIntersect);

            _chkSyncNight = CreateSyncToggleRow(cardToggles, 42, cardWidth - 28,
                "夜間睡眠排程與防反悔鎖定對齊",
                "鎖定進行中拒收關閉或縮短覆蓋，並即時對齊兩端結束時間");
            _chkSyncAudio = CreateSyncToggleRow(cardToggles, 88, cardWidth - 28,
                "舒眠音樂與靜音偏好",
                "同步提醒方式、舒眠音樂音量與鎖屏自動靜音開關");
            _chkSyncWork = CreateSyncToggleRow(cardToggles, 134, cardWidth - 28,
                "工作時段與久坐／護眼參數",
                "同步工作區間、工作日、護眼間隔時長與久坐倍率／休息分鐘");
            _chkSyncActivity = CreateSyncToggleRow(cardToggles, 180, cardWidth - 28,
                "即時活動狀態互認（起身／離開重置）",
                "任一端偵測起身走動或離開電腦達標，兩端一起重置久坐計時");

            // Card 3: Security & local-only explanation (y = 578, h = 68)
            RoundedCardPanel securityCallout = CreateCalloutCard(0, 578, cardWidth, 68, ThemeTokens.IceBlue);
            container.Controls.Add(securityCallout);

            Label lblSec1 = new Label();
            lblSec1.Text = "● 加密：僅限私人區網（RFC 1918）ECDH P-256 + AES-256-CBC / HMAC-SHA256 直連。";
            lblSec1.Font = new Font(ThemeTokens.UiFontFamily, 7.9f, FontStyle.Regular);
            lblSec1.ForeColor = ThemeTokens.IceBlueLight;
            lblSec1.BackColor = ThemeTokens.CalloutBg;
            lblSec1.AutoSize = false;
            lblSec1.Size = new Size(cardWidth - 26, 22);
            lblSec1.Location = new Point(14, 11);
            lblSec1.TextAlign = ContentAlignment.MiddleLeft;
            securityCallout.Controls.Add(lblSec1);

            Label lblSec2 = new Label();
            lblSec2.Text = "● 不同步：開機自啟、更新偏好、手把保護及 Android 感測器權限皆維持本機獨立。";
            lblSec2.Font = new Font(ThemeTokens.UiFontFamily, 7.9f, FontStyle.Regular);
            lblSec2.ForeColor = ThemeTokens.TextSecondary;
            lblSec2.BackColor = ThemeTokens.CalloutBg;
            lblSec2.AutoSize = false;
            lblSec2.Size = new Size(cardWidth - 26, 22);
            lblSec2.Location = new Point(14, 36);
            lblSec2.TextAlign = ContentAlignment.MiddleLeft;
            securityCallout.Controls.Add(lblSec2);
        }

        private CheckBox CreateSyncToggleRow(RoundedCardPanel parent, int y, int width, string title, string subtitle)
        {
            RoundedCardPanel row = new RoundedCardPanel();
            row.FillColor = ThemeTokens.InputSurface;
            row.BorderColor = ThemeTokens.CardBorder;
            row.CornerRadius = 8;
            row.Location = new Point(14, y);
            row.Size = new Size(width, 41);
            parent.Controls.Add(row);

            CheckBox chk = new CheckBox();
            chk.Text = title;
            chk.Font = new Font(ThemeTokens.UiFontFamily, 8.8f, FontStyle.Bold);
            chk.ForeColor = ThemeTokens.TextPrimary;
            chk.BackColor = ThemeTokens.InputSurface;
            chk.AutoSize = true;
            chk.Location = new Point(10, 4);
            chk.CheckedChanged += delegate { ClearSaveFeedback(); };
            row.Controls.Add(chk);

            Label sub = new Label();
            sub.Text = subtitle;
            sub.Font = new Font(ThemeTokens.UiFontFamily, 7.8f, FontStyle.Regular);
            sub.ForeColor = ThemeTokens.TextMuted;
            sub.BackColor = ThemeTokens.InputSurface;
            sub.AutoSize = false;
            sub.AutoEllipsis = true;
            sub.Size = new Size(width - 36, 15);
            sub.Location = new Point(28, 23);
            row.Controls.Add(sub);

            return chk;
        }

        private static ComboBox CreateDarkComboBox(int x, int y, int width)
        {
            ComboBox cmb = new ComboBox();
            cmb.DropDownStyle = ComboBoxStyle.DropDownList;
            cmb.FlatStyle = FlatStyle.Flat;
            cmb.DrawMode = DrawMode.OwnerDrawFixed;
            cmb.ItemHeight = 20;
            cmb.BackColor = ThemeTokens.InputSurface;
            cmb.ForeColor = ThemeTokens.TextPrimary;
            cmb.Font = new Font(ThemeTokens.UiFontFamily, 9.0f, FontStyle.Regular);
            cmb.Width = width;
            cmb.Location = new Point(x, y);
            cmb.DrawItem += OnDarkComboBoxDrawItem;
            return cmb;
        }

        private void UpdateDarkComboBoxMetrics()
        {
            ComboBox[] combos = new ComboBox[] { _cmbPreWarning, _cmbReminderMode, _cmbTestSeconds };
            for (int i = 0; i < combos.Length; i++)
            {
                ComboBox cmb = combos[i];
                if (cmb != null && cmb.Font != null)
                {
                    int targetItemH = Math.Max(20, (int)Math.Ceiling(cmb.Font.Height + 6f));
                    if (cmb.ItemHeight != targetItemH)
                    {
                        cmb.ItemHeight = targetItemH;
                    }
                }
            }
        }

        private static void OnDarkComboBoxDrawItem(object sender, DrawItemEventArgs e)
        {
            ComboBox cmb = sender as ComboBox;
            if (cmb == null)
            {
                return;
            }

            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            bool inEditBox = (e.State & DrawItemState.ComboBoxEdit) == DrawItemState.ComboBoxEdit;
            Color bg = (!inEditBox && selected) ? ThemeTokens.CardElevated : ThemeTokens.InputSurface;
            Color fg = cmb.Enabled ? ThemeTokens.TextPrimary : ThemeTokens.TextMuted;

            using (SolidBrush bgBrush = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(bgBrush, e.Bounds);
            }

            if (e.Index >= 0 && e.Index < cmb.Items.Count)
            {
                string itemText = Convert.ToString(cmb.Items[e.Index]);
                using (SolidBrush fgBrush = new SolidBrush(fg))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Near;
                    sf.LineAlignment = StringAlignment.Center;
                    sf.Trimming = StringTrimming.EllipsisCharacter;
                    sf.FormatFlags = StringFormatFlags.NoWrap;
                    RectangleF textRect = new RectangleF(
                        e.Bounds.X + 4f,
                        e.Bounds.Y,
                        Math.Max(4f, e.Bounds.Width - 6f),
                        e.Bounds.Height);
                    e.Graphics.DrawString(itemText, cmb.Font, fgBrush, textRect, sf);
                }
            }

            if ((e.State & DrawItemState.Focus) == DrawItemState.Focus && !inEditBox)
            {
                using (Pen focusPen = new Pen(ThemeTokens.IceBlue, 1f))
                {
                    focusPen.DashStyle = DashStyle.Dot;
                    e.Graphics.DrawRectangle(
                        focusPen,
                        e.Bounds.X,
                        e.Bounds.Y,
                        Math.Max(1, e.Bounds.Width - 1),
                        Math.Max(1, e.Bounds.Height - 1));
                }
            }
        }

        private NumericUpDown CreateParamNumericUpDown(int min, int max, int increment, int x, int y)
        {
            NumericUpDown nud = new NumericUpDown();
            nud.Minimum = min;
            nud.Maximum = max;
            nud.Increment = increment;
            nud.Width = 66;
            nud.Location = new Point(x, y);
            nud.Font = new Font(ThemeTokens.MonoFontFamily, 10.2f, FontStyle.Bold);
            nud.BackColor = ThemeTokens.InputSurface;
            nud.ForeColor = ThemeTokens.TextPrimary;
            nud.ValueChanged += delegate { MarkWorkParamsDirtyIfDisabled(); UpdateWindowPreview(); ClearSaveFeedback(); };
            return nud;
        }

        private static Label CreateSectionTitle(string text, int x, int y, Color bgColor)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.Font = new Font(ThemeTokens.UiFontFamily, 9.8f, FontStyle.Bold);
            lbl.ForeColor = ThemeTokens.TextPrimary;
            lbl.BackColor = bgColor;
            lbl.AutoSize = true;
            lbl.Location = new Point(x, y);
            return lbl;
        }

        private static Label CreateBodyLabel(string text, int x, int y, Color bgColor)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.Font = new Font(ThemeTokens.UiFontFamily, 8.9f, FontStyle.Regular);
            lbl.ForeColor = ThemeTokens.TextSecondary;
            lbl.BackColor = bgColor;
            lbl.AutoSize = true;
            lbl.Location = new Point(x, y);
            return lbl;
        }

        private static CheckBox CreateStyledCheckBox(string text, int x, int y, Color bgColor)
        {
            CheckBox chk = new CheckBox();
            chk.Text = text;
            chk.AutoSize = true;
            chk.ForeColor = ThemeTokens.TextPrimary;
            chk.BackColor = bgColor;
            chk.Location = new Point(x, y);
            return chk;
        }

        private static RoundedCardPanel CreateCard(int x, int y, int width, int height, bool elevated)
        {
            RoundedCardPanel panel = new RoundedCardPanel();
            panel.FillColor = elevated ? ThemeTokens.CardElevated : ThemeTokens.CardSurface;
            panel.BorderColor = elevated ? ThemeTokens.CardBorderAccent : ThemeTokens.CardBorder;
            panel.CornerRadius = 12;
            panel.Location = new Point(x, y);
            panel.Size = new Size(width, height);
            return panel;
        }

        private static RoundedCardPanel CreateCalloutCard(int x, int y, int width, int height, Color stripeColor)
        {
            RoundedCardPanel panel = new RoundedCardPanel();
            panel.FillColor = ThemeTokens.CalloutBg;
            panel.BorderColor = ThemeTokens.CalloutBorder;
            panel.AccentStripeColor = stripeColor;
            panel.AccentStripeWidth = 4;
            panel.CornerRadius = 10;
            panel.Location = new Point(x, y);
            panel.Size = new Size(width, height);
            return panel;
        }

        private static RoundedButton CreateTabButton(string text, int x, int y, int width, int height)
        {
            RoundedButton btn = new RoundedButton();
            btn.Text = text;
            btn.Location = new Point(x, y);
            btn.Size = new Size(width, height);
            btn.CornerRadius = 10;
            return btn;
        }

        private static RoundedButton CreatePrimaryButton(string text, int x, int y, int width, int height)
        {
            RoundedButton btn = new RoundedButton();
            btn.Text = text;
            btn.FillColor = ThemeTokens.IceBlue;
            btn.HoverColor = ThemeTokens.IceBlueHover;
            btn.BorderColor = ThemeTokens.IceBlue;
            btn.BorderWidth = 0f;
            btn.ForeColor = ThemeTokens.PrimaryButtonText;
            btn.Font = new Font(ThemeTokens.UiFontFamily, 9.2f, FontStyle.Bold);
            btn.Location = new Point(x, y);
            btn.Size = new Size(width, height);
            btn.CornerRadius = 8;
            return btn;
        }

        private static RoundedButton CreateSecondaryButton(string text, int x, int y, int width, int height)
        {
            RoundedButton btn = new RoundedButton();
            btn.Text = text;
            btn.FillColor = ThemeTokens.SecondaryBtnBg;
            btn.HoverColor = ThemeTokens.SecondaryBtnHover;
            btn.BorderColor = ThemeTokens.SecondaryBtnBorder;
            btn.BorderWidth = 1f;
            btn.ForeColor = ThemeTokens.TextPrimary;
            btn.Font = new Font(ThemeTokens.UiFontFamily, 8.8f, FontStyle.Regular);
            btn.Location = new Point(x, y);
            btn.Size = new Size(width, height);
            btn.CornerRadius = 8;
            return btn;
        }

        private static RoundedButton CreateAmberButton(string text, int x, int y, int width, int height)
        {
            RoundedButton btn = new RoundedButton();
            btn.Text = text;
            btn.FillColor = ThemeTokens.AmberButtonBg;
            btn.HoverColor = ThemeTokens.AmberButtonHover;
            btn.BorderColor = ThemeTokens.AmberButtonBg;
            btn.BorderWidth = 0f;
            btn.ForeColor = Color.White;
            btn.Font = new Font(ThemeTokens.UiFontFamily, 9.2f, FontStyle.Bold);
            btn.Location = new Point(x, y);
            btn.Size = new Size(width, height);
            btn.CornerRadius = 8;
            return btn;
        }

        private static RoundedButton CreateDangerButton(string text, int x, int y, int width, int height)
        {
            RoundedButton btn = new RoundedButton();
            btn.Text = text;
            btn.FillColor = ThemeTokens.DangerBtnBg;
            btn.HoverColor = ThemeTokens.AdjustBrightness(ThemeTokens.DangerBtnBg, 14);
            btn.BorderColor = ThemeTokens.DangerBtnBorder;
            btn.BorderWidth = 1f;
            btn.ForeColor = ThemeTokens.PillLockText;
            btn.Font = new Font(ThemeTokens.UiFontFamily, 8.6f, FontStyle.Bold);
            btn.Location = new Point(x, y);
            btn.Size = new Size(width, height);
            btn.CornerRadius = 8;
            return btn;
        }

        private static RoundedButton CreateSmallButton(string text, int x, int y, int width, int height)
        {
            RoundedButton btn = new RoundedButton();
            btn.Text = text;
            btn.FillColor = ThemeTokens.InputSurface;
            btn.HoverColor = ThemeTokens.SecondaryBtnHover;
            btn.BorderColor = ThemeTokens.CardBorderAccent;
            btn.BorderWidth = 1f;
            btn.ForeColor = ThemeTokens.TextPrimary;
            btn.Font = new Font(ThemeTokens.UiFontFamily, 8.4f, FontStyle.Regular);
            btn.Location = new Point(x, y);
            btn.Size = new Size(width, height);
            btn.CornerRadius = 7;
            return btn;
        }

        private void StyleTabButton(RoundedButton button, bool selected, Color accentColor)
        {
            if (selected)
            {
                button.FillColor = ThemeTokens.CardElevated;
                button.HoverColor = ThemeTokens.SecondaryBtnHover;
                button.BorderColor = ThemeTokens.CardBorderAccent;
                button.BorderWidth = 1.2f;
                button.AccentBottomColor = accentColor;
                button.AccentBottomHeight = 2;
                button.ForeColor = ThemeTokens.TextPrimary;
                button.Font = _tabFontActive;
            }
            else
            {
                button.FillColor = ThemeTokens.CardSurface;
                button.HoverColor = ThemeTokens.CardElevated;
                button.BorderColor = ThemeTokens.CardBorder;
                button.BorderWidth = 1f;
                button.AccentBottomColor = Color.Empty;
                button.AccentBottomHeight = 0;
                button.ForeColor = ThemeTokens.TextSecondary;
                button.Font = _tabFontInactive;
            }
        }

        private void ApplyPresetToUi(SedentaryPreset preset)
        {
            AppSettings temp = new AppSettings();
            temp.ApplySedentaryPreset(preset);
            _nudEyeInterval.Value = temp.EyeCareIntervalMinutes;
            _nudEyeDuration.Value = temp.EyeCareDurationSeconds;
            _nudSedentaryMultiplier.Value = temp.SedentaryMultiplier;
            _nudSedentaryBreakMinutes.Value = temp.SedentaryBreakMinutes;
            MarkWorkParamsDirtyIfDisabled();
            UpdateWindowPreview();
            ClearSaveFeedback();
        }

        private void LoadFromSettings(AppSettings settings)
        {
            _isLoadingSettings = true;
            try
            {
                AppSettings s = (settings != null ? settings.Clone() : new AppSettings());
                _baseSettings = s.Clone();

                // Night tab
                _chkScheduleEnabled.Checked = s.ScheduleEnabled;
                _dtpStartTime.Value = DateTime.Today.AddHours(s.StartHour).AddMinutes(s.StartMinute);
                _nudDuration.Value = s.DurationMinutes;

                for (int i = 0; i < 7; i++)
                {
                    _dayCheckBoxes[i].Checked = s.EnabledDays[i];
                }

                int warnIndex = 1;
                for (int i = 0; i < PreWarningValues.Length; i++)
                {
                    if (PreWarningValues[i] == s.PreWarningMinutes)
                    {
                        warnIndex = i;
                        break;
                    }
                }
                _cmbPreWarning.SelectedIndex = warnIndex;

                ReminderMode mode = s.GetReminderMode();
                int modeIndex = 0;
                for (int i = 0; i < ReminderModeValues.Length; i++)
                {
                    if (ReminderModeValues[i] == mode)
                    {
                        modeIndex = i;
                        break;
                    }
                }
                _cmbReminderMode.SelectedIndex = modeIndex;

                int normalizedVolume = SleepMelodySynthesizer.NormalizeVolumePercent(s.MusicVolumePercent);
                _trkMusicVolume.Value = normalizedVolume;
                _lblMusicVolumeValue.Text = normalizedVolume + "%";

                _txtReminderMessage.Text = s.ReminderMessage;
                _chkAutoMuteOnLock.Checked = s.AutoMuteOnLock;
                _chkAutoStart.Checked = s.AutoStartEnabled;
                _chkBlockControllers.Checked = s.BlockControllerApps;

                // Work sedentary/eye-care tab
                _chkSedentaryEnabled.Checked = s.SedentaryGuardEnabled;
                _dtpWorkStart.Value = DateTime.Today.AddHours(s.WorkStartHour).AddMinutes(s.WorkStartMinute);
                _dtpWorkEnd.Value = DateTime.Today.AddHours(s.WorkEndHour).AddMinutes(s.WorkEndMinute);

                for (int i = 0; i < 7; i++)
                {
                    _workDayCheckBoxes[i].Checked = s.WorkEnabledDays[i];
                }

                _nudEyeInterval.Value = s.EyeCareIntervalMinutes;
                _nudEyeDuration.Value = s.EyeCareDurationSeconds;
                _nudSedentaryMultiplier.Value = s.SedentaryMultiplier;
                _nudSedentaryBreakMinutes.Value = s.SedentaryBreakMinutes;

                // Sync category toggles
                _chkSyncNight.Checked = s.SyncNightScheduleEnabled;
                _chkSyncAudio.Checked = s.SyncAudioPreferencesEnabled;
                _chkSyncWork.Checked = s.SyncWorkGuardEnabled;
                _chkSyncActivity.Checked = s.SyncActivityResetEnabled;

                // App updates
                _chkAutoCheckUpdates.Checked = s.AutoCheckUpdates;
                _workParamsDirtyWhileDisabled = false;
                UpdateWorkDisabledBannerState();
            }
            finally
            {
                _isLoadingSettings = false;
            }
        }

        private AppSettings BuildSettingsFromUi()
        {
            // Clone cached baseline so pairing identity, DPAPI key, timestamps, deferred schedule,
            // and update metadata are never wiped when saving UI changes.
            AppSettings s = _baseSettings != null ? _baseSettings.Clone() : new AppSettings();

            // Night tab
            s.ScheduleEnabled = _chkScheduleEnabled.Checked;
            s.StartHour = _dtpStartTime.Value.Hour;
            s.StartMinute = _dtpStartTime.Value.Minute;
            s.DurationMinutes = (int)_nudDuration.Value;
            s.EnabledDays = new bool[7];
            for (int i = 0; i < 7; i++)
            {
                s.EnabledDays[i] = _dayCheckBoxes[i].Checked;
            }

            int warnIdx = _cmbPreWarning.SelectedIndex;
            s.PreWarningMinutes = (warnIdx >= 0 && warnIdx < PreWarningValues.Length)
                ? PreWarningValues[warnIdx]
                : 5;

            int modeIdx = _cmbReminderMode.SelectedIndex;
            ReminderMode selectedMode = (modeIdx >= 0 && modeIdx < ReminderModeValues.Length)
                ? ReminderModeValues[modeIdx]
                : ReminderMode.AudioOnly;
            s.SetReminderMode(selectedMode);

            s.MusicVolumePercent = _trkMusicVolume.Value;
            s.ReminderMessage = _txtReminderMessage.Text;
            s.AutoMuteOnLock = _chkAutoMuteOnLock.Checked;
            s.AutoStartEnabled = _chkAutoStart.Checked;
            s.BlockControllerApps = _chkBlockControllers.Checked;

            // Work sedentary/eye-care tab
            s.SedentaryGuardEnabled = _chkSedentaryEnabled.Checked;
            s.WorkStartHour = _dtpWorkStart.Value.Hour;
            s.WorkStartMinute = _dtpWorkStart.Value.Minute;
            s.WorkEndHour = _dtpWorkEnd.Value.Hour;
            s.WorkEndMinute = _dtpWorkEnd.Value.Minute;
            s.WorkEnabledDays = new bool[7];
            for (int i = 0; i < 7; i++)
            {
                s.WorkEnabledDays[i] = _workDayCheckBoxes[i].Checked;
            }

            s.EyeCareIntervalMinutes = (int)_nudEyeInterval.Value;
            s.EyeCareDurationSeconds = (int)_nudEyeDuration.Value;
            s.SedentaryMultiplier = (int)_nudSedentaryMultiplier.Value;
            s.SedentaryBreakMinutes = (int)_nudSedentaryBreakMinutes.Value;

            // Sync category toggles
            s.SyncNightScheduleEnabled = _chkSyncNight.Checked;
            s.SyncAudioPreferencesEnabled = _chkSyncAudio.Checked;
            s.SyncWorkGuardEnabled = _chkSyncWork.Checked;
            s.SyncActivityResetEnabled = _chkSyncActivity.Checked;

            // App updates
            s.AutoCheckUpdates = _chkAutoCheckUpdates.Checked;

            return s.Sanitize();
        }

        private void OnStatusRefreshTick(object sender, EventArgs e)
        {
            UpdateWindowPreview();
            if (_activeTab == SettingsTab.Sync)
            {
                SyncStatusSnapshot snap = (_syncHooks != null && _syncHooks.GetStatusSnapshot != null)
                    ? _syncHooks.GetStatusSnapshot()
                    : _lastSyncSnapshot;
                if (snap != null)
                {
                    ApplySyncStatusUi(snap);
                }
            }
        }

        private void UpdateWindowPreview()
        {
            AppSettings draft = BuildSettingsFromUi();

            // Night schedule preview
            SchedulePolicy nightPolicy = draft.ToSchedulePolicy();
            _pillWindowRange.Text = draft.FormatWindowRange();
            _lblWindowPreview.Text = string.Format(
                "預計鎖定時段：{0}（共 {1} 分鐘）",
                draft.FormatWindowRange(),
                draft.DurationMinutes);

            // Work schedule & rhythm preview
            WorkSchedulePolicy workPolicy = draft.ToWorkSchedulePolicy();
            if (workPolicy.WorkStartTime == workPolicy.WorkEndTime)
            {
                _pillWorkWindow.ApplyTone(PillTone.Lock, "時段不可相同", false);
            }
            else if (workPolicy.IsCrossMidnight)
            {
                _pillWorkWindow.ApplyTone(PillTone.Info, draft.FormatWorkWindowRange() + " 跨夜", false);
                _pillWorkWindow.ForeColor = ThemeTokens.IceBlueLight;
            }
            else
            {
                _pillWorkWindow.ApplyTone(PillTone.Info, draft.FormatWorkWindowRange(), false);
                _pillWorkWindow.ForeColor = ThemeTokens.IceBlueLight;
            }

            _lblSedentarySummary.Text = draft.FormatSedentaryRhythmSummary();
            UpdateRemoteResetIndicator();

            // Shared dynamic status pill reflects active tab
            if (_activeTab == SettingsTab.Night)
            {
                UpdateNightStatusBanner(draft, nightPolicy);
            }
            else if (_activeTab == SettingsTab.Work)
            {
                UpdateWorkStatusBanner(draft, workPolicy);
            }
            else
            {
                UpdateSyncHeaderStatusPill(_lastSyncSnapshot);
            }
        }

        private void UpdateRemoteResetIndicator()
        {
            bool recentlyReset = (_syncHooks != null && _syncHooks.IsRecentlyResetByRemote != null)
                && _syncHooks.IsRecentlyResetByRemote();

            if (_pillRemoteReset != null && _lblWorkDayNote != null)
            {
                _isRemoteResetBadgeVisible = recentlyReset;
                _pillRemoteReset.Visible = recentlyReset;
                if (recentlyReset)
                {
                    int x = _pillRemoteReset.Right + Math.Max(6, (int)Math.Round(8 * _dpiScale));
                    int avail = Math.Max(80, _pillRemoteReset.Parent.Width - x - Math.Max(10, (int)Math.Round(14 * _dpiScale)));
                    _lblWorkDayNote.Location = new Point(x, _pillRemoteReset.Top);
                    _lblWorkDayNote.Width = avail;
                    _lblWorkDayNote.Text = "手機起身走動達標，本輪久坐計時已重置";
                }
                else
                {
                    int pad = Math.Max(10, (int)Math.Round(14 * _dpiScale));
                    _lblWorkDayNote.Location = new Point(pad, _pillRemoteReset.Top);
                    _lblWorkDayNote.Width = Math.Max(120, _pillRemoteReset.Parent.Width - pad * 2);
                    _lblWorkDayNote.Text = "支援跨午夜班表（例 22:00 – 06:00），依開始工作時所屬星期判定。";
                }
            }
        }

        private void UpdateNightStatusBanner(AppSettings draft, SchedulePolicy policy)
        {
            if (!draft.ScheduleEnabled)
            {
                _statusPill.ApplyTone(PillTone.Lock, "夜間睡眠排程已暫停（僅可手動測試霸屏）", true);
                return;
            }

            TimeSpan? untilNext = policy.GetTimeUntilNextLock(DateTime.Now);
            if (!untilNext.HasValue)
            {
                _statusPill.ApplyTone(PillTone.Warn, "尚未勾選任何星期，夜間排程不會自動觸發", true);
            }
            else if (untilNext.Value == TimeSpan.Zero)
            {
                _statusPill.ApplyTone(PillTone.Lock, "目前正處於夜間睡眠鎖定時段內", true);
            }
            else
            {
                _statusPill.ApplyTone(
                    PillTone.Active,
                    string.Format(
                        "夜間守護待命中 · 距下次鎖定 {0:D2} 小時 {1:D2} 分 {2:D2} 秒",
                        (int)untilNext.Value.TotalHours,
                        untilNext.Value.Minutes,
                        untilNext.Value.Seconds),
                    true);
            }
        }

        private void UpdateWorkStatusBanner(AppSettings draft, WorkSchedulePolicy workPolicy)
        {
            if (!draft.SedentaryGuardEnabled)
            {
                _statusPill.ApplyTone(PillTone.Neutral, "工作久坐護眼已停用（勾選上方開關並儲存即可啟用）", true);
                return;
            }

            if (workPolicy.WorkStartTime == workPolicy.WorkEndTime)
            {
                _statusPill.ApplyTone(PillTone.Lock, "開始與結束時間相同，工作護眼不會觸發", true);
                return;
            }

            if (!workPolicy.HasAnyEnabledDay())
            {
                _statusPill.ApplyTone(PillTone.Warn, "尚未勾選任何工作星期，工作護眼不會觸發", true);
                return;
            }

            bool recentlyReset = (_syncHooks != null && _syncHooks.IsRecentlyResetByRemote != null)
                && _syncHooks.IsRecentlyResetByRemote();
            if (recentlyReset)
            {
                _statusPill.ApplyTone(PillTone.Active, "已由手機活動重置 · 本輪久坐計時已歸零", true);
                return;
            }

            if (_getWorkStatusSummary != null)
            {
                string live = _getWorkStatusSummary();
                if (!string.IsNullOrEmpty(live) && !live.Contains("已停用"))
                {
                    const string prefix = "工作護眼：";
                    if (live.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        live = live.Substring(prefix.Length);
                    }
                    _statusPill.ApplyTone(PillTone.Info, live, true);
                    _statusPill.ForeColor = ThemeTokens.IceBlueLight;
                    return;
                }
            }

            DateTime now = DateTime.Now;
            if (workPolicy.IsWithinWorkWindow(now))
            {
                _statusPill.ApplyTone(
                    PillTone.Info,
                    "目前位於工作時段內（" + draft.FormatWorkWindowRange() + "），儲存後即開始計時",
                    true);
                _statusPill.ForeColor = ThemeTokens.IceBlueLight;
            }
            else
            {
                DateTime? nextStart = workPolicy.GetNextWorkStart(now);
                if (nextStart.HasValue)
                {
                    TimeSpan wait = nextStart.Value - now;
                    _statusPill.ApplyTone(
                        PillTone.Active,
                        string.Format(
                            "目前非工作時段 · 距下次工作守護 {0} 小時 {1} 分",
                            (int)wait.TotalHours,
                            wait.Minutes),
                        true);
                }
                else
                {
                    _statusPill.ApplyTone(PillTone.Active, "目前非工作時段（" + draft.FormatWorkWindowRange() + "）", true);
                }
            }
        }

        private void UpdateSyncHeaderStatusPill(SyncStatusSnapshot snap)
        {
            if (snap == null)
            {
                _statusPill.ApplyTone(PillTone.Neutral, "裝置同步尚未配對 · 掃描 QR Code 即可雙端對齊", true);
                return;
            }

            switch (snap.State)
            {
                case SyncConnectionState.Connected:
                    _statusPill.ApplyTone(PillTone.Active, "已連線 · " + (string.IsNullOrEmpty(snap.PeerDeviceName) ? "配對裝置" : snap.PeerDeviceName) + "（加密直連中）", true);
                    break;
                case SyncConnectionState.Pairing:
                    _statusPill.ApplyTone(PillTone.Warn, "配對模式開啟中 · 請以手機掃描 QR Code 或輸入 6 位碼", true);
                    break;
                case SyncConnectionState.Searching:
                    _statusPill.ApplyTone(PillTone.Info, "搜尋同區網已配對裝置中...", true);
                    break;
                case SyncConnectionState.Offline:
                    _statusPill.ApplyTone(PillTone.Warn, "目前未在同區網 · 連回 Wi-Fi 後 15 秒內自動補齊", true);
                    break;
                case SyncConnectionState.Error:
                    _statusPill.ApplyTone(PillTone.Lock, string.IsNullOrEmpty(snap.LastErrorMessage) ? "裝置同步發生錯誤" : snap.LastErrorMessage, true);
                    break;
                case SyncConnectionState.Unpaired:
                default:
                    _statusPill.ApplyTone(PillTone.Neutral, "尚未配對裝置 · 零帳號、零伺服器同區網加密同步", true);
                    break;
            }
        }

        public void ApplySyncStatus(SyncStatusSnapshot snapshot)
        {
            if (IsDisposed)
            {
                return;
            }

            if (InvokeRequired)
            {
                if (IsHandleCreated && !IsDisposed)
                {
                    try
                    {
                        BeginInvoke(new Action<SyncStatusSnapshot>(ApplySyncStatusUi), snapshot);
                    }
                    catch
                    {
                    }
                }
                return;
            }

            ApplySyncStatusUi(snapshot);
        }

        private void ApplySyncStatusUi(SyncStatusSnapshot snapshot)
        {
            if (IsDisposed || _pillSyncState == null)
            {
                return;
            }

            _lastSyncSnapshot = snapshot;

            if (_activeTab == SettingsTab.Sync)
            {
                UpdateSyncHeaderStatusPill(snapshot);
            }

            if (snapshot == null)
            {
                _pillSyncState.ApplyTone(PillTone.Neutral, "未配對", true);
                _lblPeerInfo.Text = "本機裝置：" + _baseSettings.DeviceName;
                _lblPinValue.Text = "--- ---";
                _lblPinMeta.ForeColor = ThemeTokens.TextMuted;
                _lblPinMeta.Text = "未啟用";
                _lblLocalEndpoint.Text = "IP: — : " + _baseSettings.SyncListenPort;
                _lblLastSync.Text = "上次同步：尚未配對";
                _lblSyncError.Text = "";
                _btnStartPairing.Text = "產生配對碼";
                _btnCancelPairing.Visible = false;
                _btnUnpair.Visible = false;
                _btnSyncNow.Enabled = false;
                _lblFirewallHint.ForeColor = ThemeTokens.TextSecondary;
                ShowQrPlaceholder(true);
                return;
            }

            // State badge
            switch (snapshot.State)
            {
                case SyncConnectionState.Connected:
                    _pillSyncState.ApplyTone(PillTone.Active, "已連線", true);
                    break;
                case SyncConnectionState.Pairing:
                    _pillSyncState.ApplyTone(PillTone.Warn, "配對中", true);
                    break;
                case SyncConnectionState.Searching:
                    _pillSyncState.ApplyTone(PillTone.Info, "搜尋中", true);
                    break;
                case SyncConnectionState.Offline:
                    _pillSyncState.ApplyTone(PillTone.Warn, "離線", true);
                    break;
                case SyncConnectionState.Error:
                    _pillSyncState.ApplyTone(PillTone.Lock, "異常", true);
                    break;
                case SyncConnectionState.Unpaired:
                default:
                    _pillSyncState.ApplyTone(PillTone.Neutral, "未配對", true);
                    break;
            }

            string localIpText = string.IsNullOrEmpty(snapshot.LocalIp) ? "未偵測到區網 IP" : snapshot.LocalIp;
            _lblLocalEndpoint.Text = string.Format(
                CultureInfo.InvariantCulture,
                "IP: {0} : {1}",
                localIpText,
                snapshot.ListenPort > 0 ? snapshot.ListenPort : _baseSettings.SyncListenPort);

            if (snapshot.IsPaired)
            {
                string peerName = string.IsNullOrEmpty(snapshot.PeerDeviceName) ? "已配對裝置" : snapshot.PeerDeviceName;
                string peerIp = string.IsNullOrEmpty(snapshot.PeerLastIp) ? "" : " (" + snapshot.PeerLastIp + ")";
                _lblPeerInfo.Text = "已配對：" + peerName + peerIp;
                _lblLastSync.Text = "上次同步：" + FormatLastSyncDisplay(snapshot.LastSyncUtc);
            }
            else
            {
                _lblPeerInfo.Text = "本機裝置：" + _baseSettings.DeviceName;
                _lblLastSync.Text = "上次同步：尚未配對";
            }

            _lblSyncError.Text = snapshot.LastErrorMessage ?? "";
            _lblFirewallHint.ForeColor = snapshot.IsFirewallHintVisible
                ? ThemeTokens.PillWarnText
                : ThemeTokens.TextSecondary;

            PairingSessionInfo pairing = snapshot.ActivePairingSession;
            bool hasActivePairing = (pairing != null && !pairing.IsLockedOut && pairing.GetRemainingSeconds(DateTime.UtcNow) > 0);
            if (hasActivePairing)
            {
                int remSec = pairing.GetRemainingSeconds(DateTime.UtcNow);
                _lblPinValue.Text = pairing.FormattedPin;
                _lblPinMeta.ForeColor = remSec <= 60 ? ThemeTokens.PillWarnText : ThemeTokens.IceBlueLight;
                _lblPinMeta.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    "剩 {0:D2}:{1:D2} · 錯 {2}/{3}",
                    remSec / 60,
                    remSec % 60,
                    pairing.FailedAttempts,
                    SyncConstants.MaxPairingFailures);

                _btnStartPairing.Text = "重新產生";
                _btnCancelPairing.Visible = true;
                _btnUnpair.Visible = false;
                _btnSyncNow.Enabled = false;
                RefreshQrBitmapIfNeeded();
            }
            else
            {
                _lblPinValue.Text = "--- ---";
                if (pairing != null && pairing.IsLockedOut)
                {
                    _lblPinMeta.ForeColor = ThemeTokens.PillLockText;
                    _lblPinMeta.Text = "錯滿 5 次已鎖定";
                }
                else
                {
                    _lblPinMeta.ForeColor = ThemeTokens.TextMuted;
                    _lblPinMeta.Text = snapshot.IsPaired ? "已配對" : "未啟用";
                }

                _btnStartPairing.Text = snapshot.IsPaired ? "重新配對" : "產生配對碼";
                _btnCancelPairing.Visible = false;
                _btnUnpair.Visible = snapshot.IsPaired;
                _btnSyncNow.Enabled = snapshot.IsPaired;
                ShowQrPlaceholder(true);
            }
        }

        private void RefreshQrBitmapIfNeeded()
        {
            PairingSessionInfo pairing = (_lastSyncSnapshot != null) ? _lastSyncSnapshot.ActivePairingSession : null;
            if (pairing == null || string.IsNullOrEmpty(pairing.QrUri) || pairing.IsLockedOut)
            {
                ShowQrPlaceholder(true);
                return;
            }

            int modulePx = Math.Max(4, (int)Math.Round(4f * _dpiScale));
            if (string.Equals(_renderedQrUri, pairing.QrUri, StringComparison.Ordinal)
                && _renderedQrModulePx == modulePx
                && _picQrCode.Image != null)
            {
                ShowQrPlaceholder(false);
                return;
            }

            try
            {
                Bitmap bmp = QrCodeEncoder.RenderBitmap(pairing.QrUri, modulePx, 4);
                ClearQrImage();
                _picQrCode.Image = bmp;
                _renderedQrUri = pairing.QrUri;
                _renderedQrModulePx = modulePx;
                ShowQrPlaceholder(false);
            }
            catch
            {
                ShowQrPlaceholder(true);
            }
        }

        private void ShowQrPlaceholder(bool showPlaceholder)
        {
            if (_picQrCode != null)
            {
                _picQrCode.Visible = !showPlaceholder;
            }
            if (_lblQrPlaceholder != null)
            {
                _lblQrPlaceholder.Visible = showPlaceholder;
            }
            if (_qrOuterCard != null)
            {
                _qrOuterCard.FillColor = showPlaceholder ? ThemeTokens.InputSurface : Color.White;
            }
            if (showPlaceholder)
            {
                ClearQrImage();
            }
        }

        private void ClearQrImage()
        {
            _renderedQrUri = "";
            _renderedQrModulePx = 0;
            if (_picQrCode != null && _picQrCode.Image != null)
            {
                Image old = _picQrCode.Image;
                _picQrCode.Image = null;
                old.Dispose();
            }
        }

        private static string FormatLastSyncDisplay(string isoUtc)
        {
            DateTime utc;
            if (string.IsNullOrEmpty(isoUtc) || !UpdatePolicy.TryParseIsoUtc(isoUtc, out utc))
            {
                return "尚未同步";
            }

            DateTime local = utc.ToLocalTime();
            TimeSpan ago = DateTime.UtcNow - utc.ToUniversalTime();
            if (ago.TotalSeconds >= 0 && ago.TotalSeconds < 60)
            {
                return "剛才同步";
            }
            return local.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        private void ClearSaveFeedback()
        {
            if (!_isLoadingSettings && _lblSaveFeedback != null)
            {
                _lblSaveFeedback.ForeColor = ThemeTokens.TextSecondary;
                _lblSaveFeedback.Text = "設定已修改，請點擊「儲存設定」套用";
            }
        }

        private void OnPreviewMelodyClick(object sender, EventArgs e)
        {
            if (_melodyPlayer == null)
            {
                return;
            }

            if (_melodyPlayer.IsPlaying)
            {
                _melodyPlayer.Stop();
            }
            else
            {
                _melodyPlayer.Play(MelodyKind.Primary, _trkMusicVolume.Value);
            }
        }

        private void StopMelodyPreview()
        {
            if (_melodyPlayer != null)
            {
                _melodyPlayer.Stop();
            }
        }

        private void OnMelodyPlaybackStateChanged(bool isPlaying)
        {
            if (IsDisposed)
            {
                return;
            }

            if (InvokeRequired)
            {
                if (IsHandleCreated && !IsDisposed)
                {
                    try
                    {
                        BeginInvoke(new Action<bool>(UpdatePreviewButtonState), isPlaying);
                    }
                    catch
                    {
                    }
                }
                return;
            }

            UpdatePreviewButtonState(isPlaying);
        }

        private void UpdatePreviewButtonState(bool isPlaying)
        {
            if (IsDisposed || _btnPreviewMelody == null)
            {
                return;
            }

            if (isPlaying)
            {
                _btnPreviewMelody.Text = "■ 停止試聽";
                _btnPreviewMelody.FillColor = ThemeTokens.AmberButtonBg;
                _btnPreviewMelody.HoverColor = ThemeTokens.AmberButtonHover;
                _btnPreviewMelody.BorderWidth = 0f;
                _btnPreviewMelody.ForeColor = Color.White;
            }
            else
            {
                _btnPreviewMelody.Text = "♪ 試聽舒眠音樂";
                _btnPreviewMelody.FillColor = ThemeTokens.SecondaryBtnBg;
                _btnPreviewMelody.HoverColor = ThemeTokens.SecondaryBtnHover;
                _btnPreviewMelody.BorderColor = ThemeTokens.SecondaryBtnBorder;
                _btnPreviewMelody.BorderWidth = 1f;
                _btnPreviewMelody.ForeColor = ThemeTokens.TextPrimary;
            }
        }

        private void OnSaveClick(object sender, EventArgs e)
        {
            if (ShouldPromptEnableWorkGuard(_chkSedentaryEnabled.Checked, _workParamsDirtyWhileDisabled))
            {
                string promptText =
                    "您已調整工作久坐／護眼參數，但總開關目前仍為「關閉」狀態。\n\n" +
                    "是否要立即啟用「工作時段久坐與護眼守護」並套用設定？\n\n" +
                    "選「是」：自動開啟總開關並儲存\n" +
                    "選「否」：維持關閉並僅儲存參數";
                bool shouldEnable;
                if (_confirmEnableWorkGuard != null)
                {
                    shouldEnable = _confirmEnableWorkGuard(promptText);
                }
                else
                {
                    shouldEnable = (MessageBox.Show(
                        this,
                        promptText,
                        "工作久坐護眼尚未啟用",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question) == DialogResult.Yes);
                }

                if (shouldEnable)
                {
                    _chkSedentaryEnabled.Checked = true;
                }
            }

            _workParamsDirtyWhileDisabled = false;
            AppSettings updated = BuildSettingsFromUi();
            _baseSettings = updated.Clone();
            if (_onSaveSettings != null)
            {
                _onSaveSettings(updated);
            }

            _lblSaveFeedback.ForeColor = ThemeTokens.PillActiveText;
            _lblSaveFeedback.Text = "✓ 三分頁設定已儲存並立即生效";
            UpdateWorkDisabledBannerState();
            UpdateWindowPreview();
        }

        private void OnStartPairingClick(object sender, EventArgs e)
        {
            if (_syncHooks == null || _syncHooks.StartPairingSession == null)
            {
                return;
            }
            _syncHooks.StartPairingSession();
            if (_syncHooks.GetStatusSnapshot != null)
            {
                ApplySyncStatusUi(_syncHooks.GetStatusSnapshot());
            }
        }

        private void OnCancelPairingClick(object sender, EventArgs e)
        {
            if (_syncHooks == null || _syncHooks.CancelPairingSession == null)
            {
                return;
            }
            _syncHooks.CancelPairingSession();
            if (_syncHooks.GetStatusSnapshot != null)
            {
                ApplySyncStatusUi(_syncHooks.GetStatusSnapshot());
            }
        }

        private void OnSyncNowClick(object sender, EventArgs e)
        {
            if (_syncHooks == null || _syncHooks.TriggerImmediateSync == null)
            {
                return;
            }
            bool pushed = _syncHooks.TriggerImmediateSync();
            _lblSaveFeedback.ForeColor = pushed ? ThemeTokens.IceBlueLight : ThemeTokens.PillWarnText;
            _lblSaveFeedback.Text = pushed
                ? "↻ 已送出同步請求"
                : "目前尚未連線到配對裝置，請確認同一 Wi-Fi";
        }

        private void OnUnpairClick(object sender, EventArgs e)
        {
            if (_syncHooks == null || _syncHooks.Unpair == null)
            {
                return;
            }
            DialogResult confirm = MessageBox.Show(
                this,
                "確定要解除目前的裝置配對嗎？\n\n解除後兩端將停止同步，保留各自目前設定；日後可隨時重新掃描 QR Code 配對。",
                "確認解除配對",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Question);
            if (confirm != DialogResult.OK)
            {
                return;
            }
            _syncHooks.Unpair();
            if (_syncHooks.GetStatusSnapshot != null)
            {
                ApplySyncStatusUi(_syncHooks.GetStatusSnapshot());
            }
        }

        private void OnRunTestClick(object sender, EventArgs e)
        {
            int idx = _cmbTestSeconds.SelectedIndex;
            int seconds = (idx >= 0 && idx < TestSecondValues.Length) ? TestSecondValues[idx] : 15;

            DialogResult confirm = MessageBox.Show(
                this,
                string.Format(
                    "即將啟動 {0} 秒真實霸屏測試：\n\n" +
                    "• 所有螢幕將被全黑視窗覆蓋並置頂\n" +
                    "• 滑鼠游標將隱藏並鎖定於主螢幕中央\n" +
                    "• 鍵盤輸入將被攔截（仍保留系統 Ctrl+Alt+Del）\n" +
                    "• 若已開啟鎖屏自動靜音，將一併驗證靜音與倒數結束恢復原音量\n" +
                    "• 測試模式不會關閉 Steam 等程式\n\n" +
                    "倒數 {0} 秒結束後將自動完整歸還控制權。確定現在測試？",
                    seconds),
                "確認開始霸屏測試",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Information);

            if (confirm != DialogResult.OK)
            {
                return;
            }

            StopMelodyPreview();
            AppSettings previewSettings = BuildSettingsFromUi();
            if (_onRequestTestLock != null)
            {
                _onRequestTestLock(seconds, previewSettings);
            }
        }

        private void OnPreviewEyeCareClick(object sender, EventArgs e)
        {
            // Intentionally keep SettingsForm open & focused so the user can directly observe
            // the bottom-center floating banner without losing window focus.
            if (_onRequestPreviewEyeCare != null)
            {
                _onRequestPreviewEyeCare();
            }
        }

        private void OnTestSedentaryBreakClick(object sender, EventArgs e)
        {
            DialogResult confirm = MessageBox.Show(
                this,
                "即將啟動 15 秒工作久坐霸屏測試：\n\n" +
                "• 所有螢幕將以午夜藍黑護眼畫面覆蓋並置頂 15 秒\n" +
                "• 背景運行中的程式與系統音量皆不受影響（人休息，機器不停工）\n" +
                "• 滑鼠游標保持可見，您可實測長按畫面底部「緊急解鎖」按鈕 3 秒解除霸屏\n" +
                "• 或等待 15 秒自然倒數歸零自動歸還桌面與鍵盤控制權\n\n" +
                "確定現在測試？",
                "確認開始久坐霸屏測試",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Information);

            if (confirm != DialogResult.OK)
            {
                return;
            }

            StopMelodyPreview();
            if (_onRequestTestSedentaryBreak != null)
            {
                _onRequestTestSedentaryBreak(SedentaryBreakStateMachine.DefaultSedentaryTestSeconds);
            }
        }

        public void ApplyUpdateSnapshot(UpdateStatusSnapshot snapshot)
        {
            if (IsDisposed)
            {
                return;
            }

            if (InvokeRequired)
            {
                if (IsHandleCreated && !IsDisposed)
                {
                    try
                    {
                        BeginInvoke(new Action<UpdateStatusSnapshot>(ApplyUpdateSnapshotUi), snapshot);
                    }
                    catch
                    {
                    }
                }
                return;
            }

            ApplyUpdateSnapshotUi(snapshot);
        }

        private void ApplyUpdateSnapshotUi(UpdateStatusSnapshot snapshot)
        {
            if (IsDisposed || _cardAppUpdate == null)
            {
                return;
            }

            _lastUpdateSnapshot = snapshot;

            if (snapshot == null)
            {
                SetUpdateBannerVisible(false);
                _panelUpdateProgressRow.Visible = false;
                _panelUpdateStatusRow.Visible = true;
                _btnCheckUpdate.Enabled = true;
                _btnUpdateAction.Visible = false;
                _lblUpdateStatus.Width = _panelUpdateStatusRow.Width;
                _lblUpdateStatus.ForeColor = ThemeTokens.TextSecondary;
                _lblUpdateStatus.Text = "目前版本：" + _currentVersionText;
                return;
            }

            UpdateCandidate candidate = snapshot.Candidate;
            bool isProgressState = snapshot.State == UpdateState.Downloading ||
                                   snapshot.State == UpdateState.Verifying ||
                                   snapshot.State == UpdateState.Applying;
            bool isBusy = isProgressState || snapshot.State == UpdateState.Checking;

            _btnCheckUpdate.Enabled = !isBusy;

            bool bannerCandidateEligible = candidate != null &&
                (snapshot.State == UpdateState.UpdateAvailable || snapshot.State == UpdateState.ReadyToInstall) &&
                !string.Equals(candidate.Version.ToString(), _hiddenBannerVersion, StringComparison.Ordinal);

            if (bannerCandidateEligible)
            {
                string verText = "v" + candidate.Version.ToString();
                _lblUpdateBannerTitle.Text = "★ 發現新版本 " + verText;
                string singleLineSummary = string.IsNullOrEmpty(candidate.ReleaseSummary)
                    ? "包含穩定性改善與功能更新。"
                    : candidate.ReleaseSummary.Replace('\n', ' ');
                _lblUpdateBannerSummary.Text = singleLineSummary;
                if (_toolTip != null)
                {
                    _toolTip.SetToolTip(_lblUpdateBannerSummary, candidate.ReleaseSummary);
                }

                _btnBannerUpdateNow.Text = snapshot.State == UpdateState.ReadyToInstall ? "立即套用" : "立即更新";
                _btnBannerUpdateNow.Enabled = true;
                _btnBannerSnooze.Enabled = true;
                _btnBannerSkip.Enabled = true;
            }
            SetUpdateBannerVisible(bannerCandidateEligible);

            if (isProgressState)
            {
                _panelUpdateStatusRow.Visible = false;
                _panelUpdateProgressRow.Visible = true;

                int pct = Math.Max(0, Math.Min(100, snapshot.ProgressPercent));
                int innerTrackW = Math.Max(0, _progressTrack.Width - 2);
                _progressFill.Width = (int)Math.Round(innerTrackW * (pct / 100.0));

                if (snapshot.State == UpdateState.Downloading)
                {
                    _lblDownloadProgress.Text = FormatProgressLabel(pct, snapshot.BytesReceived, snapshot.TotalBytes);
                    _btnCancelUpdate.Enabled = true;
                }
                else if (snapshot.State == UpdateState.Verifying)
                {
                    _lblDownloadProgress.Text = "校驗 SHA-256...";
                    _btnCancelUpdate.Enabled = false;
                }
                else
                {
                    _lblDownloadProgress.Text = "套用更新中...";
                    _btnCancelUpdate.Enabled = false;
                }
                return;
            }

            _panelUpdateProgressRow.Visible = false;
            _panelUpdateStatusRow.Visible = true;
            bool showActionButton = false;
            _btnUpdateAction.Visible = false;
            _isActionButtonWebFallback = false;

            switch (snapshot.State)
            {
                case UpdateState.Checking:
                    _lblUpdateStatus.ForeColor = ThemeTokens.IceBlueLight;
                    _lblUpdateStatus.Text = "● 正在檢查更新...";
                    break;
                case UpdateState.UpToDate:
                    _lblUpdateStatus.ForeColor = ThemeTokens.PillActiveText;
                    _lblUpdateStatus.Text = "✓ " + (string.IsNullOrEmpty(snapshot.StatusMessage) ? "目前已是最新版本" : snapshot.StatusMessage);
                    break;
                case UpdateState.UpdateAvailable:
                    _lblUpdateStatus.ForeColor = ThemeTokens.IceBlueLight;
                    _lblUpdateStatus.Text = "● " + (string.IsNullOrEmpty(snapshot.StatusMessage) ? "發現新版本，可點上方「立即更新」" : snapshot.StatusMessage);
                    break;
                case UpdateState.ReadyToInstall:
                    _lblUpdateStatus.ForeColor = ThemeTokens.PillActiveText;
                    _lblUpdateStatus.Text = "✓ 檔案已通過 SHA-256 校驗，準備套用更新";
                    _btnUpdateAction.Text = "立即套用更新";
                    _btnUpdateAction.FillColor = ThemeTokens.IceBlue;
                    _btnUpdateAction.HoverColor = ThemeTokens.IceBlueHover;
                    _btnUpdateAction.ForeColor = ThemeTokens.PrimaryButtonText;
                    _btnUpdateAction.BorderWidth = 0f;
                    showActionButton = true;
                    _btnUpdateAction.Visible = true;
                    break;
                case UpdateState.Error:
                    _lblUpdateStatus.ForeColor = ThemeTokens.PillLockText;
                    _lblUpdateStatus.Text = string.IsNullOrEmpty(snapshot.ErrorMessage)
                        ? UpdatePolicy.GetFriendlyErrorMessage(snapshot.ErrorKind)
                        : snapshot.ErrorMessage;
                    if (_toolTip != null)
                    {
                        _toolTip.SetToolTip(_lblUpdateStatus, _lblUpdateStatus.Text);
                    }
                    if (UpdatePolicy.ShouldShowWebFallbackButton(snapshot.ErrorKind))
                    {
                        _isActionButtonWebFallback = true;
                        _btnUpdateAction.Text = "網頁查看";
                        _btnUpdateAction.FillColor = ThemeTokens.SecondaryBtnBg;
                        _btnUpdateAction.HoverColor = ThemeTokens.SecondaryBtnHover;
                        _btnUpdateAction.ForeColor = ThemeTokens.TextPrimary;
                        _btnUpdateAction.BorderColor = ThemeTokens.SecondaryBtnBorder;
                        _btnUpdateAction.BorderWidth = 1f;
                        showActionButton = true;
                        _btnUpdateAction.Visible = true;
                    }
                    break;
                case UpdateState.Idle:
                default:
                    _lblUpdateStatus.ForeColor = ThemeTokens.TextSecondary;
                    _lblUpdateStatus.Text = string.IsNullOrEmpty(snapshot.StatusMessage)
                        ? "目前版本：" + _currentVersionText
                        : snapshot.StatusMessage;
                    break;
            }

            // Use tracked boolean instead of child Control.Visible getter, which returns false while parent Form is hidden.
            _lblUpdateStatus.Width = showActionButton
                ? Math.Max(120, _panelUpdateStatusRow.Width - _btnUpdateAction.Width - 6)
                : _panelUpdateStatusRow.Width;
        }

        private void SetUpdateBannerVisible(bool visible)
        {
            if (_updateBannerPanel == null || _isUpdateBannerVisible == visible)
            {
                return;
            }

            _isUpdateBannerVisible = visible;
            _updateBannerPanel.Visible = visible;
            ReflowVerticalLayout();
            if (IsHandleCreated && WindowState != FormWindowState.Minimized)
            {
                EnsureFitsWithinWorkingArea(false);
            }
        }

        private static string FormatProgressLabel(int percent, long receivedBytes, long totalBytes)
        {
            double receivedMb = receivedBytes / 1048576.0;
            double totalMb = totalBytes > 0 ? totalBytes / 1048576.0 : receivedMb;
            string format = totalMb >= 1.0 ? "0.0" : "0.00";
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}% ({1}/{2} MB)",
                percent,
                receivedMb.ToString(format, CultureInfo.InvariantCulture),
                totalMb.ToString(format, CultureInfo.InvariantCulture));
        }

        private void OnCheckUpdateClick(object sender, EventArgs e)
        {
            _hiddenBannerVersion = "";
            if (_onRequestCheckUpdate != null)
            {
                _onRequestCheckUpdate();
            }
        }

        private void OnBannerUpdateNowClick(object sender, EventArgs e)
        {
            if (_onRequestStartOrApplyUpdate != null)
            {
                _onRequestStartOrApplyUpdate();
            }
        }

        private void OnBannerSnoozeClick(object sender, EventArgs e)
        {
            if (_onRequestSnoozeUpdate != null)
            {
                _onRequestSnoozeUpdate();
            }
            _lblUpdateStatus.ForeColor = ThemeTokens.TextSecondary;
            _lblUpdateStatus.Text = "已設為 24 小時內不主動提醒，您仍可隨時點擊上方更新。";
        }

        private void OnBannerSkipClick(object sender, EventArgs e)
        {
            if (_lastUpdateSnapshot != null && _lastUpdateSnapshot.Candidate != null)
            {
                _hiddenBannerVersion = _lastUpdateSnapshot.Candidate.Version.ToString();
            }
            SetUpdateBannerVisible(false);
            if (_onRequestSkipUpdate != null)
            {
                _onRequestSkipUpdate();
            }
            _lblUpdateStatus.ForeColor = ThemeTokens.TextSecondary;
            _lblUpdateStatus.Text = "已略過此版本提醒；之後按「檢查更新」仍可安裝。";
        }

        private void OnCancelUpdateClick(object sender, EventArgs e)
        {
            if (_onRequestCancelUpdate != null)
            {
                _onRequestCancelUpdate();
            }
        }

        private void OnUpdateActionClick(object sender, EventArgs e)
        {
            if (_isActionButtonWebFallback)
            {
                string targetUrl = (_lastUpdateSnapshot != null && !string.IsNullOrEmpty(_lastUpdateSnapshot.FallbackReleaseUrl))
                    ? _lastUpdateSnapshot.FallbackReleaseUrl
                    : UpdatePolicy.ReleasesPageUrl;
                Uri validated;
                if (!UpdatePolicy.ValidateHttpsWhitelistUri(targetUrl, out validated))
                {
                    targetUrl = UpdatePolicy.ReleasesPageUrl;
                }
                else
                {
                    targetUrl = validated.AbsoluteUri;
                }

                try
                {
                    Process.Start(new ProcessStartInfo(targetUrl) { UseShellExecute = true });
                }
                catch
                {
                }
                return;
            }

            if (_onRequestStartOrApplyUpdate != null)
            {
                _onRequestStartOrApplyUpdate();
            }
        }

        private void OnViewReleaseNotesClick(object sender, EventArgs e)
        {
            if (_lastUpdateSnapshot == null || _lastUpdateSnapshot.Candidate == null)
            {
                return;
            }

            UpdateCandidate c = _lastUpdateSnapshot.Candidate;
            string notes = string.IsNullOrWhiteSpace(c.ReleaseSummary)
                ? "包含穩定性改善與功能更新。"
                : c.ReleaseSummary;
            string detail = string.Format(
                "版本：{0}\n" +
                "檔案：{1}（{2}）\n" +
                "校驗來源：{3}\n\n" +
                "更新重點：\n{4}",
                c.TagName,
                c.AssetName,
                FormatBytesCompact(c.ExpectedSize),
                string.IsNullOrEmpty(c.ChecksumSource) ? "SHA-256" : c.ChecksumSource,
                notes);

            MessageBox.Show(
                this,
                detail,
                "SleepEnforcer " + c.TagName + " 更新說明",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private static string FormatBytesCompact(long bytes)
        {
            if (bytes >= 1048576L)
            {
                return (bytes / 1048576.0).ToString("0.00", CultureInfo.InvariantCulture) + " MB";
            }
            if (bytes >= 1024L)
            {
                return (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
            }
            return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        }
    }
}

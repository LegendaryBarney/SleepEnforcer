using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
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
    /// Slim collapsible midnight-indigo three-tab Windows GUI (v2.5.1):
    /// 1. Night Sleep Guard (core schedule, single pre-warning checkbox, compact test, 2 collapsed sections)
    /// 2. Workday Sedentary & Eye-Care Guard (auto-detect without work window, dual HP gauges, presets, 1 collapsed section)
    /// 3. LAN Device Sync (connected peer summary without blank QR box, QR/PIN pairing, 4 toggles, 1 collapsed section)
    /// Compact single-line version bar expands automatically on active update states.
    /// Zero native TabControl, strict C# 5.0, BMP-only symbols.
    /// </summary>
    public sealed class SettingsForm : Form
    {
        private const int LogicalRootWidth = 580;
        private const int LogicalMargin = 18;
        private const int LogicalCardWidth = LogicalRootWidth - (LogicalMargin * 2); // 544
        private const int LogicalTabBtnWidth = 178;
        private const int LogicalTabBtnGap = 5; // 178*3 + 5*2 = 544
        private const int LogicalTabBtnHeight = 34;
        private const int LogicalFooterHeight = 52;
        private const int LogicalCompactUpdateBarHeight = 38;
        private const int LogicalExpandedUpdateCardHeight = 92;
        private const int LogicalUpdateBannerHeight = 70;
        private const int LogicalGap = 6;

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

        // Cached baseline preserves non-UI fields (device identity, pairing keys, timestamps, metadata, HP, banner pos)
        private AppSettings _baseSettings;
        private bool _hasUnsavedChanges;
        private int _lastNonZeroPreWarningMinutes = 5;

        // Scrollable body + fixed footer shell (avoids WinForms AutoScroll displacement)
        private Panel _scrollHost;
        private Panel _contentRoot;
        private Panel _footerBar;
        private float _dpiScale = 1.0f;

        // Shared header & 3-tab bar
        private PillBadgeControl _pillBrand;
        private PillBadgeControl _pillHeaderVersion;
        private Label _lblHeaderTitle;
        private PillBadgeControl _statusPill;
        private RoundedButton _btnTabNight;
        private RoundedButton _btnTabWork;
        private RoundedButton _btnTabSync;
        private Panel _panelNightTab;
        private Panel _panelWorkTab;
        private Panel _panelSyncTab;
        private SettingsTab _activeTab = SettingsTab.Night;

        private sealed class WorkRuleRowRefs
        {
            public PillBadgeControl Badge;
            public WrappedTextLabel TextLabel;
        }

        private sealed class SyncToggleRowRefs
        {
            public RoundedCardPanel Row;
            public CheckBox CheckBox;
            public WrappedTextLabel Subtitle;
        }

        // Dynamic update banner (hidden unless UpdateAvailable / ReadyToInstall)
        private RoundedCardPanel _updateBannerPanel;
        private bool _isUpdateBannerVisible;
        private WrappedTextLabel _lblUpdateBannerTitle;
        private WrappedTextLabel _lblUpdateBannerSummary;
        private RoundedButton _btnViewReleaseNotes;
        private RoundedButton _btnBannerUpdateNow;
        private RoundedButton _btnBannerSnooze;
        private RoundedButton _btnBannerSkip;
        private ToolTip _toolTip;

        // Compact single-line App Update bar (expands automatically when update active / error)
        private RoundedCardPanel _cardAppUpdate;
        private PillBadgeControl _lblAppVersionTag;
        private CheckBox _chkAutoCheckUpdates;
        private WrappedTextLabel _lblCompactUpdateStatus;
        private RoundedButton _btnCheckUpdate;
        private Panel _panelUpdateStatusRow;
        private WrappedTextLabel _lblUpdateStatus;
        private RoundedButton _btnUpdateAction;
        private Panel _panelUpdateProgressRow;
        private RoundedCardPanel _progressTrack;
        private Panel _progressFill;
        private WrappedTextLabel _lblDownloadProgress;
        private RoundedButton _btnCancelUpdate;
        private bool _isUpdateCardExpanded;
        private bool _isUpdateProgressRowVisible;
        private bool _isUpdateActionVisible;
        private bool _isReminderDisabledHintVisible;
        private bool _isUnpairButtonVisible;

        // Update state cache
        private UpdateStatusSnapshot _lastUpdateSnapshot;
        private string _hiddenBannerVersion = "";
        private string _currentVersionText = "v2.5.1";
        private bool _isActionButtonWebFallback;
        private bool _isReflowing;

        // Night tab controls
        private RoundedCardPanel _cardNightSchedule;
        private RoundedCardPanel _cardNightQuick;
        private CollapsibleHeaderControl _hdrNightReminder;
        private RoundedCardPanel _bodyNightReminder;
        private CollapsibleHeaderControl _hdrNightAdvanced;
        private RoundedCardPanel _bodyNightAdvanced;

        private Label _lblNightTitle;
        private CheckBox _chkScheduleEnabled;
        private Label _lblNightStart;
        private RoundedCardPanel _dtpWrap;
        private DateTimePicker _dtpStartTime;
        private Label _lblNightDuration;
        private NumericUpDown _nudDuration;
        private Label _lblNightMinutesUnit;
        private PillBadgeControl _pillWindowRange;
        private Label _lblNightQuick;
        private readonly RoundedButton[] _nightPresetButtons = new RoundedButton[4];
        private Label _lblNightDays;
        private RoundedButton _btnAllDays;
        private RoundedButton _btnWeekdays;
        private RoundedCardPanel _nightCallout;
        private WrappedTextLabel _lblWindowPreview;
        private WrappedTextLabel _lblDayHint;
        private readonly CheckBox[] _dayCheckBoxes = new CheckBox[7];
        private CheckBox _chkEnablePreWarning;
        private WrappedTextLabel _lblPreWarningQuickSummary;
        private Panel _quickDivider;
        private Label _lblSafeTest;
        private PillBadgeControl _pillSafeCap;
        private Label _lblPreWarnTime;
        private ComboBox _cmbPreWarning;
        private Label _lblPreWarnMode;
        private ComboBox _cmbReminderMode;
        private Label _lblMusicVolumeTitle;
        private TrackBar _trkMusicVolume;
        private Label _lblMusicVolumeValue;
        private RoundedButton _btnPreviewMelody;
        private Label _lblReminderMsgTitle;
        private TextBox _txtReminderMessage;
        private CheckBox _chkAutoMuteOnLock;
        private CheckBox _chkAutoStart;
        private CheckBox _chkBlockControllers;
        private ComboBox _cmbTestSeconds;
        private RoundedButton _btnRunTest;
        private WrappedTextLabel _lblReminderDisabledHint;

        // Work sedentary/eye-care tab controls (auto-detect, zero work window UI)
        private RoundedCardPanel _workDisabledBanner;
        private WrappedTextLabel _lblWorkDisabledBanner;
        private bool _isWorkDisabledBannerVisible;
        private bool _workParamsDirtyWhileDisabled;
        private RoundedCardPanel _cardWorkHeader;
        private RoundedCardPanel _cardWorkHp;
        private RoundedCardPanel _cardWorkPresets;
        private CollapsibleHeaderControl _hdrWorkCustom;
        private RoundedCardPanel _bodyWorkCustom;

        private Label _lblWorkHeaderTitle;
        private CheckBox _chkSedentaryEnabled;
        private WrappedTextLabel _lblWorkAutoDetectCaption;
        private PillBadgeControl _pillRemoteReset;
        private bool _isRemoteResetBadgeVisible;
        private Label _lblWorkHpTitle;
        private PillBadgeControl _pillDailyLocal;
        private HealthBarControl _eyeHpBar;
        private HealthBarControl _sedentaryHpBar;
        private Label _lblWorkPresetsTitle;
        private RoundedButton _btnFlowBalanced;
        private RoundedButton _btnStrictHealth;
        private RoundedButton _btnDeepFlow;
        private RoundedCardPanel _workSummaryBox;
        private Label _lblEyeIntervalTitle;
        private NumericUpDown _nudEyeInterval;
        private Label _lblEyeIntervalUnit;
        private Label _lblEyeDurationTitle;
        private NumericUpDown _nudEyeDuration;
        private Label _lblEyeDurationUnit;
        private Label _lblSedentaryMultTitle;
        private NumericUpDown _nudSedentaryMultiplier;
        private Label _lblSedentaryMultUnit;
        private Label _lblSedentaryBreakTitle;
        private NumericUpDown _nudSedentaryBreakMinutes;
        private Label _lblSedentaryBreakUnit;
        private readonly List<WorkRuleRowRefs> _workRuleRows = new List<WorkRuleRowRefs>();
        private WrappedTextLabel _lblSedentarySummary;
        private RoundedButton _btnPreviewEyeCare;
        private RoundedButton _btnTestSedentaryBreak;

        // Device sync tab controls
        private RoundedCardPanel _cardSyncPairing;
        private RoundedCardPanel _cardSyncToggles;
        private CollapsibleHeaderControl _hdrSyncAdvanced;
        private RoundedCardPanel _bodySyncAdvanced;

        private Label _lblSyncPairTitle;
        private PillBadgeControl _pillSyncState;
        private Panel _panelSyncPairedSummary;
        private RoundedCardPanel _peerInset;
        private WrappedTextLabel _lblPairedName;
        private WrappedTextLabel _lblPairedMeta;
        private RoundedButton _btnSyncNow;
        private RoundedButton _btnRepair;
        private Panel _panelSyncUnpairedOrPairing;
        private RoundedCardPanel _qrOuterCard;
        private PictureBox _picQrCode;
        private WrappedTextLabel _lblQrPlaceholder;
        private WrappedTextLabel _lblPeerInfo;
        private RoundedCardPanel _pinBox;
        private WrappedTextLabel _lblPinTitle;
        private WrappedTextLabel _lblPinValue;
        private WrappedTextLabel _lblPinMeta;
        private WrappedTextLabel _lblPairingHint;
        private WrappedTextLabel _lblSyncError;
        private RoundedButton _btnStartPairing;
        private RoundedButton _btnCancelPairing;
        private Label _lblSyncTogglesTitle;
        private PillBadgeControl _pillSyncIntersect;
        private readonly List<SyncToggleRowRefs> _syncToggleRows = new List<SyncToggleRowRefs>();
        private WrappedTextLabel _lblLocalEndpoint;
        private WrappedTextLabel _lblFirewallHint;
        private WrappedTextLabel _lblSyncSec1;
        private WrappedTextLabel _lblSyncSec2;
        private RoundedButton _btnUnpair;
        private CheckBox _chkSyncNight;
        private CheckBox _chkSyncAudio;
        private CheckBox _chkSyncWork;
        private CheckBox _chkSyncActivity;
        private bool _isPairedSummaryActive;
        private bool _isSyncErrorVisible;
        private SyncStatusSnapshot _lastSyncSnapshot;
        private string _renderedQrUri = "";
        private int _renderedQrModulePx;

        // Shared footer
        private RoundedButton _btnSave;
        private RoundedButton _btnMinimize;
        private WrappedTextLabel _lblSaveFeedback;
        private Timer _statusRefreshTimer;

        private bool _forceRealClose;
        private bool _isLoadingSettings;
        private Font _tabFontActive;
        private Font _tabFontInactive;

        // Display order: Mon(1), Tue(2), Wed(3), Thu(4), Fri(5), Sat(6), Sun(0)
        private static readonly int[] DayDisplayOrder = new int[] { 1, 2, 3, 4, 5, 6, 0 };
        private static readonly string[] DayLabels = new string[] { "日", "一", "二", "三", "四", "五", "六" };
        private static readonly int[] NonZeroPreWarningValues = new int[] { 5, 10, 15 };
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

        public bool HasUnsavedChanges
        {
            get { return _hasUnsavedChanges; }
        }

        internal bool IsUpdateBannerVisibleInternal
        {
            get { return _isUpdateBannerVisible; }
        }

        internal bool IsUpdateCardExpandedInternal
        {
            get { return _isUpdateCardExpanded; }
        }

        internal int ContentRootWidthInternal
        {
            get { return _contentRoot != null ? _contentRoot.Width : 0; }
        }

        internal int ActiveTabHeightInternal
        {
            get
            {
                Panel active = GetActiveTabPanel();
                return active != null ? active.Height : 0;
            }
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

        internal bool IsPairedSummaryVisibleInternal
        {
            get { return _isPairedSummaryActive; }
        }

        internal bool IsQrCardVisibleInternal
        {
            get { return !_isPairedSummaryActive; }
        }

        internal bool IsWorkDisabledBannerVisibleInternal
        {
            get { return _isWorkDisabledBannerVisible; }
        }

        internal bool IsWorkParamsDirtyWhileDisabledInternal
        {
            get { return _workParamsDirtyWhileDisabled; }
        }

        internal string NightStartTimeTextForTest
        {
            get { return _dtpStartTime != null ? _dtpStartTime.Value.ToString("HH:mm", CultureInfo.InvariantCulture) : ""; }
        }

        internal int NightDurationForTest
        {
            get { return _nudDuration != null ? (int)_nudDuration.Value : 0; }
        }

        internal int EyeIntervalForTest
        {
            get { return _nudEyeInterval != null ? (int)_nudEyeInterval.Value : 0; }
        }

        internal bool HasUnsavedChangesForTest
        {
            get { return _hasUnsavedChanges; }
        }

        internal int MusicVolumeForTest
        {
            get { return _trkMusicVolume != null ? _trkMusicVolume.Value : 0; }
        }

        internal string EyeHpMessageForTest
        {
            get { return _eyeHpBar != null ? _eyeHpBar.CurrentTierMessageInternal : ""; }
        }

        internal string SedentaryHpMessageForTest
        {
            get { return _sedentaryHpBar != null ? _sedentaryHpBar.CurrentTierMessageInternal : ""; }
        }

        internal int EyeHpValueForTest
        {
            get { return _eyeHpBar != null ? _eyeHpBar.Hp : 0; }
        }

        internal int SedentaryHpValueForTest
        {
            get { return _sedentaryHpBar != null ? _sedentaryHpBar.Hp : 0; }
        }

        internal int UpdateCardHeightInternal
        {
            get { return _cardAppUpdate != null ? _cardAppUpdate.Height : 0; }
        }

        internal string SaveFeedbackTextInternal
        {
            get { return _lblSaveFeedback != null ? _lblSaveFeedback.Text : ""; }
        }

        internal bool AreAllSectionsCollapsedInternal
        {
            get
            {
                return !_hdrNightReminder.IsExpanded
                    && !_hdrNightAdvanced.IsExpanded
                    && !_hdrWorkCustom.IsExpanded
                    && !_hdrSyncAdvanced.IsExpanded;
            }
        }

        internal bool HasAnyWorkWindowControlsForTest
        {
            get
            {
                if (_panelWorkTab == null) return false;
                return ContainsWorkWindowControlRecursive(_panelWorkTab);
            }
        }

        private static bool ContainsWorkWindowControlRecursive(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is DateTimePicker) return true;
                string txt = c.Text ?? "";
                if (txt.Contains("開始工作") || txt.Contains("結束工作") || txt.Contains("工作時間區間"))
                {
                    return true;
                }
                if (c.HasChildren && ContainsWorkWindowControlRecursive(c))
                {
                    return true;
                }
            }
            return false;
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
                initialSettings, windowIcon, onSaveSettings, onRequestTestLock, melodyPlayer,
                onRequestPreviewEyeCare, onRequestTestSedentaryBreak, getWorkStatusSummary,
                null, null, null, null, null, null, null, null)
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
                initialSettings, windowIcon, onSaveSettings, onRequestTestLock, melodyPlayer,
                onRequestPreviewEyeCare, onRequestTestSedentaryBreak, getWorkStatusSummary,
                getUpdateSnapshot, onRequestCheckUpdate, onRequestStartOrApplyUpdate,
                onRequestCancelUpdate, onRequestSnoozeUpdate, onRequestSkipUpdate, null, null)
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
                initialSettings, windowIcon, onSaveSettings, onRequestTestLock, melodyPlayer,
                onRequestPreviewEyeCare, onRequestTestSedentaryBreak, getWorkStatusSummary,
                getUpdateSnapshot, onRequestCheckUpdate, onRequestStartOrApplyUpdate,
                onRequestCancelUpdate, onRequestSnoozeUpdate, onRequestSkipUpdate, syncHooks, null)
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
            Font = new Font(ThemeTokens.UiFontFamily, 9.0f, FontStyle.Regular);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(LogicalRootWidth, 610);

            _tabFontActive = new Font(ThemeTokens.UiFontFamily, 9.4f, FontStyle.Bold);
            _tabFontInactive = new Font(ThemeTokens.UiFontFamily, 9.0f, FontStyle.Regular);
            _toolTip = new ToolTip();

            BuildLayout();
            ResumeLayout(true);

            _dpiScale = CurrentAutoScaleDimensions.Width / 96f;
            if (_dpiScale <= 0f) _dpiScale = 1.0f;

            LoadFromSettings(_baseSettings);
            SelectTab(SettingsTab.Night);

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

            ReflowVerticalLayout();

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
            return "v2.5.1";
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

            ReflowVerticalLayout();
            if (IsHandleCreated && WindowState != FormWindowState.Minimized)
            {
                EnsureFitsWithinWorkingArea(false);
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
                        BeginInvoke(new Action<AppSettings>(RefreshFromSettings), settings);
                    }
                    catch
                    {
                    }
                }
                return;
            }

            _baseSettings = (settings != null ? settings.Clone() : new AppSettings());
            LoadFromSettings(_baseSettings);
            UpdateWindowPreview();
            RefreshHealthStatsUi(_baseSettings);
            _hasUnsavedChanges = false;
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

        public void NotifyRemoteUpdateWhileDirty()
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
                        BeginInvoke(new Action(NotifyRemoteUpdateWhileDirty));
                    }
                    catch
                    {
                    }
                }
                return;
            }

            if (_lblSaveFeedback != null)
            {
                _lblSaveFeedback.ForeColor = ThemeTokens.PillWarnText;
                _lblSaveFeedback.Text = "收到遠端新設定，儲存或重新開啟將套用";
            }
        }

        public void RefreshHealthStatsUi(AppSettings settings)
        {
            if (IsDisposed || settings == null)
            {
                return;
            }

            if (InvokeRequired)
            {
                if (IsHandleCreated && !IsDisposed)
                {
                    try
                    {
                        BeginInvoke(new Action<AppSettings>(RefreshHealthStatsUi), settings);
                    }
                    catch
                    {
                    }
                }
                return;
            }

            AppSettings statsCopy = settings.Clone();
            DailyHealthStats.RolloverIfNewDay(statsCopy, DateTime.Now);

            if (_baseSettings != null)
            {
                _baseSettings.HealthStatsDate = statsCopy.HealthStatsDate;
                _baseSettings.EyeRemindedCount = statsCopy.EyeRemindedCount;
                _baseSettings.EyeCompletedCount = statsCopy.EyeCompletedCount;
                _baseSettings.EyeHp = statsCopy.EyeHp;
                _baseSettings.SedentaryRemindedCount = statsCopy.SedentaryRemindedCount;
                _baseSettings.SedentaryCompletedCount = statsCopy.SedentaryCompletedCount;
                _baseSettings.SedentaryHp = statsCopy.SedentaryHp;
            }

            if (_eyeHpBar != null)
            {
                _eyeHpBar.ApplyStats(statsCopy.EyeHp, statsCopy.EyeRemindedCount, statsCopy.EyeCompletedCount, false);
            }
            if (_sedentaryHpBar != null)
            {
                _sedentaryHpBar.ApplyStats(statsCopy.SedentaryHp, statsCopy.SedentaryRemindedCount, statsCopy.SedentaryCompletedCount, true);
            }
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible && !_hasUnsavedChanges && _baseSettings != null)
            {
                RefreshFromSettings(_baseSettings);
            }
        }

        private sealed class FontReferenceComparer : IEqualityComparer<Font>
        {
            public bool Equals(Font x, Font y)
            {
                return object.ReferenceEquals(x, y);
            }

            public int GetHashCode(Font obj)
            {
                return obj != null ? RuntimeHelpers.GetHashCode(obj) : 0;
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

        internal Control PeerInsetInternal
        {
            get { return _peerInset; }
        }

        internal RoundedButton SyncNowButtonInternal
        {
            get { return _btnSyncNow; }
        }

        internal RoundedButton RepairButtonInternal
        {
            get { return _btnRepair; }
        }

        internal WrappedTextLabel PairedNameLabelInternal
        {
            get { return _lblPairedName; }
        }

        internal WrappedTextLabel PairedMetaLabelInternal
        {
            get { return _lblPairedMeta; }
        }

        internal WrappedTextLabel PinTitleLabelInternal
        {
            get { return _lblPinTitle; }
        }

        internal WrappedTextLabel PinMetaLabelInternal
        {
            get { return _lblPinMeta; }
        }

        internal bool IsScrollHostAutoScrollInternal
        {
            get { return _scrollHost != null && _scrollHost.AutoScroll; }
        }

        internal int IdealWindowHeightInternal
        {
            get
            {
                int autoScrollMarginH = _scrollHost != null ? _scrollHost.AutoScrollMargin.Height : 0;
                int nonClientHeight = Math.Max(0, Height - ClientSize.Height);
                return _contentRoot.Height + autoScrollMarginH + _footerBar.Height + nonClientHeight;
            }
        }

        internal RoundedCardPanel SyncAdvancedBodyInternal
        {
            get { return _bodySyncAdvanced; }
        }

        internal WrappedTextLabel LocalEndpointLabelInternal
        {
            get { return _lblLocalEndpoint; }
        }

        internal WrappedTextLabel FirewallHintLabelInternal
        {
            get { return _lblFirewallHint; }
        }

        internal WrappedTextLabel SyncSec1LabelInternal
        {
            get { return _lblSyncSec1; }
        }

        internal WrappedTextLabel SyncSec2LabelInternal
        {
            get { return _lblSyncSec2; }
        }

        internal RoundedButton UnpairButtonInternal
        {
            get { return _btnUnpair; }
        }

        internal RoundedCardPanel WorkCustomBodyInternal
        {
            get { return _bodyWorkCustom; }
        }

        internal RoundedCardPanel WorkHeaderCardInternal
        {
            get { return _cardWorkHeader; }
        }

        internal RoundedCardPanel NightScheduleCardInternal
        {
            get { return _cardNightSchedule; }
        }

        internal RoundedCardPanel AppUpdateCardInternal
        {
            get { return _cardAppUpdate; }
        }

        internal int ProgressFillWidthInternal
        {
            get { return _progressFill != null ? _progressFill.Width : 0; }
        }

        internal Rectangle SaveFeedbackBoundsInternal
        {
            get { return _lblSaveFeedback != null ? _lblSaveFeedback.Bounds : Rectangle.Empty; }
        }

        internal PillBadgeControl WindowRangePillInternal
        {
            get { return _pillWindowRange; }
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

        internal void SetStartTimeForTest(int hour, int minute)
        {
            _dtpStartTime.Value = DateTime.Today.AddHours(hour).AddMinutes(minute);
        }

        internal void SetEnablePreWarningForTest(bool enabled)
        {
            _chkEnablePreWarning.Checked = enabled;
        }

        internal void SetMusicVolumeForTest(int volume)
        {
            _trkMusicVolume.Value = SleepMelodySynthesizer.NormalizeVolumePercent(volume);
        }

        internal void TriggerSaveForTest()
        {
            OnSaveClick(this, EventArgs.Empty);
        }

        internal void TriggerSyncNowForTest()
        {
            OnSyncNowClick(this, EventArgs.Empty);
        }

        internal void SetSectionExpandedForTest(SettingsTab tab, int sectionIndex, bool expanded)
        {
            if (tab == SettingsTab.Night && sectionIndex == 0)
            {
                _hdrNightReminder.IsExpanded = expanded;
            }
            else if (tab == SettingsTab.Night && sectionIndex == 1)
            {
                _hdrNightAdvanced.IsExpanded = expanded;
            }
            else if (tab == SettingsTab.Work)
            {
                _hdrWorkCustom.IsExpanded = expanded;
            }
            else if (tab == SettingsTab.Sync)
            {
                _hdrSyncAdvanced.IsExpanded = expanded;
            }
            SyncCollapsibleVisibilityAndReflow();
        }

        internal void ApplySimulatedDpiForOffscreenTest(float targetDpiScale, Rectangle workingArea)
        {
            float clamped = ThemeTokens.Clamp(targetDpiScale, 0.75f, 2.5f);
            float factor = clamped / _dpiScale;
            if (Math.Abs(factor - 1.0f) > 0.001f)
            {
                Scale(new SizeF(factor, factor));

                FontReferenceComparer refComparer = new FontReferenceComparer();
                Dictionary<Font, Font> fontMap = new Dictionary<Font, Font>(refComparer);
                HashSet<Font> scaledOutputs = new HashSet<Font>(refComparer);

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
            Dictionary<Font, Font> fontMap,
            HashSet<Font> scaledOutputs)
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
                _scrollHost.AutoScroll = false;
            }

            Size = new Size(targetWidth, targetHeight);

            if (!needsScroll && Height < idealHeight)
            {
                needsScroll = true;
                int clampedW = Math.Min(Math.Max(320, workingArea.Width - 24), desiredWidth + scrollBarWidth);
                if (clampedW > Width)
                {
                    Width = clampedW;
                }
            }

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

            int padRight = Math.Max(10, S(LogicalMargin));
            int padLeft = padRight;
            int gap = Math.Max(6, S(8));
            int saveW = MeasureButtonWidth(_btnSave, 114, 24);
            int minW = MeasureButtonWidth(_btnMinimize, 122, 24);
            int btnH = Math.Max(S(34), MeasureButtonHeight(_btnMinimize, 12));
            _btnSave.Size = new Size(saveW, btnH);
            _btnMinimize.Size = new Size(minW, btnH);

            int top = Math.Max(4, (_footerBar.ClientSize.Height - btnH) / 2);

            _btnMinimize.Location = new Point(Math.Max(padLeft, _footerBar.ClientSize.Width - padRight - minW), top);
            _btnSave.Location = new Point(Math.Max(padLeft, _btnMinimize.Left - gap - saveW), top);

            int feedbackWidth = Math.Max(S(80), _btnSave.Left - padLeft - gap);
            int feedbackH = Math.Max(S(24), _lblSaveFeedback.MeasureRequiredHeight(feedbackWidth));
            _lblSaveFeedback.SetBounds(
                padLeft,
                Math.Max(4, (_footerBar.ClientSize.Height - feedbackH) / 2),
                feedbackWidth,
                feedbackH);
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

        private Panel GetActiveTabPanel()
        {
            switch (_activeTab)
            {
                case SettingsTab.Work:
                    return _panelWorkTab;
                case SettingsTab.Sync:
                    return _panelSyncTab;
                case SettingsTab.Night:
                default:
                    return _panelNightTab;
            }
        }

        private float GetEffectiveDpiScale()
        {
            float scale = _dpiScale;
            if (_contentRoot != null && _contentRoot.Width > 0)
            {
                float widthScale = _contentRoot.Width / (float)LogicalRootWidth;
                if (widthScale >= 0.75f && widthScale <= 2.5f)
                {
                    scale = widthScale;
                }
            }
            return scale <= 0f ? 1.0f : scale;
        }

        private void GetRenderDpi(out float dpiX, out float dpiY)
        {
            ThemeTokens.TryGetControlDpi(this, out dpiX, out dpiY);
        }

        private int MeasureButtonWidth(RoundedButton btn, int minLogicalWidth, int extraPadLogical)
        {
            if (btn == null)
            {
                return S(minLogicalWidth);
            }
            float dpiX;
            float dpiY;
            GetRenderDpi(out dpiX, out dpiY);
            int textW = ThemeTokens.MeasureSingleLineTextWidth(btn.Text ?? "", btn.Font, dpiX, dpiY);
            return Math.Max(S(minLogicalWidth), textW + S(extraPadLogical));
        }

        private int MeasureButtonHeight(RoundedButton btn, int extraPadLogical)
        {
            if (btn == null || btn.Font == null)
            {
                return S(28);
            }
            float dpiX;
            float dpiY;
            GetRenderDpi(out dpiX, out dpiY);
            float effectiveDpiY = dpiY > 0f ? dpiY : 96f;
            int fontH = (int)Math.Ceiling(btn.Font.GetHeight(effectiveDpiY));
            return Math.Max(S(26), fontH + S(extraPadLogical));
        }

        private Size MeasurePillBounds(PillBadgeControl pill, int minLogicalWidth, int minLogicalHeight, int horizPadLogical)
        {
            if (pill == null || pill.Font == null)
            {
                return new Size(S(minLogicalWidth), S(minLogicalHeight));
            }
            float dpiX;
            float dpiY;
            GetRenderDpi(out dpiX, out dpiY);
            using (Bitmap probe = new Bitmap(4, 4))
            {
                if (dpiX > 0f && dpiY > 0f)
                {
                    probe.SetResolution(dpiX, dpiY);
                }
                using (Graphics g = Graphics.FromImage(probe))
                {
                    int dotD = pill.ShowDot ? Math.Max(6, S(7)) : 0;
                    Size s = ThemeTokens.MeasurePillSize(
                        g,
                        pill.Text ?? "",
                        pill.Font,
                        pill.ShowDot,
                        dotD,
                        S(horizPadLogical),
                        S(minLogicalHeight));
                    return new Size(Math.Max(S(minLogicalWidth), s.Width), Math.Max(S(minLogicalHeight), s.Height));
                }
            }
        }

        private int S(int logicalPx)
        {
            return Math.Max(1, (int)Math.Round(logicalPx * GetEffectiveDpiScale()));
        }

        private int GetContentCardWidth()
        {
            int margin = S(LogicalMargin);
            int rootW = (_contentRoot != null && _contentRoot.ClientSize.Width > margin * 2)
                ? _contentRoot.ClientSize.Width
                : S(LogicalRootWidth);
            return Math.Max(S(240), rootW - margin * 2);
        }

        private void SyncCollapsibleVisibilityAndReflow()
        {
            if (_bodyNightReminder != null)
            {
                _bodyNightReminder.Visible = _hdrNightReminder.IsExpanded;
            }
            if (_bodyNightAdvanced != null)
            {
                _bodyNightAdvanced.Visible = _hdrNightAdvanced.IsExpanded;
            }
            if (_bodyWorkCustom != null)
            {
                _bodyWorkCustom.Visible = _hdrWorkCustom.IsExpanded;
            }
            if (_bodySyncAdvanced != null)
            {
                _bodySyncAdvanced.Visible = _hdrSyncAdvanced.IsExpanded;
            }

            ReflowVerticalLayout();
            if (IsHandleCreated && WindowState != FormWindowState.Minimized)
            {
                EnsureFitsWithinWorkingArea(false);
            }
        }

        private void ReflowVerticalLayout()
        {
            if (_isReflowing || _scrollHost == null || _contentRoot == null || _btnTabNight == null
                || _panelNightTab == null || _panelWorkTab == null || _panelSyncTab == null || _cardAppUpdate == null)
            {
                return;
            }

            _isReflowing = true;
            try
            {
                // Always reset scroll offset before shifting child Tops to avoid WinForms AutoScroll displacement.
                _scrollHost.AutoScrollPosition = Point.Empty;

                int margin = S(LogicalMargin);
                int cardWidth = GetContentCardWidth();
                int gap = S(LogicalGap);

                int y = ReflowHeaderAndTabsLayout(margin, cardWidth);

                if (_updateBannerPanel != null && _isUpdateBannerVisible)
                {
                    ReflowUpdateBannerLayout(margin, y, cardWidth);
                    y = _updateBannerPanel.Bottom + gap;
                }

                _panelNightTab.Location = new Point(margin, y);
                _panelNightTab.Width = cardWidth;
                _panelWorkTab.Location = new Point(margin, y);
                _panelWorkTab.Width = cardWidth;
                _panelSyncTab.Location = new Point(margin, y);
                _panelSyncTab.Width = cardWidth;

                ReflowNightTabLayout();
                ReflowWorkTabLayout();
                ReflowSyncTabLayout();

                Panel activePanel = GetActiveTabPanel();
                y = activePanel.Bottom + gap;

                ReflowUpdateCardLayout(margin, y, cardWidth);
                y = _cardAppUpdate.Bottom + gap;

                _contentRoot.Height = y;
                CenterContentRootHorizontally();
            }
            finally
            {
                _isReflowing = false;
            }
        }

        private int ReflowHeaderAndTabsLayout(int margin, int cardWidth)
        {
            int gap = S(LogicalGap);
            int topY = S(9);

            Size verSize = MeasurePillBounds(_pillHeaderVersion, 72, 20, 9);
            _pillHeaderVersion.Size = verSize;
            _pillHeaderVersion.Location = new Point(margin + cardWidth - verSize.Width, topY);

            Size brandSize = MeasurePillBounds(_pillBrand, 134, 20, 9);
            int maxBrandW = Math.Max(S(80), _pillHeaderVersion.Left - margin - S(8));
            _pillBrand.Size = new Size(Math.Min(brandSize.Width, maxBrandW), brandSize.Height);
            _pillBrand.Location = new Point(margin, topY);

            int titleTop = Math.Max(_pillBrand.Bottom, _pillHeaderVersion.Bottom) + S(3);
            if (_lblHeaderTitle != null)
            {
                _lblHeaderTitle.Location = new Point(margin, titleTop);
            }

            int statusTop = (_lblHeaderTitle != null ? _lblHeaderTitle.Bottom : titleTop + S(24)) + S(3);
            Size statusMin = MeasurePillBounds(_statusPill, 120, 24, 10);
            _statusPill.Location = new Point(margin, statusTop);
            _statusPill.Size = new Size(cardWidth, Math.Max(S(24), statusMin.Height));

            int tabY = _statusPill.Bottom + gap;
            int tabGap = S(LogicalTabBtnGap);
            int tabW = Math.Max(S(60), (cardWidth - tabGap * 2) / 3);
            int lastTabW = Math.Max(S(60), cardWidth - (tabW + tabGap) * 2);
            int tabH = Math.Max(S(LogicalTabBtnHeight), MeasureButtonHeight(_btnTabNight, 12));

            _btnTabNight.SetBounds(margin, tabY, tabW, tabH);
            _btnTabWork.SetBounds(margin + tabW + tabGap, tabY, tabW, tabH);
            _btnTabSync.SetBounds(margin + (tabW + tabGap) * 2, tabY, lastTabW, tabH);

            return _btnTabNight.Bottom + gap;
        }

        private void ReflowUpdateBannerLayout(int margin, int y, int cardWidth)
        {
            if (_updateBannerPanel == null)
            {
                return;
            }

            _updateBannerPanel.Location = new Point(margin, y);
            _updateBannerPanel.Width = cardWidth;
            int innerW = _updateBannerPanel.ClientSize.Width;
            int padLeft = S(14);
            int padRight = S(12);
            int gap = S(6);

            int notesW = MeasureButtonWidth(_btnViewReleaseNotes, 72, 16);
            int notesH = Math.Max(S(20), MeasureButtonHeight(_btnViewReleaseNotes, 6));
            _btnViewReleaseNotes.SetBounds(innerW - padRight - notesW, S(6), notesW, notesH);

            int titleW = Math.Max(S(80), _btnViewReleaseNotes.Left - padLeft - gap);
            int titleH = _lblUpdateBannerTitle.MeasureRequiredHeight(titleW);
            _lblUpdateBannerTitle.SetBounds(padLeft, S(7), titleW, titleH);

            int row2Top = Math.Max(_lblUpdateBannerTitle.Bottom, _btnViewReleaseNotes.Bottom) + S(4);

            int nowW = MeasureButtonWidth(_btnBannerUpdateNow, 82, 18);
            int snoozeW = MeasureButtonWidth(_btnBannerSnooze, 76, 16);
            int skipW = MeasureButtonWidth(_btnBannerSkip, 74, 16);
            int btnH = Math.Max(S(28), MeasureButtonHeight(_btnBannerUpdateNow, 10));

            _btnBannerSkip.SetBounds(innerW - padRight - skipW, row2Top, skipW, btnH);
            _btnBannerSnooze.SetBounds(_btnBannerSkip.Left - gap - snoozeW, row2Top, snoozeW, btnH);
            _btnBannerUpdateNow.SetBounds(_btnBannerSnooze.Left - gap - nowW, row2Top, nowW, btnH);

            int sumW = Math.Max(S(80), _btnBannerUpdateNow.Left - padLeft - gap);
            int sumH = Math.Max(btnH, _lblUpdateBannerSummary.MeasureRequiredHeight(sumW));
            _lblUpdateBannerSummary.SetBounds(padLeft, row2Top, sumW, sumH);

            int row2Bottom = Math.Max(_lblUpdateBannerSummary.Bottom, _btnBannerUpdateNow.Bottom);
            _updateBannerPanel.Height = Math.Max(S(LogicalUpdateBannerHeight), row2Bottom + S(8));
        }

        private void ReflowUpdateCardLayout(int margin, int y, int cardWidth)
        {
            if (_cardAppUpdate == null)
            {
                return;
            }

            _cardAppUpdate.Location = new Point(margin, y);
            _cardAppUpdate.Width = cardWidth;
            int innerW = _cardAppUpdate.ClientSize.Width;
            int padX = S(12);
            int gap = S(8);

            Size verSize = MeasurePillBounds(_lblAppVersionTag, 66, 22, 8);
            int checkW = MeasureButtonWidth(_btnCheckUpdate, 102, 20);
            int checkH = Math.Max(S(26), MeasureButtonHeight(_btnCheckUpdate, 10));
            int row1H = Math.Max(Math.Max(verSize.Height, checkH), _chkAutoCheckUpdates.PreferredSize.Height);
            int row1Y = S(6);

            _lblAppVersionTag.SetBounds(padX, row1Y + (row1H - verSize.Height) / 2, verSize.Width, verSize.Height);
            _chkAutoCheckUpdates.Location = new Point(
                _lblAppVersionTag.Right + S(10),
                row1Y + (row1H - _chkAutoCheckUpdates.PreferredSize.Height) / 2);
            _btnCheckUpdate.SetBounds(
                innerW - padX - checkW,
                row1Y + (row1H - checkH) / 2,
                checkW,
                checkH);

            int statusLeft = _chkAutoCheckUpdates.Right + S(8);
            int statusRight = _btnCheckUpdate.Left - gap;
            int statusW = Math.Max(S(40), statusRight - statusLeft);
            int statusH = Math.Max(S(20), _lblCompactUpdateStatus.MeasureRequiredHeight(statusW));
            _lblCompactUpdateStatus.SetBounds(
                statusLeft,
                row1Y + (row1H - statusH) / 2,
                statusW,
                statusH);

            int bottomY = row1Y + row1H + S(6);

            if (_isUpdateCardExpanded)
            {
                int rowW = Math.Max(S(120), innerW - padX * 2);
                int rowTop = bottomY + S(2);

                if (_panelUpdateProgressRow != null && _isUpdateProgressRowVisible)
                {
                    int cancelW = MeasureButtonWidth(_btnCancelUpdate, 74, 18);
                    int cancelH = Math.Max(S(26), MeasureButtonHeight(_btnCancelUpdate, 10));
                    int progTextW = Math.Max(
                        S(130),
                        ThemeTokens.MeasureSingleLineTextWidth("100% (99.9/99.9 MB)", _lblDownloadProgress.Font, this) + S(8));
                    int progRowH = Math.Max(S(30), cancelH + S(4));
                    _panelUpdateProgressRow.SetBounds(padX, rowTop, rowW, progRowH);

                    _btnCancelUpdate.SetBounds(rowW - cancelW, (progRowH - cancelH) / 2, cancelW, cancelH);
                    int maxProgTextW = Math.Min(progTextW, Math.Max(S(80), rowW / 2));
                    int progTextH = _lblDownloadProgress.MeasureRequiredHeight(maxProgTextW);
                    _lblDownloadProgress.SetBounds(
                        _btnCancelUpdate.Left - gap - maxProgTextW,
                        (progRowH - progTextH) / 2,
                        maxProgTextW,
                        progTextH);

                    int trackW = Math.Max(S(60), _lblDownloadProgress.Left - gap);
                    int trackH = S(14);
                    _progressTrack.SetBounds(0, (progRowH - trackH) / 2, trackW, trackH);
                    _progressFill.Top = 1;
                    _progressFill.Left = 1;
                    _progressFill.Height = Math.Max(1, _progressTrack.ClientSize.Height - 2);
                    int pct = (_lastUpdateSnapshot != null) ? Math.Max(0, Math.Min(100, _lastUpdateSnapshot.ProgressPercent)) : 0;
                    _progressFill.Width = (int)Math.Round(Math.Max(0, _progressTrack.ClientSize.Width - 2) * (pct / 100.0));

                    bottomY = _panelUpdateProgressRow.Bottom + S(8);
                }
                else if (_panelUpdateStatusRow != null)
                {
                    bool hasAction = (_btnUpdateAction != null && _isUpdateActionVisible);
                    int actionW = hasAction ? MeasureButtonWidth(_btnUpdateAction, 108, 22) : 0;
                    int actionH = hasAction ? Math.Max(S(28), MeasureButtonHeight(_btnUpdateAction, 10)) : 0;
                    int lblW = hasAction ? Math.Max(S(80), rowW - actionW - gap) : rowW;
                    int lblH = Math.Max(S(24), _lblUpdateStatus.MeasureRequiredHeight(lblW));
                    int rowH = Math.Max(S(34), Math.Max(lblH, actionH) + S(4));

                    _panelUpdateStatusRow.SetBounds(padX, rowTop, rowW, rowH);
                    _lblUpdateStatus.SetBounds(0, (rowH - lblH) / 2, lblW, lblH);
                    if (hasAction)
                    {
                        _btnUpdateAction.SetBounds(rowW - actionW, (rowH - actionH) / 2, actionW, actionH);
                    }

                    bottomY = _panelUpdateStatusRow.Bottom + S(8);
                }
                else
                {
                    bottomY = Math.Max(bottomY, S(LogicalExpandedUpdateCardHeight));
                }
            }

            _cardAppUpdate.Height = Math.Max(
                _isUpdateCardExpanded ? S(LogicalExpandedUpdateCardHeight) : S(LogicalCompactUpdateBarHeight),
                bottomY);
        }

        private void ReflowNightTabLayout()
        {
            if (_panelNightTab == null || _cardNightSchedule == null || _cardNightQuick == null
                || _hdrNightReminder == null || _bodyNightReminder == null
                || _hdrNightAdvanced == null || _bodyNightAdvanced == null)
            {
                return;
            }

            int tabWidth = _panelNightTab.ClientSize.Width;
            int padX = S(14);
            int gap = S(LogicalGap);
            int smallGap = S(4);

            // Card 1: Core Sleep Schedule
            _cardNightSchedule.Width = tabWidth;
            int c1W = _cardNightSchedule.ClientSize.Width;
            int c1InnerW = Math.Max(S(160), c1W - padX * 2);

            _lblNightTitle.Location = new Point(padX, S(10));
            _chkScheduleEnabled.Location = new Point(
                Math.Max(_lblNightTitle.Right + S(8), c1W - padX - _chkScheduleEnabled.PreferredSize.Width),
                S(10));

            int r2Y = Math.Max(_lblNightTitle.Bottom, _chkScheduleEnabled.Bottom) + S(10);
            int dtpW = _dtpStartTime.Width > 0 ? _dtpStartTime.Width : S(84);
            int dtpH = _dtpStartTime.Height > 0 ? _dtpStartTime.Height : S(24);
            _dtpStartTime.Location = new Point(S(2), S(2));
            _dtpWrap.Size = new Size(dtpW + S(4), dtpH + S(4));

            Size winPillSize = MeasurePillBounds(_pillWindowRange, 136, 25, 10);
            _pillWindowRange.Size = winPillSize;

            int r2H = Math.Max(Math.Max(_dtpWrap.Height, _nudDuration.Height), winPillSize.Height);
            _lblNightStart.Location = new Point(padX, r2Y + (r2H - _lblNightStart.PreferredSize.Height) / 2);
            _dtpWrap.Location = new Point(_lblNightStart.Right + S(4), r2Y + (r2H - _dtpWrap.Height) / 2);
            _lblNightDuration.Location = new Point(_dtpWrap.Right + S(10), r2Y + (r2H - _lblNightDuration.PreferredSize.Height) / 2);
            _nudDuration.Location = new Point(_lblNightDuration.Right + S(4), r2Y + (r2H - _nudDuration.Height) / 2);
            _lblNightMinutesUnit.Location = new Point(_nudDuration.Right + S(4), r2Y + (r2H - _lblNightMinutesUnit.PreferredSize.Height) / 2);
            _pillWindowRange.Location = new Point(
                Math.Max(_lblNightMinutesUnit.Right + S(6), c1W - padX - winPillSize.Width),
                r2Y + (r2H - winPillSize.Height) / 2);

            int r3Y = r2Y + r2H + S(8);
            int presetH = Math.Max(S(25), MeasureButtonHeight(_nightPresetButtons[0], 8));
            _lblNightQuick.Location = new Point(padX, r3Y + (presetH - _lblNightQuick.PreferredSize.Height) / 2);
            int px = _lblNightQuick.Right + S(8);
            for (int i = 0; i < _nightPresetButtons.Length; i++)
            {
                RoundedButton btn = _nightPresetButtons[i];
                if (btn != null)
                {
                    int bw = MeasureButtonWidth(btn, 60, 16);
                    btn.SetBounds(px, r3Y, bw, presetH);
                    px = btn.Right + S(8);
                }
            }

            int r4Y = r3Y + presetH + S(8);
            int dayBtnH = Math.Max(S(25), MeasureButtonHeight(_btnAllDays, 8));
            int weekW = MeasureButtonWidth(_btnWeekdays, 52, 14);
            int allW = MeasureButtonWidth(_btnAllDays, 52, 14);
            _btnWeekdays.SetBounds(c1W - padX - weekW, r4Y, weekW, dayBtnH);
            _btnAllDays.SetBounds(_btnWeekdays.Left - S(6) - allW, r4Y, allW, dayBtnH);

            _lblNightDays.Location = new Point(padX, r4Y + (dayBtnH - _lblNightDays.PreferredSize.Height) / 2);
            int dayStartX = _lblNightDays.Right + S(6);
            int dayAvailW = Math.Max(S(140), _btnAllDays.Left - S(8) - dayStartX);
            int daySlotW = dayAvailW / DayDisplayOrder.Length;
            for (int i = 0; i < DayDisplayOrder.Length; i++)
            {
                CheckBox chk = _dayCheckBoxes[DayDisplayOrder[i]];
                if (chk != null)
                {
                    chk.Location = new Point(dayStartX + i * daySlotW, r4Y + (dayBtnH - chk.PreferredSize.Height) / 2);
                }
            }

            int calloutY = r4Y + dayBtnH + S(8);
            _nightCallout.Location = new Point(padX, calloutY);
            _nightCallout.Width = c1InnerW;
            int callTextW = Math.Max(S(100), _nightCallout.ClientSize.Width - S(24));
            int prevH = _lblWindowPreview.MeasureRequiredHeight(callTextW);
            _lblWindowPreview.SetBounds(S(12), S(4), callTextW, prevH);
            int hintH = _lblDayHint.MeasureRequiredHeight(callTextW);
            _lblDayHint.SetBounds(S(12), _lblWindowPreview.Bottom + S(1), callTextW, hintH);
            _nightCallout.Height = _lblDayHint.Bottom + S(5);
            _cardNightSchedule.Height = _nightCallout.Bottom + S(10);

            // Card 2: Pre-warning toggle & quick safe test
            _cardNightQuick.Width = tabWidth;
            int c2W = _cardNightQuick.ClientSize.Width;
            int c2InnerW = Math.Max(S(160), c2W - padX * 2);

            _chkEnablePreWarning.Location = new Point(padX, S(9));
            int sumLeft = _chkEnablePreWarning.Right + S(8);
            int sumW = Math.Max(S(80), c2W - padX - sumLeft);
            int sumH = _lblPreWarningQuickSummary.MeasureRequiredHeight(sumW);
            _lblPreWarningQuickSummary.SetBounds(
                sumLeft,
                _chkEnablePreWarning.Top + (_chkEnablePreWarning.PreferredSize.Height - sumH) / 2,
                sumW,
                sumH);

            int divY = Math.Max(_chkEnablePreWarning.Bottom, _lblPreWarningQuickSummary.Bottom) + S(6);
            _quickDivider.SetBounds(padX, divY, c2InnerW, 1);

            int testY = _quickDivider.Bottom + S(7);
            int runW = MeasureButtonWidth(_btnRunTest, 148, 22);
            int runH = Math.Max(S(30), MeasureButtonHeight(_btnRunTest, 10));
            Size capSize = MeasurePillBounds(_pillSafeCap, 82, 22, 8);
            _pillSafeCap.Size = capSize;
            int testRowH = Math.Max(Math.Max(runH, capSize.Height), _cmbTestSeconds.Height);

            _btnRunTest.SetBounds(c2W - padX - runW, testY + (testRowH - runH) / 2, runW, runH);
            _lblSafeTest.Location = new Point(padX, testY + (testRowH - _lblSafeTest.PreferredSize.Height) / 2);
            int maxCmbW = Math.Max(S(80), _btnRunTest.Left - S(12) - capSize.Width - S(8) - (_lblSafeTest.Right + S(4)));
            _cmbTestSeconds.Width = Math.Min(S(134), maxCmbW);
            _cmbTestSeconds.Location = new Point(_lblSafeTest.Right + S(4), testY + (testRowH - _cmbTestSeconds.Height) / 2);
            _pillSafeCap.Location = new Point(
                Math.Min(_btnRunTest.Left - S(8) - capSize.Width, _cmbTestSeconds.Right + S(8)),
                testY + (testRowH - capSize.Height) / 2);
            _cardNightQuick.Height = testY + testRowH + S(9);

            // Collapsed 1: Bedtime reminder timing & melody
            _hdrNightReminder.Width = tabWidth;
            _hdrNightReminder.Height = S(34);
            _bodyNightReminder.Width = tabWidth;
            int brW = _bodyNightReminder.ClientSize.Width;

            int lblColRight = Math.Max(
                Math.Max(_lblPreWarnTime.PreferredSize.Width, _lblPreWarnMode.PreferredSize.Width),
                _lblMusicVolumeTitle.PreferredSize.Width);
            int inputX = padX + lblColRight + S(8);
            int inputW = Math.Max(S(120), brW - padX - inputX);

            int brY = S(10);
            _cmbPreWarning.SetBounds(inputX, brY, inputW, _cmbPreWarning.Height);
            _lblPreWarnTime.Location = new Point(padX, brY + (_cmbPreWarning.Height - _lblPreWarnTime.PreferredSize.Height) / 2);

            brY = _cmbPreWarning.Bottom + S(8);
            _cmbReminderMode.SetBounds(inputX, brY, inputW, _cmbReminderMode.Height);
            _lblPreWarnMode.Location = new Point(padX, brY + (_cmbReminderMode.Height - _lblPreWarnMode.PreferredSize.Height) / 2);

            brY = _cmbReminderMode.Bottom + S(8);
            int prevBtnW = MeasureButtonWidth(_btnPreviewMelody, 138, 22);
            int prevBtnH = Math.Max(S(28), MeasureButtonHeight(_btnPreviewMelody, 10));
            int volRowH = Math.Max(S(32), prevBtnH);
            _btnPreviewMelody.SetBounds(brW - padX - prevBtnW, brY + (volRowH - prevBtnH) / 2, prevBtnW, prevBtnH);
            int volValW = Math.Max(S(46), ThemeTokens.MeasureSingleLineTextWidth("100%", _lblMusicVolumeValue.Font, this) + S(6));
            _lblMusicVolumeValue.SetBounds(_btnPreviewMelody.Left - S(8) - volValW, brY + (volRowH - S(22)) / 2, volValW, S(22));
            int trkW = Math.Max(S(80), _lblMusicVolumeValue.Left - S(6) - inputX);
            _trkMusicVolume.SetBounds(inputX, brY + (volRowH - S(32)) / 2, trkW, S(32));
            _lblMusicVolumeTitle.Location = new Point(padX, brY + (volRowH - _lblMusicVolumeTitle.PreferredSize.Height) / 2);

            int brBottom = brY + volRowH;
            if (_isReminderDisabledHintVisible)
            {
                int hintW = Math.Max(S(100), brW - padX * 2);
                int rdh = _lblReminderDisabledHint.MeasureRequiredHeight(hintW);
                _lblReminderDisabledHint.SetBounds(padX, brBottom + S(4), hintW, rdh);
                brBottom = _lblReminderDisabledHint.Bottom;
            }
            _bodyNightReminder.Height = brBottom + S(10);

            // Collapsed 2: Advanced protections & personalization
            _hdrNightAdvanced.Width = tabWidth;
            _hdrNightAdvanced.Height = S(34);
            _bodyNightAdvanced.Width = tabWidth;
            int baW = _bodyNightAdvanced.ClientSize.Width;

            int msgX = padX + _lblReminderMsgTitle.PreferredSize.Width + S(8);
            int msgW = Math.Max(S(120), baW - padX - msgX);
            int baY = S(10);
            _txtReminderMessage.Location = new Point(msgX, baY);
            _txtReminderMessage.Width = msgW;
            _lblReminderMsgTitle.Location = new Point(padX, baY + (_txtReminderMessage.Height - _lblReminderMsgTitle.PreferredSize.Height) / 2);

            baY = _txtReminderMessage.Bottom + S(8);
            int maxChkW = Math.Max(S(120), baW - padX * 2);
            _chkAutoMuteOnLock.MaximumSize = new Size(maxChkW, 0);
            _chkAutoMuteOnLock.Location = new Point(padX, baY);
            Size szMute = _chkAutoMuteOnLock.GetPreferredSize(new Size(maxChkW, 0));
            baY += szMute.Height + S(5);
            _chkAutoStart.MaximumSize = new Size(maxChkW, 0);
            _chkAutoStart.Location = new Point(padX, baY);
            Size szStart = _chkAutoStart.GetPreferredSize(new Size(maxChkW, 0));
            baY += szStart.Height + S(5);
            _chkBlockControllers.MaximumSize = new Size(maxChkW, 0);
            _chkBlockControllers.Location = new Point(padX, baY);
            Size szCtrl = _chkBlockControllers.GetPreferredSize(new Size(maxChkW, 0));
            _bodyNightAdvanced.Height = baY + szCtrl.Height + S(10);

            // Vertical stack
            int y = 0;
            _cardNightSchedule.Top = y;
            y = _cardNightSchedule.Bottom + gap;

            _cardNightQuick.Top = y;
            y = _cardNightQuick.Bottom + gap;

            _hdrNightReminder.Top = y;
            y = _hdrNightReminder.Bottom + smallGap;
            if (_hdrNightReminder.IsExpanded)
            {
                _bodyNightReminder.Top = y;
                y = _bodyNightReminder.Bottom + gap;
            }

            _hdrNightAdvanced.Top = y;
            y = _hdrNightAdvanced.Bottom + smallGap;
            if (_hdrNightAdvanced.IsExpanded)
            {
                _bodyNightAdvanced.Top = y;
                y = _bodyNightAdvanced.Bottom + smallGap;
            }

            _panelNightTab.Height = y;
        }

        private void ReflowWorkTabLayout()
        {
            if (_panelWorkTab == null || _workDisabledBanner == null || _cardWorkHeader == null
                || _cardWorkHp == null || _cardWorkPresets == null
                || _hdrWorkCustom == null || _bodyWorkCustom == null)
            {
                return;
            }

            int tabWidth = _panelWorkTab.ClientSize.Width;
            int padX = S(14);
            int gap = S(LogicalGap);
            int smallGap = S(4);

            // Disabled amber banner
            _workDisabledBanner.Width = tabWidth;
            int bannerW = Math.Max(S(100), _workDisabledBanner.ClientSize.Width - padX - S(12));
            int bannerH = Math.Max(S(22), _lblWorkDisabledBanner.MeasureRequiredHeight(bannerW));
            _lblWorkDisabledBanner.SetBounds(padX, S(5), bannerW, bannerH);
            _workDisabledBanner.Height = Math.Max(S(32), _lblWorkDisabledBanner.Bottom + S(5));

            // Card 1: Auto-detect header
            _cardWorkHeader.Width = tabWidth;
            int whW = _cardWorkHeader.ClientSize.Width;
            _lblWorkHeaderTitle.Location = new Point(padX, S(9));
            _chkSedentaryEnabled.Location = new Point(
                Math.Max(_lblWorkHeaderTitle.Right + S(8), whW - padX - _chkSedentaryEnabled.PreferredSize.Width),
                S(9));

            int whRow2Y = Math.Max(_lblWorkHeaderTitle.Bottom, _chkSedentaryEnabled.Bottom) + S(6);
            Size remoteSize = MeasurePillBounds(_pillRemoteReset, 136, 20, 9);
            _pillRemoteReset.Size = remoteSize;
            _pillRemoteReset.Location = new Point(whW - padX - remoteSize.Width, whRow2Y);

            int capAvailW = _isRemoteResetBadgeVisible
                ? Math.Max(S(80), _pillRemoteReset.Left - padX - S(8))
                : Math.Max(S(80), whW - padX * 2);
            int capH = Math.Max(S(20), _lblWorkAutoDetectCaption.MeasureRequiredHeight(capAvailW));
            _lblWorkAutoDetectCaption.SetBounds(padX, whRow2Y, capAvailW, capH);
            _cardWorkHeader.Height = Math.Max(_lblWorkAutoDetectCaption.Bottom, _isRemoteResetBadgeVisible ? _pillRemoteReset.Bottom : 0) + S(9);

            // Card 2: Dual HP Gauge Card
            _cardWorkHp.Width = tabWidth;
            int hpW = _cardWorkHp.ClientSize.Width;
            int hpInnerW = Math.Max(S(140), hpW - padX * 2);
            _lblWorkHpTitle.Location = new Point(padX, S(8));
            Size localPillSize = MeasurePillBounds(_pillDailyLocal, 168, 20, 9);
            _pillDailyLocal.Size = localPillSize;
            _pillDailyLocal.Location = new Point(hpW - padX - localPillSize.Width, S(7));
            int barTop = Math.Max(_lblWorkHpTitle.Bottom, _pillDailyLocal.Bottom) + S(6);
            int barH = S(45);
            _eyeHpBar.SetBounds(padX, barTop, hpInnerW, barH);
            _sedentaryHpBar.SetBounds(padX, _eyeHpBar.Bottom + S(4), hpInnerW, barH);
            _cardWorkHp.Height = _sedentaryHpBar.Bottom + S(8);

            // Card 3: Quick presets & immediate verification
            _cardWorkPresets.Width = tabWidth;
            int wpW = _cardWorkPresets.ClientSize.Width;
            int wpInnerW = Math.Max(S(160), wpW - padX * 2);
            _lblWorkPresetsTitle.Location = new Point(padX, S(8));
            int pRowY = _lblWorkPresetsTitle.Bottom + S(6);
            int pGap = S(9);
            int pBtnW = Math.Max(S(70), (wpInnerW - pGap * 2) / 3);
            int pLastW = Math.Max(S(70), wpInnerW - (pBtnW + pGap) * 2);
            int pBtnH = Math.Max(S(28), MeasureButtonHeight(_btnFlowBalanced, 10));
            _btnFlowBalanced.SetBounds(padX, pRowY, pBtnW, pBtnH);
            _btnStrictHealth.SetBounds(_btnFlowBalanced.Right + pGap, pRowY, pBtnW, pBtnH);
            _btnDeepFlow.SetBounds(_btnStrictHealth.Right + pGap, pRowY, pLastW, pBtnH);

            int sumBoxY = _btnFlowBalanced.Bottom + S(6);
            _workSummaryBox.Location = new Point(padX, sumBoxY);
            _workSummaryBox.Width = wpInnerW;
            int sTextW = Math.Max(S(100), _workSummaryBox.ClientSize.Width - S(24));
            int sTextH = Math.Max(S(20), _lblSedentarySummary.MeasureRequiredHeight(sTextW));
            _lblSedentarySummary.SetBounds(S(12), S(4), sTextW, sTextH);
            _workSummaryBox.Height = Math.Max(S(28), _lblSedentarySummary.Bottom + S(4));

            int actY = _workSummaryBox.Bottom + S(7);
            int actGap = S(12);
            int actW1 = Math.Max(S(100), (wpInnerW - actGap) / 2);
            int actW2 = Math.Max(S(100), wpInnerW - actW1 - actGap);
            int actH = Math.Max(S(30), MeasureButtonHeight(_btnPreviewEyeCare, 10));
            _btnPreviewEyeCare.SetBounds(padX, actY, actW1, actH);
            _btnTestSedentaryBreak.SetBounds(_btnPreviewEyeCare.Right + actGap, actY, actW2, actH);
            _cardWorkPresets.Height = _btnPreviewEyeCare.Bottom + S(9);

            // Collapsed: Custom intervals & detection details
            _hdrWorkCustom.Width = tabWidth;
            _hdrWorkCustom.Height = S(34);
            _bodyWorkCustom.Width = tabWidth;
            int wcW = _bodyWorkCustom.ClientSize.Width;
            int wcInnerW = Math.Max(S(180), wcW - padX * 2);

            int colGap = S(12);
            int colW = Math.Max(S(120), (wcInnerW - colGap) / 2);
            int col1X = padX;
            int col2X = padX + colW + colGap;
            int nudW = S(64);

            int row1Y = S(10);
            int maxLblW = Math.Max(
                Math.Max(_lblEyeIntervalTitle.PreferredSize.Width, _lblSedentaryMultTitle.PreferredSize.Width),
                Math.Max(_lblEyeDurationTitle.PreferredSize.Width, _lblSedentaryBreakTitle.PreferredSize.Width));
            int row1H = Math.Max(_nudEyeInterval.Height, _nudEyeDuration.Height);
            int c1NudX = col1X + maxLblW + S(4);
            int c2NudX = col2X + maxLblW + S(4);

            _lblEyeIntervalTitle.Location = new Point(col1X, row1Y + (row1H - _lblEyeIntervalTitle.PreferredSize.Height) / 2);
            _nudEyeInterval.SetBounds(c1NudX, row1Y, Math.Min(nudW, Math.Max(S(48), col1X + colW - c1NudX - S(60))), _nudEyeInterval.Height);
            _lblEyeIntervalUnit.Location = new Point(_nudEyeInterval.Right + S(4), row1Y + (row1H - _lblEyeIntervalUnit.PreferredSize.Height) / 2);

            _lblEyeDurationTitle.Location = new Point(col2X, row1Y + (row1H - _lblEyeDurationTitle.PreferredSize.Height) / 2);
            _nudEyeDuration.SetBounds(c2NudX, row1Y, Math.Min(nudW, Math.Max(S(48), wcW - padX - c2NudX - S(60))), _nudEyeDuration.Height);
            _lblEyeDurationUnit.Location = new Point(_nudEyeDuration.Right + S(4), row1Y + (row1H - _lblEyeDurationUnit.PreferredSize.Height) / 2);

            int row2Y = row1Y + row1H + S(8);
            int row2H = Math.Max(_nudSedentaryMultiplier.Height, _nudSedentaryBreakMinutes.Height);
            _lblSedentaryMultTitle.Location = new Point(col1X, row2Y + (row2H - _lblSedentaryMultTitle.PreferredSize.Height) / 2);
            _nudSedentaryMultiplier.SetBounds(c1NudX, row2Y, _nudEyeInterval.Width, _nudSedentaryMultiplier.Height);
            _lblSedentaryMultUnit.Location = new Point(_nudSedentaryMultiplier.Right + S(4), row2Y + (row2H - _lblSedentaryMultUnit.PreferredSize.Height) / 2);

            _lblSedentaryBreakTitle.Location = new Point(col2X, row2Y + (row2H - _lblSedentaryBreakTitle.PreferredSize.Height) / 2);
            _nudSedentaryBreakMinutes.SetBounds(c2NudX, row2Y, _nudEyeDuration.Width, _nudSedentaryBreakMinutes.Height);
            _lblSedentaryBreakUnit.Location = new Point(_nudSedentaryBreakMinutes.Right + S(4), row2Y + (row2H - _lblSedentaryBreakUnit.PreferredSize.Height) / 2);

            int ruleY = row2Y + row2H + S(10);
            int badgeW = S(50);
            for (int i = 0; i < _workRuleRows.Count; i++)
            {
                WorkRuleRowRefs r = _workRuleRows[i];
                Size bs = MeasurePillBounds(r.Badge, 50, 20, 7);
                int bW = Math.Max(badgeW, bs.Width);
                r.Badge.Size = new Size(bW, Math.Max(S(20), bs.Height));
                int txtX = padX + bW + S(8);
                int txtW = Math.Max(S(100), wcW - padX - txtX);
                int txtH = Math.Max(r.Badge.Height, r.TextLabel.MeasureRequiredHeight(txtW));
                r.Badge.Location = new Point(padX, ruleY + (txtH - r.Badge.Height) / 2);
                r.TextLabel.SetBounds(txtX, ruleY, txtW, txtH);
                ruleY = Math.Max(r.Badge.Bottom, r.TextLabel.Bottom) + S(5);
            }
            _bodyWorkCustom.Height = ruleY + S(5);

            // Vertical stack
            int y = 0;
            if (_isWorkDisabledBannerVisible)
            {
                _workDisabledBanner.Top = y;
                y = _workDisabledBanner.Bottom + gap;
            }

            _cardWorkHeader.Top = y;
            y = _cardWorkHeader.Bottom + gap;

            _cardWorkHp.Top = y;
            y = _cardWorkHp.Bottom + gap;

            _cardWorkPresets.Top = y;
            y = _cardWorkPresets.Bottom + gap;

            _hdrWorkCustom.Top = y;
            y = _hdrWorkCustom.Bottom + smallGap;
            if (_hdrWorkCustom.IsExpanded)
            {
                _bodyWorkCustom.Top = y;
                y = _bodyWorkCustom.Bottom + smallGap;
            }

            _panelWorkTab.Height = y;
        }

        private void ReflowSyncTabLayout()
        {
            if (_panelSyncTab == null || _cardSyncPairing == null || _cardSyncToggles == null
                || _hdrSyncAdvanced == null || _bodySyncAdvanced == null
                || _panelSyncPairedSummary == null || _panelSyncUnpairedOrPairing == null)
            {
                return;
            }

            int tabWidth = _panelSyncTab.ClientSize.Width;
            int padX = S(14);
            int gap = S(LogicalGap);
            int smallGap = S(4);
            int bottomPad = S(8);

            // Card 1: Pairing / Connected Peer Summary Card
            _cardSyncPairing.Width = tabWidth;
            int cpW = _cardSyncPairing.ClientSize.Width;
            int cpInnerW = Math.Max(S(160), cpW - padX * 2);

            _lblSyncPairTitle.Location = new Point(padX, S(9));
            Size syncPillSize = MeasurePillBounds(_pillSyncState, 98, 22, 10);
            _pillSyncState.Size = syncPillSize;
            _pillSyncState.Location = new Point(cpW - padX - syncPillSize.Width, S(8));
            int headerBottom = Math.Max(_lblSyncPairTitle.Bottom, _pillSyncState.Bottom) + S(8);

            int subY = headerBottom;

            // Sub-panel A: Connected Peer Summary (ALWAYS computed from actual ClientSize.Width!)
            _panelSyncPairedSummary.Left = 0;
            _panelSyncPairedSummary.Width = cpW;
            _peerInset.Location = new Point(padX, S(2));
            _peerInset.Width = cpInnerW;

            int insetW = _peerInset.ClientSize.Width;
            int innerPad = S(12);
            int btnGap = S(8);
            int repairW = MeasureButtonWidth(_btnRepair, 96, 22);
            int syncNowW = MeasureButtonWidth(_btnSyncNow, 102, 24);
            int peerBtnH = Math.Max(S(28), Math.Max(MeasureButtonHeight(_btnSyncNow, 10), MeasureButtonHeight(_btnRepair, 10)));

            _btnRepair.Size = new Size(repairW, peerBtnH);
            _btnSyncNow.Size = new Size(syncNowW, peerBtnH);
            _btnRepair.Left = Math.Max(innerPad, insetW - innerPad - repairW);
            _btnSyncNow.Left = Math.Max(innerPad, _btnRepair.Left - btnGap - syncNowW);

            int peerTextW = Math.Max(S(80), _btnSyncNow.Left - innerPad - btnGap);
            int nameH = Math.Max(S(20), _lblPairedName.MeasureRequiredHeight(peerTextW));
            int metaH = Math.Max(S(18), _lblPairedMeta.MeasureRequiredHeight(peerTextW));
            int textBlockH = nameH + S(2) + metaH;
            int insetH = Math.Max(S(62), Math.Max(textBlockH + S(18), peerBtnH + S(22)));

            _peerInset.Height = insetH;
            int textTop = (insetH - textBlockH) / 2;
            _lblPairedName.SetBounds(innerPad, textTop, peerTextW, nameH);
            _lblPairedMeta.SetBounds(innerPad, _lblPairedName.Bottom + S(2), peerTextW, metaH);

            int btnTop = (insetH - peerBtnH) / 2;
            _btnSyncNow.Top = btnTop;
            _btnRepair.Top = btnTop;
            _panelSyncPairedSummary.Height = _peerInset.Bottom + S(2);

            // Sub-panel B: QR Code & 6-digit PIN
            _panelSyncUnpairedOrPairing.Left = 0;
            _panelSyncUnpairedOrPairing.Width = cpW;
            int qrSize = S(162);
            _qrOuterCard.SetBounds(padX, 0, qrSize, qrSize);
            _picQrCode.SetBounds(S(4), S(4), Math.Max(S(40), _qrOuterCard.ClientSize.Width - S(8)), Math.Max(S(40), _qrOuterCard.ClientSize.Height - S(8)));
            _lblQrPlaceholder.SetBounds(S(8), S(8), Math.Max(S(40), _qrOuterCard.ClientSize.Width - S(16)), Math.Max(S(40), _qrOuterCard.ClientSize.Height - S(16)));

            int rx = _qrOuterCard.Right + S(14);
            int rw = Math.Max(S(140), cpW - padX - rx);
            int peerInfoH = _lblPeerInfo.MeasureRequiredHeight(rw);
            _lblPeerInfo.SetBounds(rx, S(2), rw, peerInfoH);

            _pinBox.Location = new Point(rx, _lblPeerInfo.Bottom + S(5));
            _pinBox.Width = rw;
            int pinInnerW = _pinBox.ClientSize.Width;
            int pinTitleW = Math.Max(S(60), _lblPinTitle.MeasureNaturalSingleLineWidth() + S(4));
            int pinTitleH = _lblPinTitle.MeasureRequiredHeight(pinTitleW);
            int pinMetaLeft = S(10) + pinTitleW + S(6);
            int pinMetaW = Math.Max(S(60), pinInnerW - S(10) - pinMetaLeft);
            int pinMetaH = _lblPinMeta.MeasureRequiredHeight(pinMetaW);
            int pinHeaderH = Math.Max(pinTitleH, pinMetaH);
            _lblPinTitle.SetBounds(S(10), S(5) + (pinHeaderH - pinTitleH) / 2, pinTitleW, pinTitleH);
            _lblPinMeta.SetBounds(pinMetaLeft, S(5) + (pinHeaderH - pinMetaH) / 2, pinMetaW, pinMetaH);
            int pinValTop = Math.Max(_lblPinTitle.Bottom, _lblPinMeta.Bottom) + S(2);
            int pinValH = Math.Max(S(28), _lblPinValue.MeasureRequiredHeight(Math.Max(S(60), pinInnerW - S(20))));
            _lblPinValue.SetBounds(S(10), pinValTop, Math.Max(S(60), pinInnerW - S(20)), pinValH);
            _pinBox.Height = _lblPinValue.Bottom + S(6);

            int hintTop = _pinBox.Bottom + S(6);
            int pairHintH = _lblPairingHint.MeasureRequiredHeight(rw);
            _lblPairingHint.SetBounds(rx, hintTop, rw, pairHintH);

            int pairBtnH = Math.Max(S(30), Math.Max(MeasureButtonHeight(_btnStartPairing, 10), MeasureButtonHeight(_btnCancelPairing, 10)));
            int pairBtnY = Math.Max(_lblPairingHint.Bottom + S(8), _qrOuterCard.Bottom - pairBtnH);
            int halfW = (rw - S(8)) / 2;
            int rightHalfW = rw - halfW - S(8);
            _btnStartPairing.SetBounds(rx, pairBtnY, halfW, pairBtnH);
            _btnCancelPairing.SetBounds(rx + halfW + S(8), pairBtnY, rightHalfW, pairBtnH);
            _panelSyncUnpairedOrPairing.Height = Math.Max(_qrOuterCard.Bottom, _btnStartPairing.Bottom) + S(4);

            if (_isPairedSummaryActive)
            {
                _panelSyncPairedSummary.Top = subY;
                subY = _panelSyncPairedSummary.Bottom;
            }
            else
            {
                _panelSyncUnpairedOrPairing.Top = subY;
                subY = _panelSyncUnpairedOrPairing.Bottom;
            }

            if (_lblSyncError != null && _isSyncErrorVisible)
            {
                int errH = _lblSyncError.MeasureRequiredHeight(cpInnerW);
                _lblSyncError.SetBounds(padX, subY + S(3), cpInnerW, errH);
                _lblSyncError.Visible = true;
                subY = _lblSyncError.Bottom;
            }
            else if (_lblSyncError != null)
            {
                _lblSyncError.SetBounds(padX, S(8), cpInnerW, S(18));
                _lblSyncError.Visible = false;
            }

            _cardSyncPairing.Height = subY + bottomPad;

            // Card 2: 4 Independent Sync Category Toggles
            _cardSyncToggles.Width = tabWidth;
            int ctW = _cardSyncToggles.ClientSize.Width;
            int ctInnerW = Math.Max(S(160), ctW - padX * 2);

            _lblSyncTogglesTitle.Location = new Point(padX, S(9));
            Size interSize = MeasurePillBounds(_pillSyncIntersect, 148, 21, 9);
            _pillSyncIntersect.Size = interSize;
            _pillSyncIntersect.Location = new Point(ctW - padX - interSize.Width, S(8));
            int rowY = Math.Max(_lblSyncTogglesTitle.Bottom, _pillSyncIntersect.Bottom) + S(7);

            for (int i = 0; i < _syncToggleRows.Count; i++)
            {
                SyncToggleRowRefs r = _syncToggleRows[i];
                r.Row.Location = new Point(padX, rowY);
                r.Row.Width = ctInnerW;
                int rInnerW = r.Row.ClientSize.Width;
                int maxChkW = Math.Max(S(100), rInnerW - S(20));
                r.CheckBox.MaximumSize = new Size(maxChkW, 0);
                r.CheckBox.Location = new Point(S(10), S(4));
                Size chkPref = r.CheckBox.GetPreferredSize(new Size(maxChkW, 0));
                int subX = S(28);
                int subW = Math.Max(S(80), rInnerW - subX - S(10));
                int subH = r.Subtitle.MeasureRequiredHeight(subW);
                r.Subtitle.SetBounds(subX, r.CheckBox.Top + chkPref.Height + S(2), subW, subH);
                r.Row.Height = Math.Max(S(40), r.Subtitle.Bottom + S(5));
                rowY = r.Row.Bottom + S(4);
            }
            _cardSyncToggles.Height = rowY + S(6);

            // Collapsed: Manual IP Endpoint, Firewall Guide, Encryption & Unpair
            _hdrSyncAdvanced.Width = tabWidth;
            _hdrSyncAdvanced.Height = S(34);
            _bodySyncAdvanced.Width = tabWidth;
            int advW = Math.Max(S(120), _bodySyncAdvanced.ClientSize.Width - padX * 2);
            int ay = S(10);

            int epH = _lblLocalEndpoint.MeasureRequiredHeight(advW);
            _lblLocalEndpoint.SetBounds(padX, ay, advW, epH);
            ay = _lblLocalEndpoint.Bottom + S(5);

            int fwH = _lblFirewallHint.MeasureRequiredHeight(advW);
            _lblFirewallHint.SetBounds(padX, ay, advW, fwH);
            ay = _lblFirewallHint.Bottom + S(8);

            int s1H = _lblSyncSec1.MeasureRequiredHeight(advW);
            _lblSyncSec1.SetBounds(padX, ay, advW, s1H);
            ay = _lblSyncSec1.Bottom + S(3);

            int s2H = _lblSyncSec2.MeasureRequiredHeight(advW);
            _lblSyncSec2.SetBounds(padX, ay, advW, s2H);
            ay = _lblSyncSec2.Bottom;

            int unpairW = Math.Min(advW, MeasureButtonWidth(_btnUnpair, 124, 24));
            int unpairH = Math.Max(S(26), MeasureButtonHeight(_btnUnpair, 10));
            if (_isUnpairButtonVisible)
            {
                ay += S(8);
                _btnUnpair.SetBounds(padX, ay, unpairW, unpairH);
                ay = _btnUnpair.Bottom;
            }
            else
            {
                _btnUnpair.SetBounds(padX, ay + S(4), unpairW, unpairH);
            }
            _bodySyncAdvanced.Height = ay + S(10);

            int y = 0;
            _cardSyncPairing.Top = y;
            y = _cardSyncPairing.Bottom + gap;

            _cardSyncToggles.Top = y;
            y = _cardSyncToggles.Bottom + gap;

            _hdrSyncAdvanced.Top = y;
            y = _hdrSyncAdvanced.Bottom + smallGap;
            if (_hdrSyncAdvanced.IsExpanded)
            {
                _bodySyncAdvanced.Top = y;
                y = _bodySyncAdvanced.Bottom + smallGap;
            }

            _panelSyncTab.Height = y;
        }

        private void BuildLayout()
        {
            int margin = LogicalMargin;
            int rootWidth = LogicalRootWidth;
            int cardWidth = LogicalCardWidth;

            _scrollHost = new Panel();
            _scrollHost.Dock = DockStyle.Fill;
            _scrollHost.AutoScroll = true;
            _scrollHost.AutoScrollMargin = Size.Empty;
            _scrollHost.BackColor = ThemeTokens.BgMidnight;
            _scrollHost.Resize += delegate { CenterContentRootHorizontally(); };

            _contentRoot = new Panel();
            _contentRoot.BackColor = ThemeTokens.BgMidnight;
            _contentRoot.Location = new Point(0, 0);
            _contentRoot.Size = new Size(rootWidth, 560);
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

            // Header (y = 8..84)
            _pillBrand = new PillBadgeControl();
            _pillBrand.ApplyTone(PillTone.Info, "SLEEPENFORCER", true);
            _pillBrand.Font = new Font(ThemeTokens.MonoFontFamily, 8.0f, FontStyle.Bold);
            _pillBrand.Size = new Size(134, 20);
            _pillBrand.Location = new Point(margin, 9);
            _contentRoot.Controls.Add(_pillBrand);

            _pillHeaderVersion = new PillBadgeControl();
            _pillHeaderVersion.ApplyTone(PillTone.Neutral, _currentVersionText, false);
            _pillHeaderVersion.CenterAlign = true;
            _pillHeaderVersion.Font = new Font(ThemeTokens.MonoFontFamily, 8.2f, FontStyle.Bold);
            _pillHeaderVersion.Size = new Size(72, 20);
            _pillHeaderVersion.Location = new Point(margin + cardWidth - 72, 9);
            _contentRoot.Controls.Add(_pillHeaderVersion);

            _lblHeaderTitle = new Label();
            _lblHeaderTitle.Text = "SleepEnforcer 全天候健康守護";
            _lblHeaderTitle.Font = new Font(ThemeTokens.UiFontFamily, 13.0f, FontStyle.Bold);
            _lblHeaderTitle.ForeColor = ThemeTokens.TextPrimary;
            _lblHeaderTitle.BackColor = ThemeTokens.BgMidnight;
            _lblHeaderTitle.AutoSize = true;
            _lblHeaderTitle.Location = new Point(margin, 32);
            _contentRoot.Controls.Add(_lblHeaderTitle);

            _statusPill = new PillBadgeControl();
            _statusPill.ApplyTone(PillTone.Active, "夜間守護待命中", true);
            _statusPill.Font = new Font(ThemeTokens.UiFontFamily, 8.5f, FontStyle.Bold);
            _statusPill.Size = new Size(cardWidth, 24);
            _statusPill.Location = new Point(margin, 59);
            _contentRoot.Controls.Add(_statusPill);

            // 3-Tab Segmented Bar (y = 90..124)
            int tabY = 90;
            _btnTabNight = CreateTabButton("☾ 夜間守護", margin, tabY, LogicalTabBtnWidth, LogicalTabBtnHeight);
            _btnTabNight.Click += delegate { SelectTab(SettingsTab.Night); };
            _contentRoot.Controls.Add(_btnTabNight);

            _btnTabWork = CreateTabButton("☀ 久坐護眼", margin + LogicalTabBtnWidth + LogicalTabBtnGap, tabY, LogicalTabBtnWidth, LogicalTabBtnHeight);
            _btnTabWork.Click += delegate { SelectTab(SettingsTab.Work); };
            _contentRoot.Controls.Add(_btnTabWork);

            _btnTabSync = CreateTabButton("⇄ 裝置同步", margin + (LogicalTabBtnWidth + LogicalTabBtnGap) * 2, tabY, LogicalTabBtnWidth, LogicalTabBtnHeight);
            _btnTabSync.Click += delegate { SelectTab(SettingsTab.Sync); };
            _contentRoot.Controls.Add(_btnTabSync);

            // Dynamic Update Banner (hidden unless UpdateAvailable / ReadyToInstall)
            BuildUpdateBanner(margin, 130, cardWidth);
            _contentRoot.Controls.Add(_updateBannerPanel);

            // Tab Content Containers (heights reflowed dynamically by active tab)
            _panelNightTab = CreateTabContainer(margin, 130, cardWidth, 370, true);
            _panelWorkTab = CreateTabContainer(margin, 130, cardWidth, 390, false);
            _panelSyncTab = CreateTabContainer(margin, 130, cardWidth, 390, false);
            _contentRoot.Controls.Add(_panelNightTab);
            _contentRoot.Controls.Add(_panelWorkTab);
            _contentRoot.Controls.Add(_panelSyncTab);

            BuildNightTabContent(_panelNightTab, cardWidth);
            BuildWorkTabContent(_panelWorkTab, cardWidth);
            BuildSyncTabContent(_panelSyncTab, cardWidth);

            // Compact Single-Line Version Bar (auto-expands on update/error)
            BuildAppUpdateCard(margin, 510, cardWidth);
            _contentRoot.Controls.Add(_cardAppUpdate);

            // Fixed Bottom Footer Bar
            _lblSaveFeedback = CreateWrappedLabel(
                "關閉視窗將縮小至右下角系統匣背景守護",
                new Font(ThemeTokens.UiFontFamily, 8.2f, FontStyle.Regular),
                ThemeTokens.TextMuted,
                ThemeTokens.BgMidnight,
                true,
                true,
                ContentAlignment.MiddleLeft);
            _lblSaveFeedback.Size = new Size(292, 34);
            _lblSaveFeedback.Location = new Point(margin, 9);
            _footerBar.Controls.Add(_lblSaveFeedback);

            _btnSave = CreatePrimaryButton("儲存設定", 318, 9, 114, 34);
            _btnSave.Click += OnSaveClick;
            _footerBar.Controls.Add(_btnSave);

            _btnMinimize = CreateSecondaryButton("縮小至系統匣", 440, 9, 122, 34);
            _btnMinimize.Font = new Font(ThemeTokens.UiFontFamily, 8.8f, FontStyle.Regular);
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

            _lblUpdateBannerTitle = CreateWrappedLabel(
                "★ 發現新版本",
                new Font(ThemeTokens.UiFontFamily, 9.3f, FontStyle.Bold),
                ThemeTokens.IceBlueLight,
                ThemeTokens.CardElevated,
                true,
                true,
                ContentAlignment.MiddleLeft);
            _lblUpdateBannerTitle.Size = new Size(406, 20);
            _lblUpdateBannerTitle.Location = new Point(14, 7);
            _updateBannerPanel.Controls.Add(_lblUpdateBannerTitle);

            _btnViewReleaseNotes = new RoundedButton();
            _btnViewReleaseNotes.Text = "更新說明";
            _btnViewReleaseNotes.FillColor = ThemeTokens.CardElevated;
            _btnViewReleaseNotes.HoverColor = ThemeTokens.SecondaryBtnHover;
            _btnViewReleaseNotes.BorderColor = Color.Empty;
            _btnViewReleaseNotes.BorderWidth = 0f;
            _btnViewReleaseNotes.IsUnderlineLink = true;
            _btnViewReleaseNotes.ForeColor = ThemeTokens.IceBlueLight;
            _btnViewReleaseNotes.Font = new Font(ThemeTokens.UiFontFamily, 8.3f, FontStyle.Underline);
            _btnViewReleaseNotes.Size = new Size(88, 20);
            _btnViewReleaseNotes.Location = new Point(cardWidth - 100, 6);
            _btnViewReleaseNotes.Click += OnViewReleaseNotesClick;
            _updateBannerPanel.Controls.Add(_btnViewReleaseNotes);

            _lblUpdateBannerSummary = CreateWrappedLabel(
                "",
                new Font(ThemeTokens.UiFontFamily, 8.2f, FontStyle.Regular),
                ThemeTokens.TextSecondary,
                ThemeTokens.CardElevated,
                false,
                true,
                ContentAlignment.MiddleLeft);
            _lblUpdateBannerSummary.Size = new Size(268, 34);
            _lblUpdateBannerSummary.Location = new Point(14, 30);
            _updateBannerPanel.Controls.Add(_lblUpdateBannerSummary);

            _btnBannerUpdateNow = CreatePrimaryButton("立即更新", 288, 32, 82, 28);
            _btnBannerUpdateNow.Font = new Font(ThemeTokens.UiFontFamily, 8.3f, FontStyle.Bold);
            _btnBannerUpdateNow.Click += OnBannerUpdateNowClick;
            _updateBannerPanel.Controls.Add(_btnBannerUpdateNow);

            _btnBannerSnooze = CreateSmallButton("稍後提醒", 376, 32, 76, 28);
            _btnBannerSnooze.Click += OnBannerSnoozeClick;
            _updateBannerPanel.Controls.Add(_btnBannerSnooze);

            _btnBannerSkip = CreateSmallButton("略過此版", 458, 32, 74, 28);
            _btnBannerSkip.Click += OnBannerSkipClick;
            _updateBannerPanel.Controls.Add(_btnBannerSkip);
        }

        private void BuildAppUpdateCard(int x, int y, int cardWidth)
        {
            _cardAppUpdate = CreateCard(x, y, cardWidth, LogicalCompactUpdateBarHeight, false);
            _cardAppUpdate.CornerRadius = 10;

            _lblAppVersionTag = new PillBadgeControl();
            _lblAppVersionTag.ApplyTone(PillTone.Info, _currentVersionText, false);
            _lblAppVersionTag.CenterAlign = true;
            _lblAppVersionTag.Font = new Font(ThemeTokens.MonoFontFamily, 8.1f, FontStyle.Bold);
            _lblAppVersionTag.Size = new Size(66, 22);
            _lblAppVersionTag.Location = new Point(12, 8);
            _cardAppUpdate.Controls.Add(_lblAppVersionTag);

            _chkAutoCheckUpdates = new CheckBox();
            _chkAutoCheckUpdates.Text = "自動檢查";
            _chkAutoCheckUpdates.AutoSize = true;
            _chkAutoCheckUpdates.Font = new Font(ThemeTokens.UiFontFamily, 8.3f, FontStyle.Regular);
            _chkAutoCheckUpdates.ForeColor = ThemeTokens.TextPrimary;
            _chkAutoCheckUpdates.BackColor = ThemeTokens.CardSurface;
            _chkAutoCheckUpdates.Location = new Point(88, 9);
            _chkAutoCheckUpdates.CheckedChanged += delegate { ClearSaveFeedback(); };
            _cardAppUpdate.Controls.Add(_chkAutoCheckUpdates);

            _lblCompactUpdateStatus = CreateWrappedLabel(
                "版本與更新",
                new Font(ThemeTokens.UiFontFamily, 8.2f, FontStyle.Regular),
                ThemeTokens.TextMuted,
                ThemeTokens.CardSurface,
                true,
                true,
                ContentAlignment.MiddleRight);
            _lblCompactUpdateStatus.Size = new Size(242, 22);
            _lblCompactUpdateStatus.Location = new Point(178, 8);
            _cardAppUpdate.Controls.Add(_lblCompactUpdateStatus);

            _btnCheckUpdate = CreateSmallButton("↻ 檢查更新", cardWidth - 114, 6, 102, 26);
            _btnCheckUpdate.Font = new Font(ThemeTokens.UiFontFamily, 8.2f, FontStyle.Bold);
            _btnCheckUpdate.Click += OnCheckUpdateClick;
            _cardAppUpdate.Controls.Add(_btnCheckUpdate);

            int rowWidth = cardWidth - 24;

            // Expanded Row 2A: Status + optional contextual button
            _panelUpdateStatusRow = new Panel();
            _panelUpdateStatusRow.BackColor = ThemeTokens.CardSurface;
            _panelUpdateStatusRow.Location = new Point(12, 44);
            _panelUpdateStatusRow.Size = new Size(rowWidth, 38);
            _panelUpdateStatusRow.Visible = false;
            _cardAppUpdate.Controls.Add(_panelUpdateStatusRow);

            _lblUpdateStatus = CreateWrappedLabel(
                "目前版本：" + _currentVersionText,
                new Font(ThemeTokens.UiFontFamily, 8.3f, FontStyle.Regular),
                ThemeTokens.TextSecondary,
                ThemeTokens.CardSurface,
                false,
                true,
                ContentAlignment.MiddleLeft);
            _lblUpdateStatus.Size = new Size(rowWidth, 36);
            _lblUpdateStatus.Location = new Point(0, 1);
            _panelUpdateStatusRow.Controls.Add(_lblUpdateStatus);

            _btnUpdateAction = CreateSecondaryButton("網頁查看", rowWidth - 118, 5, 118, 28);
            _btnUpdateAction.Font = new Font(ThemeTokens.UiFontFamily, 8.3f, FontStyle.Bold);
            _btnUpdateAction.Visible = false;
            _btnUpdateAction.Click += OnUpdateActionClick;
            _panelUpdateStatusRow.Controls.Add(_btnUpdateAction);

            // Expanded Row 2B: Progress bar + MB text + cancel button
            _panelUpdateProgressRow = new Panel();
            _panelUpdateProgressRow.BackColor = ThemeTokens.CardSurface;
            _panelUpdateProgressRow.Location = new Point(12, 48);
            _panelUpdateProgressRow.Size = new Size(rowWidth, 30);
            _panelUpdateProgressRow.Visible = false;
            _cardAppUpdate.Controls.Add(_panelUpdateProgressRow);

            _progressTrack = new RoundedCardPanel();
            _progressTrack.FillColor = ThemeTokens.InputSurface;
            _progressTrack.BorderColor = ThemeTokens.CardBorder;
            _progressTrack.CornerRadius = 6;
            _progressTrack.Location = new Point(0, 8);
            _progressTrack.Size = new Size(288, 14);
            _panelUpdateProgressRow.Controls.Add(_progressTrack);

            _progressFill = new Panel();
            _progressFill.BackColor = ThemeTokens.IceBlue;
            _progressFill.Location = new Point(1, 1);
            _progressFill.Size = new Size(0, 12);
            _progressTrack.Controls.Add(_progressFill);

            _lblDownloadProgress = CreateWrappedLabel(
                "0% (0.00/0.00 MB)",
                new Font(ThemeTokens.MonoFontFamily, 8.2f, FontStyle.Regular),
                ThemeTokens.IceBlueLight,
                ThemeTokens.CardSurface,
                true,
                true,
                ContentAlignment.MiddleLeft);
            _lblDownloadProgress.Size = new Size(142, 22);
            _lblDownloadProgress.Location = new Point(296, 4);
            _panelUpdateProgressRow.Controls.Add(_lblDownloadProgress);

            _btnCancelUpdate = CreateSmallButton("取消", rowWidth - 74, 2, 74, 26);
            _btnCancelUpdate.Click += OnCancelUpdateClick;
            _panelUpdateProgressRow.Controls.Add(_btnCancelUpdate);
        }

        private void BuildNightTabContent(Panel container, int cardWidth)
        {
            // Card 1: Core Sleep Schedule (h = 188)
            _cardNightSchedule = CreateCard(0, 0, cardWidth, 188, false);
            container.Controls.Add(_cardNightSchedule);

            _lblNightTitle = CreateSectionTitle("1. 睡眠鎖定排程", 14, 10, ThemeTokens.CardSurface);
            _cardNightSchedule.Controls.Add(_lblNightTitle);

            _chkScheduleEnabled = CreateStyledCheckBox("啟用每日強制睡眠排程", 342, 10, ThemeTokens.CardSurface);
            _chkScheduleEnabled.CheckedChanged += delegate { UpdateWindowPreview(); ClearSaveFeedback(); };
            _cardNightSchedule.Controls.Add(_chkScheduleEnabled);

            _lblNightStart = CreateBodyLabel("開始時間：", 14, 42, ThemeTokens.CardSurface);
            _cardNightSchedule.Controls.Add(_lblNightStart);

            // P3 polish: dark high-contrast rounded wrapper around DateTimePicker
            // Do NOT read _dtpStartTime.Width/Height after Controls.Add (PerMonitor DPI scales immediately on Add).
            _dtpWrap = new RoundedCardPanel();
            _dtpWrap.FillColor = ThemeTokens.InputSurface;
            _dtpWrap.BorderColor = ThemeTokens.CardBorderAccent;
            _dtpWrap.CornerRadius = 6;
            _dtpWrap.Location = new Point(88, 38);
            _dtpWrap.Size = new Size(88, 29);
            _cardNightSchedule.Controls.Add(_dtpWrap);

            _dtpStartTime = new DateTimePicker();
            _dtpStartTime.Format = DateTimePickerFormat.Custom;
            _dtpStartTime.CustomFormat = "HH:mm";
            _dtpStartTime.ShowUpDown = true;
            _dtpStartTime.Width = 84;
            _dtpStartTime.Location = new Point(2, 2);
            _dtpStartTime.Font = new Font(ThemeTokens.MonoFontFamily, 10.2f, FontStyle.Bold);
            _dtpStartTime.CalendarMonthBackground = ThemeTokens.InputSurface;
            _dtpStartTime.CalendarForeColor = ThemeTokens.TextPrimary;
            _dtpStartTime.ValueChanged += delegate { UpdateWindowPreview(); ClearSaveFeedback(); };
            _dtpWrap.Controls.Add(_dtpStartTime);

            _lblNightDuration = CreateBodyLabel("持續：", 190, 42, ThemeTokens.CardSurface);
            _cardNightSchedule.Controls.Add(_lblNightDuration);

            _nudDuration = new NumericUpDown();
            _nudDuration.Minimum = AppSettings.MinDurationMinutes;
            _nudDuration.Maximum = AppSettings.MaxDurationMinutes;
            _nudDuration.Increment = 5;
            _nudDuration.Width = 70;
            _nudDuration.Location = new Point(236, 39);
            _nudDuration.Font = new Font(ThemeTokens.MonoFontFamily, 10.2f, FontStyle.Bold);
            _nudDuration.BackColor = ThemeTokens.InputSurface;
            _nudDuration.ForeColor = ThemeTokens.TextPrimary;
            _nudDuration.ValueChanged += delegate { UpdateWindowPreview(); ClearSaveFeedback(); };
            _cardNightSchedule.Controls.Add(_nudDuration);

            _lblNightMinutesUnit = CreateBodyLabel("分鐘", 312, 42, ThemeTokens.CardSurface);
            _cardNightSchedule.Controls.Add(_lblNightMinutesUnit);

            _pillWindowRange = new PillBadgeControl();
            _pillWindowRange.ApplyTone(PillTone.Info, "01:30 – 02:30", false);
            _pillWindowRange.CenterAlign = true;
            _pillWindowRange.Font = new Font(ThemeTokens.MonoFontFamily, 8.4f, FontStyle.Bold);
            _pillWindowRange.ForeColor = ThemeTokens.IceBlueLight;
            _pillWindowRange.Size = new Size(146, 25);
            _pillWindowRange.Location = new Point(cardWidth - 160, 39);
            _cardNightSchedule.Controls.Add(_pillWindowRange);

            _lblNightQuick = CreateBodyLabel("快速選擇：", 14, 78, ThemeTokens.CardSurface);
            _cardNightSchedule.Controls.Add(_lblNightQuick);

            int[] presets = new int[] { 30, 60, 90, 120 };
            for (int i = 0; i < presets.Length; i++)
            {
                int minutes = presets[i];
                RoundedButton btnPreset = CreateSmallButton(minutes + " 分", 98 + (i * 68), 73, 60, 25);
                btnPreset.Font = new Font(ThemeTokens.MonoFontFamily, 8.2f, FontStyle.Bold);
                btnPreset.Click += delegate
                {
                    _nudDuration.Value = minutes;
                    UpdateWindowPreview();
                    ClearSaveFeedback();
                };
                _nightPresetButtons[i] = btnPreset;
                _cardNightSchedule.Controls.Add(btnPreset);
            }

            _lblNightDays = CreateBodyLabel("啟用星期：", 14, 111, ThemeTokens.CardSurface);
            _cardNightSchedule.Controls.Add(_lblNightDays);

            for (int i = 0; i < DayDisplayOrder.Length; i++)
            {
                int dayIndex = DayDisplayOrder[i];
                CheckBox chk = CreateStyledCheckBox(DayLabels[dayIndex], 92 + (i * 44), 109, ThemeTokens.CardSurface);
                chk.CheckedChanged += delegate { UpdateWindowPreview(); ClearSaveFeedback(); };
                _dayCheckBoxes[dayIndex] = chk;
                _cardNightSchedule.Controls.Add(chk);
            }

            _btnAllDays = CreateSmallButton("每天", 416, 106, 52, 25);
            _btnAllDays.Click += delegate
            {
                for (int d = 0; d < 7; d++) _dayCheckBoxes[d].Checked = true;
            };
            _cardNightSchedule.Controls.Add(_btnAllDays);

            _btnWeekdays = CreateSmallButton("平日", 476, 106, 52, 25);
            _btnWeekdays.Click += delegate
            {
                for (int d = 0; d < 7; d++) _dayCheckBoxes[d].Checked = (d >= 1 && d <= 5);
            };
            _cardNightSchedule.Controls.Add(_btnWeekdays);

            _nightCallout = CreateCalloutCard(14, 140, cardWidth - 28, 42, ThemeTokens.IceBlue);
            _cardNightSchedule.Controls.Add(_nightCallout);

            _lblWindowPreview = CreateWrappedLabel(
                "",
                new Font(ThemeTokens.UiFontFamily, 8.4f, FontStyle.Bold),
                ThemeTokens.IceBlueLight,
                ThemeTokens.CalloutBg,
                true,
                true,
                ContentAlignment.MiddleLeft);
            _lblWindowPreview.Size = new Size(cardWidth - 52, 18);
            _lblWindowPreview.Location = new Point(12, 4);
            _nightCallout.Controls.Add(_lblWindowPreview);

            _lblDayHint = CreateWrappedLabel(
                "註：凌晨 01:30 請依實際凌晨所屬星期勾選（預設每天啟用）。",
                new Font(ThemeTokens.UiFontFamily, 8.1f, FontStyle.Regular),
                ThemeTokens.TextSecondary,
                ThemeTokens.CalloutBg,
                false,
                false,
                ContentAlignment.TopLeft);
            _lblDayHint.Size = new Size(cardWidth - 52, 18);
            _lblDayHint.Location = new Point(12, 22);
            _nightCallout.Controls.Add(_lblDayHint);

            // Card 2: Single pre-warning toggle + compact 15s safe test row (h = 82)
            _cardNightQuick = CreateCard(0, 194, cardWidth, 82, true);
            container.Controls.Add(_cardNightQuick);

            _chkEnablePreWarning = CreateStyledCheckBox("開啟睡前提醒", 14, 9, ThemeTokens.CardElevated);
            _chkEnablePreWarning.Font = new Font(ThemeTokens.UiFontFamily, 9.0f, FontStyle.Bold);
            _chkEnablePreWarning.CheckedChanged += OnEnablePreWarningCheckedChanged;
            _cardNightQuick.Controls.Add(_chkEnablePreWarning);

            _lblPreWarningQuickSummary = CreateWrappedLabel(
                "預設前 5 分 · 僅舒眠音樂 · 60%",
                new Font(ThemeTokens.UiFontFamily, 8.2f, FontStyle.Regular),
                ThemeTokens.TextSecondary,
                ThemeTokens.CardElevated,
                true,
                true,
                ContentAlignment.MiddleRight);
            _lblPreWarningQuickSummary.Size = new Size(376, 22);
            _lblPreWarningQuickSummary.Location = new Point(154, 8);
            _cardNightQuick.Controls.Add(_lblPreWarningQuickSummary);

            _quickDivider = new Panel();
            _quickDivider.BackColor = ThemeTokens.Divider;
            _quickDivider.Location = new Point(14, 37);
            _quickDivider.Size = new Size(cardWidth - 28, 1);
            _cardNightQuick.Controls.Add(_quickDivider);

            _lblSafeTest = CreateBodyLabel("安全測試：", 14, 49, ThemeTokens.CardElevated);
            _cardNightQuick.Controls.Add(_lblSafeTest);

            _cmbTestSeconds = CreateDarkComboBox(88, 45, 134);
            _cmbTestSeconds.Items.Add("10 秒");
            _cmbTestSeconds.Items.Add("15 秒（推薦）");
            _cmbTestSeconds.Items.Add("30 秒");
            _cmbTestSeconds.SelectedIndex = 1;
            _cardNightQuick.Controls.Add(_cmbTestSeconds);

            _pillSafeCap = new PillBadgeControl();
            _pillSafeCap.ApplyTone(PillTone.Warn, "上限 60 秒", false);
            _pillSafeCap.CenterAlign = true;
            _pillSafeCap.Font = new Font(ThemeTokens.UiFontFamily, 8.1f, FontStyle.Bold);
            _pillSafeCap.Size = new Size(86, 22);
            _pillSafeCap.Location = new Point(232, 47);
            _cardNightQuick.Controls.Add(_pillSafeCap);

            _btnRunTest = CreateAmberButton("▶ 立即測試霸屏", 368, 43, 162, 30);
            _btnRunTest.Font = new Font(ThemeTokens.UiFontFamily, 8.8f, FontStyle.Bold);
            _btnRunTest.Click += OnRunTestClick;
            _cardNightQuick.Controls.Add(_btnRunTest);

            // Collapsed Section 1: Bedtime reminder timing & melody
            _hdrNightReminder = CreateCollapsibleHeader("調整睡前提醒與舒眠音效", cardWidth, 34);
            _hdrNightReminder.ToggleRequested += delegate
            {
                _hdrNightReminder.IsExpanded = !_hdrNightReminder.IsExpanded;
                SyncCollapsibleVisibilityAndReflow();
            };
            container.Controls.Add(_hdrNightReminder);

            _bodyNightReminder = CreateCard(0, 320, cardWidth, 128, false);
            _bodyNightReminder.Visible = false;
            container.Controls.Add(_bodyNightReminder);

            _lblPreWarnTime = CreateBodyLabel("睡前預警時機：", 14, 14, ThemeTokens.CardSurface);
            _bodyNightReminder.Controls.Add(_lblPreWarnTime);

            _cmbPreWarning = CreateDarkComboBox(124, 10, 404);
            _cmbPreWarning.Items.Add("鎖定前 5 分鐘與 1 分鐘（推薦）");
            _cmbPreWarning.Items.Add("鎖定前 10 分鐘與 1 分鐘");
            _cmbPreWarning.Items.Add("鎖定前 15 分鐘與 1 分鐘");
            _cmbPreWarning.SelectedIndexChanged += delegate
            {
                if (!_isLoadingSettings && _cmbPreWarning.SelectedIndex >= 0 && _cmbPreWarning.SelectedIndex < NonZeroPreWarningValues.Length)
                {
                    _lastNonZeroPreWarningMinutes = NonZeroPreWarningValues[_cmbPreWarning.SelectedIndex];
                }
                UpdatePreWarningQuickSummary();
                ClearSaveFeedback();
            };
            _bodyNightReminder.Controls.Add(_cmbPreWarning);

            _lblPreWarnMode = CreateBodyLabel("睡前提醒方式：", 14, 46, ThemeTokens.CardSurface);
            _bodyNightReminder.Controls.Add(_lblPreWarnMode);

            _cmbReminderMode = CreateDarkComboBox(124, 42, 404);
            _cmbReminderMode.Items.Add("僅播放舒眠音樂（不彈畫面通知，預設）");
            _cmbReminderMode.Items.Add("舒眠音樂 ＋ 畫面通知");
            _cmbReminderMode.Items.Add("僅畫面通知");
            _cmbReminderMode.SelectedIndexChanged += delegate { UpdatePreWarningQuickSummary(); ClearSaveFeedback(); };
            _bodyNightReminder.Controls.Add(_cmbReminderMode);

            _lblMusicVolumeTitle = CreateBodyLabel("舒眠音樂音量：", 14, 80, ThemeTokens.CardSurface);
            _bodyNightReminder.Controls.Add(_lblMusicVolumeTitle);

            _trkMusicVolume = new TrackBar();
            _trkMusicVolume.AutoSize = false;
            _trkMusicVolume.Minimum = AppSettings.MinMusicVolumePercent;
            _trkMusicVolume.Maximum = AppSettings.MaxMusicVolumePercent;
            _trkMusicVolume.TickFrequency = 10;
            _trkMusicVolume.SmallChange = 5;
            _trkMusicVolume.LargeChange = 10;
            _trkMusicVolume.TickStyle = TickStyle.BottomRight;
            _trkMusicVolume.BackColor = ThemeTokens.CardSurface;
            _trkMusicVolume.Size = new Size(204, 32);
            _trkMusicVolume.Location = new Point(120, 74);
            _trkMusicVolume.ValueChanged += delegate
            {
                _lblMusicVolumeValue.Text = _trkMusicVolume.Value + "%";
                UpdatePreWarningQuickSummary();
                ClearSaveFeedback();
            };
            _bodyNightReminder.Controls.Add(_trkMusicVolume);

            _lblMusicVolumeValue = new Label();
            _lblMusicVolumeValue.Text = AppSettings.DefaultMusicVolumePercent + "%";
            _lblMusicVolumeValue.Font = new Font(ThemeTokens.MonoFontFamily, 9.6f, FontStyle.Bold);
            _lblMusicVolumeValue.ForeColor = ThemeTokens.IceBlueLight;
            _lblMusicVolumeValue.BackColor = ThemeTokens.CardSurface;
            _lblMusicVolumeValue.AutoSize = false;
            _lblMusicVolumeValue.TextAlign = ContentAlignment.MiddleRight;
            _lblMusicVolumeValue.Size = new Size(46, 22);
            _lblMusicVolumeValue.Location = new Point(328, 79);
            _bodyNightReminder.Controls.Add(_lblMusicVolumeValue);

            _btnPreviewMelody = CreateSecondaryButton("♪ 試聽舒眠音樂", 384, 74, 144, 28);
            _btnPreviewMelody.Font = new Font(ThemeTokens.UiFontFamily, 8.6f, FontStyle.Bold);
            _btnPreviewMelody.Click += OnPreviewMelodyClick;
            _bodyNightReminder.Controls.Add(_btnPreviewMelody);

            _lblReminderDisabledHint = CreateWrappedLabel(
                "上方「開啟睡前提醒」目前未勾選，勾選後即可調整並啟用睡前音效。",
                new Font(ThemeTokens.UiFontFamily, 8.1f, FontStyle.Regular),
                ThemeTokens.PillWarnText,
                ThemeTokens.CardSurface,
                false,
                false,
                ContentAlignment.TopLeft);
            _lblReminderDisabledHint.Size = new Size(cardWidth - 28, 20);
            _lblReminderDisabledHint.Location = new Point(14, 105);
            _lblReminderDisabledHint.Visible = false;
            _bodyNightReminder.Controls.Add(_lblReminderDisabledHint);

            // Collapsed Section 2: Advanced protections & personalization
            _hdrNightAdvanced = CreateCollapsibleHeader("進階保護與個人化設定", cardWidth, 34);
            _hdrNightAdvanced.ToggleRequested += delegate
            {
                _hdrNightAdvanced.IsExpanded = !_hdrNightAdvanced.IsExpanded;
                SyncCollapsibleVisibilityAndReflow();
            };
            container.Controls.Add(_hdrNightAdvanced);

            _bodyNightAdvanced = CreateCard(0, 360, cardWidth, 126, false);
            _bodyNightAdvanced.Visible = false;
            container.Controls.Add(_bodyNightAdvanced);

            _lblReminderMsgTitle = CreateBodyLabel("霸屏顯示標語：", 14, 14, ThemeTokens.CardSurface);
            _bodyNightAdvanced.Controls.Add(_lblReminderMsgTitle);

            _txtReminderMessage = new TextBox();
            _txtReminderMessage.MaxLength = 40;
            _txtReminderMessage.Width = 404;
            _txtReminderMessage.Location = new Point(124, 10);
            _txtReminderMessage.BackColor = ThemeTokens.InputSurface;
            _txtReminderMessage.ForeColor = ThemeTokens.TextPrimary;
            _txtReminderMessage.BorderStyle = BorderStyle.FixedSingle;
            _txtReminderMessage.TextChanged += delegate { ClearSaveFeedback(); };
            _bodyNightAdvanced.Controls.Add(_txtReminderMessage);

            _chkAutoMuteOnLock = CreateStyledCheckBox("鎖定時自動靜音系統主音量，結束後自動恢復原狀態", 14, 42, ThemeTokens.CardSurface);
            _chkAutoMuteOnLock.CheckedChanged += delegate { ClearSaveFeedback(); };
            _bodyNightAdvanced.Controls.Add(_chkAutoMuteOnLock);

            _chkAutoStart = CreateStyledCheckBox("開機自動啟動（僅本機，重開機仍在鎖定時段內會立即接續鎖定）", 14, 69, ThemeTokens.CardSurface);
            _chkAutoStart.CheckedChanged += delegate { ClearSaveFeedback(); };
            _bodyNightAdvanced.Controls.Add(_chkAutoStart);

            _chkBlockControllers = CreateStyledCheckBox("鎖定時自動關閉手把桌面對應程式（僅本機，如 Steam、DS4Windows）", 14, 96, ThemeTokens.CardSurface);
            _chkBlockControllers.CheckedChanged += delegate { ClearSaveFeedback(); };
            _bodyNightAdvanced.Controls.Add(_chkBlockControllers);
        }

        private void OnEnablePreWarningCheckedChanged(object sender, EventArgs e)
        {
            UpdatePreWarningControlsEnabled();
            UpdatePreWarningQuickSummary();
            ClearSaveFeedback();
        }

        private void UpdatePreWarningControlsEnabled()
        {
            bool enabled = _chkEnablePreWarning != null && _chkEnablePreWarning.Checked;
            if (_cmbPreWarning != null) _cmbPreWarning.Enabled = enabled;
            if (_cmbReminderMode != null) _cmbReminderMode.Enabled = enabled;
            if (_trkMusicVolume != null) _trkMusicVolume.Enabled = enabled;
            if (_btnPreviewMelody != null) _btnPreviewMelody.Enabled = enabled && _melodyPlayer != null;
            if (_lblReminderDisabledHint != null)
            {
                bool showHint = !enabled;
                bool changed = (_isReminderDisabledHintVisible != showHint);
                _isReminderDisabledHintVisible = showHint;
                _lblReminderDisabledHint.Visible = showHint;
                if (changed && _hdrNightReminder != null && _hdrNightReminder.IsExpanded)
                {
                    ReflowVerticalLayout();
                }
            }
            if (_hdrNightReminder != null)
            {
                if (enabled)
                {
                    _hdrNightReminder.ClearBadge();
                }
                else
                {
                    _hdrNightReminder.SetBadge(PillTone.Neutral, "已關閉");
                }
            }
        }

        private void UpdatePreWarningQuickSummary()
        {
            if (_lblPreWarningQuickSummary == null || _chkEnablePreWarning == null)
            {
                return;
            }
            if (!_chkEnablePreWarning.Checked)
            {
                _lblPreWarningQuickSummary.ForeColor = ThemeTokens.TextMuted;
                _lblPreWarningQuickSummary.Text = "已關閉睡前提醒";
                return;
            }

            int mins = GetSelectedNonZeroPreWarningMinutes();
            int modeIdx = _cmbReminderMode != null ? _cmbReminderMode.SelectedIndex : 0;
            string modeLabel = "僅舒眠音樂";
            if (modeIdx == 1) modeLabel = "音樂＋通知";
            else if (modeIdx == 2) modeLabel = "僅畫面通知";
            int vol = _trkMusicVolume != null ? _trkMusicVolume.Value : AppSettings.DefaultMusicVolumePercent;

            _lblPreWarningQuickSummary.ForeColor = ThemeTokens.TextSecondary;
            _lblPreWarningQuickSummary.Text = string.Format(
                CultureInfo.InvariantCulture,
                "前 {0} 分 · {1} · {2}%",
                mins,
                modeLabel,
                vol);
        }

        private int GetSelectedNonZeroPreWarningMinutes()
        {
            if (_cmbPreWarning != null && _cmbPreWarning.SelectedIndex >= 0 && _cmbPreWarning.SelectedIndex < NonZeroPreWarningValues.Length)
            {
                return NonZeroPreWarningValues[_cmbPreWarning.SelectedIndex];
            }
            return _lastNonZeroPreWarningMinutes > 0 ? _lastNonZeroPreWarningMinutes : 5;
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
            if (_isWorkDisabledBannerVisible == show)
            {
                return;
            }

            _isWorkDisabledBannerVisible = show;
            _workDisabledBanner.Visible = show;
            ReflowVerticalLayout();
        }

        private void BuildWorkTabContent(Panel container, int cardWidth)
        {
            _workRuleRows.Clear();

            // Amber warning banner shown while SedentaryGuardEnabled == false
            _workDisabledBanner = new RoundedCardPanel();
            _workDisabledBanner.FillColor = ThemeTokens.PillWarnBg;
            _workDisabledBanner.BorderColor = ThemeTokens.PillWarnBorder;
            _workDisabledBanner.AccentStripeColor = ThemeTokens.PillWarnText;
            _workDisabledBanner.AccentStripeWidth = 4;
            _workDisabledBanner.CornerRadius = 9;
            _workDisabledBanner.Location = new Point(0, 0);
            _workDisabledBanner.Size = new Size(cardWidth, 32);
            _workDisabledBanner.Visible = false;
            _isWorkDisabledBannerVisible = false;
            container.Controls.Add(_workDisabledBanner);

            _lblWorkDisabledBanner = CreateWrappedLabel(
                "● 目前為關閉狀態（不會觸發護眼提醒與久坐霸屏）",
                new Font(ThemeTokens.UiFontFamily, 8.4f, FontStyle.Bold),
                ThemeTokens.PillWarnText,
                ThemeTokens.PillWarnBg,
                false,
                true,
                ContentAlignment.MiddleLeft);
            _lblWorkDisabledBanner.Size = new Size(cardWidth - 26, 22);
            _lblWorkDisabledBanner.Location = new Point(14, 5);
            _workDisabledBanner.Controls.Add(_lblWorkDisabledBanner);

            // Card 1: Auto-detect master switch (ZERO work window / weekday controls)
            _cardWorkHeader = CreateCard(0, 0, cardWidth, 58, false);
            container.Controls.Add(_cardWorkHeader);

            _lblWorkHeaderTitle = CreateSectionTitle("1. 全自動久坐與護眼守護", 14, 9, ThemeTokens.CardSurface);
            _cardWorkHeader.Controls.Add(_lblWorkHeaderTitle);

            _chkSedentaryEnabled = CreateStyledCheckBox("啟用久坐與護眼守護", 346, 9, ThemeTokens.CardSurface);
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
            _cardWorkHeader.Controls.Add(_chkSedentaryEnabled);

            _lblWorkAutoDetectCaption = CreateWrappedLabel(
                "偵測到使用自動起算，無需工作時段",
                new Font(ThemeTokens.UiFontFamily, 8.2f, FontStyle.Regular),
                ThemeTokens.TextSecondary,
                ThemeTokens.CardSurface,
                true,
                true,
                ContentAlignment.MiddleLeft);
            _lblWorkAutoDetectCaption.Size = new Size(340, 20);
            _lblWorkAutoDetectCaption.Location = new Point(14, 33);
            _cardWorkHeader.Controls.Add(_lblWorkAutoDetectCaption);

            _pillRemoteReset = new PillBadgeControl();
            _pillRemoteReset.ApplyTone(PillTone.Active, "已由手機活動重置", true);
            _pillRemoteReset.Font = new Font(ThemeTokens.UiFontFamily, 8.1f, FontStyle.Bold);
            _pillRemoteReset.Size = new Size(146, 20);
            _pillRemoteReset.Location = new Point(cardWidth - 160, 33);
            _pillRemoteReset.Visible = false;
            _cardWorkHeader.Controls.Add(_pillRemoteReset);

            // Card 2: Dual Daily HP Reward Card (h = 132)
            _cardWorkHp = CreateCard(0, 64, cardWidth, 132, false);
            container.Controls.Add(_cardWorkHp);

            _lblWorkHpTitle = CreateSectionTitle("今日健康血量（HP）", 14, 8, ThemeTokens.CardSurface);
            _cardWorkHp.Controls.Add(_lblWorkHpTitle);

            _pillDailyLocal = new PillBadgeControl();
            _pillDailyLocal.ApplyTone(PillTone.Neutral, "每日 00:00 重置 · 本機獨立", false);
            _pillDailyLocal.CenterAlign = true;
            _pillDailyLocal.Font = new Font(ThemeTokens.UiFontFamily, 8.1f, FontStyle.Bold);
            _pillDailyLocal.Size = new Size(184, 20);
            _pillDailyLocal.Location = new Point(cardWidth - 198, 7);
            _cardWorkHp.Controls.Add(_pillDailyLocal);

            _eyeHpBar = new HealthBarControl();
            _eyeHpBar.TitleText = "護眼 HP";
            _eyeHpBar.Font = new Font(ThemeTokens.UiFontFamily, 8.6f, FontStyle.Bold);
            _eyeHpBar.Location = new Point(14, 32);
            _eyeHpBar.Size = new Size(cardWidth - 28, 45);
            _eyeHpBar.ApplyStats(AppSettings.DefaultHealthHp, 0, 0, false);
            _cardWorkHp.Controls.Add(_eyeHpBar);

            _sedentaryHpBar = new HealthBarControl();
            _sedentaryHpBar.TitleText = "久坐 HP";
            _sedentaryHpBar.Font = new Font(ThemeTokens.UiFontFamily, 8.6f, FontStyle.Bold);
            _sedentaryHpBar.Location = new Point(14, 81);
            _sedentaryHpBar.Size = new Size(cardWidth - 28, 45);
            _sedentaryHpBar.ApplyStats(AppSettings.DefaultHealthHp, 0, 0, true);
            _cardWorkHp.Controls.Add(_sedentaryHpBar);

            // Card 3: Quick Presets, Summary & Preview/Test Buttons (h = 136)
            _cardWorkPresets = CreateCard(0, 202, cardWidth, 136, true);
            container.Controls.Add(_cardWorkPresets);

            _lblWorkPresetsTitle = CreateSectionTitle("快速節奏與即時驗證", 14, 8, ThemeTokens.CardElevated);
            _cardWorkPresets.Controls.Add(_lblWorkPresetsTitle);

            _btnFlowBalanced = CreateSmallButton("心流平衡 (25/×2)", 14, 32, 166, 28);
            _btnFlowBalanced.Click += delegate { ApplyPresetToUi(SedentaryPreset.FlowBalanced); };
            _cardWorkPresets.Controls.Add(_btnFlowBalanced);

            _btnStrictHealth = CreateSmallButton("嚴格衛教 (20/×3)", 189, 32, 166, 28);
            _btnStrictHealth.Click += delegate { ApplyPresetToUi(SedentaryPreset.StrictHealth); };
            _cardWorkPresets.Controls.Add(_btnStrictHealth);

            _btnDeepFlow = CreateSmallButton("深度心流 (50/×1)", 364, 32, 166, 28);
            _btnDeepFlow.Click += delegate { ApplyPresetToUi(SedentaryPreset.DeepFlow); };
            _cardWorkPresets.Controls.Add(_btnDeepFlow);

            _workSummaryBox = CreateCalloutCard(14, 65, cardWidth - 28, 28, ThemeTokens.IceBlue);
            _cardWorkPresets.Controls.Add(_workSummaryBox);

            _lblSedentarySummary = CreateWrappedLabel(
                "",
                new Font(ThemeTokens.UiFontFamily, 8.3f, FontStyle.Bold),
                ThemeTokens.IceBlueLight,
                ThemeTokens.CalloutBg,
                true,
                true,
                ContentAlignment.MiddleLeft);
            _lblSedentarySummary.Size = new Size(cardWidth - 52, 22);
            _lblSedentarySummary.Location = new Point(12, 3);
            _workSummaryBox.Controls.Add(_lblSedentarySummary);

            _btnPreviewEyeCare = CreatePrimaryButton("◉ 預覽護眼條 (10s)", 14, 99, 252, 30);
            _btnPreviewEyeCare.Font = new Font(ThemeTokens.UiFontFamily, 8.8f, FontStyle.Bold);
            _btnPreviewEyeCare.Click += OnPreviewEyeCareClick;
            _cardWorkPresets.Controls.Add(_btnPreviewEyeCare);

            _btnTestSedentaryBreak = CreateAmberButton("▶ 測試久坐霸屏 (15s)", 278, 99, 252, 30);
            _btnTestSedentaryBreak.Font = new Font(ThemeTokens.UiFontFamily, 8.8f, FontStyle.Bold);
            _btnTestSedentaryBreak.Click += OnTestSedentaryBreakClick;
            _cardWorkPresets.Controls.Add(_btnTestSedentaryBreak);

            // Collapsed Section: Custom Intervals, Duration & Auto-Detect Details
            _hdrWorkCustom = CreateCollapsibleHeader("自訂間隔、時長與偵測細節", cardWidth, 34);
            _hdrWorkCustom.ToggleRequested += delegate
            {
                _hdrWorkCustom.IsExpanded = !_hdrWorkCustom.IsExpanded;
                SyncCollapsibleVisibilityAndReflow();
            };
            container.Controls.Add(_hdrWorkCustom);

            _bodyWorkCustom = CreateCard(0, 384, cardWidth, 152, false);
            _bodyWorkCustom.Visible = false;
            container.Controls.Add(_bodyWorkCustom);

            _lblEyeIntervalTitle = CreateBodyLabel("護眼間隔：", 14, 14, ThemeTokens.CardSurface);
            _bodyWorkCustom.Controls.Add(_lblEyeIntervalTitle);
            _nudEyeInterval = CreateParamNumericUpDown(AppSettings.MinEyeCareIntervalMinutes, AppSettings.MaxEyeCareIntervalMinutes, 5, 92, 10);
            _bodyWorkCustom.Controls.Add(_nudEyeInterval);
            _lblEyeIntervalUnit = CreateBodyLabel("分鐘 (10–120)", 164, 14, ThemeTokens.CardSurface);
            _bodyWorkCustom.Controls.Add(_lblEyeIntervalUnit);

            _lblEyeDurationTitle = CreateBodyLabel("護眼時長：", 282, 14, ThemeTokens.CardSurface);
            _bodyWorkCustom.Controls.Add(_lblEyeDurationTitle);
            _nudEyeDuration = CreateParamNumericUpDown(AppSettings.MinEyeCareDurationSeconds, AppSettings.MaxEyeCareDurationSeconds, 5, 360, 10);
            _bodyWorkCustom.Controls.Add(_nudEyeDuration);
            _lblEyeDurationUnit = CreateBodyLabel("秒 (15–180)", 432, 14, ThemeTokens.CardSurface);
            _bodyWorkCustom.Controls.Add(_lblEyeDurationUnit);

            _lblSedentaryMultTitle = CreateBodyLabel("久坐倍率：", 14, 46, ThemeTokens.CardSurface);
            _bodyWorkCustom.Controls.Add(_lblSedentaryMultTitle);
            _nudSedentaryMultiplier = CreateParamNumericUpDown(AppSettings.MinSedentaryMultiplier, AppSettings.MaxSedentaryMultiplier, 1, 92, 42);
            _bodyWorkCustom.Controls.Add(_nudSedentaryMultiplier);
            _lblSedentaryMultUnit = CreateBodyLabel("倍 (每第 N 次)", 164, 46, ThemeTokens.CardSurface);
            _bodyWorkCustom.Controls.Add(_lblSedentaryMultUnit);

            _lblSedentaryBreakTitle = CreateBodyLabel("久坐休息：", 282, 46, ThemeTokens.CardSurface);
            _bodyWorkCustom.Controls.Add(_lblSedentaryBreakTitle);
            _nudSedentaryBreakMinutes = CreateParamNumericUpDown(AppSettings.MinSedentaryBreakMinutes, AppSettings.MaxSedentaryBreakMinutes, 1, 360, 42);
            _bodyWorkCustom.Controls.Add(_nudSedentaryBreakMinutes);
            _lblSedentaryBreakUnit = CreateBodyLabel("分鐘 (1–30)", 432, 46, ThemeTokens.CardSurface);
            _bodyWorkCustom.Controls.Add(_lblSedentaryBreakUnit);

            // Pass logical cardWidth (never parent.Width after Controls.Add) to prevent PerMonitor DPI double-scaling.
            AddWorkRuleRow(_bodyWorkCustom, cardWidth, 78, "自動", PillTone.Info, "無輸入 ≥ 護眼時長歸零護眼、≥ 久坐時長歸零待機（含手把／全螢幕防誤判）。");
            AddWorkRuleRow(_bodyWorkCustom, cardWidth, 102, "15s", PillTone.Warn, "眼休前 15s／久坐前 30s 於右下角預告（不搶焦點）；護眼條可滑鼠拖曳移位。");
            AddWorkRuleRow(_bodyWorkCustom, cardWidth, 126, "HP", PillTone.Active, "每日 60% 起始；預覽、測試與夜間睡眠鎖搶佔皆不計次、不扣血。");
        }

        private void AddWorkRuleRow(RoundedCardPanel parent, int logicalParentWidth, int y, string badgeText, PillTone tone, string text)
        {
            PillBadgeControl badge = new PillBadgeControl();
            badge.ApplyTone(tone, badgeText, false);
            badge.CenterAlign = true;
            badge.Font = new Font(ThemeTokens.MonoFontFamily, 8.0f, FontStyle.Bold);
            badge.Size = new Size(50, 20);
            badge.Location = new Point(14, y);
            parent.Controls.Add(badge);

            WrappedTextLabel lbl = CreateWrappedLabel(
                text,
                new Font(ThemeTokens.UiFontFamily, 8.2f, FontStyle.Regular),
                ThemeTokens.TextSecondary,
                ThemeTokens.CardSurface,
                false,
                false,
                ContentAlignment.MiddleLeft);
            lbl.Size = new Size(Math.Max(100, logicalParentWidth - 84), 20);
            lbl.Location = new Point(70, y);
            parent.Controls.Add(lbl);

            WorkRuleRowRefs refs = new WorkRuleRowRefs();
            refs.Badge = badge;
            refs.TextLabel = lbl;
            _workRuleRows.Add(refs);
        }

        private void BuildSyncTabContent(Panel container, int cardWidth)
        {
            _syncToggleRows.Clear();

            // Card 1: Pairing / Connected Peer Summary Card (dynamic height!)
            _cardSyncPairing = CreateCard(0, 0, cardWidth, 214, true);
            container.Controls.Add(_cardSyncPairing);

            _lblSyncPairTitle = CreateSectionTitle("1. 同區網（Wi-Fi）加密配對", 14, 9, ThemeTokens.CardElevated);
            _cardSyncPairing.Controls.Add(_lblSyncPairTitle);

            _pillSyncState = new PillBadgeControl();
            _pillSyncState.ApplyTone(PillTone.Neutral, "未配對", true);
            _pillSyncState.CenterAlign = true;
            _pillSyncState.Font = new Font(ThemeTokens.UiFontFamily, 8.1f, FontStyle.Bold);
            _pillSyncState.Size = new Size(106, 22);
            _pillSyncState.Location = new Point(cardWidth - 120, 8);
            _cardSyncPairing.Controls.Add(_pillSyncState);

            // Sub-panel A: Clean Connected Peer Summary (ZERO blank QR placeholder box!)
            _panelSyncPairedSummary = new Panel();
            _panelSyncPairedSummary.BackColor = ThemeTokens.CardElevated;
            _panelSyncPairedSummary.Location = new Point(0, 36);
            _panelSyncPairedSummary.Size = new Size(cardWidth, 68);
            _panelSyncPairedSummary.Visible = false;
            _cardSyncPairing.Controls.Add(_panelSyncPairedSummary);

            int peerInsetLogicalWidth = cardWidth - 28;
            _peerInset = new RoundedCardPanel();
            _peerInset.FillColor = ThemeTokens.InputSurface;
            _peerInset.BorderColor = ThemeTokens.CardBorder;
            _peerInset.CornerRadius = 10;
            _peerInset.Location = new Point(14, 2);
            _peerInset.Size = new Size(peerInsetLogicalWidth, 62);
            _panelSyncPairedSummary.Controls.Add(_peerInset);

            _lblPairedName = CreateWrappedLabel(
                "● 已配對裝置",
                new Font(ThemeTokens.UiFontFamily, 9.5f, FontStyle.Bold),
                ThemeTokens.TextPrimary,
                ThemeTokens.InputSurface,
                true,
                true,
                ContentAlignment.MiddleLeft);
            _lblPairedName.Size = new Size(274, 22);
            _lblPairedName.Location = new Point(12, 9);
            _peerInset.Controls.Add(_lblPairedName);

            _lblPairedMeta = CreateWrappedLabel(
                "IP: — : 47821 · 上次同步：尚未同步",
                new Font(ThemeTokens.UiFontFamily, 8.2f, FontStyle.Regular),
                ThemeTokens.TextSecondary,
                ThemeTokens.InputSurface,
                true,
                true,
                ContentAlignment.MiddleLeft);
            _lblPairedMeta.Size = new Size(274, 20);
            _lblPairedMeta.Location = new Point(12, 33);
            _peerInset.Controls.Add(_lblPairedMeta);

            // Use logical peerInsetLogicalWidth (NOT _peerInset.Width after Controls.Add!) to prevent PerMonitor DPI double-scaling.
            _btnSyncNow = CreatePrimaryButton("↻ 立即同步", peerInsetLogicalWidth - 220, 17, 102, 28);
            _btnSyncNow.Font = new Font(ThemeTokens.UiFontFamily, 8.3f, FontStyle.Bold);
            _btnSyncNow.Enabled = false;
            _btnSyncNow.Click += OnSyncNowClick;
            _peerInset.Controls.Add(_btnSyncNow);

            _btnRepair = CreateSecondaryButton("重新配對", peerInsetLogicalWidth - 110, 17, 98, 28);
            _btnRepair.Font = new Font(ThemeTokens.UiFontFamily, 8.3f, FontStyle.Bold);
            _btnRepair.Click += OnStartPairingClick;
            _peerInset.Controls.Add(_btnRepair);

            // Sub-panel B: QR Code & 6-digit PIN (shown ONLY when unpaired or actively pairing)
            _panelSyncUnpairedOrPairing = new Panel();
            _panelSyncUnpairedOrPairing.BackColor = ThemeTokens.CardElevated;
            _panelSyncUnpairedOrPairing.Location = new Point(0, 36);
            _panelSyncUnpairedOrPairing.Size = new Size(cardWidth, 168);
            _panelSyncUnpairedOrPairing.Visible = true;
            _cardSyncPairing.Controls.Add(_panelSyncUnpairedOrPairing);

            _qrOuterCard = new RoundedCardPanel();
            _qrOuterCard.FillColor = ThemeTokens.InputSurface;
            _qrOuterCard.BorderColor = ThemeTokens.CardBorderAccent;
            _qrOuterCard.CornerRadius = 10;
            _qrOuterCard.Location = new Point(14, 0);
            _qrOuterCard.Size = new Size(162, 162);
            _panelSyncUnpairedOrPairing.Controls.Add(_qrOuterCard);

            _picQrCode = new PictureBox();
            _picQrCode.SizeMode = PictureBoxSizeMode.Zoom;
            _picQrCode.BackColor = Color.White;
            _picQrCode.Location = new Point(4, 4);
            _picQrCode.Size = new Size(154, 154);
            _picQrCode.Visible = false;
            _qrOuterCard.Controls.Add(_picQrCode);

            _lblQrPlaceholder = CreateWrappedLabel(
                "點擊右側「產生配對碼」\n建立一次性 QR Code\n（有效期限 5 分鐘）",
                new Font(ThemeTokens.UiFontFamily, 8.2f, FontStyle.Regular),
                ThemeTokens.TextMuted,
                ThemeTokens.InputSurface,
                false,
                false,
                ContentAlignment.MiddleCenter);
            _lblQrPlaceholder.Size = new Size(146, 146);
            _lblQrPlaceholder.Location = new Point(8, 8);
            _qrOuterCard.Controls.Add(_lblQrPlaceholder);

            int rx = 190;
            int rw = cardWidth - rx - 14; // 340

            _lblPeerInfo = CreateWrappedLabel(
                "本機裝置：" + _baseSettings.DeviceName,
                new Font(ThemeTokens.UiFontFamily, 9.0f, FontStyle.Bold),
                ThemeTokens.TextPrimary,
                ThemeTokens.CardElevated,
                true,
                true,
                ContentAlignment.MiddleLeft);
            _lblPeerInfo.Size = new Size(rw, 22);
            _lblPeerInfo.Location = new Point(rx, 2);
            _panelSyncUnpairedOrPairing.Controls.Add(_lblPeerInfo);

            _pinBox = new RoundedCardPanel();
            _pinBox.FillColor = ThemeTokens.InputSurface;
            _pinBox.BorderColor = ThemeTokens.CardBorder;
            _pinBox.CornerRadius = 9;
            _pinBox.Location = new Point(rx, 28);
            _pinBox.Size = new Size(rw, 58);
            _panelSyncUnpairedOrPairing.Controls.Add(_pinBox);

            _lblPinTitle = CreateWrappedLabel(
                "6 位數備援配對碼",
                new Font(ThemeTokens.UiFontFamily, 8.4f, FontStyle.Regular),
                ThemeTokens.TextMuted,
                ThemeTokens.InputSurface,
                true,
                false,
                ContentAlignment.MiddleLeft);
            _lblPinTitle.Size = new Size(124, 18);
            _lblPinTitle.Location = new Point(10, 6);
            _pinBox.Controls.Add(_lblPinTitle);

            _lblPinMeta = CreateWrappedLabel(
                "未啟用",
                new Font(ThemeTokens.UiFontFamily, 8.3f, FontStyle.Regular),
                ThemeTokens.TextMuted,
                ThemeTokens.InputSurface,
                true,
                true,
                ContentAlignment.MiddleRight);
            _lblPinMeta.Size = new Size(176, 18);
            _lblPinMeta.Location = new Point(rw - 186, 5);
            _pinBox.Controls.Add(_lblPinMeta);

            _lblPinValue = CreateWrappedLabel(
                "--- ---",
                new Font(ThemeTokens.MonoFontFamily, 16.5f, FontStyle.Bold),
                ThemeTokens.IceBlueLight,
                ThemeTokens.InputSurface,
                true,
                false,
                ContentAlignment.MiddleLeft);
            _lblPinValue.Size = new Size(rw - 20, 30);
            _lblPinValue.Location = new Point(10, 24);
            _pinBox.Controls.Add(_lblPinValue);

            _lblPairingHint = CreateWrappedLabel(
                "同一 Wi-Fi 下以手機掃描左側 QR Code 或輸入上方配對碼。",
                new Font(ThemeTokens.UiFontFamily, 8.2f, FontStyle.Regular),
                ThemeTokens.TextSecondary,
                ThemeTokens.CardElevated,
                false,
                false,
                ContentAlignment.TopLeft);
            _lblPairingHint.Size = new Size(rw, 24);
            _lblPairingHint.Location = new Point(rx, 92);
            _panelSyncUnpairedOrPairing.Controls.Add(_lblPairingHint);

            _btnStartPairing = CreatePrimaryButton("產生配對碼", rx, 126, 164, 30);
            _btnStartPairing.Font = new Font(ThemeTokens.UiFontFamily, 8.5f, FontStyle.Bold);
            _btnStartPairing.Click += OnStartPairingClick;
            _panelSyncUnpairedOrPairing.Controls.Add(_btnStartPairing);

            _btnCancelPairing = CreateSecondaryButton("取消配對碼", rx + 172, 126, 168, 30);
            _btnCancelPairing.Font = new Font(ThemeTokens.UiFontFamily, 8.4f, FontStyle.Regular);
            _btnCancelPairing.Visible = false;
            _btnCancelPairing.Click += OnCancelPairingClick;
            _panelSyncUnpairedOrPairing.Controls.Add(_btnCancelPairing);

            // Prominent error line (visible above the fold whenever non-empty)
            _lblSyncError = CreateWrappedLabel(
                "",
                new Font(ThemeTokens.UiFontFamily, 8.2f, FontStyle.Bold),
                ThemeTokens.PillLockText,
                ThemeTokens.CardElevated,
                false,
                false,
                ContentAlignment.MiddleLeft);
            _lblSyncError.Size = new Size(cardWidth - 28, 20);
            _lblSyncError.Location = new Point(14, 108);
            _lblSyncError.Visible = false;
            _cardSyncPairing.Controls.Add(_lblSyncError);

            // Card 2: 4 Independent Sync Category Toggles (h = 220)
            _cardSyncToggles = CreateCard(0, 220, cardWidth, 220, false);
            container.Controls.Add(_cardSyncToggles);

            _lblSyncTogglesTitle = CreateSectionTitle("2. 自選同步數據", 14, 9, ThemeTokens.CardSurface);
            _cardSyncToggles.Controls.Add(_lblSyncTogglesTitle);

            _pillSyncIntersect = new PillBadgeControl();
            _pillSyncIntersect.ApplyTone(PillTone.Info, "兩端皆勾選才生效", false);
            _pillSyncIntersect.CenterAlign = true;
            _pillSyncIntersect.Font = new Font(ThemeTokens.UiFontFamily, 8.1f, FontStyle.Bold);
            _pillSyncIntersect.Size = new Size(154, 21);
            _pillSyncIntersect.Location = new Point(cardWidth - 168, 8);
            _cardSyncToggles.Controls.Add(_pillSyncIntersect);

            _chkSyncNight = CreateSyncToggleRow(_cardSyncToggles, 36, cardWidth - 28,
                "夜間睡眠排程與防反悔鎖定對齊",
                "鎖定進行中拒收關閉或縮短覆蓋，並即時對齊兩端結束時間");
            _chkSyncAudio = CreateSyncToggleRow(_cardSyncToggles, 80, cardWidth - 28,
                "舒眠音樂與靜音偏好",
                "同步提醒方式、舒眠音樂音量與鎖屏自動靜音開關");
            _chkSyncWork = CreateSyncToggleRow(_cardSyncToggles, 124, cardWidth - 28,
                "久坐與護眼參數",
                "同步護眼間隔時長、久坐倍率與休息分鐘");
            _chkSyncActivity = CreateSyncToggleRow(_cardSyncToggles, 168, cardWidth - 28,
                "即時活動狀態互認（起身／離開重置）",
                "任一端偵測起身走動或離開電腦達標，兩端一起重置久坐計時");

            // Collapsed Section: Manual IP Endpoint, Firewall Guide, Encryption & Unpair
            _hdrSyncAdvanced = CreateCollapsibleHeader("手動 IP 配對與連線進階", cardWidth, 34);
            _hdrSyncAdvanced.ToggleRequested += delegate
            {
                _hdrSyncAdvanced.IsExpanded = !_hdrSyncAdvanced.IsExpanded;
                SyncCollapsibleVisibilityAndReflow();
            };
            container.Controls.Add(_hdrSyncAdvanced);

            _bodySyncAdvanced = CreateCard(0, 486, cardWidth, 152, false);
            _bodySyncAdvanced.Visible = false;
            container.Controls.Add(_bodySyncAdvanced);

            _lblLocalEndpoint = CreateWrappedLabel(
                "本機區網位置：偵測中 : " + _baseSettings.SyncListenPort,
                new Font(ThemeTokens.MonoFontFamily, 8.5f, FontStyle.Bold),
                ThemeTokens.IceBlueLight,
                ThemeTokens.CardSurface,
                false,
                false,
                ContentAlignment.TopLeft);
            _lblLocalEndpoint.Size = new Size(cardWidth - 28, 20);
            _lblLocalEndpoint.Location = new Point(14, 10);
            _bodySyncAdvanced.Controls.Add(_lblLocalEndpoint);

            // Bug 2 root fix: owner-drawn GDI+ ClearTypeGridFit WrappedTextLabel at >= 8.4f
            // eliminates Win32 GDI DrawText overlap on "找不" / "並允" at 125%+ DPI.
            _lblFirewallHint = CreateWrappedLabel(
                SyncConstants.FirewallHintMessage,
                new Font(ThemeTokens.UiFontFamily, 8.4f, FontStyle.Regular),
                ThemeTokens.TextSecondary,
                ThemeTokens.CardSurface,
                false,
                false,
                ContentAlignment.TopLeft);
            _lblFirewallHint.Size = new Size(cardWidth - 28, 36);
            _lblFirewallHint.Location = new Point(14, 34);
            _bodySyncAdvanced.Controls.Add(_lblFirewallHint);

            _lblSyncSec1 = CreateWrappedLabel(
                "● 加密：僅限私人區網（RFC 1918）ECDH P-256 + AES-256-CBC / HMAC-SHA256 直連。",
                new Font(ThemeTokens.UiFontFamily, 8.2f, FontStyle.Regular),
                ThemeTokens.IceBlueLight,
                ThemeTokens.CardSurface,
                false,
                false,
                ContentAlignment.TopLeft);
            _lblSyncSec1.Size = new Size(cardWidth - 28, 20);
            _lblSyncSec1.Location = new Point(14, 74);
            _bodySyncAdvanced.Controls.Add(_lblSyncSec1);

            _lblSyncSec2 = CreateWrappedLabel(
                "● 不同步：HP 統計、護眼條位置、開機自啟、更新偏好與手把保護維持本機獨立。",
                new Font(ThemeTokens.UiFontFamily, 8.2f, FontStyle.Regular),
                ThemeTokens.TextSecondary,
                ThemeTokens.CardSurface,
                false,
                false,
                ContentAlignment.TopLeft);
            _lblSyncSec2.Size = new Size(cardWidth - 28, 20);
            _lblSyncSec2.Location = new Point(14, 96);
            _bodySyncAdvanced.Controls.Add(_lblSyncSec2);

            _btnUnpair = CreateDangerButton("解除配對", 14, 122, 124, 26);
            _btnUnpair.Font = new Font(ThemeTokens.UiFontFamily, 8.3f, FontStyle.Bold);
            _btnUnpair.Visible = false;
            _btnUnpair.Click += OnUnpairClick;
            _bodySyncAdvanced.Controls.Add(_btnUnpair);
        }

        private CheckBox CreateSyncToggleRow(RoundedCardPanel parent, int y, int width, string title, string subtitle)
        {
            RoundedCardPanel row = new RoundedCardPanel();
            row.FillColor = ThemeTokens.InputSurface;
            row.BorderColor = ThemeTokens.CardBorder;
            row.CornerRadius = 8;
            row.Location = new Point(14, y);
            row.Size = new Size(width, 40);
            parent.Controls.Add(row);

            CheckBox chk = new CheckBox();
            chk.Text = title;
            chk.Font = new Font(ThemeTokens.UiFontFamily, 8.6f, FontStyle.Bold);
            chk.ForeColor = ThemeTokens.TextPrimary;
            chk.BackColor = ThemeTokens.InputSurface;
            chk.AutoSize = true;
            chk.Location = new Point(10, 3);
            chk.CheckedChanged += delegate { ClearSaveFeedback(); };
            row.Controls.Add(chk);

            WrappedTextLabel sub = CreateWrappedLabel(
                subtitle,
                new Font(ThemeTokens.UiFontFamily, 8.1f, FontStyle.Regular),
                ThemeTokens.TextMuted,
                ThemeTokens.InputSurface,
                false,
                false,
                ContentAlignment.TopLeft);
            sub.Size = new Size(Math.Max(80, width - 38), 16);
            sub.Location = new Point(28, 22);
            row.Controls.Add(sub);

            SyncToggleRowRefs refs = new SyncToggleRowRefs();
            refs.Row = row;
            refs.CheckBox = chk;
            refs.Subtitle = sub;
            _syncToggleRows.Add(refs);

            return chk;
        }

        private static WrappedTextLabel CreateWrappedLabel(
            string text,
            Font font,
            Color foreColor,
            Color bgColor,
            bool singleLine,
            bool autoEllipsis,
            ContentAlignment align)
        {
            WrappedTextLabel lbl = new WrappedTextLabel();
            lbl.Text = text ?? "";
            lbl.Font = font;
            lbl.ForeColor = foreColor;
            lbl.SurfaceColor = bgColor;
            lbl.SingleLine = singleLine;
            lbl.WordWrap = !singleLine;
            lbl.AutoEllipsis = autoEllipsis;
            lbl.TextAlign = align;
            return lbl;
        }

        private static CollapsibleHeaderControl CreateCollapsibleHeader(string title, int width, int height)
        {
            CollapsibleHeaderControl hdr = new CollapsibleHeaderControl();
            hdr.Text = title;
            hdr.Font = new Font(ThemeTokens.UiFontFamily, 8.8f, FontStyle.Bold);
            hdr.ForeColor = ThemeTokens.TextPrimary;
            hdr.BackColor = ThemeTokens.CardSurface;
            hdr.Location = new Point(0, 0);
            hdr.Size = new Size(width, height);
            hdr.CornerRadius = 9;
            return hdr;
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
            cmb.Font = new Font(ThemeTokens.UiFontFamily, 8.8f, FontStyle.Regular);
            cmb.Width = width;
            cmb.Location = new Point(x, y);
            cmb.DrawItem += OnDarkComboBoxDrawItem;
            return cmb;
        }

        private void UpdateDarkComboBoxMetrics()
        {
            float dpiX;
            float dpiY;
            GetRenderDpi(out dpiX, out dpiY);
            float effectiveDpiY = dpiY > 0f ? dpiY : 96f;
            ComboBox[] combos = new ComboBox[] { _cmbPreWarning, _cmbReminderMode, _cmbTestSeconds };
            for (int i = 0; i < combos.Length; i++)
            {
                ComboBox cmb = combos[i];
                if (cmb != null && cmb.Font != null)
                {
                    int fontH = (int)Math.Ceiling(cmb.Font.GetHeight(effectiveDpiY));
                    int targetItemH = Math.Max(20, fontH + 6);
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
            nud.Font = new Font(ThemeTokens.MonoFontFamily, 10.0f, FontStyle.Bold);
            nud.BackColor = ThemeTokens.InputSurface;
            nud.ForeColor = ThemeTokens.TextPrimary;
            nud.ValueChanged += delegate { MarkWorkParamsDirtyIfDisabled(); UpdateWindowPreview(); ClearSaveFeedback(); };
            return nud;
        }

        private static Label CreateSectionTitle(string text, int x, int y, Color bgColor)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.Font = new Font(ThemeTokens.UiFontFamily, 9.5f, FontStyle.Bold);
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
            lbl.Font = new Font(ThemeTokens.UiFontFamily, 8.6f, FontStyle.Regular);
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
            chk.Font = new Font(ThemeTokens.UiFontFamily, 8.6f, FontStyle.Regular);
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
            panel.CornerRadius = 11;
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
            panel.CornerRadius = 9;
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
            btn.CornerRadius = 9;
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
            btn.Font = new Font(ThemeTokens.UiFontFamily, 9.0f, FontStyle.Bold);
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
            btn.Font = new Font(ThemeTokens.UiFontFamily, 8.6f, FontStyle.Regular);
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
            btn.Font = new Font(ThemeTokens.UiFontFamily, 9.0f, FontStyle.Bold);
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
            btn.Font = new Font(ThemeTokens.UiFontFamily, 8.4f, FontStyle.Bold);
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
            btn.Font = new Font(ThemeTokens.UiFontFamily, 8.2f, FontStyle.Regular);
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
                DailyHealthStats.RolloverIfNewDay(s, DateTime.Now);
                _baseSettings = s.Clone();

                // Night tab
                _chkScheduleEnabled.Checked = s.ScheduleEnabled;
                _dtpStartTime.Value = DateTime.Today.AddHours(s.StartHour).AddMinutes(s.StartMinute);
                _nudDuration.Value = s.DurationMinutes;

                for (int i = 0; i < 7; i++)
                {
                    _dayCheckBoxes[i].Checked = s.EnabledDays[i];
                }

                bool preWarnOn = (s.PreWarningMinutes > 0);
                _lastNonZeroPreWarningMinutes = preWarnOn ? s.PreWarningMinutes : (_lastNonZeroPreWarningMinutes > 0 ? _lastNonZeroPreWarningMinutes : 5);
                int warnIndex = 0;
                for (int i = 0; i < NonZeroPreWarningValues.Length; i++)
                {
                    if (NonZeroPreWarningValues[i] == _lastNonZeroPreWarningMinutes)
                    {
                        warnIndex = i;
                        break;
                    }
                }
                _cmbPreWarning.SelectedIndex = warnIndex;
                _chkEnablePreWarning.Checked = preWarnOn;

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

                UpdatePreWarningControlsEnabled();
                UpdatePreWarningQuickSummary();

                // Work sedentary/eye-care tab (auto-detect, zero work window UI)
                _chkSedentaryEnabled.Checked = s.SedentaryGuardEnabled;
                _nudEyeInterval.Value = s.EyeCareIntervalMinutes;
                _nudEyeDuration.Value = s.EyeCareDurationSeconds;
                _nudSedentaryMultiplier.Value = s.SedentaryMultiplier;
                _nudSedentaryBreakMinutes.Value = s.SedentaryBreakMinutes;

                _eyeHpBar.ApplyStats(s.EyeHp, s.EyeRemindedCount, s.EyeCompletedCount, false);
                _sedentaryHpBar.ApplyStats(s.SedentaryHp, s.SedentaryRemindedCount, s.SedentaryCompletedCount, true);

                // Sync category toggles
                _chkSyncNight.Checked = s.SyncNightScheduleEnabled;
                _chkSyncAudio.Checked = s.SyncAudioPreferencesEnabled;
                _chkSyncWork.Checked = s.SyncWorkGuardEnabled;
                _chkSyncActivity.Checked = s.SyncActivityResetEnabled;

                // App updates
                _chkAutoCheckUpdates.Checked = s.AutoCheckUpdates;
                _workParamsDirtyWhileDisabled = false;
                _hasUnsavedChanges = false;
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
            // legacy work window compatibility fields, HP stats, banner pos, and update metadata are never wiped.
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

            s.PreWarningMinutes = _chkEnablePreWarning.Checked
                ? GetSelectedNonZeroPreWarningMinutes()
                : 0;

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

            // Work sedentary/eye-care tab (preserve legacy WorkStart/End/Days untouched for v2.4.0 wire compat)
            s.SedentaryGuardEnabled = _chkSedentaryEnabled.Checked;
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
            if (_baseSettings != null && DailyHealthStats.RolloverIfNewDay(_baseSettings, DateTime.Now))
            {
                RefreshHealthStatsUi(_baseSettings);
            }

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

            SchedulePolicy nightPolicy = draft.ToSchedulePolicy();
            _pillWindowRange.Text = draft.FormatWindowRange();
            _lblWindowPreview.Text = string.Format(
                "預計鎖定時段：{0}（共 {1} 分鐘）",
                draft.FormatWindowRange(),
                draft.DurationMinutes);

            _lblSedentarySummary.Text = draft.FormatSedentaryRhythmSummary();
            UpdateRemoteResetIndicator();

            if (_activeTab == SettingsTab.Night)
            {
                UpdateNightStatusBanner(draft, nightPolicy);
            }
            else if (_activeTab == SettingsTab.Work)
            {
                UpdateWorkStatusBanner(draft);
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

            if (_pillRemoteReset != null && _lblWorkAutoDetectCaption != null)
            {
                bool visChanged = (_isRemoteResetBadgeVisible != recentlyReset);
                _isRemoteResetBadgeVisible = recentlyReset;
                _pillRemoteReset.Visible = recentlyReset;
                _lblWorkAutoDetectCaption.Text = recentlyReset
                    ? "手機起身走動達標，本輪久坐計時已重置"
                    : "偵測到使用自動起算，無需工作時段";
                if (visChanged)
                {
                    ReflowVerticalLayout();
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

        private void UpdateWorkStatusBanner(AppSettings draft)
        {
            if (!draft.SedentaryGuardEnabled)
            {
                _statusPill.ApplyTone(PillTone.Neutral, "久坐與護眼已停用（開啟上方開關並儲存即可啟用）", true);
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

            _statusPill.ApplyTone(PillTone.Active, "自動偵測使用中 · 無需設定工作時段", true);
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

            bool prevPairedSummary = _isPairedSummaryActive;
            bool prevErrorVisible = _isSyncErrorVisible;
            int prevContentHeight = _contentRoot != null ? _contentRoot.Height : 0;

            if (snapshot == null)
            {
                _pillSyncState.ApplyTone(PillTone.Neutral, "未配對", true);
                _lblPeerInfo.Text = "本機裝置：" + _baseSettings.DeviceName;
                _lblPinValue.Text = "--- ---";
                _lblPinMeta.ForeColor = ThemeTokens.TextMuted;
                _lblPinMeta.Text = "未啟用";
                _lblLocalEndpoint.Text = "本機區網位置：— : " + _baseSettings.SyncListenPort;
                _lblSyncError.Text = "";
                _isSyncErrorVisible = false;
                _btnStartPairing.Text = "產生配對碼";
                _btnCancelPairing.Visible = false;
                _isUnpairButtonVisible = false;
                _btnUnpair.Visible = false;
                _btnSyncNow.Enabled = false;
                _lblFirewallHint.ForeColor = ThemeTokens.TextSecondary;
                _isPairedSummaryActive = false;
                _panelSyncPairedSummary.Visible = false;
                _panelSyncUnpairedOrPairing.Visible = true;
                ShowQrPlaceholder(true);

                ReflowVerticalLayout();
                if (IsHandleCreated && WindowState != FormWindowState.Minimized
                    && (prevPairedSummary != _isPairedSummaryActive || prevErrorVisible != _isSyncErrorVisible || prevContentHeight != _contentRoot.Height))
                {
                    EnsureFitsWithinWorkingArea(false);
                }
                return;
            }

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
            int portVal = snapshot.ListenPort > 0 ? snapshot.ListenPort : _baseSettings.SyncListenPort;
            _lblLocalEndpoint.Text = string.Format(
                CultureInfo.InvariantCulture,
                "本機區網位置：{0} : {1}",
                localIpText,
                portVal);

            string errText = snapshot.LastErrorMessage ?? "";
            _lblSyncError.Text = errText;
            _isSyncErrorVisible = !string.IsNullOrEmpty(errText);
            _lblFirewallHint.ForeColor = snapshot.IsFirewallHintVisible
                ? ThemeTokens.PillWarnText
                : ThemeTokens.TextSecondary;

            PairingSessionInfo pairing = snapshot.ActivePairingSession;
            bool hasActivePairing = (pairing != null && !pairing.IsLockedOut && pairing.GetRemainingSeconds(DateTime.UtcNow) > 0);
            bool showPairedSummary = snapshot.IsPaired && !hasActivePairing;

            _isPairedSummaryActive = showPairedSummary;
            _panelSyncPairedSummary.Visible = showPairedSummary;
            _panelSyncUnpairedOrPairing.Visible = !showPairedSummary;

            if (showPairedSummary)
            {
                string peerName = string.IsNullOrEmpty(snapshot.PeerDeviceName) ? "已配對裝置" : snapshot.PeerDeviceName;
                string peerIp = string.IsNullOrEmpty(snapshot.PeerLastIp) ? "—" : snapshot.PeerLastIp;
                string lastSyncText = FormatLastSyncDisplay(snapshot.LastSyncUtc);

                Color dotColor = (snapshot.State == SyncConnectionState.Connected)
                    ? ThemeTokens.PillActiveText
                    : ((snapshot.State == SyncConnectionState.Offline) ? ThemeTokens.PillWarnText : ThemeTokens.IceBlueLight);
                _lblPairedName.ForeColor = dotColor;
                _lblPairedName.Text = "● " + peerName;
                _lblPairedMeta.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} : {1} · 上次同步：{2}",
                    peerIp,
                    portVal,
                    lastSyncText);

                _btnSyncNow.Enabled = true;
                _isUnpairButtonVisible = true;
                _btnUnpair.Visible = true;
                ClearQrImage();
            }
            else if (hasActivePairing)
            {
                int remSec = pairing.GetRemainingSeconds(DateTime.UtcNow);
                _lblPeerInfo.Text = "本機裝置：" + _baseSettings.DeviceName;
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
                _isUnpairButtonVisible = snapshot.IsPaired;
                _btnUnpair.Visible = snapshot.IsPaired;
                _btnSyncNow.Enabled = false;
                RefreshQrBitmapIfNeeded();
            }
            else
            {
                _lblPeerInfo.Text = "本機裝置：" + _baseSettings.DeviceName;
                _lblPinValue.Text = "--- ---";
                if (pairing != null && pairing.IsLockedOut)
                {
                    _lblPinMeta.ForeColor = ThemeTokens.PillLockText;
                    _lblPinMeta.Text = "錯滿 5 次已鎖定";
                }
                else
                {
                    _lblPinMeta.ForeColor = ThemeTokens.TextMuted;
                    _lblPinMeta.Text = "未啟用";
                }

                _btnStartPairing.Text = "產生配對碼";
                _btnCancelPairing.Visible = false;
                _isUnpairButtonVisible = false;
                _btnUnpair.Visible = false;
                _btnSyncNow.Enabled = false;
                ShowQrPlaceholder(true);
            }

            ReflowVerticalLayout();
            if (IsHandleCreated && WindowState != FormWindowState.Minimized
                && (prevPairedSummary != _isPairedSummaryActive || prevErrorVisible != _isSyncErrorVisible || prevContentHeight != _contentRoot.Height))
            {
                EnsureFitsWithinWorkingArea(false);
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
            if (!_isLoadingSettings)
            {
                _hasUnsavedChanges = true;
                if (_lblSaveFeedback != null)
                {
                    _lblSaveFeedback.ForeColor = ThemeTokens.TextSecondary;
                    _lblSaveFeedback.Text = "設定已修改，請點擊「儲存設定」套用";
                }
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
                    "您已調整久坐／護眼參數，但總開關目前仍為「關閉」狀態。\n\n" +
                    "是否要立即啟用「久坐與護眼守護」並套用設定？\n\n" +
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
                        "久坐護眼尚未啟用",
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
            _hasUnsavedChanges = false;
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
            if (pushed)
            {
                _lblSaveFeedback.ForeColor = ThemeTokens.IceBlueLight;
                _lblSaveFeedback.Text = "↻ 已送出同步請求";
            }
            else if (_lastSyncSnapshot != null && _lastSyncSnapshot.State == SyncConnectionState.Connected)
            {
                _lblSaveFeedback.ForeColor = ThemeTokens.IceBlueLight;
                _lblSaveFeedback.Text = "已排入同步，將於 5 秒內與手機對齊";
            }
            else
            {
                _lblSaveFeedback.ForeColor = ThemeTokens.PillWarnText;
                _lblSaveFeedback.Text = "目前尚未連線到配對裝置，請確認同一 Wi-Fi";
            }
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
            if (_onRequestPreviewEyeCare != null)
            {
                _onRequestPreviewEyeCare();
            }
        }

        private void OnTestSedentaryBreakClick(object sender, EventArgs e)
        {
            DialogResult confirm = MessageBox.Show(
                this,
                "即將啟動 15 秒久坐霸屏測試：\n\n" +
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
                _lblCompactUpdateStatus.ForeColor = ThemeTokens.TextMuted;
                _lblCompactUpdateStatus.Text = "版本與更新";
                _btnCheckUpdate.Enabled = true;
                _isUpdateActionVisible = false;
                _btnUpdateAction.Visible = false;
                _isUpdateProgressRowVisible = false;
                _panelUpdateProgressRow.Visible = false;
                _panelUpdateStatusRow.Visible = false;
                SetUpdateCardExpanded(false);
                SetUpdateBannerVisible(false);
                return;
            }

            UpdateCandidate candidate = snapshot.Candidate;
            bool isProgressState = snapshot.State == UpdateState.Downloading
                || snapshot.State == UpdateState.Verifying
                || snapshot.State == UpdateState.Applying;
            bool isBusy = isProgressState || snapshot.State == UpdateState.Checking;
            bool shouldExpandCard = snapshot.State == UpdateState.UpdateAvailable
                || snapshot.State == UpdateState.Downloading
                || snapshot.State == UpdateState.Verifying
                || snapshot.State == UpdateState.Applying
                || snapshot.State == UpdateState.ReadyToInstall
                || snapshot.State == UpdateState.Error;

            _btnCheckUpdate.Enabled = !isBusy;

            bool bannerCandidateEligible = candidate != null
                && (snapshot.State == UpdateState.UpdateAvailable || snapshot.State == UpdateState.ReadyToInstall)
                && !string.Equals(candidate.Version.ToString(), _hiddenBannerVersion, StringComparison.Ordinal);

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

            if (!shouldExpandCard)
            {
                _isUpdateProgressRowVisible = false;
                _panelUpdateProgressRow.Visible = false;
                _panelUpdateStatusRow.Visible = false;
                _isUpdateActionVisible = false;
                _btnUpdateAction.Visible = false;
                if (snapshot.State == UpdateState.Checking)
                {
                    _lblCompactUpdateStatus.ForeColor = ThemeTokens.IceBlueLight;
                    _lblCompactUpdateStatus.Text = "● 正在檢查更新...";
                }
                else if (snapshot.State == UpdateState.UpToDate)
                {
                    _lblCompactUpdateStatus.ForeColor = ThemeTokens.PillActiveText;
                    _lblCompactUpdateStatus.Text = "✓ 已是最新版本";
                }
                else
                {
                    _lblCompactUpdateStatus.ForeColor = ThemeTokens.TextMuted;
                    _lblCompactUpdateStatus.Text = "版本與更新";
                }
                SetUpdateCardExpanded(false);
                SetUpdateBannerVisible(bannerCandidateEligible);
                return;
            }

            // Expanded card state
            _lblCompactUpdateStatus.ForeColor = ThemeTokens.IceBlueLight;
            _lblCompactUpdateStatus.Text = snapshot.State == UpdateState.Error
                ? "更新發生錯誤"
                : "版本與更新";
            SetUpdateCardExpanded(true);

            if (isProgressState)
            {
                _panelUpdateStatusRow.Visible = false;
                _isUpdateProgressRowVisible = true;
                _panelUpdateProgressRow.Visible = true;

                int pct = Math.Max(0, Math.Min(100, snapshot.ProgressPercent));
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
                SetUpdateBannerVisible(bannerCandidateEligible);
                ReflowVerticalLayout();
                return;
            }

            _isUpdateProgressRowVisible = false;
            _panelUpdateProgressRow.Visible = false;
            _panelUpdateStatusRow.Visible = true;
            _isUpdateActionVisible = false;
            _btnUpdateAction.Visible = false;
            _isActionButtonWebFallback = false;

            switch (snapshot.State)
            {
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
                    _isUpdateActionVisible = true;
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
                        _isUpdateActionVisible = true;
                        _btnUpdateAction.Visible = true;
                    }
                    break;
                default:
                    _lblUpdateStatus.ForeColor = ThemeTokens.TextSecondary;
                    _lblUpdateStatus.Text = "目前版本：" + _currentVersionText;
                    break;
            }

            SetUpdateBannerVisible(bannerCandidateEligible);
            ReflowVerticalLayout();
        }

        private void SetUpdateCardExpanded(bool expanded)
        {
            if (_cardAppUpdate == null || _isUpdateCardExpanded == expanded)
            {
                return;
            }

            _isUpdateCardExpanded = expanded;
            ReflowVerticalLayout();
            if (IsHandleCreated && WindowState != FormWindowState.Minimized)
            {
                EnsureFitsWithinWorkingArea(false);
            }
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
            if (_lblUpdateStatus != null)
            {
                _lblUpdateStatus.ForeColor = ThemeTokens.TextSecondary;
                _lblUpdateStatus.Text = "已設為 24 小時內不主動提醒，您仍可隨時點擊上方更新。";
            }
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
            if (_lblUpdateStatus != null)
            {
                _lblUpdateStatus.ForeColor = ThemeTokens.TextSecondary;
                _lblUpdateStatus.Text = "已略過此版本提醒；之後按「檢查更新」仍可安裝。";
            }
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

using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Windows.Forms;

namespace SleepEnforcer
{
    /// <summary>
    /// Dark-themed two-tab Windows GUI for configuring both Nighttime Forced Sleep Guard
    /// (schedule, bedtime melody, auto-mute, controller protection, test lock) and
    /// Workday Sedentary/Eye-Care Guard (work window, integer-multiple rhythm, live preview & test).
    /// Uses a custom segmented dark tab bar to avoid WinForms TabControl white borders.
    /// </summary>
    public sealed class SettingsForm : Form
    {
        private static readonly Color BgColor = Color.FromArgb(24, 28, 36);
        private static readonly Color CardColor = Color.FromArgb(34, 40, 52);
        private static readonly Color InputBgColor = Color.FromArgb(44, 51, 66);
        private static readonly Color TextPrimary = Color.FromArgb(242, 245, 250);
        private static readonly Color TextSecondary = Color.FromArgb(165, 176, 196);
        private static readonly Color AccentBlue = Color.FromArgb(59, 130, 246);
        private static readonly Color AccentTeal = Color.FromArgb(13, 148, 136);
        private static readonly Color AccentTealBright = Color.FromArgb(94, 234, 212);
        private static readonly Color AccentAmber = Color.FromArgb(217, 119, 6);
        private static readonly Color AccentGreen = Color.FromArgb(34, 197, 94);
        private static readonly Color WarnRed = Color.FromArgb(248, 113, 113);
        private static readonly Color WarnYellow = Color.FromArgb(251, 191, 36);
        private static readonly Color TabBorderColor = Color.FromArgb(56, 66, 86);
        private static readonly Color UpdateBannerBgColor = Color.FromArgb(26, 44, 72);
        private static readonly Color UpdateBannerTitleColor = Color.FromArgb(147, 197, 253);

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

        // Scrollable body + fixed footer shell (avoids WinForms AutoScroll displacement)
        private Panel _scrollHost;
        private Panel _contentRoot;
        private Panel _footerBar;
        private float _dpiScale = 1.0f;

        // Shared header & tabs
        private Label _lblCurrentVersion;
        private Label _statusBanner;
        private Button _btnTabNight;
        private Button _btnTabWork;
        private Panel _panelNightTab;
        private Panel _panelWorkTab;
        private bool _isWorkTabActive;

        // Dynamic update banner (hidden unless UpdateAvailable / ReadyToInstall)
        private Panel _updateBannerPanel;
        private bool _isUpdateBannerVisible;
        private Label _lblUpdateBannerTitle;
        private Label _lblUpdateBannerSummary;
        private Button _btnViewReleaseNotes;
        private Button _btnBannerUpdateNow;
        private Button _btnBannerSnooze;
        private Button _btnBannerSkip;
        private ToolTip _updateToolTip;

        // Shared App Update card (below tabs)
        private Panel _cardAppUpdate;
        private Label _lblAppVersionTag;
        private CheckBox _chkAutoCheckUpdates;
        private Button _btnCheckUpdate;
        private Panel _panelUpdateStatusRow;
        private Label _lblUpdateStatus;
        private Button _btnUpdateAction;
        private Panel _panelUpdateProgressRow;
        private Panel _progressTrack;
        private Panel _progressFill;
        private Label _lblDownloadProgress;
        private Button _btnCancelUpdate;

        // Update state cache
        private UpdateStatusSnapshot _lastUpdateSnapshot;
        private string _hiddenBannerVersion = "";
        private string _currentVersionText = "v2.3.0";
        private bool _isActionButtonWebFallback;

        // Night tab controls (100% preserved)
        private CheckBox _chkScheduleEnabled;
        private DateTimePicker _dtpStartTime;
        private NumericUpDown _nudDuration;
        private Label _lblWindowPreview;
        private readonly CheckBox[] _dayCheckBoxes = new CheckBox[7];
        private ComboBox _cmbPreWarning;
        private ComboBox _cmbReminderMode;
        private TrackBar _trkMusicVolume;
        private Label _lblMusicVolumeValue;
        private Button _btnPreviewMelody;
        private TextBox _txtReminderMessage;
        private CheckBox _chkAutoMuteOnLock;
        private CheckBox _chkAutoStart;
        private CheckBox _chkBlockControllers;
        private ComboBox _cmbTestSeconds;
        private Button _btnRunTest;

        // Work sedentary/eye-care tab controls
        private CheckBox _chkSedentaryEnabled;
        private DateTimePicker _dtpWorkStart;
        private DateTimePicker _dtpWorkEnd;
        private Label _lblWorkWindowHint;
        private readonly CheckBox[] _workDayCheckBoxes = new CheckBox[7];
        private NumericUpDown _nudEyeInterval;
        private NumericUpDown _nudEyeDuration;
        private NumericUpDown _nudSedentaryMultiplier;
        private NumericUpDown _nudSedentaryBreakMinutes;
        private Label _lblSedentarySummary;
        private Button _btnPreviewEyeCare;
        private Button _btnTestSedentaryBreak;

        // Shared footer
        private Button _btnSave;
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
            _currentVersionText = ResolveDisplayVersion();

            SuspendLayout();

            Text = "SleepEnforcer — 全天候健康守護設定";
            Icon = windowIcon;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = BgColor;
            ForeColor = TextPrimary;
            Font = new Font("Microsoft JhengHei UI", 9.5f, FontStyle.Regular);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(560, 902);

            _tabFontActive = new Font("Microsoft JhengHei UI", 10f, FontStyle.Bold);
            _tabFontInactive = new Font("Microsoft JhengHei UI", 9.5f, FontStyle.Regular);
            _updateToolTip = new ToolTip();

            BuildLayout();
            ResumeLayout(true);

            _dpiScale = CurrentAutoScaleDimensions.Width / 96f;
            if (_dpiScale <= 0f) _dpiScale = 1.0f;

            LoadFromSettings(initialSettings);
            SelectTab(false);
            ReflowVerticalLayout();

            if (_getUpdateSnapshot != null)
            {
                ApplyUpdateSnapshot(_getUpdateSnapshot());
            }
            else
            {
                ApplyUpdateSnapshot(null);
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
            _statusRefreshTimer.Tick += delegate { UpdateWindowPreview(); };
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
            return "v2.3.0";
        }

        public void SelectTab(bool workTab)
        {
            _isWorkTabActive = workTab;
            _panelNightTab.Visible = !workTab;
            _panelWorkTab.Visible = workTab;

            StyleTabButton(_btnTabNight, !workTab, AccentBlue);
            StyleTabButton(_btnTabWork, workTab, AccentTeal);

            UpdateWindowPreview();
        }

        public void ForceClose()
        {
            StopMelodyPreview();
            _forceRealClose = true;
            Close();
        }

        public void RefreshFromSettings(AppSettings settings)
        {
            LoadFromSettings(settings);
            UpdateWindowPreview();
            if (_melodyPlayer != null)
            {
                UpdatePreviewButtonState(_melodyPlayer.IsPlaying);
            }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            UpdateDpiScaleFromDevice();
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
                if (_updateToolTip != null)
                {
                    _updateToolTip.Dispose();
                    _updateToolTip = null;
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
        }

        private void ReflowVerticalLayout()
        {
            if (_scrollHost == null || _contentRoot == null || _btnTabNight == null || _panelNightTab == null || _panelWorkTab == null || _cardAppUpdate == null)
            {
                return;
            }

            // Always reset scroll offset before shifting child Tops to avoid WinForms AutoScroll displacement.
            _scrollHost.AutoScrollPosition = Point.Empty;

            int gap = Math.Max(4, (int)Math.Round(8.0 * _dpiScale));
            int y = _btnTabNight.Bottom + gap;

            if (_updateBannerPanel != null && _isUpdateBannerVisible)
            {
                _updateBannerPanel.Top = y;
                y = _updateBannerPanel.Bottom + gap;
            }

            _panelNightTab.Top = y;
            _panelWorkTab.Top = y;
            y = _panelNightTab.Bottom + gap;

            _cardAppUpdate.Top = y;
            y = _cardAppUpdate.Bottom + gap;

            _contentRoot.Height = y;
            CenterContentRootHorizontally();
        }

        private void BuildLayout()
        {
            int margin = 18;
            int rootWidth = 560;
            int cardWidth = rootWidth - (margin * 2); // 524

            // Scrollable body host + fixed bottom footer bar
            _scrollHost = new Panel();
            _scrollHost.Dock = DockStyle.Fill;
            _scrollHost.AutoScroll = true;
            _scrollHost.AutoScrollMargin = Size.Empty;
            _scrollHost.BackColor = BgColor;
            _scrollHost.Resize += delegate { CenterContentRootHorizontally(); };

            _contentRoot = new Panel();
            _contentRoot.BackColor = BgColor;
            _contentRoot.Location = new Point(0, 0);
            _contentRoot.Size = new Size(rootWidth, 854);
            _scrollHost.Controls.Add(_contentRoot);

            _footerBar = new Panel();
            _footerBar.Dock = DockStyle.Bottom;
            _footerBar.Height = 48;
            _footerBar.BackColor = BgColor;

            Panel footerDivider = new Panel();
            footerDivider.Dock = DockStyle.Top;
            footerDivider.Height = 1;
            footerDivider.BackColor = TabBorderColor;
            _footerBar.Controls.Add(footerDivider);

            // Add Fill host FIRST and Bottom footer SECOND so Bottom docks first along window edge.
            Controls.Add(_scrollHost);
            Controls.Add(_footerBar);

            // Header (y = 12..62)
            Label lblTitle = new Label();
            lblTitle.Text = "SleepEnforcer 全天候健康守護";
            lblTitle.Font = new Font("Microsoft JhengHei UI", 14f, FontStyle.Bold);
            lblTitle.ForeColor = TextPrimary;
            lblTitle.AutoSize = true;
            lblTitle.Location = new Point(margin, 12);
            _contentRoot.Controls.Add(lblTitle);

            _lblCurrentVersion = new Label();
            _lblCurrentVersion.Text = _currentVersionText;
            _lblCurrentVersion.Font = new Font("Consolas", 9.5f, FontStyle.Regular);
            _lblCurrentVersion.ForeColor = TextSecondary;
            _lblCurrentVersion.AutoSize = false;
            _lblCurrentVersion.Size = new Size(74, 22);
            _lblCurrentVersion.TextAlign = ContentAlignment.MiddleRight;
            _lblCurrentVersion.Location = new Point(margin + cardWidth - 74, 16);
            _contentRoot.Controls.Add(_lblCurrentVersion);

            _statusBanner = new Label();
            _statusBanner.Font = new Font("Microsoft JhengHei UI", 9f, FontStyle.Regular);
            _statusBanner.ForeColor = AccentGreen;
            _statusBanner.AutoSize = false;
            _statusBanner.Size = new Size(cardWidth, 22);
            _statusBanner.Location = new Point(margin, 42);
            _contentRoot.Controls.Add(_statusBanner);

            // Segmented Dark Tab Bar (y = 68..106)
            _btnTabNight = CreateTabButton("☾ 夜間睡眠守護", margin, 68, 260, 38);
            _btnTabNight.Click += delegate { SelectTab(false); };
            _contentRoot.Controls.Add(_btnTabNight);

            _btnTabWork = CreateTabButton("☀ 工作久坐護眼", margin + 264, 68, 260, 38);
            _btnTabWork.Click += delegate { SelectTab(true); };
            _contentRoot.Controls.Add(_btnTabWork);

            // Dynamic Update Banner (y = 114, h = 74; hidden when no update available)
            BuildUpdateBanner(margin, 114, cardWidth);
            _contentRoot.Controls.Add(_updateBannerPanel);

            // Content Containers (height = 636; Top positioned dynamically by ReflowVerticalLayout)
            _panelNightTab = new Panel();
            _panelNightTab.BackColor = BgColor;
            _panelNightTab.Location = new Point(margin, 114);
            _panelNightTab.Size = new Size(cardWidth, 636);
            _contentRoot.Controls.Add(_panelNightTab);

            _panelWorkTab = new Panel();
            _panelWorkTab.BackColor = BgColor;
            _panelWorkTab.Location = new Point(margin, 114);
            _panelWorkTab.Size = new Size(cardWidth, 636);
            _panelWorkTab.Visible = false;
            _contentRoot.Controls.Add(_panelWorkTab);

            BuildNightTabContent(_panelNightTab, cardWidth);
            BuildWorkTabContent(_panelWorkTab, cardWidth);

            // Shared App Update Card (height = 82; positioned below active tab by ReflowVerticalLayout)
            BuildAppUpdateCard(margin, 758, cardWidth);
            _contentRoot.Controls.Add(_cardAppUpdate);

            // Fixed Bottom Footer Bar (always visible without scrolling)
            _lblSaveFeedback = new Label();
            _lblSaveFeedback.Text = "關閉視窗將縮小至右下角系統匣背景守護";
            _lblSaveFeedback.Font = new Font("Microsoft JhengHei UI", 8.5f, FontStyle.Regular);
            _lblSaveFeedback.ForeColor = TextSecondary;
            _lblSaveFeedback.AutoSize = false;
            _lblSaveFeedback.Size = new Size(276, 32);
            _lblSaveFeedback.Location = new Point(margin, 10);
            _footerBar.Controls.Add(_lblSaveFeedback);

            _btnSave = new Button();
            _btnSave.Text = "儲存設定";
            _btnSave.BackColor = AccentBlue;
            _btnSave.ForeColor = Color.White;
            _btnSave.FlatStyle = FlatStyle.Flat;
            _btnSave.FlatAppearance.BorderSize = 0;
            _btnSave.Font = new Font("Microsoft JhengHei UI", 9.5f, FontStyle.Bold);
            _btnSave.Size = new Size(112, 34);
            _btnSave.Location = new Point(304, 8);
            _btnSave.Cursor = Cursors.Hand;
            _btnSave.Click += OnSaveClick;
            _footerBar.Controls.Add(_btnSave);

            Button btnMinimize = new Button();
            btnMinimize.Text = "縮小至系統匣";
            btnMinimize.BackColor = InputBgColor;
            btnMinimize.ForeColor = TextPrimary;
            btnMinimize.FlatStyle = FlatStyle.Flat;
            btnMinimize.FlatAppearance.BorderSize = 0;
            btnMinimize.Size = new Size(118, 34);
            btnMinimize.Location = new Point(424, 8);
            btnMinimize.Cursor = Cursors.Hand;
            btnMinimize.Click += delegate
            {
                StopMelodyPreview();
                Hide();
            };
            _footerBar.Controls.Add(btnMinimize);
        }

        private void BuildUpdateBanner(int x, int y, int cardWidth)
        {
            _updateBannerPanel = new Panel();
            _updateBannerPanel.BackColor = UpdateBannerBgColor;
            _updateBannerPanel.Location = new Point(x, y);
            _updateBannerPanel.Size = new Size(cardWidth, 74);
            _isUpdateBannerVisible = false;
            _updateBannerPanel.Visible = false;
            _updateBannerPanel.Paint += delegate(object sender, PaintEventArgs pe)
            {
                using (Pen borderPen = new Pen(AccentBlue, 1))
                {
                    pe.Graphics.DrawRectangle(
                        borderPen,
                        0,
                        0,
                        _updateBannerPanel.Width - 1,
                        _updateBannerPanel.Height - 1);
                }
            };

            _lblUpdateBannerTitle = new Label();
            _lblUpdateBannerTitle.Text = "★ 發現新版本";
            _lblUpdateBannerTitle.Font = new Font("Microsoft JhengHei UI", 9.5f, FontStyle.Bold);
            _lblUpdateBannerTitle.ForeColor = UpdateBannerTitleColor;
            _lblUpdateBannerTitle.AutoSize = false;
            _lblUpdateBannerTitle.Size = new Size(388, 22);
            _lblUpdateBannerTitle.Location = new Point(12, 7);
            _updateBannerPanel.Controls.Add(_lblUpdateBannerTitle);

            _btnViewReleaseNotes = new Button();
            _btnViewReleaseNotes.Text = "更新說明";
            _btnViewReleaseNotes.BackColor = UpdateBannerBgColor;
            _btnViewReleaseNotes.ForeColor = UpdateBannerTitleColor;
            _btnViewReleaseNotes.FlatStyle = FlatStyle.Flat;
            _btnViewReleaseNotes.FlatAppearance.BorderSize = 0;
            _btnViewReleaseNotes.FlatAppearance.MouseOverBackColor = Color.FromArgb(34, 58, 94);
            _btnViewReleaseNotes.Font = new Font("Microsoft JhengHei UI", 8.5f, FontStyle.Underline);
            _btnViewReleaseNotes.Size = new Size(86, 22);
            _btnViewReleaseNotes.Location = new Point(cardWidth - 98, 6);
            _btnViewReleaseNotes.Cursor = Cursors.Hand;
            _btnViewReleaseNotes.Click += OnViewReleaseNotesClick;
            _updateBannerPanel.Controls.Add(_btnViewReleaseNotes);

            _lblUpdateBannerSummary = new Label();
            _lblUpdateBannerSummary.Text = "";
            _lblUpdateBannerSummary.Font = new Font("Microsoft JhengHei UI", 8.5f, FontStyle.Regular);
            _lblUpdateBannerSummary.ForeColor = TextSecondary;
            _lblUpdateBannerSummary.AutoSize = false;
            _lblUpdateBannerSummary.AutoEllipsis = true;
            _lblUpdateBannerSummary.Size = new Size(254, 36);
            _lblUpdateBannerSummary.Location = new Point(12, 31);
            _updateBannerPanel.Controls.Add(_lblUpdateBannerSummary);

            _btnBannerUpdateNow = new Button();
            _btnBannerUpdateNow.Text = "立即更新";
            _btnBannerUpdateNow.BackColor = AccentBlue;
            _btnBannerUpdateNow.ForeColor = Color.White;
            _btnBannerUpdateNow.FlatStyle = FlatStyle.Flat;
            _btnBannerUpdateNow.FlatAppearance.BorderSize = 0;
            _btnBannerUpdateNow.Font = new Font("Microsoft JhengHei UI", 8.5f, FontStyle.Bold);
            _btnBannerUpdateNow.Size = new Size(82, 28);
            _btnBannerUpdateNow.Location = new Point(274, 34);
            _btnBannerUpdateNow.Cursor = Cursors.Hand;
            _btnBannerUpdateNow.Click += OnBannerUpdateNowClick;
            _updateBannerPanel.Controls.Add(_btnBannerUpdateNow);

            _btnBannerSnooze = CreateSmallButton("稍後提醒", 362, 34, 76, 28);
            _btnBannerSnooze.Click += OnBannerSnoozeClick;
            _updateBannerPanel.Controls.Add(_btnBannerSnooze);

            _btnBannerSkip = CreateSmallButton("略過此版", 444, 34, 68, 28);
            _btnBannerSkip.Click += OnBannerSkipClick;
            _updateBannerPanel.Controls.Add(_btnBannerSkip);
        }

        private void BuildAppUpdateCard(int x, int y, int cardWidth)
        {
            _cardAppUpdate = CreateCard(x, y, cardWidth, 88);

            Label lblTitle = CreateSectionTitle("版本與更新", 14, 12);
            _cardAppUpdate.Controls.Add(lblTitle);

            _lblAppVersionTag = new Label();
            _lblAppVersionTag.Text = _currentVersionText;
            _lblAppVersionTag.Font = new Font("Consolas", 9.5f, FontStyle.Regular);
            _lblAppVersionTag.ForeColor = TextSecondary;
            _lblAppVersionTag.AutoSize = true;
            _lblAppVersionTag.Location = new Point(108, 14);
            _cardAppUpdate.Controls.Add(_lblAppVersionTag);

            _chkAutoCheckUpdates = new CheckBox();
            _chkAutoCheckUpdates.Text = "自動檢查更新";
            _chkAutoCheckUpdates.AutoSize = true;
            _chkAutoCheckUpdates.ForeColor = TextPrimary;
            _chkAutoCheckUpdates.Location = new Point(196, 12);
            _chkAutoCheckUpdates.CheckedChanged += delegate { ClearSaveFeedback(); };
            _cardAppUpdate.Controls.Add(_chkAutoCheckUpdates);

            _btnCheckUpdate = CreateSmallButton("↻ 檢查更新", 384, 9, 126, 28);
            _btnCheckUpdate.Font = new Font("Microsoft JhengHei UI", 8.8f, FontStyle.Bold);
            _btnCheckUpdate.Click += OnCheckUpdateClick;
            _cardAppUpdate.Controls.Add(_btnCheckUpdate);

            int rowWidth = cardWidth - 28; // 496

            // Row 2A: Status (allows 2 lines so long security messages never clip) + optional contextual button
            _panelUpdateStatusRow = new Panel();
            _panelUpdateStatusRow.BackColor = CardColor;
            _panelUpdateStatusRow.Location = new Point(14, 44);
            _panelUpdateStatusRow.Size = new Size(rowWidth, 36);
            _cardAppUpdate.Controls.Add(_panelUpdateStatusRow);

            _lblUpdateStatus = new Label();
            _lblUpdateStatus.Text = "目前版本：" + _currentVersionText;
            _lblUpdateStatus.Font = new Font("Microsoft JhengHei UI", 8.5f, FontStyle.Regular);
            _lblUpdateStatus.ForeColor = TextSecondary;
            _lblUpdateStatus.AutoSize = false;
            _lblUpdateStatus.AutoEllipsis = true;
            _lblUpdateStatus.Size = new Size(rowWidth, 34);
            _lblUpdateStatus.Location = new Point(0, 1);
            _lblUpdateStatus.TextAlign = ContentAlignment.MiddleLeft;
            _panelUpdateStatusRow.Controls.Add(_lblUpdateStatus);

            _btnUpdateAction = new Button();
            _btnUpdateAction.Text = "網頁查看";
            _btnUpdateAction.BackColor = InputBgColor;
            _btnUpdateAction.ForeColor = TextPrimary;
            _btnUpdateAction.FlatStyle = FlatStyle.Flat;
            _btnUpdateAction.FlatAppearance.BorderColor = Color.FromArgb(72, 84, 108);
            _btnUpdateAction.FlatAppearance.BorderSize = 1;
            _btnUpdateAction.Font = new Font("Microsoft JhengHei UI", 8.5f, FontStyle.Bold);
            _btnUpdateAction.Size = new Size(118, 28);
            _btnUpdateAction.Location = new Point(rowWidth - 118, 4);
            _btnUpdateAction.Cursor = Cursors.Hand;
            _btnUpdateAction.Visible = false;
            _btnUpdateAction.Click += OnUpdateActionClick;
            _panelUpdateStatusRow.Controls.Add(_btnUpdateAction);

            // Row 2B: Custom dark flat progress bar (zero white system border) + MB text + cancel button
            _panelUpdateProgressRow = new Panel();
            _panelUpdateProgressRow.BackColor = CardColor;
            _panelUpdateProgressRow.Location = new Point(14, 48);
            _panelUpdateProgressRow.Size = new Size(rowWidth, 28);
            _panelUpdateProgressRow.Visible = false;
            _cardAppUpdate.Controls.Add(_panelUpdateProgressRow);

            _progressTrack = new Panel();
            _progressTrack.BackColor = InputBgColor;
            _progressTrack.Location = new Point(0, 7);
            _progressTrack.Size = new Size(274, 14);
            _panelUpdateProgressRow.Controls.Add(_progressTrack);

            _progressFill = new Panel();
            _progressFill.BackColor = AccentBlue;
            _progressFill.Location = new Point(0, 0);
            _progressFill.Size = new Size(0, 14);
            _progressTrack.Controls.Add(_progressFill);

            _lblDownloadProgress = new Label();
            _lblDownloadProgress.Text = "0% (0.00/0.00 MB)";
            _lblDownloadProgress.Font = new Font("Consolas", 8.5f, FontStyle.Regular);
            _lblDownloadProgress.ForeColor = TextPrimary;
            _lblDownloadProgress.AutoSize = false;
            _lblDownloadProgress.Size = new Size(134, 22);
            _lblDownloadProgress.Location = new Point(282, 3);
            _lblDownloadProgress.TextAlign = ContentAlignment.MiddleLeft;
            _panelUpdateProgressRow.Controls.Add(_lblDownloadProgress);

            _btnCancelUpdate = CreateSmallButton("取消", rowWidth - 74, 1, 74, 26);
            _btnCancelUpdate.Click += OnCancelUpdateClick;
            _panelUpdateProgressRow.Controls.Add(_btnCancelUpdate);
        }

        private void BuildNightTabContent(Panel container, int cardWidth)
        {
            // Card 1: Schedule settings (y = 0, h = 212)
            Panel cardSchedule = CreateCard(0, 0, cardWidth, 212);
            container.Controls.Add(cardSchedule);

            Label lblScheduleHeader = CreateSectionTitle("1. 睡眠鎖定排程", 14, 12);
            cardSchedule.Controls.Add(lblScheduleHeader);

            _chkScheduleEnabled = new CheckBox();
            _chkScheduleEnabled.Text = "啟用每日強制睡眠排程";
            _chkScheduleEnabled.AutoSize = true;
            _chkScheduleEnabled.ForeColor = TextPrimary;
            _chkScheduleEnabled.Location = new Point(310, 12);
            _chkScheduleEnabled.CheckedChanged += delegate { UpdateWindowPreview(); ClearSaveFeedback(); };
            cardSchedule.Controls.Add(_chkScheduleEnabled);

            Label lblStart = new Label();
            lblStart.Text = "開始鎖定時間：";
            lblStart.AutoSize = true;
            lblStart.ForeColor = TextSecondary;
            lblStart.Location = new Point(14, 48);
            cardSchedule.Controls.Add(lblStart);

            _dtpStartTime = new DateTimePicker();
            _dtpStartTime.Format = DateTimePickerFormat.Custom;
            _dtpStartTime.CustomFormat = "HH:mm";
            _dtpStartTime.ShowUpDown = true;
            _dtpStartTime.Width = 92;
            _dtpStartTime.Location = new Point(122, 44);
            _dtpStartTime.Font = new Font("Consolas", 11f, FontStyle.Bold);
            _dtpStartTime.ValueChanged += delegate { UpdateWindowPreview(); ClearSaveFeedback(); };
            cardSchedule.Controls.Add(_dtpStartTime);

            Label lblDuration = new Label();
            lblDuration.Text = "霸屏持續時間：";
            lblDuration.AutoSize = true;
            lblDuration.ForeColor = TextSecondary;
            lblDuration.Location = new Point(236, 48);
            cardSchedule.Controls.Add(lblDuration);

            _nudDuration = new NumericUpDown();
            _nudDuration.Minimum = AppSettings.MinDurationMinutes;
            _nudDuration.Maximum = AppSettings.MaxDurationMinutes;
            _nudDuration.Increment = 5;
            _nudDuration.Width = 74;
            _nudDuration.Location = new Point(344, 44);
            _nudDuration.Font = new Font("Consolas", 11f, FontStyle.Bold);
            _nudDuration.BackColor = InputBgColor;
            _nudDuration.ForeColor = TextPrimary;
            _nudDuration.ValueChanged += delegate { UpdateWindowPreview(); ClearSaveFeedback(); };
            cardSchedule.Controls.Add(_nudDuration);

            Label lblMinUnit = new Label();
            lblMinUnit.Text = "分鐘";
            lblMinUnit.AutoSize = true;
            lblMinUnit.ForeColor = TextSecondary;
            lblMinUnit.Location = new Point(424, 48);
            cardSchedule.Controls.Add(lblMinUnit);

            Label lblQuick = new Label();
            lblQuick.Text = "快速選擇：";
            lblQuick.AutoSize = true;
            lblQuick.ForeColor = TextSecondary;
            lblQuick.Location = new Point(14, 86);
            cardSchedule.Controls.Add(lblQuick);

            int[] presets = new int[] { 30, 60, 90, 120 };
            for (int i = 0; i < presets.Length; i++)
            {
                int minutes = presets[i];
                Button btnPreset = CreateSmallButton(minutes + " 分", 122 + (i * 68), 81, 60, 26);
                btnPreset.Click += delegate
                {
                    _nudDuration.Value = minutes;
                    UpdateWindowPreview();
                    ClearSaveFeedback();
                };
                cardSchedule.Controls.Add(btnPreset);
            }

            _lblWindowPreview = new Label();
            _lblWindowPreview.Font = new Font("Microsoft JhengHei UI", 9.5f, FontStyle.Bold);
            _lblWindowPreview.ForeColor = Color.FromArgb(147, 197, 253);
            _lblWindowPreview.AutoSize = false;
            _lblWindowPreview.Size = new Size(cardWidth - 28, 22);
            _lblWindowPreview.Location = new Point(14, 118);
            cardSchedule.Controls.Add(_lblWindowPreview);

            Label lblDays = new Label();
            lblDays.Text = "啟用星期：";
            lblDays.AutoSize = true;
            lblDays.ForeColor = TextSecondary;
            lblDays.Location = new Point(14, 152);
            cardSchedule.Controls.Add(lblDays);

            for (int i = 0; i < DayDisplayOrder.Length; i++)
            {
                int dayIndex = DayDisplayOrder[i];
                CheckBox chk = new CheckBox();
                chk.Text = DayLabels[dayIndex];
                chk.AutoSize = true;
                chk.ForeColor = TextPrimary;
                chk.Location = new Point(102 + (i * 44), 150);
                chk.CheckedChanged += delegate { UpdateWindowPreview(); ClearSaveFeedback(); };
                _dayCheckBoxes[dayIndex] = chk;
                cardSchedule.Controls.Add(chk);
            }

            Button btnAllDays = CreateSmallButton("每天", 412, 146, 46, 25);
            btnAllDays.Click += delegate
            {
                for (int d = 0; d < 7; d++) _dayCheckBoxes[d].Checked = true;
            };
            cardSchedule.Controls.Add(btnAllDays);

            Button btnWeekdays = CreateSmallButton("平日", 464, 146, 46, 25);
            btnWeekdays.Click += delegate
            {
                for (int d = 0; d < 7; d++) _dayCheckBoxes[d].Checked = (d >= 1 && d <= 5);
            };
            cardSchedule.Controls.Add(btnWeekdays);

            Label lblDayHint = new Label();
            lblDayHint.Text = "註：若鎖定時間為凌晨 01:30，請依實際凌晨所屬星期勾選（預設每天啟用）。";
            lblDayHint.Font = new Font("Microsoft JhengHei UI", 8.2f, FontStyle.Regular);
            lblDayHint.ForeColor = TextSecondary;
            lblDayHint.AutoSize = true;
            lblDayHint.Location = new Point(14, 182);
            cardSchedule.Controls.Add(lblDayHint);

            // Card 2: Reminders, Bedtime Melody & Protections (y = 224, h = 282)
            Panel cardOptions = CreateCard(0, 224, cardWidth, 282);
            container.Controls.Add(cardOptions);

            Label lblOptHeader = CreateSectionTitle("2. 提醒、舒眠音樂與防繞過保護", 14, 12);
            cardOptions.Controls.Add(lblOptHeader);

            Label lblWarn = new Label();
            lblWarn.Text = "睡前預警時機：";
            lblWarn.AutoSize = true;
            lblWarn.ForeColor = TextSecondary;
            lblWarn.Location = new Point(14, 44);
            cardOptions.Controls.Add(lblWarn);

            _cmbPreWarning = new ComboBox();
            _cmbPreWarning.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbPreWarning.BackColor = InputBgColor;
            _cmbPreWarning.ForeColor = TextPrimary;
            _cmbPreWarning.Width = 384;
            _cmbPreWarning.Location = new Point(122, 40);
            _cmbPreWarning.Items.Add("關閉睡前提醒");
            _cmbPreWarning.Items.Add("鎖定前 5 分鐘與 1 分鐘（推薦）");
            _cmbPreWarning.Items.Add("鎖定前 10 分鐘與 1 分鐘");
            _cmbPreWarning.Items.Add("鎖定前 15 分鐘與 1 分鐘");
            _cmbPreWarning.SelectedIndexChanged += delegate { ClearSaveFeedback(); };
            cardOptions.Controls.Add(_cmbPreWarning);

            Label lblReminderMode = new Label();
            lblReminderMode.Text = "睡前提醒方式：";
            lblReminderMode.AutoSize = true;
            lblReminderMode.ForeColor = TextSecondary;
            lblReminderMode.Location = new Point(14, 78);
            cardOptions.Controls.Add(lblReminderMode);

            _cmbReminderMode = new ComboBox();
            _cmbReminderMode.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbReminderMode.BackColor = InputBgColor;
            _cmbReminderMode.ForeColor = TextPrimary;
            _cmbReminderMode.Width = 384;
            _cmbReminderMode.Location = new Point(122, 74);
            _cmbReminderMode.Items.Add("僅播放舒眠音樂（不彈畫面通知，預設）");
            _cmbReminderMode.Items.Add("舒眠音樂 ＋ 畫面通知");
            _cmbReminderMode.Items.Add("僅畫面通知");
            _cmbReminderMode.SelectedIndexChanged += delegate { ClearSaveFeedback(); };
            cardOptions.Controls.Add(_cmbReminderMode);

            Label lblMusicVolume = new Label();
            lblMusicVolume.Text = "舒眠音樂音量：";
            lblMusicVolume.AutoSize = true;
            lblMusicVolume.ForeColor = TextSecondary;
            lblMusicVolume.Location = new Point(14, 114);
            cardOptions.Controls.Add(lblMusicVolume);

            _trkMusicVolume = new TrackBar();
            _trkMusicVolume.AutoSize = false;
            _trkMusicVolume.Minimum = AppSettings.MinMusicVolumePercent;
            _trkMusicVolume.Maximum = AppSettings.MaxMusicVolumePercent;
            _trkMusicVolume.TickFrequency = 10;
            _trkMusicVolume.SmallChange = 5;
            _trkMusicVolume.LargeChange = 10;
            _trkMusicVolume.TickStyle = TickStyle.BottomRight;
            _trkMusicVolume.BackColor = CardColor;
            _trkMusicVolume.Size = new Size(194, 34);
            _trkMusicVolume.Location = new Point(118, 108);
            _trkMusicVolume.ValueChanged += delegate
            {
                _lblMusicVolumeValue.Text = _trkMusicVolume.Value + "%";
                ClearSaveFeedback();
            };
            cardOptions.Controls.Add(_trkMusicVolume);

            _lblMusicVolumeValue = new Label();
            _lblMusicVolumeValue.Text = AppSettings.DefaultMusicVolumePercent + "%";
            _lblMusicVolumeValue.Font = new Font("Consolas", 10f, FontStyle.Bold);
            _lblMusicVolumeValue.ForeColor = Color.FromArgb(147, 197, 253);
            _lblMusicVolumeValue.AutoSize = false;
            _lblMusicVolumeValue.TextAlign = ContentAlignment.MiddleRight;
            _lblMusicVolumeValue.Size = new Size(44, 22);
            _lblMusicVolumeValue.Location = new Point(316, 113);
            cardOptions.Controls.Add(_lblMusicVolumeValue);

            _btnPreviewMelody = new Button();
            _btnPreviewMelody.Text = "♪ 試聽舒眠音樂";
            _btnPreviewMelody.BackColor = InputBgColor;
            _btnPreviewMelody.ForeColor = TextPrimary;
            _btnPreviewMelody.FlatStyle = FlatStyle.Flat;
            _btnPreviewMelody.FlatAppearance.BorderColor = Color.FromArgb(72, 84, 108);
            _btnPreviewMelody.FlatAppearance.BorderSize = 1;
            _btnPreviewMelody.Font = new Font("Microsoft JhengHei UI", 9f, FontStyle.Bold);
            _btnPreviewMelody.Size = new Size(138, 30);
            _btnPreviewMelody.Location = new Point(368, 108);
            _btnPreviewMelody.Cursor = Cursors.Hand;
            _btnPreviewMelody.Click += OnPreviewMelodyClick;
            cardOptions.Controls.Add(_btnPreviewMelody);

            Label lblMsg = new Label();
            lblMsg.Text = "霸屏顯示標語：";
            lblMsg.AutoSize = true;
            lblMsg.ForeColor = TextSecondary;
            lblMsg.Location = new Point(14, 154);
            cardOptions.Controls.Add(lblMsg);

            _txtReminderMessage = new TextBox();
            _txtReminderMessage.MaxLength = 40;
            _txtReminderMessage.Width = 384;
            _txtReminderMessage.Location = new Point(122, 150);
            _txtReminderMessage.BackColor = InputBgColor;
            _txtReminderMessage.ForeColor = TextPrimary;
            _txtReminderMessage.BorderStyle = BorderStyle.FixedSingle;
            _txtReminderMessage.TextChanged += delegate { ClearSaveFeedback(); };
            cardOptions.Controls.Add(_txtReminderMessage);

            _chkAutoMuteOnLock = new CheckBox();
            _chkAutoMuteOnLock.Text = "鎖定時自動靜音系統主音量，結束後自動恢復原狀態";
            _chkAutoMuteOnLock.AutoSize = true;
            _chkAutoMuteOnLock.ForeColor = TextPrimary;
            _chkAutoMuteOnLock.Location = new Point(14, 188);
            _chkAutoMuteOnLock.CheckedChanged += delegate { ClearSaveFeedback(); };
            cardOptions.Controls.Add(_chkAutoMuteOnLock);

            _chkAutoStart = new CheckBox();
            _chkAutoStart.Text = "開機自動啟動（重開機若仍在鎖定時段內會立即接續鎖定）";
            _chkAutoStart.AutoSize = true;
            _chkAutoStart.ForeColor = TextPrimary;
            _chkAutoStart.Location = new Point(14, 217);
            _chkAutoStart.CheckedChanged += delegate { ClearSaveFeedback(); };
            cardOptions.Controls.Add(_chkAutoStart);

            _chkBlockControllers = new CheckBox();
            _chkBlockControllers.Text = "鎖定時自動關閉無線手把桌面對應程式（如 Steam、DS4Windows）";
            _chkBlockControllers.AutoSize = true;
            _chkBlockControllers.ForeColor = TextPrimary;
            _chkBlockControllers.Location = new Point(14, 246);
            _chkBlockControllers.CheckedChanged += delegate { ClearSaveFeedback(); };
            cardOptions.Controls.Add(_chkBlockControllers);

            // Card 3: Instant Safe Night Test Mode (y = 518, h = 112)
            Panel cardTest = CreateCard(0, 518, cardWidth, 112);
            container.Controls.Add(cardTest);

            Label lblTestHeader = CreateSectionTitle("3. 立即測試睡眠霸屏（無需等待半夜）", 14, 12);
            cardTest.Controls.Add(lblTestHeader);

            Label lblTestDesc = new Label();
            lblTestDesc.Text = "驗證多螢幕黑屏覆蓋、游標釘選與鍵盤攔截；若已開啟自動靜音，將一併驗證靜音與倒數結束恢復原音量（不會關閉 Steam）。";
            lblTestDesc.Font = new Font("Microsoft JhengHei UI", 8.5f, FontStyle.Regular);
            lblTestDesc.ForeColor = TextSecondary;
            lblTestDesc.AutoSize = false;
            lblTestDesc.Size = new Size(cardWidth - 28, 36);
            lblTestDesc.Location = new Point(14, 35);
            cardTest.Controls.Add(lblTestDesc);

            Label lblTestLen = new Label();
            lblTestLen.Text = "測試秒數：";
            lblTestLen.AutoSize = true;
            lblTestLen.ForeColor = TextSecondary;
            lblTestLen.Location = new Point(14, 78);
            cardTest.Controls.Add(lblTestLen);

            _cmbTestSeconds = new ComboBox();
            _cmbTestSeconds.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbTestSeconds.BackColor = InputBgColor;
            _cmbTestSeconds.ForeColor = TextPrimary;
            _cmbTestSeconds.Width = 140;
            _cmbTestSeconds.Location = new Point(92, 74);
            _cmbTestSeconds.Items.Add("10 秒");
            _cmbTestSeconds.Items.Add("15 秒（推薦）");
            _cmbTestSeconds.Items.Add("30 秒");
            _cmbTestSeconds.SelectedIndex = 1;
            cardTest.Controls.Add(_cmbTestSeconds);

            _btnRunTest = new Button();
            _btnRunTest.Text = "▶ 立即測試霸屏";
            _btnRunTest.BackColor = AccentAmber;
            _btnRunTest.ForeColor = Color.White;
            _btnRunTest.FlatStyle = FlatStyle.Flat;
            _btnRunTest.FlatAppearance.BorderSize = 0;
            _btnRunTest.Font = new Font("Microsoft JhengHei UI", 9.5f, FontStyle.Bold);
            _btnRunTest.Size = new Size(168, 30);
            _btnRunTest.Location = new Point(340, 71);
            _btnRunTest.Cursor = Cursors.Hand;
            _btnRunTest.Click += OnRunTestClick;
            cardTest.Controls.Add(_btnRunTest);
        }

        private void BuildWorkTabContent(Panel container, int cardWidth)
        {
            // Card A: Work Window (y = 0, h = 176)
            Panel cardWorkWindow = CreateCard(0, 0, cardWidth, 176);
            container.Controls.Add(cardWorkWindow);

            Label lblWorkHeader = CreateSectionTitle("1. 工作時間區間", 14, 12);
            cardWorkWindow.Controls.Add(lblWorkHeader);

            _chkSedentaryEnabled = new CheckBox();
            _chkSedentaryEnabled.Text = "啟用工作時段久坐與護眼守護";
            _chkSedentaryEnabled.AutoSize = true;
            _chkSedentaryEnabled.ForeColor = TextPrimary;
            _chkSedentaryEnabled.Location = new Point(276, 12);
            _chkSedentaryEnabled.CheckedChanged += delegate { UpdateWindowPreview(); ClearSaveFeedback(); };
            cardWorkWindow.Controls.Add(_chkSedentaryEnabled);

            Label lblWorkStart = new Label();
            lblWorkStart.Text = "開始工作：";
            lblWorkStart.AutoSize = true;
            lblWorkStart.ForeColor = TextSecondary;
            lblWorkStart.Location = new Point(14, 50);
            cardWorkWindow.Controls.Add(lblWorkStart);

            _dtpWorkStart = new DateTimePicker();
            _dtpWorkStart.Format = DateTimePickerFormat.Custom;
            _dtpWorkStart.CustomFormat = "HH:mm";
            _dtpWorkStart.ShowUpDown = true;
            _dtpWorkStart.Width = 88;
            _dtpWorkStart.Location = new Point(92, 46);
            _dtpWorkStart.Font = new Font("Consolas", 11f, FontStyle.Bold);
            _dtpWorkStart.ValueChanged += delegate { UpdateWindowPreview(); ClearSaveFeedback(); };
            cardWorkWindow.Controls.Add(_dtpWorkStart);

            Label lblWorkEnd = new Label();
            lblWorkEnd.Text = "～  結束工作：";
            lblWorkEnd.AutoSize = true;
            lblWorkEnd.ForeColor = TextSecondary;
            lblWorkEnd.Location = new Point(192, 50);
            cardWorkWindow.Controls.Add(lblWorkEnd);

            _dtpWorkEnd = new DateTimePicker();
            _dtpWorkEnd.Format = DateTimePickerFormat.Custom;
            _dtpWorkEnd.CustomFormat = "HH:mm";
            _dtpWorkEnd.ShowUpDown = true;
            _dtpWorkEnd.Width = 88;
            _dtpWorkEnd.Location = new Point(294, 46);
            _dtpWorkEnd.Font = new Font("Consolas", 11f, FontStyle.Bold);
            _dtpWorkEnd.ValueChanged += delegate { UpdateWindowPreview(); ClearSaveFeedback(); };
            cardWorkWindow.Controls.Add(_dtpWorkEnd);

            _lblWorkWindowHint = new Label();
            _lblWorkWindowHint.Font = new Font("Microsoft JhengHei UI", 9.2f, FontStyle.Bold);
            _lblWorkWindowHint.ForeColor = AccentTealBright;
            _lblWorkWindowHint.AutoSize = false;
            _lblWorkWindowHint.Size = new Size(cardWidth - 28, 22);
            _lblWorkWindowHint.Location = new Point(14, 82);
            cardWorkWindow.Controls.Add(_lblWorkWindowHint);

            Label lblWorkDays = new Label();
            lblWorkDays.Text = "啟用星期：";
            lblWorkDays.AutoSize = true;
            lblWorkDays.ForeColor = TextSecondary;
            lblWorkDays.Location = new Point(14, 114);
            cardWorkWindow.Controls.Add(lblWorkDays);

            for (int i = 0; i < DayDisplayOrder.Length; i++)
            {
                int dayIndex = DayDisplayOrder[i];
                CheckBox chk = new CheckBox();
                chk.Text = DayLabels[dayIndex];
                chk.AutoSize = true;
                chk.ForeColor = TextPrimary;
                chk.Location = new Point(102 + (i * 44), 112);
                chk.CheckedChanged += delegate { UpdateWindowPreview(); ClearSaveFeedback(); };
                _workDayCheckBoxes[dayIndex] = chk;
                cardWorkWindow.Controls.Add(chk);
            }

            Button btnWorkWeekdays = CreateSmallButton("平日", 412, 108, 46, 25);
            btnWorkWeekdays.Click += delegate
            {
                for (int d = 0; d < 7; d++) _workDayCheckBoxes[d].Checked = (d >= 1 && d <= 5);
            };
            cardWorkWindow.Controls.Add(btnWorkWeekdays);

            Button btnWorkAllDays = CreateSmallButton("每天", 464, 108, 46, 25);
            btnWorkAllDays.Click += delegate
            {
                for (int d = 0; d < 7; d++) _workDayCheckBoxes[d].Checked = true;
            };
            cardWorkWindow.Controls.Add(btnWorkAllDays);

            Label lblWorkDayNote = new Label();
            lblWorkDayNote.Text = "支援跨午夜班表（例 22:00 – 06:00），依開始工作時所屬星期判定。";
            lblWorkDayNote.Font = new Font("Microsoft JhengHei UI", 8.2f, FontStyle.Regular);
            lblWorkDayNote.ForeColor = TextSecondary;
            lblWorkDayNote.AutoSize = true;
            lblWorkDayNote.Location = new Point(14, 146);
            cardWorkWindow.Controls.Add(lblWorkDayNote);

            // Card B: Dual-track rhythm & full parameters (y = 188, h = 304)
            Panel cardRhythm = CreateCard(0, 188, cardWidth, 304);
            container.Controls.Add(cardRhythm);

            Label lblRhythmHeader = CreateSectionTitle("2. 雙軌休息節奏與全參數", 14, 12);
            cardRhythm.Controls.Add(lblRhythmHeader);

            Label lblPresets = new Label();
            lblPresets.Text = "推薦節奏：";
            lblPresets.AutoSize = true;
            lblPresets.ForeColor = TextSecondary;
            lblPresets.Location = new Point(14, 48);
            cardRhythm.Controls.Add(lblPresets);

            Button btnFlowBalanced = CreateSmallButton("心流平衡 (25分/×2)", 92, 43, 134, 28);
            btnFlowBalanced.Click += delegate { ApplyPresetToUi(SedentaryPreset.FlowBalanced); };
            cardRhythm.Controls.Add(btnFlowBalanced);

            Button btnStrictHealth = CreateSmallButton("嚴格衛教 (20分/×3)", 232, 43, 134, 28);
            btnStrictHealth.Click += delegate { ApplyPresetToUi(SedentaryPreset.StrictHealth); };
            cardRhythm.Controls.Add(btnStrictHealth);

            Button btnDeepFlow = CreateSmallButton("深度心流 (50分/×1)", 372, 43, 134, 28);
            btnDeepFlow.Click += delegate { ApplyPresetToUi(SedentaryPreset.DeepFlow); };
            cardRhythm.Controls.Add(btnDeepFlow);

            // 2x2 parameter grid
            Label lblEyeInterval = new Label();
            lblEyeInterval.Text = "護眼間隔：";
            lblEyeInterval.AutoSize = true;
            lblEyeInterval.ForeColor = TextSecondary;
            lblEyeInterval.Location = new Point(14, 92);
            cardRhythm.Controls.Add(lblEyeInterval);

            _nudEyeInterval = CreateParamNumericUpDown(
                AppSettings.MinEyeCareIntervalMinutes,
                AppSettings.MaxEyeCareIntervalMinutes,
                5,
                92,
                88);
            cardRhythm.Controls.Add(_nudEyeInterval);

            Label lblEyeIntervalUnit = new Label();
            lblEyeIntervalUnit.Text = "分鐘 (10–120)";
            lblEyeIntervalUnit.AutoSize = true;
            lblEyeIntervalUnit.ForeColor = TextSecondary;
            lblEyeIntervalUnit.Location = new Point(164, 92);
            cardRhythm.Controls.Add(lblEyeIntervalUnit);

            Label lblEyeDuration = new Label();
            lblEyeDuration.Text = "護眼時長：";
            lblEyeDuration.AutoSize = true;
            lblEyeDuration.ForeColor = TextSecondary;
            lblEyeDuration.Location = new Point(272, 92);
            cardRhythm.Controls.Add(lblEyeDuration);

            _nudEyeDuration = CreateParamNumericUpDown(
                AppSettings.MinEyeCareDurationSeconds,
                AppSettings.MaxEyeCareDurationSeconds,
                5,
                350,
                88);
            cardRhythm.Controls.Add(_nudEyeDuration);

            Label lblEyeDurationUnit = new Label();
            lblEyeDurationUnit.Text = "秒 (15–180)";
            lblEyeDurationUnit.AutoSize = true;
            lblEyeDurationUnit.ForeColor = TextSecondary;
            lblEyeDurationUnit.Location = new Point(422, 92);
            cardRhythm.Controls.Add(lblEyeDurationUnit);

            Label lblMultiplier = new Label();
            lblMultiplier.Text = "久坐倍率：";
            lblMultiplier.AutoSize = true;
            lblMultiplier.ForeColor = TextSecondary;
            lblMultiplier.Location = new Point(14, 134);
            cardRhythm.Controls.Add(lblMultiplier);

            _nudSedentaryMultiplier = CreateParamNumericUpDown(
                AppSettings.MinSedentaryMultiplier,
                AppSettings.MaxSedentaryMultiplier,
                1,
                92,
                130);
            cardRhythm.Controls.Add(_nudSedentaryMultiplier);

            Label lblMultiplierUnit = new Label();
            lblMultiplierUnit.Text = "倍（每第 N 次）";
            lblMultiplierUnit.AutoSize = true;
            lblMultiplierUnit.ForeColor = TextSecondary;
            lblMultiplierUnit.Location = new Point(164, 134);
            cardRhythm.Controls.Add(lblMultiplierUnit);

            Label lblBreakMinutes = new Label();
            lblBreakMinutes.Text = "久坐休息：";
            lblBreakMinutes.AutoSize = true;
            lblBreakMinutes.ForeColor = TextSecondary;
            lblBreakMinutes.Location = new Point(272, 134);
            cardRhythm.Controls.Add(lblBreakMinutes);

            _nudSedentaryBreakMinutes = CreateParamNumericUpDown(
                AppSettings.MinSedentaryBreakMinutes,
                AppSettings.MaxSedentaryBreakMinutes,
                1,
                350,
                130);
            cardRhythm.Controls.Add(_nudSedentaryBreakMinutes);

            Label lblBreakMinutesUnit = new Label();
            lblBreakMinutesUnit.Text = "分鐘 (1–30)";
            lblBreakMinutesUnit.AutoSize = true;
            lblBreakMinutesUnit.ForeColor = TextSecondary;
            lblBreakMinutesUnit.Location = new Point(422, 134);
            cardRhythm.Controls.Add(lblBreakMinutesUnit);

            // Live rhythm summary box
            Panel summaryBox = new Panel();
            summaryBox.BackColor = InputBgColor;
            summaryBox.Location = new Point(14, 176);
            summaryBox.Size = new Size(cardWidth - 28, 42);
            cardRhythm.Controls.Add(summaryBox);

            _lblSedentarySummary = new Label();
            _lblSedentarySummary.Font = new Font("Microsoft JhengHei UI", 9.3f, FontStyle.Bold);
            _lblSedentarySummary.ForeColor = AccentTealBright;
            _lblSedentarySummary.AutoSize = false;
            _lblSedentarySummary.Dock = DockStyle.Fill;
            _lblSedentarySummary.Padding = new Padding(10, 0, 10, 0);
            _lblSedentarySummary.TextAlign = ContentAlignment.MiddleLeft;
            summaryBox.Controls.Add(_lblSedentarySummary);

            Label lblRhythmNotes = new Label();
            lblRhythmNotes.Text =
                "• 護眼採主螢幕底部正中央不搶焦點提示條；久坐前 30 秒預告後全螢幕霸屏（不殺背景程式、不靜音、長按 3 秒可緊急解鎖）。\n" +
                "• 離座超過久坐時長或鎖屏／休眠喚醒自動重置計時；夜間睡眠鎖優先權永遠最高。";
            lblRhythmNotes.Font = new Font("Microsoft JhengHei UI", 8.3f, FontStyle.Regular);
            lblRhythmNotes.ForeColor = TextSecondary;
            lblRhythmNotes.AutoSize = false;
            lblRhythmNotes.Size = new Size(cardWidth - 28, 66);
            lblRhythmNotes.Location = new Point(14, 228);
            cardRhythm.Controls.Add(lblRhythmNotes);

            // Card C: Instant preview & safe test (y = 504, h = 126)
            Panel cardWorkTest = CreateCard(0, 504, cardWidth, 126);
            container.Controls.Add(cardWorkTest);

            Label lblWorkTestHeader = CreateSectionTitle("3. 即時預覽與安全測試（免等 50 分鐘）", 14, 12);
            cardWorkTest.Controls.Add(lblWorkTestHeader);

            Label lblWorkTestDesc = new Label();
            lblWorkTestDesc.Text = "立即驗證護眼懸浮條位置與不搶焦點效果，或啟動 15 秒久坐霸屏實測「長按 3 秒緊急解鎖」（絕不關閉任何背景程式、不動系統音量）。";
            lblWorkTestDesc.Font = new Font("Microsoft JhengHei UI", 8.5f, FontStyle.Regular);
            lblWorkTestDesc.ForeColor = TextSecondary;
            lblWorkTestDesc.AutoSize = false;
            lblWorkTestDesc.Size = new Size(cardWidth - 28, 36);
            lblWorkTestDesc.Location = new Point(14, 36);
            cardWorkTest.Controls.Add(lblWorkTestDesc);

            _btnPreviewEyeCare = new Button();
            _btnPreviewEyeCare.Text = "◉ 預覽護眼懸浮條（10 秒）";
            _btnPreviewEyeCare.BackColor = AccentTeal;
            _btnPreviewEyeCare.ForeColor = Color.White;
            _btnPreviewEyeCare.FlatStyle = FlatStyle.Flat;
            _btnPreviewEyeCare.FlatAppearance.BorderSize = 0;
            _btnPreviewEyeCare.Font = new Font("Microsoft JhengHei UI", 9.3f, FontStyle.Bold);
            _btnPreviewEyeCare.Size = new Size(242, 34);
            _btnPreviewEyeCare.Location = new Point(14, 80);
            _btnPreviewEyeCare.Cursor = Cursors.Hand;
            _btnPreviewEyeCare.Click += OnPreviewEyeCareClick;
            cardWorkTest.Controls.Add(_btnPreviewEyeCare);

            _btnTestSedentaryBreak = new Button();
            _btnTestSedentaryBreak.Text = "▶ 立即測試久坐霸屏（15 秒）";
            _btnTestSedentaryBreak.BackColor = AccentAmber;
            _btnTestSedentaryBreak.ForeColor = Color.White;
            _btnTestSedentaryBreak.FlatStyle = FlatStyle.Flat;
            _btnTestSedentaryBreak.FlatAppearance.BorderSize = 0;
            _btnTestSedentaryBreak.Font = new Font("Microsoft JhengHei UI", 9.3f, FontStyle.Bold);
            _btnTestSedentaryBreak.Size = new Size(242, 34);
            _btnTestSedentaryBreak.Location = new Point(268, 80);
            _btnTestSedentaryBreak.Cursor = Cursors.Hand;
            _btnTestSedentaryBreak.Click += OnTestSedentaryBreakClick;
            cardWorkTest.Controls.Add(_btnTestSedentaryBreak);
        }

        private NumericUpDown CreateParamNumericUpDown(int min, int max, int increment, int x, int y)
        {
            NumericUpDown nud = new NumericUpDown();
            nud.Minimum = min;
            nud.Maximum = max;
            nud.Increment = increment;
            nud.Width = 66;
            nud.Location = new Point(x, y);
            nud.Font = new Font("Consolas", 10.5f, FontStyle.Bold);
            nud.BackColor = InputBgColor;
            nud.ForeColor = TextPrimary;
            nud.ValueChanged += delegate { UpdateWindowPreview(); ClearSaveFeedback(); };
            return nud;
        }

        private static Button CreateTabButton(string text, int x, int y, int width, int height)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.Location = new Point(x, y);
            btn.Size = new Size(width, height);
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderColor = TabBorderColor;
            btn.FlatAppearance.BorderSize = 1;
            btn.Cursor = Cursors.Hand;
            return btn;
        }

        private void StyleTabButton(Button button, bool selected, Color activeColor)
        {
            if (selected)
            {
                button.BackColor = activeColor;
                button.ForeColor = Color.White;
                button.FlatAppearance.BorderSize = 0;
                button.Font = _tabFontActive;
            }
            else
            {
                button.BackColor = CardColor;
                button.ForeColor = TextSecondary;
                button.FlatAppearance.BorderColor = TabBorderColor;
                button.FlatAppearance.BorderSize = 1;
                button.Font = _tabFontInactive;
            }
        }

        private static Panel CreateCard(int x, int y, int width, int height)
        {
            Panel panel = new Panel();
            panel.BackColor = CardColor;
            panel.Location = new Point(x, y);
            panel.Size = new Size(width, height);
            return panel;
        }

        private static Label CreateSectionTitle(string text, int x, int y)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.Font = new Font("Microsoft JhengHei UI", 10f, FontStyle.Bold);
            lbl.ForeColor = TextPrimary;
            lbl.AutoSize = true;
            lbl.Location = new Point(x, y);
            return lbl;
        }

        private static Button CreateSmallButton(string text, int x, int y, int width, int height)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.BackColor = InputBgColor;
            btn.ForeColor = TextPrimary;
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderColor = Color.FromArgb(72, 84, 108);
            btn.FlatAppearance.BorderSize = 1;
            btn.Font = new Font("Microsoft JhengHei UI", 8.5f, FontStyle.Regular);
            btn.Location = new Point(x, y);
            btn.Size = new Size(width, height);
            btn.Cursor = Cursors.Hand;
            return btn;
        }

        private void ApplyPresetToUi(SedentaryPreset preset)
        {
            AppSettings temp = new AppSettings();
            temp.ApplySedentaryPreset(preset);
            _nudEyeInterval.Value = temp.EyeCareIntervalMinutes;
            _nudEyeDuration.Value = temp.EyeCareDurationSeconds;
            _nudSedentaryMultiplier.Value = temp.SedentaryMultiplier;
            _nudSedentaryBreakMinutes.Value = temp.SedentaryBreakMinutes;
            UpdateWindowPreview();
            ClearSaveFeedback();
        }

        private void LoadFromSettings(AppSettings settings)
        {
            _isLoadingSettings = true;
            try
            {
                AppSettings s = settings.Clone();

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

                // App updates
                _chkAutoCheckUpdates.Checked = s.AutoCheckUpdates;
            }
            finally
            {
                _isLoadingSettings = false;
            }
        }

        private AppSettings BuildSettingsFromUi()
        {
            AppSettings s = new AppSettings();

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

            // App updates (background metadata fields are merged safely in AppContext)
            s.AutoCheckUpdates = _chkAutoCheckUpdates.Checked;

            return s.Sanitize();
        }

        private void UpdateWindowPreview()
        {
            AppSettings draft = BuildSettingsFromUi();

            // Night schedule preview
            SchedulePolicy nightPolicy = draft.ToSchedulePolicy();
            _lblWindowPreview.Text = string.Format(
                "預計鎖定時段：{0}（共 {1} 分鐘）",
                draft.FormatWindowRange(),
                draft.DurationMinutes);

            // Work schedule & rhythm preview
            WorkSchedulePolicy workPolicy = draft.ToWorkSchedulePolicy();
            if (workPolicy.WorkStartTime == workPolicy.WorkEndTime)
            {
                _lblWorkWindowHint.ForeColor = WarnRed;
                _lblWorkWindowHint.Text = "開始與結束時間不可相同，請重新設定工作時段";
            }
            else if (workPolicy.IsCrossMidnight)
            {
                _lblWorkWindowHint.ForeColor = AccentTealBright;
                _lblWorkWindowHint.Text = "工作時段 " + draft.FormatWorkWindowRange() + "（跨午夜班表）";
            }
            else
            {
                _lblWorkWindowHint.ForeColor = AccentTealBright;
                _lblWorkWindowHint.Text = "工作時段 " + draft.FormatWorkWindowRange();
            }

            _lblSedentarySummary.Text = draft.FormatSedentaryRhythmSummary();

            // Shared dynamic status banner reflects the active tab
            if (!_isWorkTabActive)
            {
                UpdateNightStatusBanner(draft, nightPolicy);
            }
            else
            {
                UpdateWorkStatusBanner(draft, workPolicy);
            }
        }

        private void UpdateNightStatusBanner(AppSettings draft, SchedulePolicy policy)
        {
            if (!draft.ScheduleEnabled)
            {
                _statusBanner.ForeColor = WarnRed;
                _statusBanner.Text = "狀態：夜間睡眠排程已暫停（僅可手動測試霸屏）";
                return;
            }

            TimeSpan? untilNext = policy.GetTimeUntilNextLock(DateTime.Now);
            if (!untilNext.HasValue)
            {
                _statusBanner.ForeColor = WarnYellow;
                _statusBanner.Text = "狀態：尚未勾選任何星期，夜間排程不會自動觸發";
            }
            else if (untilNext.Value == TimeSpan.Zero)
            {
                _statusBanner.ForeColor = WarnRed;
                _statusBanner.Text = "狀態：目前正處於夜間睡眠鎖定時段內！";
            }
            else
            {
                _statusBanner.ForeColor = AccentGreen;
                _statusBanner.Text = string.Format(
                    "狀態：夜間守護待命中 — 距離下次鎖定還有 {0} 小時 {1} 分 {2} 秒",
                    (int)untilNext.Value.TotalHours,
                    untilNext.Value.Minutes,
                    untilNext.Value.Seconds);
            }
        }

        private void UpdateWorkStatusBanner(AppSettings draft, WorkSchedulePolicy workPolicy)
        {
            if (!draft.SedentaryGuardEnabled)
            {
                _statusBanner.ForeColor = TextSecondary;
                _statusBanner.Text = "狀態：工作久坐護眼已停用（勾選上方開關並儲存即可啟用）";
                return;
            }

            if (workPolicy.WorkStartTime == workPolicy.WorkEndTime)
            {
                _statusBanner.ForeColor = WarnRed;
                _statusBanner.Text = "狀態：開始與結束時間相同，工作護眼不會觸發";
                return;
            }

            if (!workPolicy.HasAnyEnabledDay())
            {
                _statusBanner.ForeColor = WarnYellow;
                _statusBanner.Text = "狀態：尚未勾選任何工作星期，工作護眼不會觸發";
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
                    _statusBanner.ForeColor = AccentTealBright;
                    _statusBanner.Text = "狀態：" + live;
                    return;
                }
            }

            DateTime now = DateTime.Now;
            if (workPolicy.IsWithinWorkWindow(now))
            {
                _statusBanner.ForeColor = AccentTealBright;
                _statusBanner.Text = "狀態：目前位於工作時段內（" + draft.FormatWorkWindowRange() + "），儲存後即開始計時";
            }
            else
            {
                DateTime? nextStart = workPolicy.GetNextWorkStart(now);
                _statusBanner.ForeColor = AccentGreen;
                if (nextStart.HasValue)
                {
                    TimeSpan wait = nextStart.Value - now;
                    _statusBanner.Text = string.Format(
                        "狀態：目前非工作時段 — 距離下次工作守護還有 {0} 小時 {1} 分",
                        (int)wait.TotalHours,
                        wait.Minutes);
                }
                else
                {
                    _statusBanner.Text = "狀態：目前非工作時段（" + draft.FormatWorkWindowRange() + "）";
                }
            }
        }

        private void ClearSaveFeedback()
        {
            if (!_isLoadingSettings && _lblSaveFeedback != null)
            {
                _lblSaveFeedback.ForeColor = TextSecondary;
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
                _btnPreviewMelody.BackColor = AccentAmber;
                _btnPreviewMelody.ForeColor = Color.White;
                _btnPreviewMelody.FlatAppearance.BorderSize = 0;
            }
            else
            {
                _btnPreviewMelody.Text = "♪ 試聽舒眠音樂";
                _btnPreviewMelody.BackColor = InputBgColor;
                _btnPreviewMelody.ForeColor = TextPrimary;
                _btnPreviewMelody.FlatAppearance.BorderColor = Color.FromArgb(72, 84, 108);
                _btnPreviewMelody.FlatAppearance.BorderSize = 1;
            }
        }

        private void OnSaveClick(object sender, EventArgs e)
        {
            AppSettings updated = BuildSettingsFromUi();
            if (_onSaveSettings != null)
            {
                _onSaveSettings(updated);
            }

            _lblSaveFeedback.ForeColor = AccentGreen;
            _lblSaveFeedback.Text = "✓ 雙分頁設定已儲存並立即生效！";
            UpdateWindowPreview();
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
                "• 所有螢幕將以深靛藍護眼畫面覆蓋並置頂 15 秒\n" +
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
                _lblUpdateStatus.ForeColor = TextSecondary;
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
                if (_updateToolTip != null)
                {
                    _updateToolTip.SetToolTip(_lblUpdateBannerSummary, candidate.ReleaseSummary);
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
                _progressFill.Width = (int)Math.Round(_progressTrack.Width * (pct / 100.0));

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
                    _lblUpdateStatus.ForeColor = UpdateBannerTitleColor;
                    _lblUpdateStatus.Text = "● 正在檢查更新...";
                    break;
                case UpdateState.UpToDate:
                    _lblUpdateStatus.ForeColor = AccentGreen;
                    _lblUpdateStatus.Text = "✓ " + (string.IsNullOrEmpty(snapshot.StatusMessage) ? "目前已是最新版本" : snapshot.StatusMessage);
                    break;
                case UpdateState.UpdateAvailable:
                    _lblUpdateStatus.ForeColor = UpdateBannerTitleColor;
                    _lblUpdateStatus.Text = "● " + (string.IsNullOrEmpty(snapshot.StatusMessage) ? "發現新版本，可點上方「立即更新」" : snapshot.StatusMessage);
                    break;
                case UpdateState.ReadyToInstall:
                    _lblUpdateStatus.ForeColor = AccentGreen;
                    _lblUpdateStatus.Text = "✓ 檔案已通過 SHA-256 校驗，準備套用更新";
                    _btnUpdateAction.Text = "立即套用更新";
                    _btnUpdateAction.BackColor = AccentBlue;
                    _btnUpdateAction.ForeColor = Color.White;
                    _btnUpdateAction.FlatAppearance.BorderSize = 0;
                    showActionButton = true;
                    _btnUpdateAction.Visible = true;
                    break;
                case UpdateState.Error:
                    _lblUpdateStatus.ForeColor = WarnRed;
                    _lblUpdateStatus.Text = string.IsNullOrEmpty(snapshot.ErrorMessage)
                        ? UpdatePolicy.GetFriendlyErrorMessage(snapshot.ErrorKind)
                        : snapshot.ErrorMessage;
                    if (_updateToolTip != null)
                    {
                        _updateToolTip.SetToolTip(_lblUpdateStatus, _lblUpdateStatus.Text);
                    }
                    if (UpdatePolicy.ShouldShowWebFallbackButton(snapshot.ErrorKind))
                    {
                        _isActionButtonWebFallback = true;
                        _btnUpdateAction.Text = "網頁查看";
                        _btnUpdateAction.BackColor = InputBgColor;
                        _btnUpdateAction.ForeColor = TextPrimary;
                        _btnUpdateAction.FlatAppearance.BorderColor = Color.FromArgb(72, 84, 108);
                        _btnUpdateAction.FlatAppearance.BorderSize = 1;
                        showActionButton = true;
                        _btnUpdateAction.Visible = true;
                    }
                    break;
                case UpdateState.Idle:
                default:
                    _lblUpdateStatus.ForeColor = TextSecondary;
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
            _lblUpdateStatus.ForeColor = TextSecondary;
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
            _lblUpdateStatus.ForeColor = TextSecondary;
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

using System;
using System.Drawing;
using System.Windows.Forms;

namespace SleepEnforcer
{
    /// <summary>
    /// Clean Windows GUI for configuring SleepEnforcer schedule, bedtime warning,
    /// custom reminder message, system protections, and launching a safe short test lock.
    /// </summary>
    public sealed class SettingsForm : Form
    {
        private static readonly Color BgColor = Color.FromArgb(24, 28, 36);
        private static readonly Color CardColor = Color.FromArgb(34, 40, 52);
        private static readonly Color InputBgColor = Color.FromArgb(44, 51, 66);
        private static readonly Color TextPrimary = Color.FromArgb(242, 245, 250);
        private static readonly Color TextSecondary = Color.FromArgb(165, 176, 196);
        private static readonly Color AccentBlue = Color.FromArgb(59, 130, 246);
        private static readonly Color AccentAmber = Color.FromArgb(217, 119, 6);
        private static readonly Color AccentGreen = Color.FromArgb(34, 197, 94);

        private readonly Action<AppSettings> _onSaveSettings;
        private readonly Action<int, AppSettings> _onRequestTestLock;
        private readonly ISleepMelodyPlayer _melodyPlayer;

        private Label _nextLockBanner;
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
        private Button _btnSave;
        private Label _lblSaveFeedback;
        private Timer _statusRefreshTimer;

        private bool _forceRealClose;
        private bool _isLoadingSettings;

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
            ISleepMelodyPlayer melodyPlayer)
        {
            _onSaveSettings = onSaveSettings;
            _onRequestTestLock = onRequestTestLock;
            _melodyPlayer = melodyPlayer;

            SuspendLayout();

            Text = "SleepEnforcer — 強制睡眠守護設定";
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
            ClientSize = new Size(560, 768);

            BuildLayout();
            ResumeLayout(true);

            LoadFromSettings(initialSettings);
            UpdateWindowPreview();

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
            EnsureFitsWithinWorkingArea();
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
        }

        private void EnsureFitsWithinWorkingArea()
        {
            Rectangle workingArea = Screen.FromControl(this).WorkingArea;
            int maxAllowedHeight = (int)(workingArea.Height * 0.92);
            if (Height > maxAllowedHeight)
            {
                AutoScroll = true;
                AutoScrollMargin = new Size(0, 14);

                int targetHeight = Math.Max(420, (int)(workingArea.Height * 0.90));
                int scrollBarWidth = SystemInformation.VerticalScrollBarWidth + 4;
                int targetWidth = Math.Min(workingArea.Width - 24, Width + scrollBarWidth);

                Size = new Size(targetWidth, targetHeight);
                int left = workingArea.Left + Math.Max(0, (workingArea.Width - Width) / 2);
                int top = workingArea.Top + Math.Max(0, (workingArea.Height - Height) / 2);
                Location = new Point(left, top);
            }
        }

        private void BuildLayout()
        {
            int margin = 18;
            int cardWidth = ClientSize.Width - (margin * 2);

            // Header
            Label lblTitle = new Label();
            lblTitle.Text = "SleepEnforcer 強制睡眠守護";
            lblTitle.Font = new Font("Microsoft JhengHei UI", 14f, FontStyle.Bold);
            lblTitle.ForeColor = TextPrimary;
            lblTitle.AutoSize = true;
            lblTitle.Location = new Point(margin, 14);
            Controls.Add(lblTitle);

            _nextLockBanner = new Label();
            _nextLockBanner.Font = new Font("Microsoft JhengHei UI", 9f, FontStyle.Regular);
            _nextLockBanner.ForeColor = AccentGreen;
            _nextLockBanner.AutoSize = false;
            _nextLockBanner.Size = new Size(cardWidth, 22);
            _nextLockBanner.Location = new Point(margin, 44);
            Controls.Add(_nextLockBanner);

            // Card 1: Schedule settings
            Panel cardSchedule = CreateCard(margin, 74, cardWidth, 212);
            Controls.Add(cardSchedule);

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

            // Quick duration buttons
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

            // Active days row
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

            // Card 2: Reminders, Bedtime Melody & Protections
            Panel cardOptions = CreateCard(margin, 298, cardWidth, 282);
            Controls.Add(cardOptions);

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

            // Card 3: Instant Safe Test Mode
            Panel cardTest = CreateCard(margin, 592, cardWidth, 112);
            Controls.Add(cardTest);

            Label lblTestHeader = CreateSectionTitle("3. 立即測試霸屏（無需等待半夜）", 14, 12);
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

            // Footer bar
            _lblSaveFeedback = new Label();
            _lblSaveFeedback.Text = "關閉視窗將縮小至右下角系統匣背景守護";
            _lblSaveFeedback.Font = new Font("Microsoft JhengHei UI", 8.5f, FontStyle.Regular);
            _lblSaveFeedback.ForeColor = TextSecondary;
            _lblSaveFeedback.AutoSize = false;
            _lblSaveFeedback.Size = new Size(275, 34);
            _lblSaveFeedback.Location = new Point(margin, 718);
            Controls.Add(_lblSaveFeedback);

            _btnSave = new Button();
            _btnSave.Text = "儲存設定";
            _btnSave.BackColor = AccentBlue;
            _btnSave.ForeColor = Color.White;
            _btnSave.FlatStyle = FlatStyle.Flat;
            _btnSave.FlatAppearance.BorderSize = 0;
            _btnSave.Font = new Font("Microsoft JhengHei UI", 9.5f, FontStyle.Bold);
            _btnSave.Size = new Size(112, 34);
            _btnSave.Location = new Point(304, 716);
            _btnSave.Cursor = Cursors.Hand;
            _btnSave.Click += OnSaveClick;
            Controls.Add(_btnSave);

            Button btnMinimize = new Button();
            btnMinimize.Text = "縮小至系統匣";
            btnMinimize.BackColor = InputBgColor;
            btnMinimize.ForeColor = TextPrimary;
            btnMinimize.FlatStyle = FlatStyle.Flat;
            btnMinimize.FlatAppearance.BorderSize = 0;
            btnMinimize.Size = new Size(118, 34);
            btnMinimize.Location = new Point(424, 716);
            btnMinimize.Cursor = Cursors.Hand;
            btnMinimize.Click += delegate
            {
                StopMelodyPreview();
                Hide();
            };
            Controls.Add(btnMinimize);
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

        private void LoadFromSettings(AppSettings settings)
        {
            _isLoadingSettings = true;
            try
            {
                AppSettings s = settings.Clone();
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
            }
            finally
            {
                _isLoadingSettings = false;
            }
        }

        private AppSettings BuildSettingsFromUi()
        {
            AppSettings s = new AppSettings();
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
            return s.Sanitize();
        }

        private void UpdateWindowPreview()
        {
            AppSettings draft = BuildSettingsFromUi();
            SchedulePolicy policy = draft.ToSchedulePolicy();

            _lblWindowPreview.Text = string.Format(
                "預計鎖定時段：{0}（共 {1} 分鐘）",
                draft.FormatWindowRange(),
                draft.DurationMinutes);

            if (!draft.ScheduleEnabled)
            {
                _nextLockBanner.ForeColor = Color.FromArgb(248, 113, 113);
                _nextLockBanner.Text = "狀態：每日排程已暫停（僅可手動測試霸屏）";
                return;
            }

            TimeSpan? untilNext = policy.GetTimeUntilNextLock(DateTime.Now);
            if (!untilNext.HasValue)
            {
                _nextLockBanner.ForeColor = Color.FromArgb(251, 191, 36);
                _nextLockBanner.Text = "狀態：尚未勾選任何星期，排程不會自動觸發";
            }
            else if (untilNext.Value == TimeSpan.Zero)
            {
                _nextLockBanner.ForeColor = Color.FromArgb(248, 113, 113);
                _nextLockBanner.Text = "狀態：目前正處於鎖定時段內！";
            }
            else
            {
                _nextLockBanner.ForeColor = AccentGreen;
                _nextLockBanner.Text = string.Format(
                    "狀態：守護待命中 — 距離下次鎖定還有 {0} 小時 {1} 分 {2} 秒",
                    (int)untilNext.Value.TotalHours,
                    untilNext.Value.Minutes,
                    untilNext.Value.Seconds);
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
            _lblSaveFeedback.Text = "✓ 設定已儲存並立即生效！";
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
    }
}

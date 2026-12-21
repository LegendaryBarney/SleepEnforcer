using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SleepEnforcer
{
    /// <summary>
    /// Full virtual-screen deep-indigo overlay for workday sedentary breaks.
    /// Keeps the mouse cursor visible so the user can operate the 3-second continuous hold
    /// emergency unlock button. Background applications and audio remain completely untouched.
    /// </summary>
    public sealed class SedentaryBreakOverlayForm : Form
    {
        private static readonly Color BgIndigo = Color.FromArgb(15, 23, 42);
        private static readonly Color CardBg = Color.FromArgb(30, 41, 59);
        private static readonly Color CardBorder = Color.FromArgb(51, 65, 85);
        private static readonly Color TextPrimary = Color.FromArgb(241, 245, 249);
        private static readonly Color TextSecondary = Color.FromArgb(148, 163, 184);
        private static readonly Color CountdownIceBlue = Color.FromArgb(125, 211, 252);
        private static readonly Color TestBadgeAmber = Color.FromArgb(251, 191, 36);
        private static readonly Color UnlockBtnBg = Color.FromArgb(30, 41, 59);
        private static readonly Color UnlockBtnHoverBg = Color.FromArgb(42, 56, 78);
        private static readonly Color UnlockBtnBorder = Color.FromArgb(100, 116, 139);
        private static readonly Color UnlockProgressFill = Color.FromArgb(217, 119, 6);
        private static readonly Color UnlockProgressBorder = Color.FromArgb(245, 158, 11);

        private readonly HoldToUnlockTracker _holdTracker = new HoldToUnlockTracker();
        private readonly System.Windows.Forms.Timer _holdAnimTimer;
        private readonly bool _isTestMode;

        private Rectangle _virtualBounds;
        private Rectangle _primaryBounds;
        private Rectangle _unlockButtonRect = Rectangle.Empty;
        private string _countdownText = "05:00";
        private bool _allowClose;
        private bool _isUnlockHovered;

        public event Action EmergencyUnlocked;

        public bool IsTestMode
        {
            get { return _isTestMode; }
        }

        public SedentaryBreakOverlayForm(bool isTestMode)
        {
            _isTestMode = isTestMode;

            FormBorderStyle = FormBorderStyle.None;
            BackColor = BgIndigo;
            ForeColor = TextPrimary;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            KeyPreview = false;
            Cursor = Cursors.Default;

            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer,
                true);

            _holdAnimTimer = new System.Windows.Forms.Timer();
            _holdAnimTimer.Interval = 30;
            _holdAnimTimer.Tick += OnHoldAnimTimerTick;

            RefreshMonitorGeometry();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TOPMOST;
                cp.ExStyle &= ~NativeMethods.WS_EX_APPWINDOW;
                return cp;
            }
        }

        public void RefreshMonitorGeometry()
        {
            _virtualBounds = NativeMethods.GetVirtualScreenBounds();
            _primaryBounds = NativeMethods.GetPrimaryMonitorBounds();
        }

        public void ApplyVirtualScreenBoundsAndTopmost()
        {
            Rectangle prevVirtual = _virtualBounds;
            Rectangle prevPrimary = _primaryBounds;
            RefreshMonitorGeometry();

            if (IsHandleCreated)
            {
                NativeMethods.SetWindowPos(
                    Handle,
                    NativeMethods.HWND_TOPMOST,
                    _virtualBounds.X,
                    _virtualBounds.Y,
                    _virtualBounds.Width,
                    _virtualBounds.Height,
                    NativeMethods.SWP_SHOWWINDOW |
                    NativeMethods.SWP_NOACTIVATE |
                    NativeMethods.SWP_NOSENDCHANGING);
            }
            else
            {
                Bounds = _virtualBounds;
            }

            if (prevVirtual != _virtualBounds || prevPrimary != _primaryBounds)
            {
                Invalidate();
            }
        }

        public void UpdateCountdown(TimeSpan remaining)
        {
            string formatted = SchedulePolicy.FormatCountdown(remaining);
            if (!string.Equals(_countdownText, formatted, StringComparison.Ordinal))
            {
                _countdownText = formatted;
                Invalidate();
            }
        }

        public void AllowCloseAndClose()
        {
            CancelHoldAndStopTimer();
            _allowClose = true;
            if (!IsDisposed)
            {
                Close();
            }
        }

        private void CancelHoldAndStopTimer()
        {
            if (_holdAnimTimer != null && _holdAnimTimer.Enabled)
            {
                _holdAnimTimer.Stop();
            }

            bool neededRedraw = _holdTracker.IsHolding || _holdTracker.Progress > 0.0;
            if (!_holdTracker.IsUnlocked)
            {
                _holdTracker.CancelHold();
            }

            if (Capture)
            {
                Capture = false;
            }

            if (neededRedraw && !IsDisposed)
            {
                Invalidate();
            }
        }

        private void OnHoldAnimTimerTick(object sender, EventArgs e)
        {
            if (IsDisposed || !_holdTracker.IsHolding)
            {
                _holdAnimTimer.Stop();
                return;
            }

            bool unlocked = _holdTracker.Update(DateTime.UtcNow);
            Invalidate();

            if (unlocked)
            {
                _holdAnimTimer.Stop();
                if (Capture)
                {
                    Capture = false;
                }

                Action handler = EmergencyUnlocked;
                if (handler != null)
                {
                    handler();
                }
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ApplyVirtualScreenBoundsAndTopmost();
            Activate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                return;
            }
            CancelHoldAndStopTimer();
            base.OnFormClosing(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && _unlockButtonRect.Contains(e.Location) && !_holdTracker.IsUnlocked)
            {
                _holdTracker.BeginHold(DateTime.UtcNow);
                Capture = true;
                _holdAnimTimer.Start();
                Invalidate();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool inside = _unlockButtonRect.Contains(e.Location);

            if (_holdTracker.IsHolding)
            {
                if (!inside)
                {
                    CancelHoldAndStopTimer();
                }
                return;
            }

            if (inside != _isUnlockHovered)
            {
                _isUnlockHovered = inside;
                Cursor = inside ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_holdTracker.IsHolding && !_holdTracker.IsUnlocked)
            {
                CancelHoldAndStopTimer();
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture && _holdTracker.IsHolding && !_holdTracker.IsUnlocked)
            {
                CancelHoldAndStopTimer();
            }
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (_holdTracker.IsHolding && !_holdTracker.IsUnlocked)
            {
                CancelHoldAndStopTimer();
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_GETMINMAXINFO)
            {
                NativeMethods.MINMAXINFO mmi =
                    (NativeMethods.MINMAXINFO)Marshal.PtrToStructure(
                        m.LParam,
                        typeof(NativeMethods.MINMAXINFO));

                int maxW = Math.Max(_virtualBounds.Width + 256, 16384);
                int maxH = Math.Max(_virtualBounds.Height + 256, 16384);

                mmi.ptMaxSize.X = maxW;
                mmi.ptMaxSize.Y = maxH;
                mmi.ptMaxTrackSize.X = maxW;
                mmi.ptMaxTrackSize.Y = maxH;

                Marshal.StructureToPtr(mmi, m.LParam, true);
                m.Result = IntPtr.Zero;
                return;
            }

            base.WndProc(ref m);
        }

        private static GraphicsPath CreateRoundedRectPath(Rectangle bounds, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int diameter = radius * 2;
            if (diameter > bounds.Width) diameter = bounds.Width;
            if (diameter > bounds.Height) diameter = bounds.Height;
            if (diameter <= 0)
            {
                path.AddRectangle(bounds);
                return path;
            }

            Rectangle arc = new Rectangle(bounds.Location, new Size(diameter, diameter));
            path.AddArc(arc, 180, 90);
            arc.X = bounds.Right - diameter;
            path.AddArc(arc, 270, 90);
            arc.Y = bounds.Bottom - diameter;
            path.AddArc(arc, 0, 90);
            arc.X = bounds.Left;
            path.AddArc(arc, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BgIndigo);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Rectangle primaryRect = DisplayLayoutHelper.ComputePrimaryRectInOverlay(_primaryBounds, _virtualBounds);
            float scale = Math.Max(0.65f, Math.Min(1.5f, primaryRect.Height / 1080f));

            int centerX = primaryRect.Left + (primaryRect.Width / 2);
            int centerY = primaryRect.Top + (primaryRect.Height / 2);
            int contentWidth = Math.Min((int)(1160 * scale), primaryRect.Width - (int)(80 * scale));
            if (contentWidth < 520) contentWidth = Math.Max(320, primaryRect.Width - 24);
            int contentLeft = centerX - (contentWidth / 2);

            const float pxPerPt = 96f / 72f;
            using (Font badgeFont = new Font("Microsoft JhengHei UI", 14f * pxPerPt * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font titleFont = new Font("Microsoft JhengHei UI", 36f * pxPerPt * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font countdownFont = new Font("Microsoft JhengHei UI", 42f * pxPerPt * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font cardTitleFont = new Font("Microsoft JhengHei UI", 16f * pxPerPt * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font cardBodyFont = new Font("Microsoft JhengHei UI", 12.5f * pxPerPt * scale, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font subFont = new Font("Microsoft JhengHei UI", 13.5f * pxPerPt * scale, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font btnFont = new Font("Microsoft JhengHei UI", 13.5f * pxPerPt * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (SolidBrush badgeBrush = new SolidBrush(TestBadgeAmber))
            using (SolidBrush titleBrush = new SolidBrush(TextPrimary))
            using (SolidBrush countdownBrush = new SolidBrush(CountdownIceBlue))
            using (SolidBrush cardBgBrush = new SolidBrush(CardBg))
            using (Pen cardBorderPen = new Pen(CardBorder, 1.5f))
            using (SolidBrush cardBodyBrush = new SolidBrush(TextSecondary))
            using (SolidBrush subBrush = new SolidBrush(TextSecondary))
            using (StringFormat centerFormat = new StringFormat())
            {
                centerFormat.Alignment = StringAlignment.Center;
                centerFormat.LineAlignment = StringAlignment.Center;

                // 1. Optional test mode badge
                if (_isTestMode)
                {
                    RectangleF badgeRect = new RectangleF(
                        primaryRect.Left + (int)(24 * scale),
                        centerY - (int)(325 * scale),
                        primaryRect.Width - (int)(48 * scale),
                        (int)(42 * scale));
                    g.DrawString(
                        "【15 秒久坐霸屏測試】背景程式持續運行且不靜音 — 可實測長按下方按鈕 3 秒解鎖",
                        badgeFont,
                        badgeBrush,
                        badgeRect,
                        centerFormat);
                }

                // 2. Gentle headline
                RectangleF titleRect = new RectangleF(
                    primaryRect.Left + (int)(24 * scale),
                    centerY - (int)(265 * scale),
                    primaryRect.Width - (int)(48 * scale),
                    (int)(86 * scale));
                g.DrawString("起來動一動，讓眼睛與身體休息一下", titleFont, titleBrush, titleRect, centerFormat);

                // 3. Prominent countdown
                RectangleF countdownRect = new RectangleF(
                    primaryRect.Left + (int)(24 * scale),
                    centerY - (int)(168 * scale),
                    primaryRect.Width - (int)(48 * scale),
                    (int)(96 * scale));
                g.DrawString("還有 " + _countdownText + " 後回來繼續做事", countdownFont, countdownBrush, countdownRect, centerFormat);

                // 4. Four health guidance action cards
                string[] cardTitles = new string[]
                {
                    "01 · 望向遠方",
                    "02 · 起身走動",
                    "03 · 喝一杯水",
                    "04 · 伸展肩頸"
                };
                string[] cardBodies = new string[]
                {
                    "看 6 公尺外目標並多眨眼",
                    "離開椅子活絡下肢循環",
                    "補充水分緩解疲勞",
                    "慢轉肩頸放鬆腰背"
                };

                int cardGap = (int)(20 * scale);
                int cardWidth = (contentWidth - (cardGap * 3)) / 4;
                int cardHeight = (int)(128 * scale);
                int cardTop = centerY - (int)(30 * scale);
                int cardRadius = Math.Max(8, (int)(14 * scale));

                for (int i = 0; i < 4; i++)
                {
                    Rectangle cardRect = new Rectangle(
                        contentLeft + i * (cardWidth + cardGap),
                        cardTop,
                        cardWidth,
                        cardHeight);

                    using (GraphicsPath cardPath = CreateRoundedRectPath(cardRect, cardRadius))
                    {
                        g.FillPath(cardBgBrush, cardPath);
                        g.DrawPath(cardBorderPen, cardPath);
                    }

                    RectangleF cTitleRect = new RectangleF(
                        cardRect.Left + (int)(10 * scale),
                        cardRect.Top + (int)(18 * scale),
                        cardRect.Width - (int)(20 * scale),
                        (int)(42 * scale));
                    RectangleF cBodyRect = new RectangleF(
                        cardRect.Left + (int)(12 * scale),
                        cardRect.Top + (int)(64 * scale),
                        cardRect.Width - (int)(24 * scale),
                        (int)(50 * scale));

                    g.DrawString(cardTitles[i], cardTitleFont, titleBrush, cTitleRect, centerFormat);
                    g.DrawString(cardBodies[i], cardBodyFont, cardBodyBrush, cBodyRect, centerFormat);
                }

                // 5. Reassuring subtitle
                RectangleF subRect = new RectangleF(
                    primaryRect.Left + (int)(24 * scale),
                    cardTop + cardHeight + (int)(34 * scale),
                    primaryRect.Width - (int)(48 * scale),
                    (int)(40 * scale));
                g.DrawString(
                    "背景運行中的程式與音訊皆不受影響 — 人休息，機器繼續為您工作",
                    subFont,
                    subBrush,
                    subRect,
                    centerFormat);

                // 6. Bottom 3-second continuous hold emergency unlock button
                int btnWidth = (int)(360 * scale);
                int btnHeight = (int)(54 * scale);
                int btnTop = cardTop + cardHeight + (int)(108 * scale);
                int maxBtnTop = primaryRect.Bottom - btnHeight - (int)(36 * scale);
                if (btnTop > maxBtnTop)
                {
                    btnTop = maxBtnTop;
                }

                _unlockButtonRect = new Rectangle(
                    centerX - (btnWidth / 2),
                    btnTop,
                    btnWidth,
                    btnHeight);

                int btnRadius = Math.Max(8, (int)(12 * scale));
                bool activeHold = _holdTracker.IsHolding || _holdTracker.Progress > 0.0;
                Color btnBg = activeHold
                    ? UnlockBtnBg
                    : (_isUnlockHovered ? UnlockBtnHoverBg : UnlockBtnBg);
                Color btnBorder = activeHold ? UnlockProgressBorder : UnlockBtnBorder;

                using (GraphicsPath btnPath = CreateRoundedRectPath(_unlockButtonRect, btnRadius))
                using (SolidBrush btnBgBrush = new SolidBrush(btnBg))
                using (SolidBrush fillBrush = new SolidBrush(UnlockProgressFill))
                using (Pen btnBorderPen = new Pen(btnBorder, activeHold ? 2.0f : 1.5f))
                {
                    g.FillPath(btnBgBrush, btnPath);

                    if (_holdTracker.Progress > 0.0)
                    {
                        int fillWidth = (int)Math.Round(_unlockButtonRect.Width * _holdTracker.Progress);
                        if (fillWidth > 0)
                        {
                            GraphicsState prevState = g.Save();
                            g.SetClip(btnPath, CombineMode.Intersect);
                            g.FillRectangle(
                                fillBrush,
                                _unlockButtonRect.Left,
                                _unlockButtonRect.Top,
                                fillWidth,
                                _unlockButtonRect.Height);
                            g.Restore(prevState);
                        }
                    }

                    g.DrawPath(btnBorderPen, btnPath);
                }

                string btnText;
                if (_holdTracker.IsHolding)
                {
                    btnText = string.Format("持續按住緊急解鎖... 剩 {0:F1} 秒", _holdTracker.RemainingSeconds);
                }
                else if (_holdTracker.IsUnlocked)
                {
                    btnText = "已解鎖，正在返回桌面...";
                }
                else
                {
                    btnText = "緊急解鎖（長按 3 秒）";
                }

                g.DrawString(btnText, btnFont, titleBrush, _unlockButtonRect, centerFormat);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_holdAnimTimer != null)
                {
                    _holdAnimTimer.Stop();
                    _holdAnimTimer.Tick -= OnHoldAnimTimerTick;
                    _holdAnimTimer.Dispose();
                }
            }
            base.Dispose(disposing);
        }
    }
}

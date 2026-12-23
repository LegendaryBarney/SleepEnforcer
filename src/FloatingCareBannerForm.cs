using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace SleepEnforcer
{
    /// <summary>
    /// Visual style variants for the non-activating bottom-center floating care banner.
    /// </summary>
    public enum FloatingBannerKind
    {
        EyeCare = 0,
        EyeCarePreview = 1,
        PreBreakWarning = 2
    }

    /// <summary>
    /// Non-blocking, non-focus-stealing floating banner anchored at the bottom-center of the primary
    /// monitor's working area (directly above the Windows taskbar, strictly away from the top-right
    /// window controls; future macOS builds must similarly stay away from the top-left corner).
    ///
    /// Five-layer zero-focus-steal guarantee:
    /// 1. ShowWithoutActivation returns true.
    /// 2. WS_EX_NOACTIVATE | WS_EX_TOPMOST | WS_EX_TOOLWINDOW without WS_EX_APPWINDOW.
    /// 3. Displayed exclusively via ShowWindow(SW_SHOWNOACTIVATE) + SetWindowPos(SWP_NOACTIVATE).
    /// 4. WndProc intercepts WM_MOUSEACTIVATE and returns MA_NOACTIVATE.
    /// 5. Owner-drawn dismiss 'x' hitbox with zero child Button controls.
    /// </summary>
    public sealed class FloatingCareBannerForm : Form
    {
        private const int BaseWidthPx = 580;
        private const int BaseHeightPx = 52;
        private const int BaseBottomMarginPx = 18;
        private const int BaseCornerRadiusPx = 12;

        private FloatingBannerKind _kind = FloatingBannerKind.EyeCare;
        private string _messageText = "";
        private string _countdownText = "00:40";
        private Rectangle _closeButtonRect = Rectangle.Empty;
        private bool _closeHovered;
        private bool _allowClose;
        private float _dpiScale = 1.0f;
        private Size _lastRegionSize = Size.Empty;
        private float _lastRegionDpiScale = 0.0f;

        public event Action DismissRequested;

        public FloatingCareBannerForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            KeyPreview = false;
            TabStop = false;
            BackColor = ThemeTokens.CardSurface;

            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);

            UpdateScaleAndSize();
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_NOACTIVATE
                    | NativeMethods.WS_EX_TOPMOST
                    | NativeMethods.WS_EX_TOOLWINDOW;
                cp.ExStyle &= ~NativeMethods.WS_EX_APPWINDOW;
                return cp;
            }
        }

        public void UpdateContent(FloatingBannerKind kind, TimeSpan remaining, int breakMinutes)
        {
            string formattedCountdown = SchedulePolicy.FormatCountdown(remaining);
            string nextMessage;

            switch (kind)
            {
                case FloatingBannerKind.EyeCarePreview:
                    nextMessage = "【預覽】◉ 護眼時間：望向 6 公尺遠方（不搶焦點）";
                    break;
                case FloatingBannerKind.PreBreakWarning:
                    nextMessage = string.Format(
                        "◆ 30 秒後進入 {0} 分鐘久坐大休息，請先暫停遊戲或存檔",
                        breakMinutes);
                    break;
                case FloatingBannerKind.EyeCare:
                default:
                    nextMessage = "◉ 護眼時間：請望向 6 公尺外遠方並多眨眼";
                    break;
            }

            if (_kind != kind
                || !string.Equals(_messageText, nextMessage, StringComparison.Ordinal)
                || !string.Equals(_countdownText, formattedCountdown, StringComparison.Ordinal))
            {
                _kind = kind;
                _messageText = nextMessage;
                _countdownText = formattedCountdown;
                Invalidate();
            }
        }

        public void ShowNonActivating()
        {
            if (IsDisposed)
            {
                return;
            }

            if (!IsHandleCreated)
            {
                CreateHandle();
            }

            Point loc = ComputeLayoutAndApplyRegion();
            if (!Visible)
            {
                NativeMethods.ShowWindow(Handle, NativeMethods.SW_SHOWNOACTIVATE);
            }
            NativeMethods.SetWindowPos(
                Handle,
                NativeMethods.HWND_TOPMOST,
                loc.X,
                loc.Y,
                Width,
                Height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
        }

        public void RepositionBottomCenter()
        {
            if (IsDisposed || !IsHandleCreated)
            {
                return;
            }

            Point loc = ComputeLayoutAndApplyRegion();
            NativeMethods.SetWindowPos(
                Handle,
                NativeMethods.HWND_TOPMOST,
                loc.X,
                loc.Y,
                Width,
                Height,
                NativeMethods.SWP_NOACTIVATE | (Visible ? NativeMethods.SWP_SHOWWINDOW : 0U));
            Invalidate();
        }

        public void AllowCloseAndClose()
        {
            _allowClose = true;
            if (!IsDisposed)
            {
                Close();
            }
        }

        private float ReadDpiScale()
        {
            try
            {
                using (Graphics g = CreateGraphics())
                {
                    float scale = g.DpiX / 96.0f;
                    if (scale < 0.75f) scale = 0.75f;
                    if (scale > 2.5f) scale = 2.5f;
                    return scale;
                }
            }
            catch
            {
                return 1.0f;
            }
        }

        private void UpdateScaleAndSize()
        {
            _dpiScale = ReadDpiScale();
            Rectangle workArea = NativeMethods.GetPrimaryMonitorWorkArea();
            int desiredWidth = (int)Math.Round(BaseWidthPx * _dpiScale);
            int maxWidth = Math.Max(280, workArea.Width - 32);
            int finalWidth = Math.Min(desiredWidth, maxWidth);
            int finalHeight = (int)Math.Round(BaseHeightPx * _dpiScale);

            Size target = new Size(finalWidth, finalHeight);
            if (Size != target)
            {
                Size = target;
            }
        }

        private Point ComputeLayoutAndApplyRegion()
        {
            UpdateScaleAndSize();
            ApplyRoundedRegion();

            Rectangle workArea = NativeMethods.GetPrimaryMonitorWorkArea();
            int bottomMargin = (int)Math.Round(BaseBottomMarginPx * _dpiScale);
            return DisplayLayoutHelper.CalculateBottomCenterBannerLocation(workArea, Size, bottomMargin);
        }

        private void ApplyRoundedRegion()
        {
            if (Width <= 0 || Height <= 0)
            {
                return;
            }

            if (Region != null && _lastRegionSize == Size && Math.Abs(_lastRegionDpiScale - _dpiScale) < 0.001f)
            {
                return;
            }

            int radius = Math.Max(6, (int)Math.Round(BaseCornerRadiusPx * _dpiScale));
            using (GraphicsPath path = ThemeTokens.CreateRoundedRectPath(new Rectangle(0, 0, Width, Height), radius))
            {
                Region oldRegion = Region;
                Region = new Region(path);
                _lastRegionSize = Size;
                _lastRegionDpiScale = _dpiScale;
                if (oldRegion != null)
                {
                    oldRegion.Dispose();
                }
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_MOUSEACTIVATE)
            {
                m.Result = new IntPtr(NativeMethods.MA_NOACTIVATE);
                return;
            }

            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool inside = _closeButtonRect.Contains(e.Location);
            if (inside != _closeHovered)
            {
                _closeHovered = inside;
                Cursor = inside ? Cursors.Hand : Cursors.Default;
                Invalidate(_closeButtonRect);
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_closeHovered)
            {
                _closeHovered = false;
                Cursor = Cursors.Default;
                Invalidate(_closeButtonRect);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left && _closeButtonRect.Contains(e.Location))
            {
                Action handler = DismissRequested;
                if (handler != null)
                {
                    handler();
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            RenderBanner(e.Graphics, Width, Height, _dpiScale);
        }

        internal void RenderBanner(Graphics g, int width, int height, float dpiScale)
        {
            float scale = ThemeTokens.Clamp(dpiScale, 0.75f, 2.5f);
            g.Clear(ThemeTokens.BgMidnight);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            bool isAmber = (_kind == FloatingBannerKind.PreBreakWarning);
            Color bgColor = isAmber ? ThemeTokens.PillWarnBg : ThemeTokens.CardSurface;
            Color borderColor = isAmber ? ThemeTokens.PillWarnBorder : ThemeTokens.CardBorder;
            Color stripeColor = isAmber ? ThemeTokens.PillWarnText : ThemeTokens.IceBlue;
            Color textColor = isAmber ? Color.FromArgb(254, 243, 199) : ThemeTokens.TextPrimary;
            Color chipBg = ThemeTokens.InputSurface;
            Color chipBorder = isAmber ? ThemeTokens.PillWarnBorder : ThemeTokens.CardBorderAccent;
            Color chipText = isAmber ? ThemeTokens.PillWarnText : ThemeTokens.IceBlueLight;
            Color closeBgColor = _closeHovered
                ? Color.FromArgb(64, stripeColor.R, stripeColor.G, stripeColor.B)
                : Color.FromArgb(24, 255, 255, 255);
            Color closeFgColor = _closeHovered ? Color.White : ThemeTokens.TextSecondary;

            int radius = Math.Max(6, (int)Math.Round(BaseCornerRadiusPx * scale));
            int stripeWidth = Math.Max(4, (int)Math.Round(4f * scale));
            int closeSize = Math.Max(22, (int)Math.Round(26f * scale));
            int rightPadding = Math.Max(10, (int)Math.Round(12f * scale));
            int chipGap = Math.Max(8, (int)Math.Round(10f * scale));
            int leftPadding = stripeWidth + Math.Max(12, (int)Math.Round(14f * scale));

            _closeButtonRect = new Rectangle(
                width - rightPadding - closeSize,
                (height - closeSize) / 2,
                closeSize,
                closeSize);

            ThemeTokens.DrawLeftStripeCard(
                g,
                new Rectangle(0, 0, width, height),
                radius,
                bgColor,
                borderColor,
                stripeColor,
                stripeWidth);

            // Monospace countdown chip (GraphicsUnit.Pixel scaled by dpiScale)
            float textPx = ThemeTokens.ToPixelSize(9.8f, scale);
            float timerPx = ThemeTokens.ToPixelSize(11f, scale);

            using (Font textFont = new Font(ThemeTokens.UiFontFamily, textPx, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font timerFont = new Font(ThemeTokens.MonoFontFamily, timerPx, FontStyle.Bold, GraphicsUnit.Pixel))
            using (SolidBrush textBrush = new SolidBrush(textColor))
            using (SolidBrush chipTextBrush = new SolidBrush(chipText))
            using (StringFormat leftFormat = new StringFormat())
            using (StringFormat centerFormat = new StringFormat())
            {
                leftFormat.Alignment = StringAlignment.Near;
                leftFormat.LineAlignment = StringAlignment.Center;
                leftFormat.Trimming = StringTrimming.EllipsisCharacter;
                leftFormat.FormatFlags = StringFormatFlags.NoWrap;

                centerFormat.Alignment = StringAlignment.Center;
                centerFormat.LineAlignment = StringAlignment.Center;
                centerFormat.FormatFlags = StringFormatFlags.NoWrap;

                SizeF timerMeasured = g.MeasureString(_countdownText, timerFont);
                int chipW = Math.Max((int)Math.Round(56f * scale), (int)Math.Ceiling(timerMeasured.Width) + (int)Math.Round(16f * scale));
                int chipH = Math.Max(22, (int)Math.Round(28f * scale));
                Rectangle chipRect = new Rectangle(
                    _closeButtonRect.Left - chipGap - chipW,
                    (height - chipH) / 2,
                    chipW,
                    chipH);

                ThemeTokens.FillAndStrokeRoundedRect(
                    g,
                    chipRect,
                    Math.Max(5, (int)Math.Round(7f * scale)),
                    chipBg,
                    chipBorder,
                    1f);
                g.DrawString(_countdownText, timerFont, chipTextBrush, chipRect, centerFormat);

                // Message text area
                Rectangle textRect = new Rectangle(
                    leftPadding,
                    0,
                    Math.Max(40, chipRect.Left - leftPadding - Math.Max(8, (int)Math.Round(10f * scale))),
                    height);
                g.DrawString(_messageText, textFont, textBrush, textRect, leftFormat);
            }

            // Owner-drawn dismiss 'x' circle glyph
            using (SolidBrush closeBrush = new SolidBrush(closeBgColor))
            using (Pen crossPen = new Pen(closeFgColor, Math.Max(1.5f, 1.7f * scale)))
            {
                crossPen.StartCap = LineCap.Round;
                crossPen.EndCap = LineCap.Round;
                g.FillEllipse(closeBrush, _closeButtonRect);

                int pad = Math.Max(6, (int)Math.Round(closeSize * 0.31f));
                g.DrawLine(
                    crossPen,
                    _closeButtonRect.Left + pad,
                    _closeButtonRect.Top + pad,
                    _closeButtonRect.Right - pad,
                    _closeButtonRect.Bottom - pad);
                g.DrawLine(
                    crossPen,
                    _closeButtonRect.Right - pad,
                    _closeButtonRect.Top + pad,
                    _closeButtonRect.Left + pad,
                    _closeButtonRect.Bottom - pad);
            }
        }
    }
}

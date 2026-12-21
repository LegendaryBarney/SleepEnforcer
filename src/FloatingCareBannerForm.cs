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
    /// 5. Owner-drawn dismiss '×' hitbox with zero child Button controls.
    /// </summary>
    public sealed class FloatingCareBannerForm : Form
    {
        private const int BaseWidthPx = 560;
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
            BackColor = Color.FromArgb(18, 30, 38);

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
                    nextMessage = "【預覽】◉ 護眼時間：望向 6 公尺遠方（不搶焦點） — 剩 " + formattedCountdown;
                    break;
                case FloatingBannerKind.PreBreakWarning:
                    nextMessage = string.Format(
                        "◆ 30 秒後進入 {0} 分鐘久坐休息，請準備收尾起身  —  倒數 {1}",
                        breakMinutes,
                        formattedCountdown);
                    break;
                case FloatingBannerKind.EyeCare:
                default:
                    nextMessage = "◉ 護眼時間：請望向 6 公尺外遠方並多眨眼  —  剩 " + formattedCountdown;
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
            using (GraphicsPath path = CreateRoundedRectPath(new Rectangle(0, 0, Width, Height), radius))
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
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            bool isAmber = (_kind == FloatingBannerKind.PreBreakWarning);
            Color bgColor = isAmber ? Color.FromArgb(38, 28, 16) : Color.FromArgb(18, 30, 38);
            Color accentColor = isAmber ? Color.FromArgb(245, 158, 11) : Color.FromArgb(45, 212, 191);
            Color textColor = isAmber ? Color.FromArgb(254, 243, 199) : Color.FromArgb(226, 248, 245);
            Color closeBgColor = _closeHovered
                ? Color.FromArgb(70, accentColor.R, accentColor.G, accentColor.B)
                : Color.FromArgb(26, 255, 255, 255);
            Color closeFgColor = _closeHovered ? Color.White : Color.FromArgb(180, 200, 210);

            int radius = Math.Max(6, (int)Math.Round(BaseCornerRadiusPx * _dpiScale));
            int stripeWidth = Math.Max(4, (int)Math.Round(5 * _dpiScale));
            int closeSize = Math.Max(24, (int)Math.Round(26 * _dpiScale));
            int rightPadding = Math.Max(10, (int)Math.Round(12 * _dpiScale));
            int leftPadding = stripeWidth + Math.Max(12, (int)Math.Round(14 * _dpiScale));

            _closeButtonRect = new Rectangle(
                Width - rightPadding - closeSize,
                (Height - closeSize) / 2,
                closeSize,
                closeSize);

            Rectangle outerRect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath outerPath = CreateRoundedRectPath(outerRect, radius))
            using (SolidBrush bgBrush = new SolidBrush(bgColor))
            using (SolidBrush stripeBrush = new SolidBrush(accentColor))
            using (Pen borderPen = new Pen(accentColor, 1.5f))
            {
                g.FillPath(bgBrush, outerPath);

                // Left accent stripe clipped cleanly inside rounded corners
                GraphicsState prevState = g.Save();
                g.SetClip(outerPath, CombineMode.Intersect);
                g.FillRectangle(stripeBrush, 0, 0, stripeWidth, Height);
                g.Restore(prevState);

                g.DrawPath(borderPen, outerPath);
            }

            // Text area
            Rectangle textRect = new Rectangle(
                leftPadding,
                0,
                Math.Max(40, _closeButtonRect.Left - leftPadding - 8),
                Height);

            float fontSize = 10.2f;
            using (Font textFont = new Font("Microsoft JhengHei UI", fontSize, FontStyle.Bold, GraphicsUnit.Point))
            using (SolidBrush textBrush = new SolidBrush(textColor))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Near;
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(_messageText, textFont, textBrush, textRect, sf);
            }

            // Owner-drawn dismiss '×' circle button
            using (SolidBrush closeBrush = new SolidBrush(closeBgColor))
            using (Pen crossPen = new Pen(closeFgColor, Math.Max(1.6f, 1.8f * _dpiScale)))
            {
                crossPen.StartCap = LineCap.Round;
                crossPen.EndCap = LineCap.Round;
                g.FillEllipse(closeBrush, _closeButtonRect);

                int pad = Math.Max(7, (int)Math.Round(closeSize * 0.31f));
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

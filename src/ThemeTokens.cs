using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace SleepEnforcer
{
    public enum PillTone
    {
        Active = 0,
        Lock = 1,
        Warn = 2,
        Info = 3,
        Neutral = 4
    }

    /// <summary>
    /// Centralized midnight-indigo design tokens and GDI+ drawing helpers aligned with
    /// BarneyDevSocial/assets/sleep-enforcer/ig-card-1..4.png and design.md section 3.
    /// Strict C# 5.0 syntax, zero third-party dependencies, BMP-only symbols.
    /// </summary>
    public static class ThemeTokens
    {
        public const string UiFontFamily = "Microsoft JhengHei UI";
        public const string MonoFontFamily = "Consolas";
        public const float PxPerPt = 96f / 72f;

        // Core backgrounds
        public static readonly Color BgMidnight = Color.FromArgb(11, 15, 26);         // #0B0F1A
        public static readonly Color BgAmbientIndigo = Color.FromArgb(15, 20, 38);    // #0F1426
        public static readonly Color BgLockPure = Color.FromArgb(0, 0, 0);            // #000000
        public static readonly Color BgLockCard = Color.FromArgb(7, 10, 18);          // #070A12

        // Surfaces & borders
        public static readonly Color CardSurface = Color.FromArgb(19, 25, 43);        // #13192B
        public static readonly Color CardElevated = Color.FromArgb(23, 30, 56);       // #171E38
        public static readonly Color InputSurface = Color.FromArgb(12, 17, 32);       // #0C1120
        public static readonly Color CardBorder = Color.FromArgb(35, 45, 71);         // #232D47
        public static readonly Color CardBorderAccent = Color.FromArgb(56, 67, 117);  // #384375
        public static readonly Color Divider = Color.FromArgb(30, 39, 62);            // #1E273E

        // Brand accents
        public static readonly Color IceBlue = Color.FromArgb(56, 189, 248);          // #38BDF8
        public static readonly Color IceBlueHover = Color.FromArgb(125, 211, 252);    // #7DD3FC
        public static readonly Color IceBlueLight = Color.FromArgb(125, 211, 252);    // #7DD3FC
        public static readonly Color Lavender = Color.FromArgb(129, 140, 248);        // #818CF8
        public static readonly Color LavenderLight = Color.FromArgb(165, 180, 252);   // #A5B4FC

        // Typography colors
        public static readonly Color TextPrimary = Color.FromArgb(248, 250, 252);     // #F8FAFC
        public static readonly Color TextSecondary = Color.FromArgb(148, 163, 184);   // #94A3B8
        public static readonly Color TextMuted = Color.FromArgb(100, 116, 139);       // #64748B
        public static readonly Color PrimaryButtonText = Color.FromArgb(7, 16, 28);   // #07101C

        // Semantic pill tokens
        public static readonly Color PillActiveBg = Color.FromArgb(14, 41, 34);       // #0E2922
        public static readonly Color PillActiveBorder = Color.FromArgb(27, 77, 62);   // #1B4D3E
        public static readonly Color PillActiveText = Color.FromArgb(74, 222, 128);   // #4ADE80

        public static readonly Color PillLockBg = Color.FromArgb(45, 20, 28);         // #2D141C
        public static readonly Color PillLockBorder = Color.FromArgb(90, 36, 51);     // #5A2433
        public static readonly Color PillLockText = Color.FromArgb(251, 113, 133);    // #FB7185

        public static readonly Color PillWarnBg = Color.FromArgb(42, 32, 14);         // #2A200E
        public static readonly Color PillWarnBorder = Color.FromArgb(92, 69, 24);     // #5C4518
        public static readonly Color PillWarnText = Color.FromArgb(251, 191, 36);     // #FBBF24

        public static readonly Color PillInfoBg = Color.FromArgb(27, 34, 64);         // #1B2240
        public static readonly Color PillInfoBorder = Color.FromArgb(45, 56, 96);     // #2D3860
        public static readonly Color PillInfoText = Color.FromArgb(165, 180, 252);    // #A5B4FC

        // Left-stripe callout card tokens
        public static readonly Color CalloutBg = Color.FromArgb(15, 28, 44);          // #0F1C2C
        public static readonly Color CalloutBorder = Color.FromArgb(30, 53, 80);      // #1E3550
        public static readonly Color CalloutStripe = Color.FromArgb(56, 189, 248);    // #38BDF8

        // Interactive action colors
        public static readonly Color AmberButtonBg = Color.FromArgb(217, 119, 6);     // #D97706
        public static readonly Color AmberButtonHover = Color.FromArgb(245, 158, 11); // #F59E0B
        public static readonly Color DangerBtnBg = Color.FromArgb(45, 20, 28);        // #2D141C
        public static readonly Color DangerBtnBorder = Color.FromArgb(90, 36, 51);    // #5A2433
        public static readonly Color SecondaryBtnBg = Color.FromArgb(23, 30, 56);     // #171E38
        public static readonly Color SecondaryBtnHover = Color.FromArgb(32, 42, 72);  // #202A48
        public static readonly Color SecondaryBtnBorder = Color.FromArgb(56, 67, 117);// #384375

        // Health HP tier colors
        public static readonly Color HpEmeraldBright = Color.FromArgb(52, 211, 153);   // #34D399
        public static readonly Color HpFullStart = Color.FromArgb(34, 197, 94);        // #22C55E
        public static readonly Color HpFullEnd = Color.FromArgb(125, 211, 252);        // #7DD3FC

        // Unlock button progress
        public static readonly Color UnlockProgressFill = Color.FromArgb(217, 119, 6);
        public static readonly Color UnlockProgressBorder = Color.FromArgb(245, 158, 11);

        public static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        public static float ToPixelSize(float pointSize, float scale)
        {
            float px = pointSize * PxPerPt * scale;
            return px < 6f ? 6f : px;
        }

        public static Color AdjustBrightness(Color color, int delta)
        {
            int r = Math.Max(0, Math.Min(255, color.R + delta));
            int g = Math.Max(0, Math.Min(255, color.G + delta));
            int b = Math.Max(0, Math.Min(255, color.B + delta));
            return Color.FromArgb(color.A, r, g, b);
        }

        public static void GetPillColors(PillTone tone, out Color bg, out Color border, out Color text, out Color dot)
        {
            switch (tone)
            {
                case PillTone.Active:
                    bg = PillActiveBg;
                    border = PillActiveBorder;
                    text = PillActiveText;
                    dot = PillActiveText;
                    break;
                case PillTone.Lock:
                    bg = PillLockBg;
                    border = PillLockBorder;
                    text = PillLockText;
                    dot = PillLockText;
                    break;
                case PillTone.Warn:
                    bg = PillWarnBg;
                    border = PillWarnBorder;
                    text = PillWarnText;
                    dot = PillWarnText;
                    break;
                case PillTone.Info:
                    bg = PillInfoBg;
                    border = PillInfoBorder;
                    text = PillInfoText;
                    dot = IceBlue;
                    break;
                case PillTone.Neutral:
                default:
                    bg = CardSurface;
                    border = CardBorder;
                    text = TextSecondary;
                    dot = TextMuted;
                    break;
            }
        }

        public static GraphicsPath CreateRoundedRectPath(Rectangle bounds, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                return path;
            }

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

        public static void FillAndStrokeRoundedRect(
            Graphics g,
            Rectangle bounds,
            int radius,
            Color fillColor,
            Color borderColor,
            float borderWidth)
        {
            if (bounds.Width <= 1 || bounds.Height <= 1)
            {
                return;
            }

            Rectangle drawRect = new Rectangle(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
            using (GraphicsPath path = CreateRoundedRectPath(drawRect, radius))
            using (SolidBrush fillBrush = new SolidBrush(fillColor))
            {
                g.FillPath(fillBrush, path);
                if (borderWidth > 0f && borderColor.A > 0)
                {
                    using (Pen borderPen = new Pen(borderColor, borderWidth))
                    {
                        g.DrawPath(borderPen, path);
                    }
                }
            }
        }

        public static void DrawLeftStripeCard(
            Graphics g,
            Rectangle bounds,
            int radius,
            Color fillColor,
            Color borderColor,
            Color stripeColor,
            int stripeWidth)
        {
            if (bounds.Width <= 1 || bounds.Height <= 1)
            {
                return;
            }

            Rectangle drawRect = new Rectangle(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
            using (GraphicsPath path = CreateRoundedRectPath(drawRect, radius))
            using (SolidBrush fillBrush = new SolidBrush(fillColor))
            {
                g.FillPath(fillBrush, path);

                if (stripeWidth > 0 && stripeColor.A > 0)
                {
                    GraphicsState prev = g.Save();
                    g.SetClip(path, CombineMode.Intersect);
                    using (SolidBrush stripeBrush = new SolidBrush(stripeColor))
                    {
                        g.FillRectangle(stripeBrush, drawRect.Left, drawRect.Top, stripeWidth, drawRect.Height + 1);
                    }
                    g.Restore(prev);
                }

                if (borderColor.A > 0)
                {
                    using (Pen borderPen = new Pen(borderColor, 1f))
                    {
                        g.DrawPath(borderPen, path);
                    }
                }
            }
        }

        public static Size MeasurePillSize(
            Graphics g,
            string text,
            Font font,
            bool showDot,
            int dotDiameter,
            int horizontalPad,
            int minHeight)
        {
            string safeText = text ?? "";
            SizeF textSize = g.MeasureString(safeText, font);
            int dotSpace = showDot ? (dotDiameter + Math.Max(6, dotDiameter)) : 0;
            int width = (int)Math.Ceiling(textSize.Width) + dotSpace + (horizontalPad * 2) + 4;
            int height = Math.Max(minHeight, (int)Math.Ceiling(textSize.Height) + 10);
            return new Size(width, height);
        }

        public static int MeasureSingleLineTextWidth(string text, Font font)
        {
            return MeasureSingleLineTextWidth(text, font, 0f, 0f);
        }

        public static int MeasureSingleLineTextWidth(string text, Font font, Control referenceControl)
        {
            float dpiX = 0f;
            float dpiY = 0f;
            TryGetControlDpi(referenceControl, out dpiX, out dpiY);
            return MeasureSingleLineTextWidth(text, font, dpiX, dpiY);
        }

        public static int MeasureSingleLineTextWidth(string text, Font font, float dpiX, float dpiY)
        {
            if (string.IsNullOrEmpty(text) || font == null)
            {
                return 0;
            }
            using (Bitmap probe = new Bitmap(4, 4))
            {
                if (dpiX > 0f && dpiY > 0f)
                {
                    probe.SetResolution(dpiX, dpiY);
                }
                using (Graphics g = Graphics.FromImage(probe))
                using (StringFormat sf = new StringFormat())
                {
                    g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                    sf.FormatFlags = StringFormatFlags.NoWrap;
                    SizeF measured = g.MeasureString(text, font, int.MaxValue, sf);
                    return (int)Math.Ceiling(measured.Width);
                }
            }
        }

        public static void TryGetControlDpi(Control control, out float dpiX, out float dpiY)
        {
            dpiX = 0f;
            dpiY = 0f;
            if (control == null || control.IsDisposed || !control.IsHandleCreated)
            {
                return;
            }
            try
            {
                using (Graphics g = control.CreateGraphics())
                {
                    if (g.DpiX > 0f && g.DpiY > 0f)
                    {
                        dpiX = g.DpiX;
                        dpiY = g.DpiY;
                    }
                }
            }
            catch
            {
                dpiX = 0f;
                dpiY = 0f;
            }
        }

        public static void DrawPill(
            Graphics g,
            Rectangle bounds,
            Color bgColor,
            Color borderColor,
            Color textColor,
            string text,
            Font font,
            bool showDot,
            Color dotColor,
            bool centerAlign)
        {
            if (bounds.Width <= 2 || bounds.Height <= 2)
            {
                return;
            }

            int radius = bounds.Height / 2;
            FillAndStrokeRoundedRect(g, bounds, radius, bgColor, borderColor, 1f);

            string safeText = text ?? "";
            int dotSize = Math.Max(6, (int)Math.Round(bounds.Height * 0.27f));
            int padX = Math.Max(8, (int)Math.Round(bounds.Height * 0.42f));

            using (SolidBrush textBrush = new SolidBrush(textColor))
            using (StringFormat sf = new StringFormat())
            {
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags = StringFormatFlags.NoWrap;

                if (centerAlign)
                {
                    SizeF measured = g.MeasureString(safeText, font, Math.Max(20, bounds.Width - padX * 2), sf);
                    int dotGap = showDot ? Math.Max(5, dotSize - 1) : 0;
                    float totalContentW = (showDot ? dotSize + dotGap : 0) + measured.Width;
                    float startX = bounds.Left + (bounds.Width - totalContentW) / 2f;
                    if (startX < bounds.Left + padX)
                    {
                        startX = bounds.Left + padX;
                    }

                    if (showDot)
                    {
                        float dotY = bounds.Top + (bounds.Height - dotSize) / 2f;
                        using (SolidBrush dotBrush = new SolidBrush(dotColor))
                        {
                            g.FillEllipse(dotBrush, startX, dotY, dotSize, dotSize);
                        }
                        startX += dotSize + dotGap;
                    }

                    RectangleF textRect = new RectangleF(
                        startX,
                        bounds.Top,
                        Math.Max(10f, bounds.Right - startX - padX + 2f),
                        bounds.Height);
                    sf.Alignment = StringAlignment.Near;
                    g.DrawString(safeText, font, textBrush, textRect, sf);
                }
                else
                {
                    float startX = bounds.Left + padX;
                    if (showDot)
                    {
                        float dotY = bounds.Top + (bounds.Height - dotSize) / 2f;
                        using (SolidBrush dotBrush = new SolidBrush(dotColor))
                        {
                            g.FillEllipse(dotBrush, startX, dotY, dotSize, dotSize);
                        }
                        startX += dotSize + Math.Max(6, dotSize - 1);
                    }

                    RectangleF textRect = new RectangleF(
                        startX,
                        bounds.Top,
                        Math.Max(10f, bounds.Right - startX - padX + 2f),
                        bounds.Height);
                    sf.Alignment = StringAlignment.Near;
                    g.DrawString(safeText, font, textBrush, textRect, sf);
                }
            }
        }
    }

    /// <summary>
    /// Double-buffered owner-drawn rounded card panel with optional 1px hairline border
    /// and left accent stripe (matching ig-card-2 callout cards).
    /// </summary>
    public sealed class RoundedCardPanel : Panel
    {
        private Color _fillColor = ThemeTokens.CardSurface;
        private Color _borderColor = ThemeTokens.CardBorder;
        private Color _accentStripeColor = Color.Empty;
        private int _accentStripeWidth;
        private int _cornerRadius = 12;
        private float _borderWidth = 1f;

        public Color FillColor
        {
            get { return _fillColor; }
            set { _fillColor = value; BackColor = value; Invalidate(); }
        }

        public Color BorderColor
        {
            get { return _borderColor; }
            set { _borderColor = value; Invalidate(); }
        }

        public Color AccentStripeColor
        {
            get { return _accentStripeColor; }
            set { _accentStripeColor = value; Invalidate(); }
        }

        public int AccentStripeWidth
        {
            get { return _accentStripeWidth; }
            set { _accentStripeWidth = Math.Max(0, value); Invalidate(); }
        }

        public int CornerRadius
        {
            get { return _cornerRadius; }
            set { _cornerRadius = Math.Max(0, value); Invalidate(); }
        }

        public float BorderWidth
        {
            get { return _borderWidth; }
            set { _borderWidth = Math.Max(0f, value); Invalidate(); }
        }

        public RoundedCardPanel()
        {
            BackColor = _fillColor;
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color outer = (Parent != null && Parent.BackColor.A > 0) ? Parent.BackColor : ThemeTokens.BgMidnight;
            e.Graphics.Clear(outer);

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rect = new Rectangle(0, 0, Width, Height);
            if (_accentStripeWidth > 0 && _accentStripeColor.A > 0)
            {
                ThemeTokens.DrawLeftStripeCard(
                    e.Graphics,
                    rect,
                    _cornerRadius,
                    _fillColor,
                    _borderColor,
                    _accentStripeColor,
                    _accentStripeWidth);
            }
            else
            {
                ThemeTokens.FillAndStrokeRoundedRect(
                    e.Graphics,
                    rect,
                    _cornerRadius,
                    _fillColor,
                    _borderColor,
                    _borderWidth);
            }
        }
    }

    /// <summary>
    /// Crisp owner-drawn semantic pill badge with optional status dot.
    /// </summary>
    public sealed class PillBadgeControl : Control
    {
        private Color _pillBackColor = ThemeTokens.PillInfoBg;
        private Color _pillBorderColor = ThemeTokens.PillInfoBorder;
        private Color _pillDotColor = ThemeTokens.IceBlue;
        private bool _showDot = true;
        private bool _centerAlign;

        public Color PillBackColor
        {
            get { return _pillBackColor; }
            set { _pillBackColor = value; Invalidate(); }
        }

        public Color PillBorderColor
        {
            get { return _pillBorderColor; }
            set { _pillBorderColor = value; Invalidate(); }
        }

        public Color PillDotColor
        {
            get { return _pillDotColor; }
            set { _pillDotColor = value; Invalidate(); }
        }

        public bool ShowDot
        {
            get { return _showDot; }
            set { _showDot = value; Invalidate(); }
        }

        public bool CenterAlign
        {
            get { return _centerAlign; }
            set { _centerAlign = value; Invalidate(); }
        }

        public PillBadgeControl()
        {
            TabStop = false;
            ForeColor = ThemeTokens.PillInfoText;
            BackColor = ThemeTokens.BgMidnight;
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
        }

        public void ApplyTone(PillTone tone, string text, bool showDot)
        {
            Color bg;
            Color border;
            Color fg;
            Color dot;
            ThemeTokens.GetPillColors(tone, out bg, out border, out fg, out dot);
            _pillBackColor = bg;
            _pillBorderColor = border;
            ForeColor = fg;
            _pillDotColor = dot;
            _showDot = showDot;
            Text = text ?? "";
            Invalidate();
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color outer = (Parent != null && Parent.BackColor.A > 0) ? Parent.BackColor : ThemeTokens.BgMidnight;
            e.Graphics.Clear(outer);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            ThemeTokens.DrawPill(
                g,
                new Rectangle(0, 0, Width, Height),
                _pillBackColor,
                _pillBorderColor,
                ForeColor,
                Text,
                Font,
                _showDot,
                _pillDotColor,
                _centerAlign);
        }
    }

    /// <summary>
    /// Accessible WinForms Button with crisp rounded corners, hairline border,
    /// hover/pressed/disabled feedback, and optional bottom accent indicator for tabs.
    /// </summary>
    public sealed class RoundedButton : Button
    {
        private Color _fillColor = ThemeTokens.SecondaryBtnBg;
        private Color _hoverColor = ThemeTokens.SecondaryBtnHover;
        private Color _borderColor = ThemeTokens.SecondaryBtnBorder;
        private Color _accentBottomColor = Color.Empty;
        private int _accentBottomHeight;
        private int _cornerRadius = 8;
        private float _borderWidth = 1f;
        private bool _isHovered;
        private bool _isPressed;
        private bool _isUnderlineLink;

        public Color FillColor
        {
            get { return _fillColor; }
            set { _fillColor = value; Invalidate(); }
        }

        public Color HoverColor
        {
            get { return _hoverColor; }
            set { _hoverColor = value; Invalidate(); }
        }

        public Color BorderColor
        {
            get { return _borderColor; }
            set { _borderColor = value; Invalidate(); }
        }

        public Color AccentBottomColor
        {
            get { return _accentBottomColor; }
            set { _accentBottomColor = value; Invalidate(); }
        }

        public int AccentBottomHeight
        {
            get { return _accentBottomHeight; }
            set { _accentBottomHeight = Math.Max(0, value); Invalidate(); }
        }

        public int CornerRadius
        {
            get { return _cornerRadius; }
            set { _cornerRadius = Math.Max(0, value); Invalidate(); }
        }

        public float BorderWidth
        {
            get { return _borderWidth; }
            set { _borderWidth = Math.Max(0f, value); Invalidate(); }
        }

        public bool IsUnderlineLink
        {
            get { return _isUnderlineLink; }
            set { _isUnderlineLink = value; Invalidate(); }
        }

        public RoundedButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            ForeColor = ThemeTokens.TextPrimary;
            BackColor = _fillColor;
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _isHovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _isHovered = false;
            _isPressed = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs mevent)
        {
            base.OnMouseDown(mevent);
            if (mevent.Button == MouseButtons.Left)
            {
                _isPressed = true;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs mevent)
        {
            base.OnMouseUp(mevent);
            _isPressed = false;
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            Graphics g = pevent.Graphics;
            Color outer = (Parent != null && Parent.BackColor.A > 0) ? Parent.BackColor : ThemeTokens.BgMidnight;
            g.Clear(outer);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color bg = _fillColor;
            Color fg = ForeColor;
            Color border = _borderColor;

            if (!Enabled)
            {
                bg = ThemeTokens.AdjustBrightness(_fillColor, -6);
                fg = ThemeTokens.TextMuted;
                border = ThemeTokens.CardBorder;
            }
            else if (_isPressed)
            {
                bg = ThemeTokens.AdjustBrightness(_hoverColor, -14);
            }
            else if (_isHovered)
            {
                bg = _hoverColor;
            }

            Rectangle rect = new Rectangle(0, 0, Width, Height);
            if (!_isUnderlineLink || _isHovered)
            {
                ThemeTokens.FillAndStrokeRoundedRect(g, rect, _cornerRadius, bg, _isUnderlineLink ? Color.Empty : border, _isUnderlineLink ? 0f : _borderWidth);
            }

            if (_accentBottomHeight > 0 && _accentBottomColor.A > 0 && Width > 8 && Height > 6)
            {
                Rectangle drawRect = new Rectangle(0, 0, Width - 1, Height - 1);
                using (GraphicsPath clipPath = ThemeTokens.CreateRoundedRectPath(drawRect, _cornerRadius))
                {
                    GraphicsState prev = g.Save();
                    g.SetClip(clipPath, CombineMode.Intersect);
                    int barMargin = Math.Max(14, (int)Math.Round(Width * 0.22));
                    using (SolidBrush barBrush = new SolidBrush(_accentBottomColor))
                    {
                        g.FillRectangle(
                            barBrush,
                            barMargin,
                            Height - _accentBottomHeight - 1,
                            Math.Max(16, Width - barMargin * 2),
                            _accentBottomHeight);
                    }
                    g.Restore(prev);
                }
            }

            if (Focused && Enabled && ShowFocusCues)
            {
                Rectangle focusRect = new Rectangle(2, 2, Math.Max(1, Width - 5), Math.Max(1, Height - 5));
                using (GraphicsPath fp = ThemeTokens.CreateRoundedRectPath(focusRect, Math.Max(2, _cornerRadius - 2)))
                using (Pen fpen = new Pen(ThemeTokens.IceBlueLight, 1f))
                {
                    fpen.DashStyle = DashStyle.Dot;
                    g.DrawPath(fpen, fp);
                }
            }

            using (SolidBrush textBrush = new SolidBrush(fg))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                RectangleF textRect = new RectangleF(4f, 0f, Math.Max(4f, Width - 8f), Height);
                g.DrawString(Text, Font, textBrush, textRect, sf);
            }
        }
    }

    /// <summary>
    /// Lightweight double-buffered collapsible accordion header using BMP arrows
    /// (U+25B8 collapsed, U+25BE expanded; strictly zero non-BMP or U+FE0F)
    /// and an optional right-aligned semantic status badge.
    /// </summary>
    public sealed class CollapsibleHeaderControl : Control
    {
        private bool _isExpanded;
        private bool _isHovered;
        private bool _isPressed;
        private string _badgeText = "";
        private PillTone _badgeTone = PillTone.Neutral;
        private bool _showBadge;
        private int _cornerRadius = 9;

        public event EventHandler ToggleRequested;

        public bool IsExpanded
        {
            get { return _isExpanded; }
            set
            {
                if (_isExpanded != value)
                {
                    _isExpanded = value;
                    Invalidate();
                }
            }
        }

        public int CornerRadius
        {
            get { return _cornerRadius; }
            set { _cornerRadius = Math.Max(0, value); Invalidate(); }
        }

        public string BadgeText
        {
            get { return _badgeText; }
        }

        public CollapsibleHeaderControl()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.Selectable,
                true);
            Cursor = Cursors.Hand;
            TabStop = true;
            ForeColor = ThemeTokens.TextPrimary;
            BackColor = ThemeTokens.CardSurface;
        }

        public void SetBadge(PillTone tone, string text)
        {
            _badgeTone = tone;
            _badgeText = text ?? "";
            _showBadge = !string.IsNullOrEmpty(_badgeText);
            Invalidate();
        }

        public void ClearBadge()
        {
            if (_showBadge || !string.IsNullOrEmpty(_badgeText))
            {
                _showBadge = false;
                _badgeText = "";
                Invalidate();
            }
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _isHovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _isHovered = false;
            _isPressed = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                _isPressed = true;
                Focus();
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            bool wasPressed = _isPressed;
            _isPressed = false;
            Invalidate();
            if (wasPressed && e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location))
            {
                RaiseToggle();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                RaiseToggle();
                e.Handled = true;
            }
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        private void RaiseToggle()
        {
            EventHandler handler = ToggleRequested;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color outer = (Parent != null && Parent.BackColor.A > 0) ? Parent.BackColor : ThemeTokens.BgMidnight;
            e.Graphics.Clear(outer);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color bg = _isExpanded
                ? (_isHovered ? ThemeTokens.SecondaryBtnHover : ThemeTokens.CardElevated)
                : (_isHovered ? ThemeTokens.CardElevated : ThemeTokens.CardSurface);
            if (_isPressed)
            {
                bg = ThemeTokens.AdjustBrightness(bg, -8);
            }
            Color border = (_isExpanded || _isHovered) ? ThemeTokens.CardBorderAccent : ThemeTokens.CardBorder;
            int radius = Math.Max(4, _cornerRadius);

            ThemeTokens.FillAndStrokeRoundedRect(g, new Rectangle(0, 0, Width, Height), radius, bg, border, 1f);

            if (Focused && Enabled && ShowFocusCues)
            {
                Rectangle focusRect = new Rectangle(2, 2, Math.Max(1, Width - 5), Math.Max(1, Height - 5));
                using (GraphicsPath fp = ThemeTokens.CreateRoundedRectPath(focusRect, Math.Max(2, radius - 2)))
                using (Pen fpen = new Pen(ThemeTokens.IceBlueLight, 1f))
                {
                    fpen.DashStyle = DashStyle.Dot;
                    g.DrawPath(fpen, fp);
                }
            }

            int padX = Math.Max(10, (int)Math.Round(Height * 0.36f));
            int badgeRightPad = padX;
            int rightLimit = Width - padX;

            if (_showBadge && !string.IsNullOrEmpty(_badgeText))
            {
                float badgeFontSize = Math.Max(6.5f, Font.Size * 0.86f);
                using (Font badgeFont = new Font(ThemeTokens.UiFontFamily, badgeFontSize, FontStyle.Bold, Font.Unit))
                {
                    int pillMinH = Math.Max(18, Math.Min(Height - 10, (int)Math.Round(Height * 0.62f)));
                    Size pillSize = ThemeTokens.MeasurePillSize(g, _badgeText, badgeFont, false, 0, Math.Max(7, (int)Math.Round(pillMinH * 0.36f)), pillMinH);
                    int pillW = Math.Min(pillSize.Width, Math.Max(60, Width / 2));
                    Rectangle pillRect = new Rectangle(
                        Width - badgeRightPad - pillW,
                        (Height - pillSize.Height) / 2,
                        pillW,
                        pillSize.Height);
                    Color pBg;
                    Color pBorder;
                    Color pText;
                    Color pDot;
                    ThemeTokens.GetPillColors(_badgeTone, out pBg, out pBorder, out pText, out pDot);
                    ThemeTokens.DrawPill(g, pillRect, pBg, pBorder, pText, _badgeText, badgeFont, false, pDot, true);
                    rightLimit = pillRect.Left - 8;
                }
            }

            string arrow = _isExpanded ? "\u25BE" : "\u25B8";
            Color arrowColor = _isExpanded ? ThemeTokens.IceBlueLight : ThemeTokens.TextSecondary;
            Color textColor = Enabled ? ForeColor : ThemeTokens.TextMuted;

            float arrowWidth = Math.Max(14f, Font.Size * 1.45f);
            RectangleF arrowRect = new RectangleF(padX, 0f, arrowWidth, Height);
            RectangleF titleRect = new RectangleF(
                padX + arrowWidth + 2f,
                0f,
                Math.Max(20f, rightLimit - (padX + arrowWidth + 2f)),
                Height);

            using (SolidBrush arrowBrush = new SolidBrush(arrowColor))
            using (SolidBrush textBrush = new SolidBrush(textColor))
            using (StringFormat sfArrow = new StringFormat())
            using (StringFormat sfTitle = new StringFormat())
            {
                sfArrow.Alignment = StringAlignment.Center;
                sfArrow.LineAlignment = StringAlignment.Center;
                sfArrow.FormatFlags = StringFormatFlags.NoWrap;

                sfTitle.Alignment = StringAlignment.Near;
                sfTitle.LineAlignment = StringAlignment.Center;
                sfTitle.Trimming = StringTrimming.EllipsisCharacter;
                sfTitle.FormatFlags = StringFormatFlags.NoWrap;

                g.DrawString(arrow, Font, arrowBrush, arrowRect, sfArrow);
                g.DrawString(Text ?? "", Font, textBrush, titleRect, sfTitle);
            }
        }
    }

    /// <summary>
    /// Owner-drawn daily health HP gauge bar displaying title, reminder/completion counts,
    /// rounded progress track with 5-tier color/full-gradient fill, monospace percentage,
    /// and dynamic encouragement message aligned with DailyHealthStats.
    /// </summary>
    public sealed class HealthBarControl : Control
    {
        private string _titleText = "";
        private int _hp = AppSettings.DefaultHealthHp;
        private int _remindedCount;
        private int _completedCount;
        private bool _isSedentary;

        public string TitleText
        {
            get { return _titleText; }
            set { _titleText = value ?? ""; Invalidate(); }
        }

        public int Hp
        {
            get { return _hp; }
        }

        public int RemindedCount
        {
            get { return _remindedCount; }
        }

        public int CompletedCount
        {
            get { return _completedCount; }
        }

        public bool IsSedentary
        {
            get { return _isSedentary; }
        }

        internal string CurrentTierMessageInternal
        {
            get { return DailyHealthStats.GetTierColorAndMessage(_hp, _remindedCount, _isSedentary).Message; }
        }

        public HealthBarControl()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
            TabStop = false;
            ForeColor = ThemeTokens.TextPrimary;
            BackColor = ThemeTokens.CardSurface;
        }

        public void ApplyStats(int hp, int remindedCount, int completedCount, bool isSedentary)
        {
            int clampedHp = Math.Max(AppSettings.MinHealthHp, Math.Min(AppSettings.MaxHealthHp, hp));
            int safeRem = remindedCount < 0 ? 0 : remindedCount;
            int safeComp = completedCount < 0 ? 0 : completedCount;

            if (_hp != clampedHp
                || _remindedCount != safeRem
                || _completedCount != safeComp
                || _isSedentary != isSedentary)
            {
                _hp = clampedHp;
                _remindedCount = safeRem;
                _completedCount = safeComp;
                _isSedentary = isSedentary;
                Invalidate();
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color outer = (Parent != null && Parent.BackColor.A > 0) ? Parent.BackColor : ThemeTokens.CardSurface;
            e.Graphics.Clear(outer);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            HealthTierInfo tier = DailyHealthStats.GetTierColorAndMessage(_hp, _remindedCount, _isSedentary);
            Color primaryColor = ParseHexOrFallback(tier.ColorHex, ThemeTokens.IceBlue);
            Color endColor = ParseHexOrFallback(tier.GradientEndHex, primaryColor);
            bool isGradient = (tier.Tier == HealthHpTier.Perfect);

            int padX = 2;
            int innerW = Math.Max(60, Width - (padX * 2));
            int row1H = Math.Max(14, (int)Math.Round(Height * 0.36f));
            int trackH = Math.Max(8, (int)Math.Round(Height * 0.21f));
            int trackY = row1H + Math.Max(2, (int)Math.Round(Height * 0.04f));
            int msgY = trackY + trackH + Math.Max(2, (int)Math.Round(Height * 0.04f));
            int msgH = Math.Max(12, Height - msgY);

            float titleSize = Math.Max(6.5f, Font.Size);
            float statsSize = Math.Max(6.0f, Font.Size * 0.88f);
            float pctSize = Math.Max(6.5f, Font.Size * 1.02f);
            float msgSize = Math.Max(6.0f, Font.Size * 0.90f);

            string summaryText = DailyHealthStats.FormatDailySummaryText(_remindedCount, _completedCount);
            string pctText = _hp.ToString() + "%";

            using (Font titleFont = new Font(ThemeTokens.UiFontFamily, titleSize, FontStyle.Bold, Font.Unit))
            using (Font statsFont = new Font(ThemeTokens.UiFontFamily, statsSize, FontStyle.Regular, Font.Unit))
            using (Font pctFont = new Font(ThemeTokens.MonoFontFamily, pctSize, FontStyle.Bold, Font.Unit))
            using (Font msgFont = new Font(ThemeTokens.UiFontFamily, msgSize, FontStyle.Bold, Font.Unit))
            using (SolidBrush titleBrush = new SolidBrush(ThemeTokens.TextPrimary))
            using (SolidBrush statsBrush = new SolidBrush(ThemeTokens.TextSecondary))
            using (SolidBrush pctBrush = new SolidBrush(isGradient ? ThemeTokens.HpFullEnd : primaryColor))
            using (SolidBrush msgBrush = new SolidBrush(isGradient ? ThemeTokens.HpFullEnd : primaryColor))
            using (StringFormat leftSf = new StringFormat())
            using (StringFormat rightSf = new StringFormat())
            {
                leftSf.Alignment = StringAlignment.Near;
                leftSf.LineAlignment = StringAlignment.Center;
                leftSf.Trimming = StringTrimming.EllipsisCharacter;
                leftSf.FormatFlags = StringFormatFlags.NoWrap;

                rightSf.Alignment = StringAlignment.Far;
                rightSf.LineAlignment = StringAlignment.Center;
                rightSf.FormatFlags = StringFormatFlags.NoWrap;

                int pctColW = Math.Max(42, (int)Math.Ceiling(g.MeasureString("100%", pctFont).Width) + 4);
                int titleColW = (int)Math.Ceiling(g.MeasureString(_titleText, titleFont).Width) + 8;

                RectangleF titleRect = new RectangleF(padX, 0f, Math.Min(innerW - pctColW - 10, titleColW), row1H);
                RectangleF pctRect = new RectangleF(Width - padX - pctColW, 0f, pctColW, row1H);
                float statsLeft = titleRect.Right + 4f;
                float statsW = Math.Max(0f, pctRect.Left - statsLeft - 4f);
                RectangleF statsRect = new RectangleF(statsLeft, 0f, statsW, row1H);

                g.DrawString(_titleText, titleFont, titleBrush, titleRect, leftSf);
                if (statsW > 20f)
                {
                    g.DrawString(summaryText, statsFont, statsBrush, statsRect, leftSf);
                }
                g.DrawString(pctText, pctFont, pctBrush, pctRect, rightSf);

                // Rounded HP track
                Rectangle trackRect = new Rectangle(padX, trackY, innerW, trackH);
                int trackRadius = Math.Max(3, trackH / 2);
                ThemeTokens.FillAndStrokeRoundedRect(g, trackRect, trackRadius, ThemeTokens.InputSurface, ThemeTokens.CardBorder, 1f);

                if (_hp > 0 && innerW > 4 && trackH > 4)
                {
                    int maxFillW = innerW - 2;
                    int fillW = (int)Math.Round(maxFillW * (_hp / 100.0));
                    if (fillW < Math.Min(trackH, maxFillW))
                    {
                        fillW = Math.Min(trackH, maxFillW);
                    }
                    Rectangle fillRect = new Rectangle(trackRect.Left + 1, trackRect.Top + 1, fillW, trackH - 2);
                    int fillRadius = Math.Max(2, (trackH - 2) / 2);
                    using (GraphicsPath fillPath = ThemeTokens.CreateRoundedRectPath(fillRect, fillRadius))
                    {
                        if (isGradient && fillRect.Width > 2)
                        {
                            using (LinearGradientBrush grad = new LinearGradientBrush(
                                fillRect,
                                primaryColor,
                                endColor,
                                LinearGradientMode.Horizontal))
                            {
                                g.FillPath(grad, fillPath);
                            }
                        }
                        else
                        {
                            using (SolidBrush fillBrush = new SolidBrush(primaryColor))
                            {
                                g.FillPath(fillBrush, fillPath);
                            }
                        }
                    }
                }

                // Encouragement message
                RectangleF msgRect = new RectangleF(padX, msgY, innerW, msgH);
                g.DrawString(tier.Message, msgFont, msgBrush, msgRect, leftSf);
            }
        }

        private static Color ParseHexOrFallback(string hex, Color fallback)
        {
            if (string.IsNullOrEmpty(hex))
            {
                return fallback;
            }
            try
            {
                return ColorTranslator.FromHtml(hex);
            }
            catch
            {
                return fallback;
            }
        }
    }

    /// <summary>
    /// Lightweight owner-drawn text control using GDI+ Graphics.DrawString with
    /// ClearTypeGridFit to eliminate Win32 GDI DrawText glyph-overlap bugs on
    /// Microsoft JhengHei UI mixed CJK/ASCII text at high DPI (e.g. 125% fractional pt).
    /// Supports deterministic wrapping height measurement for dynamic reflow.
    /// Strict C# 5.0 syntax, zero third-party dependencies.
    /// </summary>
    public sealed class WrappedTextLabel : Control
    {
        private ContentAlignment _textAlign = ContentAlignment.TopLeft;
        private bool _singleLine;
        private bool _wordWrap = true;
        private bool _autoEllipsis;
        private Color _surfaceColor = Color.Empty;

        public ContentAlignment TextAlign
        {
            get { return _textAlign; }
            set { _textAlign = value; Invalidate(); }
        }

        public bool SingleLine
        {
            get { return _singleLine; }
            set { _singleLine = value; Invalidate(); }
        }

        public bool WordWrap
        {
            get { return _wordWrap; }
            set { _wordWrap = value; Invalidate(); }
        }

        public bool AutoEllipsis
        {
            get { return _autoEllipsis; }
            set { _autoEllipsis = value; Invalidate(); }
        }

        public Color SurfaceColor
        {
            get { return _surfaceColor; }
            set
            {
                _surfaceColor = value;
                if (value.A > 0)
                {
                    BackColor = value;
                }
                Invalidate();
            }
        }

        public WrappedTextLabel()
        {
            TabStop = false;
            ForeColor = ThemeTokens.TextPrimary;
            BackColor = ThemeTokens.CardSurface;
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
        }

        public int MeasureRequiredHeight(int availableWidth)
        {
            float dpiX = 0f;
            float dpiY = 0f;
            ThemeTokens.TryGetControlDpi(this, out dpiX, out dpiY);
            if (dpiX <= 0f || dpiY <= 0f)
            {
                Form host = FindForm();
                ThemeTokens.TryGetControlDpi(host, out dpiX, out dpiY);
            }
            return MeasureRequiredHeight(availableWidth, dpiX, dpiY);
        }

        public int MeasureRequiredHeight(int availableWidth, float dpiX, float dpiY)
        {
            string safeText = Text ?? "";
            Font font = Font;
            if (font == null)
            {
                return 16;
            }

            int width = Math.Max(8, availableWidth);
            using (Bitmap probe = new Bitmap(4, 4))
            {
                if (dpiX > 0f && dpiY > 0f)
                {
                    probe.SetResolution(dpiX, dpiY);
                }
                using (Graphics g = Graphics.FromImage(probe))
                using (StringFormat sf = BuildStringFormat())
                {
                    g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                    string sample = safeText.Length > 0 ? safeText : "Ag";
                    SizeF measured;
                    if (_singleLine || !_wordWrap)
                    {
                        measured = g.MeasureString(sample, font, int.MaxValue, sf);
                    }
                    else
                    {
                        measured = g.MeasureString(sample, font, width, sf);
                    }
                    float effectiveDpiY = (dpiY > 0f) ? dpiY : g.DpiY;
                    int fontPx = (int)Math.Ceiling(font.GetHeight(effectiveDpiY));
                    int minSingle = Math.Max(12, fontPx + 3);
                    int computed = (int)Math.Ceiling(measured.Height) + 3;
                    return Math.Max(minSingle, computed);
                }
            }
        }

        public int MeasureNaturalSingleLineWidth()
        {
            return ThemeTokens.MeasureSingleLineTextWidth(Text ?? "", Font, this);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            Invalidate();
        }

        protected override void OnForeColorChanged(EventArgs e)
        {
            base.OnForeColorChanged(e);
            Invalidate();
        }

        private StringFormat BuildStringFormat()
        {
            StringFormat sf = new StringFormat();
            if (_textAlign == ContentAlignment.TopCenter
                || _textAlign == ContentAlignment.MiddleCenter
                || _textAlign == ContentAlignment.BottomCenter)
            {
                sf.Alignment = StringAlignment.Center;
            }
            else if (_textAlign == ContentAlignment.TopRight
                || _textAlign == ContentAlignment.MiddleRight
                || _textAlign == ContentAlignment.BottomRight)
            {
                sf.Alignment = StringAlignment.Far;
            }
            else
            {
                sf.Alignment = StringAlignment.Near;
            }

            if (_textAlign == ContentAlignment.MiddleLeft
                || _textAlign == ContentAlignment.MiddleCenter
                || _textAlign == ContentAlignment.MiddleRight)
            {
                sf.LineAlignment = StringAlignment.Center;
            }
            else if (_textAlign == ContentAlignment.BottomLeft
                || _textAlign == ContentAlignment.BottomCenter
                || _textAlign == ContentAlignment.BottomRight)
            {
                sf.LineAlignment = StringAlignment.Far;
            }
            else
            {
                sf.LineAlignment = StringAlignment.Near;
            }

            if (_singleLine)
            {
                sf.FormatFlags = StringFormatFlags.NoWrap;
                sf.Trimming = _autoEllipsis ? StringTrimming.EllipsisCharacter : StringTrimming.None;
            }
            else if (!_wordWrap)
            {
                sf.FormatFlags = StringFormatFlags.NoWrap;
                sf.Trimming = _autoEllipsis ? StringTrimming.EllipsisCharacter : StringTrimming.None;
            }
            else
            {
                sf.Trimming = _autoEllipsis ? StringTrimming.EllipsisWord : StringTrimming.None;
            }
            return sf;
        }

        private Color ResolveBackgroundColor()
        {
            if (_surfaceColor.A > 0)
            {
                return _surfaceColor;
            }
            if (BackColor.A > 0)
            {
                return BackColor;
            }
            if (Parent != null && Parent.BackColor.A > 0)
            {
                return Parent.BackColor;
            }
            return ThemeTokens.CardSurface;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(ResolveBackgroundColor());
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(ResolveBackgroundColor());
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            string safeText = Text ?? "";
            if (safeText.Length == 0 || Font == null || Width <= 0 || Height <= 0)
            {
                return;
            }

            Color fg = Enabled ? ForeColor : ThemeTokens.TextMuted;
            using (SolidBrush brush = new SolidBrush(fg))
            using (StringFormat sf = BuildStringFormat())
            {
                RectangleF rect = new RectangleF(0f, 0f, Width, Height);
                g.DrawString(safeText, Font, brush, rect, sf);
            }
        }
    }
}

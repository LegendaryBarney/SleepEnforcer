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
}

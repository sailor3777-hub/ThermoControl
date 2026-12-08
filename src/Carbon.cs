// Carbon GUI controls for WinForms (GDI+): carbon plates with Torx screws, LED aluminium keys, dark screens.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ThermoControl
{
    public static class Theme
    {
        public static readonly Color CarbonDark = Color.FromArgb(10, 11, 12);
        public static readonly Color CarbonFiber = Color.FromArgb(32, 35, 39);
        public static readonly Color CarbonShine = Color.FromArgb(42, 46, 50);
        public static readonly Color AluTop = Color.FromArgb(94, 100, 106);
        public static readonly Color AluMid = Color.FromArgb(60, 65, 70);
        public static readonly Color AluBottom = Color.FromArgb(42, 46, 50);
        public static readonly Color BevelLight = Color.FromArgb(174, 181, 188);
        public static readonly Color BevelDark = Color.FromArgb(18, 20, 22);
        public static readonly Color Led = Color.FromArgb(25, 240, 216);
        public static readonly Color LedOff = Color.FromArgb(128, 156, 153);
        public static readonly Color LedRed = Color.FromArgb(255, 42, 42);
        public static readonly Color ScreenBack = Color.FromArgb(6, 18, 13);
        public static readonly Color ScreenGrid = Color.FromArgb(18, 49, 36);
        public static readonly Color ScreenText = Color.FromArgb(141, 255, 196);
        public static readonly Color ScreenDim = Color.FromArgb(78, 156, 120);
        public static readonly Color Warning = Color.FromArgb(255, 176, 32);
        public static readonly Color Engraving = Color.FromArgb(138, 144, 150);
        public static readonly Color Label = Color.FromArgb(196, 202, 208);

        static Bitmap weave;
        static Font digits;

        public static Font Digits { get { return digits ?? (digits = new Font("Consolas", 9f)); } }

        /// <summary>2x2 twill tile, generated once.</summary>
        public static Bitmap Weave
        {
            get
            {
                if (weave != null) return weave;
                const int c = 6;
                weave = new Bitmap(c * 4, c * 4);
                using (Graphics g = Graphics.FromImage(weave))
                {
                    g.Clear(CarbonDark);
                    for (int i = 0; i < 4; i++)
                        for (int j = 0; j < 4; j++)
                        {
                            bool horizontal = (i + j) % 4 < 2;
                            Rectangle r = new Rectangle(i * c, j * c, c, c);
                            using (LinearGradientBrush b = new LinearGradientBrush(r, CarbonDark, CarbonDark,
                                horizontal ? LinearGradientMode.Vertical : LinearGradientMode.Horizontal))
                            {
                                ColorBlend blend = new ColorBlend();
                                blend.Colors = new Color[] { CarbonDark, horizontal ? CarbonShine : CarbonFiber, CarbonDark };
                                blend.Positions = new float[] { 0f, 0.5f, 1f };
                                b.InterpolationColors = blend;
                                g.FillRectangle(b, r);
                            }
                        }
                }
                return weave;
            }
        }

        /// <summary>Paints what lies behind a control: the plate's weave, aligned, or the parent's solid colour.</summary>
        public static void PaintBehind(Control c, Graphics g)
        {
            if (c.Parent is CarbonPanel || c.Parent is CarbonForm || c.Parent is CarbonPanelHost)
            {
                using (TextureBrush b = new TextureBrush(Weave))
                {
                    b.TranslateTransform(-c.Left, -c.Top);
                    g.FillRectangle(b, c.ClientRectangle);
                }
                if (c.Parent is CarbonPanel) Lacquer(g, new Rectangle(-c.Left, -c.Top, c.Parent.Width, c.Parent.Height), c.ClientRectangle);
            }
            else g.Clear(c.Parent == null ? CarbonDark : c.Parent.BackColor);
        }

        /// <summary>Soft diagonal reflection across a plate; "area" is the whole plate, "clip" the part to paint.</summary>
        public static void Lacquer(Graphics g, Rectangle area, Rectangle clip)
        {
            if (area.Width <= 0 || area.Height <= 0) return;
            using (LinearGradientBrush b = new LinearGradientBrush(area, Color.FromArgb(26, Color.White), Color.FromArgb(0, Color.White), 60f))
                g.FillRectangle(b, Rectangle.Intersect(area, clip));
        }

        public static GraphicsPath Rounded(RectangleF r, float radius)
        {
            float d = radius * 2;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>Black Torx screw: round head with a six-lobed recess.</summary>
        public static void Torx(Graphics g, float cx, float cy, float radius, float angle)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF head = new RectangleF(cx - radius, cy - radius, radius * 2, radius * 2);
            using (SolidBrush shadow = new SolidBrush(Color.FromArgb(150, 0, 0, 0)))
                g.FillEllipse(shadow, head.X, head.Y + radius * 0.25f, head.Width, head.Height);
            using (LinearGradientBrush b = new LinearGradientBrush(RectangleF.Inflate(head, 1, 1),
                Color.FromArgb(78, 82, 88), Color.FromArgb(8, 9, 10), LinearGradientMode.Vertical))
                g.FillEllipse(b, head);
            using (Pen rim = new Pen(Color.FromArgb(90, 190, 196, 204), 1f))
                g.DrawArc(rim, head, 200, 140);

            PointF[] star = new PointF[48];
            for (int i = 0; i < star.Length; i++)
            {
                double t = i * 2 * Math.PI / star.Length;
                double r = radius * 0.62 * (0.80 + 0.20 * Math.Cos(6 * t));
                star[i] = new PointF(cx + (float)(r * Math.Cos(t + angle)), cy + (float)(r * Math.Sin(t + angle)));
            }
            using (SolidBrush b = new SolidBrush(Color.Black)) g.FillPolygon(b, star);
            using (Pen p = new Pen(Color.FromArgb(70, 160, 166, 174), 0.7f)) g.DrawPolygon(p, star);
        }

        /// <summary>Glowing outline: wide faint strokes under a thin bright one.</summary>
        public static void Glow(Graphics g, GraphicsPath path, Color color, float strength, float scale)
        {
            float[] widths = new float[] { 7f, 4.5f, 2.8f };
            int[] alphas = new int[] { 22, 45, 80 };
            for (int i = 0; i < widths.Length; i++)
                using (Pen p = new Pen(Color.FromArgb(Math.Min(255, (int)(alphas[i] * strength)), color), widths[i] * scale))
                {
                    p.LineJoin = LineJoin.Round;
                    g.DrawPath(p, path);
                }
        }

        /// <summary>Anodized, brushed aluminium body.</summary>
        public static void Aluminium(Graphics g, GraphicsPath path, RectangleF body)
        {
            using (LinearGradientBrush b = new LinearGradientBrush(RectangleF.Inflate(body, 1, 1), AluTop, AluBottom, LinearGradientMode.Vertical))
            {
                ColorBlend blend = new ColorBlend();
                blend.Colors = new Color[] { AluTop, AluMid, AluBottom };
                blend.Positions = new float[] { 0f, 0.45f, 1f };
                b.InterpolationColors = blend;
                g.FillPath(b, path);
            }
            GraphicsState state = g.Save();
            g.SetClip(path, CombineMode.Intersect);
            Random rnd = new Random(7);
            for (float y = body.Top; y < body.Bottom; y += 2f)
                using (Pen p = new Pen(Color.FromArgb(rnd.Next(4, 22), Color.White)))
                    g.DrawLine(p, body.Left, y, body.Right, y);
            g.Restore(state);
        }

        /// <summary>Round indicator lamp.</summary>
        public static void Lamp(Graphics g, float cx, float cy, float r, bool on, Color color)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (on)
                using (SolidBrush halo = new SolidBrush(Color.FromArgb(60, color)))
                    g.FillEllipse(halo, cx - r * 2, cy - r * 2, r * 4, r * 4);
            using (SolidBrush b = new SolidBrush(on ? color : Color.FromArgb(24, 34, 33)))
                g.FillEllipse(b, cx - r, cy - r, r * 2, r * 2);
            if (!on) using (Pen rim = new Pen(Color.FromArgb(150, LedOff))) g.DrawEllipse(rim, cx - r, cy - r, r * 2, r * 2);
        }

        /// <summary>Sunken dark display: background, faint scanlines, glass reflection, bevel.</summary>
        public static void Screen(Graphics g, Rectangle r)
        {
            if (r.Width < 4 || r.Height < 4) return;
            using (SolidBrush b = new SolidBrush(ScreenBack)) g.FillRectangle(b, r);
            using (Pen line = new Pen(Color.FromArgb(40, ScreenGrid)))
                for (int y = r.Top + 2; y < r.Bottom; y += 3) g.DrawLine(line, r.Left, y, r.Right, y);
            Rectangle glass = new Rectangle(r.X, r.Y, r.Width, Math.Max(2, Math.Min(28, r.Height / 3)));
            using (LinearGradientBrush b = new LinearGradientBrush(glass, Color.FromArgb(18, Color.White),
                Color.FromArgb(0, Color.White), LinearGradientMode.Vertical))
                g.FillRectangle(b, glass);
            Bezel(g, r);
        }

        public static void Bezel(Graphics g, Rectangle r)
        {
            using (Pen dark = new Pen(Color.Black))
            using (Pen light = new Pen(Color.FromArgb(80, BevelLight)))
            {
                g.DrawLine(dark, r.Left, r.Top, r.Right - 1, r.Top);
                g.DrawLine(dark, r.Left, r.Top, r.Left, r.Bottom - 1);
                g.DrawLine(light, r.Left, r.Bottom - 1, r.Right - 1, r.Bottom - 1);
                g.DrawLine(light, r.Right - 1, r.Top, r.Right - 1, r.Bottom - 1);
            }
        }

        // ---- Windows parts that cannot be painted: title bar and native scrollbars

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr window, string app, string idList);

        public static void DarkTitle(Form f)
        {
            int[][] settings = { new int[] { 20, 1 }, new int[] { 35, 0x000C0B0A }, new int[] { 36, 0x0096908A }, new int[] { 34, 0x00322E2A } };
            foreach (int[] s in settings)
            {
                int value = s[1];
                try { DwmSetWindowAttribute(f.Handle, s[0], ref value, 4); } catch { }
            }
        }

        public static void DarkScrollbars(Control c)
        {
            if (c.IsHandleCreated) SetWindowTheme(c.Handle, "DarkMode_Explorer", null);
            c.HandleCreated += delegate { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); };
        }

        public static ContextMenuStrip Menu()
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Renderer = new DarkRenderer();
            m.ShowImageMargin = false;
            m.BackColor = ScreenBack;
            m.ForeColor = ScreenText;
            return m;
        }

        public static ToolTip Tips()
        {
            ToolTip t = new ToolTip();
            t.OwnerDraw = true;
            t.BackColor = ScreenBack;
            t.ForeColor = ScreenText;
            t.Draw += delegate(object s, DrawToolTipEventArgs e)
            {
                using (SolidBrush b = new SolidBrush(ScreenBack)) e.Graphics.FillRectangle(b, e.Bounds);
                using (Pen p = new Pen(ScreenDim)) e.Graphics.DrawRectangle(p, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
                TextRenderer.DrawText(e.Graphics, e.ToolTipText, e.Font, e.Bounds, ScreenText,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            };
            return t;
        }

        sealed class DarkRenderer : ToolStripRenderer
        {
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                using (SolidBrush b = new SolidBrush(ScreenBack)) e.Graphics.FillRectangle(b, e.AffectedBounds);
            }
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                using (Pen p = new Pen(ScreenDim)) e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            }
            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                if (!e.Item.Selected) return;
                using (SolidBrush b = new SolidBrush(ScreenGrid)) e.Graphics.FillRectangle(b, 2, 0, e.Item.Width - 4, e.Item.Height);
            }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = ScreenText;
                base.OnRenderItemText(e);
            }
            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                using (Pen p = new Pen(ScreenGrid)) e.Graphics.DrawLine(p, 6, e.Item.Height / 2, e.Item.Width - 6, e.Item.Height / 2);
            }
        }
    }

    /// <summary>Window with a carbon body and a dark title bar.</summary>
    public class CarbonForm : Form
    {
        public CarbonForm()
        {
            BackColor = Theme.CarbonDark;
            ForeColor = Theme.Label;
            BackgroundImage = Theme.Weave;
            BackgroundImageLayout = ImageLayout.Tile;
            DoubleBuffered = true;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkTitle(this);
        }

        /// <summary>Dark replacement for a yes/no warning box; "No" is the default.</summary>
        public static bool Confirm(Form owner, string text, float scale)
        {
            using (CarbonForm f = new CarbonForm())
            {
                f.Text = "ThermoControl";
                f.Font = owner.Font;
                f.AutoScaleMode = AutoScaleMode.None;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MaximizeBox = false;
                f.MinimizeBox = false;
                f.ShowInTaskbar = false;
                f.StartPosition = FormStartPosition.CenterParent;
                f.ClientSize = new Size((int)(380 * scale), (int)(190 * scale));

                CarbonPanel plate = new CarbonPanel();
                plate.SetBounds((int)(8 * scale), (int)(8 * scale), (int)(364 * scale), (int)(130 * scale));
                Label l = new Label();
                l.BackColor = Color.Transparent;
                l.ForeColor = Theme.Warning;
                l.Text = text;
                l.SetBounds((int)(20 * scale), (int)(22 * scale), (int)(324 * scale), (int)(90 * scale));
                plate.Controls.Add(l);

                LedButton yes = new LedButton(), no = new LedButton();
                yes.Text = "Yes"; yes.DialogResult = DialogResult.Yes;
                no.Text = "No"; no.DialogResult = DialogResult.No;
                yes.SetBounds((int)(160 * scale), (int)(146 * scale), (int)(104 * scale), (int)(36 * scale));
                no.SetBounds((int)(268 * scale), (int)(146 * scale), (int)(104 * scale), (int)(36 * scale));
                f.Controls.AddRange(new Control[] { plate, no, yes });
                f.AcceptButton = no;
                f.CancelButton = no;
                return f.ShowDialog(owner) == DialogResult.Yes;
            }
        }
    }

    /// <summary>Layout helper that shows the carbon behind it.</summary>
    public sealed class CarbonPanelHost : Panel
    {
        public CarbonPanelHost()
        {
            DoubleBuffered = true;
            BackColor = Color.Transparent;
        }
    }

    /// <summary>Carbon plate with a bevel and four Torx screws.</summary>
    public class CarbonPanel : Panel
    {
        public CarbonPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.CarbonDark;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            float s = g.DpiX / 96f;
            using (TextureBrush b = new TextureBrush(Theme.Weave)) g.FillRectangle(b, ClientRectangle);
            Theme.Lacquer(g, ClientRectangle, ClientRectangle);
            using (Pen light = new Pen(Color.FromArgb(70, Theme.BevelLight)))
            using (Pen dark = new Pen(Color.Black, 2f))
            {
                g.DrawLine(light, 0, 0, Width - 1, 0);
                g.DrawLine(light, 0, 0, 0, Height - 1);
                g.DrawLine(dark, 0, Height - 1, Width, Height - 1);
                g.DrawLine(dark, Width - 1, 0, Width - 1, Height);
            }
            float m = 11 * s, r = 5.5f * s;
            Theme.Torx(g, m, m, r, 0.15f);
            Theme.Torx(g, Width - m, m, r, 0.55f);
            Theme.Torx(g, m, Height - m, r, 0.80f);
            Theme.Torx(g, Width - m, Height - m, r, 0.35f);
            base.OnPaint(e);
        }
    }

    /// <summary>Anodized aluminium button with turquoise LED legend and a red flash on click.</summary>
    [DefaultEvent("Click")]
    public class LedButton : Button
    {
        readonly Timer flash = new Timer();
        bool hover, down, lit;

        public LedButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Font = new Font("Bahnschrift", 8.5f, FontStyle.Bold);
            flash.Interval = 180;
            flash.Tick += delegate { flash.Stop(); lit = false; Invalidate(); };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) flash.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnClick(EventArgs e)
        {
            lit = true;
            flash.Stop();
            flash.Start();
            Invalidate();
            Update();   // show red before a slow handler runs
            base.OnClick(e);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            float s = g.DpiX / 96f;
            Theme.PaintBehind(this, g);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            bool red = down || lit;
            Color led = !Enabled ? Theme.LedOff : red ? Theme.LedRed : Theme.Led;
            float strength = !Enabled ? 0f : red || hover || Focused ? 1.7f : 1f;
            float press = down ? s : 0f;
            RectangleF body = new RectangleF(4 * s, 4 * s + press, Width - 8 * s, Height - 8 * s);

            using (GraphicsPath path = Theme.Rounded(body, 5 * s))
            {
                Theme.Aluminium(g, path, body);
                Theme.Glow(g, path, led, strength, s);
                using (Pen p = new Pen(led, 1.4f * s)) g.DrawPath(p, path);
            }

            using (GraphicsPath legend = new GraphicsPath())
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                legend.AddString(Text.ToUpperInvariant(), Font.FontFamily, (int)Font.Style,
                    Font.SizeInPoints * g.DpiY / 72f, body, sf);
                Theme.Glow(g, legend, led, strength * 0.5f, s * 0.6f);
                using (SolidBrush b = new SolidBrush(led)) g.FillPath(b, legend);
            }
        }
    }

    /// <summary>Check box: small aluminium key with a lamp.</summary>
    public class LedCheck : CheckBox
    {
        public LedCheck()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            float s = g.DpiX / 96f;
            Theme.PaintBehind(this, g);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float side = 13 * s;
            RectangleF box = new RectangleF(1 * s, (Height - side) / 2f, side, side);
            using (GraphicsPath path = Theme.Rounded(box, 3 * s))
            {
                Theme.Aluminium(g, path, box);
                using (Pen p = new Pen(Focused ? Theme.Led : Theme.BevelDark, 1f * s)) g.DrawPath(p, path);
            }
            Theme.Lamp(g, box.X + side / 2, box.Y + side / 2, 3 * s, Checked, Enabled ? Theme.Led : Theme.LedOff);
            Rectangle text = new Rectangle((int)(side + 6 * s), 0, Width - (int)(side + 6 * s), Height);
            TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                                    (AutoEllipsis ? TextFormatFlags.EndEllipsis : TextFormatFlags.WordBreak);
            TextRenderer.DrawText(g, Text, Font, text, Enabled ? Theme.Label : Theme.Engraving, flags);
        }
    }

    /// <summary>Percent / number field on a small screen with two aluminium arrow keys.</summary>
    public class LedSpin : Control
    {
        readonly TextBox box = new TextBox();
        decimal value, minimum, maximum = 100;

        public event EventHandler ValueChanged;

        public LedSpin()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            box.BorderStyle = BorderStyle.None;
            box.BackColor = Theme.ScreenBack;
            box.ForeColor = Theme.ScreenText;
            box.TextAlign = HorizontalAlignment.Right;
            box.Font = Theme.Digits;
            box.Text = "0";
            box.ContextMenuStrip = Theme.Menu();
            // typed text takes effect on Enter or when leaving, never digit by digit (5 on the way to 50)
            box.Leave += delegate { Commit(); };
            box.PreviewKeyDown += delegate(object s, PreviewKeyDownEventArgs e) { if (e.KeyCode == Keys.Enter) e.IsInputKey = true; };
            box.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { Commit(); e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Up) { Step(1); e.Handled = true; }
                else if (e.KeyCode == Keys.Down) { Step(-1); e.Handled = true; }
            };
            box.MouseWheel += delegate(object s, MouseEventArgs e) { Step(Math.Sign(e.Delta)); };
            Controls.Add(box);
        }

        public decimal Minimum { get { return minimum; } set { minimum = value; if (this.value < value) Value = value; } }
        public decimal Maximum { get { return maximum; } set { maximum = value; if (this.value > value) Value = value; } }

        public decimal Value
        {
            get { return value; }
            set
            {
                decimal v = Math.Max(minimum, Math.Min(maximum, Math.Round(value)));
                bool changed = v != this.value;
                this.value = v;
                box.Text = v.ToString("0");
                Invalidate();
                if (changed && ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }

        public void Commit()
        {
            decimal v;
            if (decimal.TryParse(box.Text, out v)) Value = v; else box.Text = value.ToString("0");
        }

        void Step(int d) { if (Enabled) { Commit(); Value = value + d; } }

        int ArrowWidth { get { return Height * 3 / 4; } }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            box.SetBounds(3, Math.Max(1, (Height - box.PreferredHeight) / 2), Math.Max(8, Width - ArrowWidth - 6), box.PreferredHeight);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            box.Visible = Enabled;      // a disabled TextBox would be painted light by Windows
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.X >= Width - ArrowWidth) Step(e.Y < Height / 2 ? 1 : -1);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Screen(g, ClientRectangle);
            int aw = ArrowWidth;
            if (!Enabled)
                TextRenderer.DrawText(g, value.ToString("0"), Theme.Digits, new Rectangle(3, 0, Width - aw - 4, Height),
                    Theme.ScreenDim, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            RectangleF keys = new RectangleF(Width - aw, 1, aw - 1, Height - 2);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = Theme.Rounded(keys, 2f)) Theme.Aluminium(g, path, keys);
            float cx = keys.X + keys.Width / 2, h = keys.Height / 4f;
            using (SolidBrush b = new SolidBrush(Enabled ? Theme.Led : Theme.LedOff))
            {
                g.FillPolygon(b, new PointF[] { new PointF(cx, keys.Y + h * 0.5f), new PointF(cx + h, keys.Y + h * 1.5f), new PointF(cx - h, keys.Y + h * 1.5f) });
                g.FillPolygon(b, new PointF[] { new PointF(cx, keys.Bottom - h * 0.5f), new PointF(cx + h, keys.Bottom - h * 1.5f), new PointF(cx - h, keys.Bottom - h * 1.5f) });
            }
        }
    }

    /// <summary>Drop-down selector on a screen, with a dark list.</summary>
    public class LedCombo : Control
    {
        public readonly List<string> Items = new List<string>();
        int index = -1;
        public event EventHandler SelectedIndexChanged;

        public LedCombo()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
        }

        public int SelectedIndex
        {
            get { return index; }
            set
            {
                if (value < -1 || value >= Items.Count || value == index) return;
                index = value;
                Invalidate();
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }

        void Open()
        {
            ContextMenuStrip m = Theme.Menu();
            m.Font = Font;
            for (int i = 0; i < Items.Count; i++)
            {
                int k = i;
                ToolStripMenuItem it = new ToolStripMenuItem((i == index ? "● " : "    ") + Items[i]);
                it.Click += delegate { SelectedIndex = k; };
                m.Items.Add(it);
            }
            m.Closed += delegate { if (IsHandleCreated) BeginInvoke(new MethodInvoker(m.Dispose)); };
            m.Show(this, new Point(0, Height));
        }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); if (e.Button == MouseButtons.Left) Open(); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || (e.Alt && e.KeyCode == Keys.Down)) Open();
            else if (e.KeyCode == Keys.Down) SelectedIndex = Math.Min(Items.Count - 1, index + 1);
            else if (e.KeyCode == Keys.Up) SelectedIndex = Math.Max(0, index - 1);
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Screen(g, ClientRectangle);
            int aw = Height;
            if (index >= 0)
                TextRenderer.DrawText(g, Items[index], Font, new Rectangle(4, 0, Width - aw - 4, Height), Theme.ScreenText,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            RectangleF key = new RectangleF(Width - aw, 1, aw - 1, Height - 2);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = Theme.Rounded(key, 3f)) Theme.Aluminium(g, path, key);
            float cx = key.X + key.Width / 2, cy = key.Y + key.Height / 2, h = key.Height / 6f;
            using (SolidBrush b = new SolidBrush(Theme.Led))
                g.FillPolygon(b, new PointF[] { new PointF(cx - h * 1.4f, cy - h * 0.7f), new PointF(cx + h * 1.4f, cy - h * 0.7f), new PointF(cx, cy + h) });
            if (Focused) using (Pen p = new Pen(Theme.Led)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }
    }

    /// <summary>One line of a ScreenList.</summary>
    public sealed class ScreenRow
    {
        public string Id = "", Text = "", Tip;
        public string[] Values = new string[0];
        public int Image = -1;
        public bool Checked, Header;

        public bool Same(ScreenRow o)
        {
            if (Id != o.Id || Text != o.Text || Image != o.Image || Checked != o.Checked || Header != o.Header) return false;
            if (Values.Length != o.Values.Length) return false;
            for (int i = 0; i < Values.Length; i++) if (Values[i] != o.Values[i]) return false;
            return true;
        }
    }

    /// <summary>List on a dark display with its own scrollbar; replaces ListView, ListBox and CheckedListBox.</summary>
    public sealed class ScreenList : Control
    {
        List<ScreenRow> rows = new List<ScreenRow>();
        public bool Checkable;
        public ImageList Images;
        public int[] ColumnWidths;          // widths of the value columns in pixels; null = fit the content
        public string[] Titles;             // optional column titles: name column first
        int top, selected = -1, dragFrom = -1, dragTop;
        string shownTip;
        readonly ToolTip tip = Theme.Tips();

        public event EventHandler SelectedIndexChanged;
        public event Action<int> CheckChanged;

        public ScreenList()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tip.Dispose();
            base.Dispose(disposing);
        }

        public IList<ScreenRow> Rows { get { return rows; } }
        public int RowHeight { get { return Math.Max(Font.Height, Theme.Digits.Height) + 3; } }
        public string SelectedId { get { return selected >= 0 && selected < rows.Count ? rows[selected].Id : null; } }

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                if (value < -1 || value >= rows.Count || value == selected) return;
                selected = value;
                Reveal();
                Invalidate();
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>Replaces the content, keeping scroll position and selection; repaints only on a change.</summary>
        public void SetRows(List<ScreenRow> list)
        {
            bool same = list.Count == rows.Count;
            for (int i = 0; same && i < list.Count; i++) same = list[i].Same(rows[i]);
            if (same) return;
            string id = SelectedId;
            rows = list;
            selected = -1;
            if (id != null) selected = rows.FindIndex(delegate(ScreenRow r) { return r.Id == id; });
            Clamp();
            Invalidate();
        }

        int HeaderHeight { get { return Titles == null ? 0 : RowHeight; } }
        int Visible_ { get { return Math.Max(1, (Height - 4 - HeaderHeight) / RowHeight); } }
        bool Scrolls { get { return rows.Count > Visible_; } }
        int BarWidth { get { return Math.Max(8, Font.Height * 2 / 3); } }

        void Clamp() { top = Math.Max(0, Math.Min(top, rows.Count - Visible_)); }

        void Reveal()
        {
            if (selected < 0) return;
            if (selected < top) top = selected;
            else if (selected >= top + Visible_) top = selected - Visible_ + 1;
            Clamp();
        }

        Rectangle Thumb()
        {
            int y = 2 + HeaderHeight, h = Height - 4 - HeaderHeight;
            int th = Math.Max(16, h * Visible_ / Math.Max(1, rows.Count));
            int range = Math.Max(1, rows.Count - Visible_);
            return new Rectangle(Width - BarWidth - 2, y + (h - th) * top / range, BarWidth, th);
        }

        int RowAt(int y)
        {
            int i = y - 2 - HeaderHeight;
            if (i < 0) return -1;
            i = top + i / RowHeight;
            return i < rows.Count ? i : -1;
        }

        void Toggle(int i)
        {
            if (!Checkable || i < 0 || rows[i].Header) return;
            rows[i].Checked = !rows[i].Checked;
            Invalidate();
            if (CheckChanged != null) CheckChanged(i);
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Clamp(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (Scrolls && e.X >= Width - BarWidth - 3)
            {
                Rectangle t = Thumb();
                if (e.Y < t.Top) { top -= Visible_; Clamp(); Invalidate(); }
                else if (e.Y > t.Bottom) { top += Visible_; Clamp(); Invalidate(); }
                else { dragFrom = e.Y; dragTop = top; }
                return;
            }
            int i = RowAt(e.Y);
            if (i < 0 || rows[i].Header) return;
            SelectedIndex = i;
            if (e.Button == MouseButtons.Left) Toggle(i);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragFrom >= 0)
            {
                int track = Math.Max(1, Height - 4 - HeaderHeight - Thumb().Height);
                top = dragTop + (e.Y - dragFrom) * (rows.Count - Visible_) / track;
                Clamp();
                Invalidate();
                return;
            }
            int i = RowAt(e.Y);
            string text = i >= 0 ? rows[i].Tip : null;
            if (text != shownTip) { shownTip = text; tip.SetToolTip(this, text); }
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); dragFrom = -1; }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            top -= Math.Sign(e.Delta) * 3;
            Clamp();
            Invalidate();
        }

        protected override bool IsInputKey(Keys k)
        {
            return k == Keys.Up || k == Keys.Down || base.IsInputKey(k);
        }

        void Move_(int to, int direction)
        {
            to = Math.Max(0, Math.Min(rows.Count - 1, to));
            while (to >= 0 && to < rows.Count && rows[to].Header) to += direction;
            if (to >= 0 && to < rows.Count) SelectedIndex = to;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Down) Move_(selected + 1, 1);
            else if (e.KeyCode == Keys.Up) Move_(selected - 1, -1);
            else if (e.KeyCode == Keys.PageDown) Move_(selected + Visible_, 1);
            else if (e.KeyCode == Keys.PageUp) Move_(selected - Visible_, -1);
            else if (e.KeyCode == Keys.Home) Move_(0, 1);
            else if (e.KeyCode == Keys.End) Move_(rows.Count - 1, -1);
            else if (e.KeyCode == Keys.Space) Toggle(selected);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Screen(g, ClientRectangle);
            const TextFormatFlags one = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
            int rowH = RowHeight, right = Width - 4 - (Scrolls ? BarWidth + 2 : 0);

            int[] widths = ColumnWidths;
            if (widths == null)
            {
                int w = 0;
                foreach (ScreenRow r in rows)
                    if (r.Values.Length > 0) w = Math.Max(w, TextRenderer.MeasureText(g, r.Values[0], Theme.Digits, Size.Empty, one).Width);
                widths = w == 0 ? new int[0] : new int[] { w + 4 };
            }
            int values = 0;
            foreach (int w in widths) values += w;

            if (Titles != null)
            {
                TextRenderer.DrawText(g, Titles[0], Font, new Rectangle(6, 2, right - values - 6, rowH), Theme.ScreenDim, one);
                int tx = right - values;
                for (int c = 0; c < widths.Length && c + 1 < Titles.Length; c++)
                {
                    TextRenderer.DrawText(g, Titles[c + 1], Font, new Rectangle(tx, 2, widths[c], rowH), Theme.ScreenDim, one | TextFormatFlags.Right);
                    tx += widths[c];
                }
                using (Pen p = new Pen(Theme.ScreenGrid)) g.DrawLine(p, 3, rowH + 1, Width - 4, rowH + 1);
            }

            for (int i = top; i < rows.Count; i++)
            {
                int y = 2 + HeaderHeight + (i - top) * rowH;
                if (y + rowH > Height - 1) break;
                ScreenRow r = rows[i];
                if (r.Header)
                {
                    TextRenderer.DrawText(g, r.Text, Font, new Rectangle(6, y, right - 6, rowH), Theme.Warning, one | TextFormatFlags.EndEllipsis);
                    continue;
                }
                if (i == selected)
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(Focused ? 255 : 160, Theme.ScreenGrid)))
                        g.FillRectangle(b, 2, y, right - 1, rowH);
                    using (SolidBrush b = new SolidBrush(Theme.Led)) g.FillRectangle(b, 2, y, 2, rowH);
                }
                int x = 7;
                if (Checkable)
                {
                    float s = g.DpiX / 96f;
                    Theme.Lamp(g, x + 4 * s, y + rowH / 2f, 3.5f * s, r.Checked, Theme.Led);
                    x += (int)(15 * s);
                }
                if (Images != null && r.Image >= 0)
                {
                    Images.Draw(g, x - 2, y + (rowH - Images.ImageSize.Height) / 2, r.Image);
                    x += Images.ImageSize.Width + 2;
                }
                int vx = right - values;
                TextRenderer.DrawText(g, r.Text, Font, new Rectangle(x, y, Math.Max(0, vx - x - 4), rowH), Theme.ScreenText,
                    one | TextFormatFlags.EndEllipsis);
                for (int c = 0; c < widths.Length && c < r.Values.Length; c++)
                {
                    TextRenderer.DrawText(g, r.Values[c], Theme.Digits, new Rectangle(vx, y, widths[c], rowH), Theme.ScreenText,
                        one | TextFormatFlags.Right);
                    vx += widths[c];
                }
            }

            if (Scrolls)
            {
                RectangleF t = Thumb();
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath path = Theme.Rounded(t, 3f)) Theme.Aluminium(g, path, t);
                using (Pen p = new Pen(Theme.Led)) g.DrawLine(p, t.X + t.Width / 2, t.Y + 5, t.X + t.Width / 2, t.Bottom - 5);
            }
        }
    }

    /// <summary>Screen around a native control (log, info text, fan speed panel).</summary>
    public sealed class ScreenFrame : Panel
    {
        public ScreenFrame(Control inner)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.ScreenBack;
            Padding = new Padding(3);
            inner.Dock = DockStyle.Fill;
            inner.BackColor = Theme.ScreenBack;
            inner.ForeColor = Theme.ScreenText;
            Theme.DarkScrollbars(inner);
            TextBox box = inner as TextBox;
            if (box != null)
            {
                box.BorderStyle = BorderStyle.None;
                ContextMenuStrip m = Theme.Menu();
                m.Items.Add("Copy", null, delegate { box.Copy(); });
                m.Items.Add("Select all", null, delegate { box.Focus(); box.SelectAll(); });
                box.ContextMenuStrip = m;
            }
            Controls.Add(inner);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(Theme.ScreenBack)) e.Graphics.FillRectangle(b, ClientRectangle);
            Theme.Bezel(e.Graphics, ClientRectangle);
        }
    }

    /// <summary>Row of aluminium tabs with a lamp on the active one; the pages are carbon plates.</summary>
    public sealed class CarbonTabs : Control
    {
        public readonly List<CarbonPanel> Pages = new List<CarbonPanel>();
        readonly List<string> titles = new List<string>();
        int index;
        public event EventHandler SelectedIndexChanged;

        public CarbonTabs()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
        }

        public CarbonPanel AddPage(string title)
        {
            CarbonPanel p = new CarbonPanel();
            p.Visible = Pages.Count == 0;
            Pages.Add(p);
            titles.Add(title);
            Controls.Add(p);
            PerformLayout();
            return p;
        }

        public CarbonPanel SelectedPage { get { return Pages[index]; } }

        public int SelectedIndex
        {
            get { return index; }
            set
            {
                if (value < 0 || value >= Pages.Count || value == index) return;
                Pages[value].Visible = true;
                Pages[index].Visible = false;
                index = value;
                Invalidate();
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }

        int Strip { get { return Font.Height * 2 + 2; } }

        Rectangle TabRect(int i)
        {
            int x = 0;
            for (int k = 0; k <= i; k++)
            {
                int w = TextRenderer.MeasureText(titles[k].ToUpperInvariant(), Font).Width + Font.Height * 2;
                if (k == i) return new Rectangle(x, 1, w, Strip - 4);
                x += w + 3;
            }
            return Rectangle.Empty;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            foreach (Panel p in Pages) p.SetBounds(0, Strip, Width, Math.Max(0, Height - Strip));
        }

        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); PerformLayout(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            for (int i = 0; i < Pages.Count; i++) if (TabRect(i).Contains(e.Location)) SelectedIndex = i;
        }

        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left) SelectedIndex = index - 1;
            else if (e.KeyCode == Keys.Right) SelectedIndex = index + 1;
        }

        /// <summary>Ctrl+Tab and Ctrl+Shift+Tab, as on a standard tab control.</summary>
        public bool CycleKey(Keys keys)
        {
            if ((keys & Keys.KeyCode) != Keys.Tab || (keys & Keys.Control) == 0 || Pages.Count == 0) return false;
            int d = (keys & Keys.Shift) != 0 ? Pages.Count - 1 : 1;
            SelectedIndex = (index + d) % Pages.Count;
            return true;
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            float s = g.DpiX / 96f;
            Theme.PaintBehind(this, g);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 0; i < Pages.Count; i++)
            {
                Rectangle r = TabRect(i);
                bool on = i == index;
                using (GraphicsPath path = Theme.Rounded(r, 5 * s))
                {
                    Theme.Aluminium(g, path, r);
                    if (!on) using (SolidBrush dim = new SolidBrush(Color.FromArgb(110, 0, 0, 0))) g.FillPath(dim, path);
                    using (Pen p = new Pen(on && Focused ? Theme.Led : Theme.BevelDark)) g.DrawPath(p, path);
                }
                Theme.Lamp(g, r.X + Font.Height * 0.6f, r.Y + r.Height / 2f, 3 * s, on, Theme.Led);
                TextRenderer.DrawText(g, titles[i].ToUpperInvariant(), Font,
                    new Rectangle(r.X + Font.Height, r.Y, r.Width - Font.Height, r.Height),
                    on ? Color.White : Theme.Engraving, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }
}

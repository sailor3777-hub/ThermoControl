using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ThermoControl
{
    /// <summary>Row of small per-core load boxes, as in the classic "CPU Usage" strip.</summary>
    public sealed class CpuBars : Control
    {
        float[] values = new float[0];

        public CpuBars()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        public void SetValues(float[] v) { values = v; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            int n = values.Length;
            if (n == 0) return;
            float gap = 2f;
            float w = Math.Min(Height * 1.2f, (Width - gap * (n - 1)) / n);
            if (w < 3) w = 3;
            using (Pen border = new Pen(Color.FromArgb(120, 120, 120)))
            using (SolidBrush fill = new SolidBrush(Color.FromArgb(0, 170, 0)))
            using (SolidBrush hot = new SolidBrush(Color.FromArgb(220, 60, 0)))
            {
                for (int i = 0; i < n; i++)
                {
                    float x = i * (w + gap);
                    RectangleF box = new RectangleF(x, 0, w - 1, Height - 1);
                    g.FillRectangle(Brushes.White, box);
                    float v = Math.Max(0f, Math.Min(100f, values[i]));
                    float h = (box.Height - 2) * v / 100f;
                    if (v > 0 && h < 1) h = 1;
                    g.FillRectangle(v >= 90f ? hot : fill, box.X + 1, box.Bottom - 1 - h, box.Width - 1, h);
                    g.DrawRectangle(border, box.X, box.Y, box.Width, box.Height);
                }
            }
        }
    }

    /// <summary>Three sunken boxes holding "name value" pairs (the voltage area).</summary>
    public sealed class ColumnsBox : Control
    {
        public const int Columns = 3;
        List<string[]> items = new List<string[]>();

        public ColumnsBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        public int ItemCount { get { return items.Count; } }

        int RowHeight { get { return Font.Height + 2; } }

        public int PreferredHeightFor(int count)
        {
            int rows = Math.Max(2, (count + Columns - 1) / Columns);
            return rows * RowHeight + 8;
        }

        public void SetItems(List<string[]> list) { items = list; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            int gap = 4;
            int colW = (Width - gap * (Columns - 1)) / Columns;
            int rows = Math.Max(1, (items.Count + Columns - 1) / Columns);
            int rowH = RowHeight;
            for (int c = 0; c < Columns; c++)
            {
                Rectangle box = new Rectangle(c * (colW + gap), 0, colW, Height);
                ControlPaint.DrawBorder3D(g, box, Border3DStyle.SunkenOuter);
                for (int r = 0; r < rows; r++)
                {
                    int i = c * rows + r;
                    if (i >= items.Count) break;
                    int y = box.Y + 4 + r * rowH;
                    if (y + rowH > box.Bottom) break;
                    Size vs = TextRenderer.MeasureText(g, items[i][1], Font, Size.Empty, TextFormatFlags.NoPadding);
                    Rectangle vr = new Rectangle(box.Right - 5 - vs.Width, y, vs.Width, rowH);
                    Rectangle lr = new Rectangle(box.X + 5, y, Math.Max(0, vr.X - box.X - 9), rowH);
                    TextRenderer.DrawText(g, items[i][0], Font, lr, ForeColor,
                        TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.Left);
                    TextRenderer.DrawText(g, items[i][1], Font, vr, ForeColor,
                        TextFormatFlags.NoPadding | TextFormatFlags.Left);
                }
            }
        }
    }

    public sealed class ChartSeries
    {
        public string Label;
        public Color Color;
        public Ring Data;
    }

    /// <summary>Simple scrolling line chart.</summary>
    public sealed class ChartPanel : Control
    {
        List<ChartSeries> series = new List<ChartSeries>();
        string unit = "";
        public int IntervalMs = 1000;

        public static readonly Color[] Palette = new Color[]
        {
            Color.FromArgb(220, 40, 40), Color.FromArgb(30, 110, 220), Color.FromArgb(0, 150, 60),
            Color.FromArgb(230, 140, 0), Color.FromArgb(150, 60, 190), Color.FromArgb(0, 160, 170),
            Color.FromArgb(200, 60, 140), Color.FromArgb(120, 120, 0), Color.FromArgb(90, 90, 90),
            Color.FromArgb(140, 80, 30)
        };

        public ChartPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
        }

        public void SetSeries(List<ChartSeries> list, string unitText)
        {
            series = list;
            unit = unitText;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            ControlPaint.DrawBorder3D(g, ClientRectangle, Border3DStyle.SunkenOuter);

            if (series.Count == 0)
            {
                TextRenderer.DrawText(g, "Tick sensors on the left to plot them", Font, ClientRectangle,
                    SystemColors.GrayText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }

            float min = float.MaxValue, max = float.MinValue;
            foreach (ChartSeries s in series)
                for (int i = 0; i < s.Data.Count; i++)
                {
                    float v = s.Data[i];
                    if (v < min) min = v;
                    if (v > max) max = v;
                }
            if (min > max) { min = 0; max = 1; }
            float span = max - min;
            float pad = span < 0.001f ? Math.Max(1f, Math.Abs(max) * 0.05f) : span * 0.1f;
            min -= pad; max += pad;
            if (min < 0 && min + pad >= 0) min = 0;

            int fh = Font.Height;
            Rectangle plot = new Rectangle(fh * 4, fh / 2 + 2, Width - fh * 4 - 8, Height - fh * 2 - 4);
            if (plot.Width < 20 || plot.Height < 20) return;

            using (Pen grid = new Pen(Color.FromArgb(225, 225, 225)))
            {
                for (int i = 0; i <= 4; i++)
                {
                    int y = plot.Bottom - plot.Height * i / 4;
                    g.DrawLine(grid, plot.Left, y, plot.Right, y);
                    float v = min + (max - min) * i / 4f;
                    string t = v.ToString(Math.Abs(max - min) < 5 ? "F2" : "F0", CultureInfo.InvariantCulture);
                    TextRenderer.DrawText(g, t, Font, new Rectangle(0, y - fh / 2, plot.Left - 4, fh),
                        SystemColors.ControlText, TextFormatFlags.Right | TextFormatFlags.NoPadding);
                }
                for (int i = 0; i <= 3; i++)
                {
                    int x = plot.Left + plot.Width * i / 3;
                    g.DrawLine(grid, x, plot.Top, x, plot.Bottom);
                }
            }
            g.DrawRectangle(Pens.Gray, plot);

            double totalMin = Ring.Capacity * (IntervalMs / 1000.0) / 60.0;
            TextRenderer.DrawText(g, "-" + totalMin.ToString("F0", CultureInfo.InvariantCulture) + " min", Font,
                new Point(plot.Left, plot.Bottom + 2), SystemColors.GrayText);
            string right = "now" + (unit.Length > 0 ? "  [" + unit + "]" : "");
            Size rs = TextRenderer.MeasureText(right, Font);
            TextRenderer.DrawText(g, right, Font, new Point(plot.Right - rs.Width, plot.Bottom + 2), SystemColors.GrayText);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            float step = plot.Width / (float)(Ring.Capacity - 1);
            foreach (ChartSeries s in series)
            {
                int n = s.Data.Count;
                if (n < 2) continue;
                PointF[] pts = new PointF[n];
                for (int i = 0; i < n; i++)
                {
                    float x = plot.Right - (n - 1 - i) * step;
                    float y = plot.Bottom - (s.Data[i] - min) / (max - min) * plot.Height;
                    pts[i] = new PointF(x, y);
                }
                using (Pen p = new Pen(s.Color, 1.6f)) g.DrawLines(p, pts);
            }

            // legend
            g.SmoothingMode = SmoothingMode.None;
            int ly = plot.Top + 4;
            foreach (ChartSeries s in series)
            {
                if (ly + fh > plot.Bottom) break;
                Size ts = TextRenderer.MeasureText(s.Label, Font);
                using (SolidBrush veil = new SolidBrush(Color.FromArgb(200, Color.White)))
                    g.FillRectangle(veil, plot.Left + 4, ly, ts.Width + fh + 4, fh);
                using (SolidBrush b = new SolidBrush(s.Color))
                    g.FillRectangle(b, plot.Left + 7, ly + fh / 2 - 2, fh - 4, 4);
                TextRenderer.DrawText(g, s.Label, Font, new Point(plot.Left + fh + 6, ly), SystemColors.ControlText);
                ly += fh;
            }
        }
    }

    /// <summary>Generated bitmaps: trend arrows and the tray icon.</summary>
    public static class Art
    {
        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr handle);

        public const int Down = 0, Ok = 1, Up = 2, Flame = 3;

        public static ImageList TrendIcons(int size)
        {
            ImageList il = new ImageList();
            il.ColorDepth = ColorDepth.Depth32Bit;
            il.ImageSize = new Size(size, size);
            il.Images.Add(Arrow(size, Color.FromArgb(0, 70, 220), false));
            il.Images.Add(Check(size));
            il.Images.Add(Arrow(size, Color.FromArgb(225, 20, 20), true));
            il.Images.Add(FlameIcon(size));
            return il;
        }

        static Bitmap Arrow(int s, Color c, bool up)
        {
            Bitmap b = new Bitmap(s, s);
            using (Graphics g = Graphics.FromImage(b))
            using (SolidBrush br = new SolidBrush(c))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float u = s / 16f;
                PointF[] p = new PointF[]
                {
                    new PointF(8 * u, 2 * u), new PointF(13 * u, 8 * u), new PointF(9.5f * u, 8 * u),
                    new PointF(9.5f * u, 14 * u), new PointF(6.5f * u, 14 * u), new PointF(6.5f * u, 8 * u),
                    new PointF(3 * u, 8 * u)
                };
                if (!up) for (int i = 0; i < p.Length; i++) p[i].Y = s - p[i].Y;
                g.FillPolygon(br, p);
            }
            return b;
        }

        static Bitmap Check(int s)
        {
            Bitmap b = new Bitmap(s, s);
            using (Graphics g = Graphics.FromImage(b))
            using (Pen p = new Pen(Color.FromArgb(0, 150, 0), s / 16f * 2.6f))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float u = s / 16f;
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                g.DrawLines(p, new PointF[] { new PointF(3 * u, 8.5f * u), new PointF(6.5f * u, 12 * u), new PointF(13 * u, 4 * u) });
            }
            return b;
        }

        static Bitmap FlameIcon(int s)
        {
            Bitmap b = new Bitmap(s, s);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float u = s / 16f;
                using (GraphicsPath outer = new GraphicsPath())
                {
                    outer.AddBezier(8 * u, 1 * u, 9 * u, 5 * u, 14 * u, 7 * u, 13 * u, 11 * u);
                    outer.AddBezier(13 * u, 11 * u, 12.5f * u, 14 * u, 10 * u, 15 * u, 8 * u, 15 * u);
                    outer.AddBezier(8 * u, 15 * u, 5 * u, 15 * u, 3 * u, 13 * u, 3 * u, 10.5f * u);
                    outer.AddBezier(3 * u, 10.5f * u, 3 * u, 8 * u, 5 * u, 7 * u, 5.5f * u, 5 * u);
                    outer.AddBezier(5.5f * u, 5 * u, 6.5f * u, 6.5f * u, 7 * u, 4 * u, 8 * u, 1 * u);
                    outer.CloseFigure();
                    using (SolidBrush br = new SolidBrush(Color.FromArgb(235, 70, 0))) g.FillPath(br, outer);
                }
                using (SolidBrush br = new SolidBrush(Color.FromArgb(255, 200, 0)))
                    g.FillEllipse(br, 5.5f * u, 9 * u, 5 * u, 5.5f * u);
            }
            return b;
        }

        public static Color TempColor(float t)
        {
            if (t >= 85f) return Color.FromArgb(200, 20, 20);
            if (t >= 70f) return Color.FromArgb(205, 110, 0);
            if (t >= 50f) return Color.FromArgb(0, 125, 30);
            return Color.FromArgb(0, 90, 170);
        }

        /// <summary>Tray icon with a number drawn on it.</summary>
        public static Icon NumberIcon(string text, Color back)
        {
            int sz = SystemInformation.SmallIconSize.Width;
            using (Bitmap bmp = new Bitmap(sz, sz))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    using (SolidBrush b = new SolidBrush(back)) g.FillRectangle(b, 0, 0, sz, sz);
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    float px = text.Length >= 3 ? sz * 0.56f : sz * 0.72f;
                    using (Font f = new Font("Tahoma", px, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
                    {
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        g.DrawString(text, f, Brushes.White, new RectangleF(0, 0, sz, sz + 1), sf);
                    }
                }
                IntPtr h = bmp.GetHicon();
                try { return (Icon)Icon.FromHandle(h).Clone(); }
                finally { DestroyIcon(h); }
            }
        }
    }
}

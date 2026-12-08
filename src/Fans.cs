using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;
using System.Windows.Forms;

namespace ThermoControl
{
    /// <summary>How one fan control is driven. The curves belong to the temperature sensors.</summary>
    public sealed class FanRule
    {
        public string Id = "";
        public bool Managed;                 // false = left to BIOS / other software
        public float Manual = 50f;           // percent used when automatic mode is off or no curve uses the fan
        public float Target;                 // last computed duty

        // settings written by version 1.1 kept a curve per fan; only read to convert them
        public string OldTempId = "";
        public List<PointF> OldCurve;

        public string Serialize()
        {
            return Id + "|" + (Managed ? "1" : "0") + "|" + Manual.ToString("F0", CultureInfo.InvariantCulture);
        }

        public static FanRule Parse(string s)
        {
            string[] p = s.Split('|');
            if (p.Length < 3 || p[0].Length == 0) return null;
            FanRule r = new FanRule();
            r.Id = p[0];
            r.Managed = p[1] == "1";
            float f;
            if (float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out f)) r.Manual = Math.Max(0f, Math.Min(100f, f));
            if (p.Length >= 5 && p[3].Length > 0)
            {
                r.OldTempId = p[3];
                r.OldCurve = SensorCurve.ParsePoints(p[4]);
            }
            return r;
        }
    }

    /// <summary>The fan curve of one temperature sensor and the fans that follow it.</summary>
    public sealed class SensorCurve
    {
        public string TempId = "";
        public List<PointF> Points = DefaultPoints();
        public List<string> Fans = new List<string>();
        float effTemp = float.NaN;

        public const float Hysteresis = 2f;

        public static List<PointF> DefaultPoints()
        {
            List<PointF> c = new List<PointF>();
            c.Add(new PointF(35, 25));
            c.Add(new PointF(55, 45));
            c.Add(new PointF(70, 70));
            c.Add(new PointF(85, 100));
            return c;
        }

        public void ResetHysteresis() { effTemp = float.NaN; }

        /// <summary>Rises at once, falls only after the temperature dropped by the hysteresis.</summary>
        public float Evaluate(float temp)
        {
            if (float.IsNaN(effTemp) || temp > effTemp || temp <= effTemp - Hysteresis) effTemp = temp;
            return Interpolate(Points, effTemp);
        }

        public static float Interpolate(List<PointF> c, float t)
        {
            if (c.Count == 0) return 100f;
            if (t <= c[0].X) return c[0].Y;
            for (int i = 1; i < c.Count; i++)
            {
                if (t > c[i].X) continue;
                PointF a = c[i - 1], b = c[i];
                if (b.X - a.X < 0.001f) return b.Y;
                return a.Y + (b.Y - a.Y) * (t - a.X) / (b.X - a.X);
            }
            return c[c.Count - 1].Y;
        }

        /// <summary>Worth storing: it drives a fan or was changed by the user.</summary>
        public bool InUse
        {
            get
            {
                if (Fans.Count > 0) return true;
                List<PointF> d = DefaultPoints();
                if (d.Count != Points.Count) return true;
                for (int i = 0; i < d.Count; i++) if (d[i] != Points[i]) return true;
                return false;
            }
        }

        public SensorCurve Clone()
        {
            SensorCurve c = new SensorCurve();
            c.TempId = TempId;
            c.Points = new List<PointF>(Points);
            c.Fans = new List<string>(Fans);
            return c;
        }

        public string Serialize()
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            StringBuilder sb = new StringBuilder();
            sb.Append(TempId).Append('|');
            for (int i = 0; i < Points.Count; i++)
            {
                if (i > 0) sb.Append(';');
                sb.Append(Points[i].X.ToString("F0", inv)).Append(':').Append(Points[i].Y.ToString("F0", inv));
            }
            sb.Append('|').Append(string.Join(",", Fans.ToArray()));
            return sb.ToString();
        }

        public static SensorCurve Parse(string s)
        {
            string[] p = s.Split('|');
            if (p.Length < 3 || p[0].Length == 0) return null;
            SensorCurve c = new SensorCurve();
            c.TempId = p[0];
            c.Points = ParsePoints(p[1]);
            c.Fans.AddRange(p[2].Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
            return c;
        }

        public static List<PointF> ParsePoints(string s)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            List<PointF> c = new List<PointF>();
            foreach (string pair in s.Split(';'))
            {
                string[] xy = pair.Split(':');
                float x, y;
                if (xy.Length == 2 && float.TryParse(xy[0], NumberStyles.Float, inv, out x) &&
                    float.TryParse(xy[1], NumberStyles.Float, inv, out y))
                    c.Add(new PointF(x, Math.Max(0f, Math.Min(100f, y))));
            }
            if (c.Count < 2) return DefaultPoints();
            c.Sort(delegate(PointF a, PointF b) { return a.X.CompareTo(b.X); });
            return c;
        }

        /// <summary>
        /// Percent wanted for a fan: the highest of all curves it follows, null if it follows none.
        /// A lost temperature sensor must never leave a fan slow.
        /// </summary>
        public static float? Demand(IEnumerable<SensorCurve> curves, string fanId, Func<string, float?> temperature)
        {
            float? result = null;
            foreach (SensorCurve c in curves)
            {
                if (!c.Fans.Contains(fanId)) continue;
                float? t = temperature(c.TempId);
                float v = t.HasValue ? c.Evaluate(t.Value) : 100f;
                if (!result.HasValue || v > result.Value) result = v;
            }
            return result;
        }

        /// <summary>Converts per-fan curves; fans that shared a sensor get the faster of their curves.</summary>
        public static List<SensorCurve> FromOldRules(IEnumerable<FanRule> rules)
        {
            Dictionary<string, SensorCurve> byTemp = new Dictionary<string, SensorCurve>();
            foreach (FanRule r in rules)
            {
                if (r.OldTempId.Length == 0) continue;
                SensorCurve c;
                if (!byTemp.TryGetValue(r.OldTempId, out c))
                {
                    c = new SensorCurve();
                    c.TempId = r.OldTempId;
                    c.Points = new List<PointF>(r.OldCurve);
                    byTemp[c.TempId] = c;
                }
                else c.Points = Faster(c.Points, r.OldCurve);
                c.Fans.Add(r.Id);
            }
            return new List<SensorCurve>(byTemp.Values);
        }

        static List<PointF> Faster(List<PointF> a, List<PointF> b)
        {
            SortedDictionary<float, float> points = new SortedDictionary<float, float>();
            foreach (List<PointF> list in new List<PointF>[] { a, b })
                foreach (PointF p in list)
                    points[p.X] = Math.Max(Interpolate(a, p.X), Interpolate(b, p.X));
            List<PointF> result = new List<PointF>();
            foreach (KeyValuePair<float, float> kv in points) result.Add(new PointF(kv.Key, kv.Value));
            return result;
        }
    }

    /// <summary>Temperature -> fan percent curve with draggable points.</summary>
    public sealed class CurveEditor : Control
    {
        const float MinT = 20f, MaxT = 100f;
        List<PointF> points = new List<PointF>();
        int drag = -1;
        float? marker;

        public CurveEditor()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.ScreenBack;
        }

        /// <summary>The list is edited in place.</summary>
        public List<PointF> Points
        {
            get { return points; }
            set { points = value ?? new List<PointF>(); drag = -1; Invalidate(); }
        }

        /// <summary>Current temperature of the followed sensor, drawn as a vertical line.</summary>
        public float? Marker
        {
            get { return marker; }
            set { marker = value; Invalidate(); }
        }

        Rectangle Plot
        {
            get
            {
                int fh = Font.Height;
                return new Rectangle(fh * 3, fh / 2 + 2, Width - fh * 3 - 18, Height - fh * 2 - 6);
            }
        }

        PointF ToScreen(PointF p)
        {
            Rectangle r = Plot;
            return new PointF(r.Left + (p.X - MinT) / (MaxT - MinT) * r.Width, r.Bottom - p.Y / 100f * r.Height);
        }

        PointF FromScreen(Point p)
        {
            Rectangle r = Plot;
            float t = MinT + (p.X - r.Left) / (float)r.Width * (MaxT - MinT);
            float y = (r.Bottom - p.Y) / (float)r.Height * 100f;
            return new PointF((float)Math.Round(Math.Max(MinT, Math.Min(MaxT, t))),
                              (float)Math.Round(Math.Max(0f, Math.Min(100f, y))));
        }

        int HitTest(Point p)
        {
            for (int i = 0; i < points.Count; i++)
            {
                PointF s = ToScreen(points[i]);
                if (Math.Abs(s.X - p.X) <= 7 && Math.Abs(s.Y - p.Y) <= 7) return i;
            }
            return -1;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Enabled) return;
            int hit = HitTest(e.Location);
            if (e.Button == MouseButtons.Left) drag = hit;
            else if (e.Button == MouseButtons.Right && hit >= 0 && points.Count > 2)
            {
                points.RemoveAt(hit);
                Invalidate();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (drag < 0) { Cursor = HitTest(e.Location) >= 0 ? Cursors.Hand : Cursors.Default; return; }
            PointF v = FromScreen(e.Location);
            float lo = drag > 0 ? points[drag - 1].X + 1 : MinT;
            float hi = drag < points.Count - 1 ? points[drag + 1].X - 1 : MaxT;
            v.X = Math.Max(lo, Math.Min(hi, v.X));
            points[drag] = v;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            drag = -1;
            Invalidate();
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (!Enabled || e.Button != MouseButtons.Left || HitTest(e.Location) >= 0) return;
            PointF v = FromScreen(e.Location);
            int at = 0;
            while (at < points.Count && points[at].X < v.X) at++;
            if (at < points.Count && Math.Abs(points[at].X - v.X) < 1f) return;
            points.Insert(at, v);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Screen(g, ClientRectangle);
            Rectangle r = Plot;
            if (r.Width < 20 || r.Height < 20) return;
            int fh = Font.Height;

            using (Pen grid = new Pen(Theme.ScreenGrid))
            {
                for (int p = 0; p <= 100; p += 25)
                {
                    int y = r.Bottom - r.Height * p / 100;
                    g.DrawLine(grid, r.Left, y, r.Right, y);
                    TextRenderer.DrawText(g, p + "%", Font, new Rectangle(0, y - fh / 2, r.Left - 4, fh),
                        Theme.ScreenDim, TextFormatFlags.Right | TextFormatFlags.NoPadding);
                }
                for (int t = (int)MinT; t <= (int)MaxT; t += 20)
                {
                    int x = r.Left + (int)((t - MinT) / (MaxT - MinT) * r.Width);
                    g.DrawLine(grid, x, r.Top, x, r.Bottom);
                    string s = t + "°";
                    Size ts = TextRenderer.MeasureText(s, Font);
                    TextRenderer.DrawText(g, s, Font, new Point(x - ts.Width / 2, r.Bottom + 2), Theme.ScreenDim);
                }
            }
            using (Pen frame = new Pen(Theme.ScreenGrid)) g.DrawRectangle(frame, r);
            if (points.Count == 0) return;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (marker.HasValue && marker.Value >= MinT && marker.Value <= MaxT)
            {
                float mx = r.Left + (marker.Value - MinT) / (MaxT - MinT) * r.Width;
                using (Pen mp = new Pen(Theme.Warning, 1f))
                {
                    mp.DashStyle = DashStyle.Dash;
                    g.DrawLine(mp, mx, r.Top, mx, r.Bottom);
                }
            }

            List<PointF> line = new List<PointF>();
            line.Add(new PointF(r.Left, ToScreen(points[0]).Y));
            foreach (PointF p in points) line.Add(ToScreen(p));
            line.Add(new PointF(r.Right, ToScreen(points[points.Count - 1]).Y));
            Color c = Enabled ? Theme.ScreenText : Theme.ScreenDim;
            using (Pen halo = new Pen(Color.FromArgb(50, c), 6f)) { halo.LineJoin = LineJoin.Round; g.DrawLines(halo, line.ToArray()); }
            using (Pen pen = new Pen(c, 2f)) g.DrawLines(pen, line.ToArray());
            using (SolidBrush b = new SolidBrush(c))
            using (SolidBrush hole = new SolidBrush(Theme.ScreenBack))
                for (int i = 0; i < points.Count; i++)
                {
                    PointF s = ToScreen(points[i]);
                    float rad = i == drag ? 6f : 4.5f;
                    g.FillEllipse(hole, s.X - rad, s.Y - rad, rad * 2, rad * 2);
                    g.FillEllipse(b, s.X - rad + 2f, s.Y - rad + 2f, rad * 2 - 4, rad * 2 - 4);
                    using (Pen pen = new Pen(i == drag ? Theme.Led : c, 1.4f)) g.DrawEllipse(pen, s.X - rad, s.Y - rad, rad * 2, rad * 2);
                }

            if (drag >= 0)
            {
                string t = points[drag].X.ToString("F0", CultureInfo.InvariantCulture) + "°C  →  " +
                           points[drag].Y.ToString("F0", CultureInfo.InvariantCulture) + "%";
                TextRenderer.DrawText(g, t, Font, new Point(r.Left + 6, r.Top + 4), Theme.Warning, Theme.ScreenBack);
            }
        }
    }
}

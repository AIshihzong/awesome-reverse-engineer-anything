using System;
using System.Collections.Generic;
using System.Linq;

namespace CutterPlugin.Core
{
    public class CutOptions
    {
        public bool Mirror;
        public int Rotate;               // 0, 90, 180, 270
        public int Copies = 1;
        public double CopyGap = 5;       // mm
        public bool InnerFirst = true;
        public double BladeOffset;       // mm, 0 = off (plotter handles it)
        public double OverCut;           // mm, 0 = off
        public int Speed, Force;         // 0 = use the plotter's panel
    }

    public static class CutJob
    {
        public static void Size(IList<CutPath> paths, out double w, out double h)
        {
            var a = paths.SelectMany(p => p.Points).ToList();
            w = a.Count == 0 ? 0 : a.Max(p => p.X) - a.Min(p => p.X);
            h = a.Count == 0 ? 0 : a.Max(p => p.Y) - a.Min(p => p.Y);
        }

        /// <summary>Design layout as it will be cut: rotated, mirrored, at the origin, ordered and repeated.</summary>
        public static List<CutPath> Layout(IList<CutPath> source, CutOptions o)
        {
            var one = source.Select(p => new CutPath { Points = p.Points.Select(q => Turn(q, o)).ToList() }).ToList();
            if (one.Count == 0) return one;
            double minX = one.Min(p => p.Points.Min(q => q.X)), minY = one.Min(p => p.Points.Min(q => q.Y));
            foreach (var p in one) p.Points = p.Points.Select(q => new Pt(q.X - minX, q.Y - minY)).ToList();
            if (o.InnerFirst) one = SortInnerFirst(one);
            double w, h; Size(one, out w, out h);
            var all = new List<CutPath>();
            for (int c = 0; c < Math.Max(1, o.Copies); c++)
            {
                double dx = c * (w + o.CopyGap);
                all.AddRange(one.Select(p => new CutPath { Points = p.Points.Select(q => new Pt(q.X + dx, q.Y)).ToList() }));
            }
            return all;
        }

        public static string ToHpgl(IList<CutPath> source, CutOptions o)
        {
            var layout = Layout(source, o);
            double w, h; Size(layout, out w, out h);
            var cut = layout.Select(p => Compensate(p, o.BladeOffset, o.OverCut)).ToList();
            // Compensation can reach slightly past the origin; plotters clip negative positions.
            double minX = Math.Min(0, cut.Min(p => p.Points.Min(q => q.X))), minY = Math.Min(0, cut.Min(p => p.Points.Min(q => q.Y)));
            if (minX < 0 || minY < 0)
                foreach (var p in cut) p.Points = p.Points.Select(q => new Pt(q.X - minX, q.Y - minY)).ToList();
            return HpglWriter.Write(cut, o.Speed, o.Force, w + 10);
        }

        static Pt Turn(Pt p, CutOptions o)
        {
            if (o.Mirror) p = new Pt(-p.X, p.Y);
            switch (((o.Rotate % 360) + 360) % 360)
            {
                case 90: return new Pt(-p.Y, p.X);
                case 180: return new Pt(-p.X, -p.Y);
                case 270: return new Pt(p.Y, -p.X);
                default: return p;
            }
        }

        /// <summary>
        /// A drag knife's tip trails the centre of its holder by d. To put the tip on the line the holder
        /// runs d ahead of it, and at a corner swings round the corner point until the blade has turned.
        /// </summary>
        public static CutPath Compensate(CutPath path, double d, double overCut)
        {
            var pts = new List<Pt>();
            foreach (var p in path.Points) if (pts.Count == 0 || pts[pts.Count - 1].DistanceTo(p) > 1e-6) pts.Add(p);
            if (pts.Count < 2) return path;
            if (overCut > 0 && path.IsClosed) AddOverCut(pts, overCut);
            if (d <= 0) return new CutPath { Points = pts };

            var r = new List<Pt>();
            double prev = 0;
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                double ang = Math.Atan2(pts[i + 1].Y - pts[i].Y, pts[i + 1].X - pts[i].X);
                if (i > 0)
                {
                    double turn = ang - prev;
                    while (turn > Math.PI) turn -= 2 * Math.PI;
                    while (turn < -Math.PI) turn += 2 * Math.PI;
                    int steps = (int)(Math.Abs(turn) / (Math.PI / 12)); // 15 degree steps; smooth curves need none
                    for (int s = 1; s <= steps; s++) r.Add(Ahead(pts[i], prev + turn * s / (steps + 1), d));
                }
                r.Add(Ahead(pts[i], ang, d));
                r.Add(Ahead(pts[i + 1], ang, d));
                prev = ang;
            }
            return new CutPath { Points = r };
        }

        static Pt Ahead(Pt p, double ang, double d) { return new Pt(p.X + d * Math.Cos(ang), p.Y + d * Math.Sin(ang)); }

        static void AddOverCut(List<Pt> pts, double length)
        {
            int n = pts.Count;
            for (int i = 0; i + 1 < n && length > 0; i++)
            {
                double seg = pts[i].DistanceTo(pts[i + 1]);
                double t = Math.Min(1, length / seg);
                pts.Add(new Pt(pts[i].X + (pts[i + 1].X - pts[i].X) * t, pts[i].Y + (pts[i + 1].Y - pts[i].Y) * t));
                length -= seg;
            }
        }

        static List<CutPath> SortInnerFirst(List<CutPath> paths)
        {
            int n = paths.Count;
            var box = paths.Select(p => new[] { p.Points.Min(q => q.X), p.Points.Min(q => q.Y), p.Points.Max(q => q.X), p.Points.Max(q => q.Y) }).ToArray();
            var depth = new int[n];
            for (int a = 0; a < n; a++)
                for (int b = 0; b < n; b++)
                    if (a != b && paths[b].IsClosed && box[a][0] >= box[b][0] && box[a][1] >= box[b][1] && box[a][2] <= box[b][2] && box[a][3] <= box[b][3]
                        && Inside(paths[a].Points[0], paths[b].Points)) depth[a]++;
            var result = new List<CutPath>();
            var at = new Pt(0, 0);
            foreach (var level in Enumerable.Range(0, n).GroupBy(i => depth[i]).OrderByDescending(g => g.Key))
            {
                var left = level.ToList();
                while (left.Count > 0) // nearest next, to cut down travel
                {
                    int best = left[0]; double bd = double.MaxValue;
                    foreach (int i in left) { double dd = at.DistanceTo(paths[i].Points[0]); if (dd < bd) { bd = dd; best = i; } }
                    left.Remove(best);
                    result.Add(paths[best]);
                    at = paths[best].Points[paths[best].Points.Count - 1];
                }
            }
            return result;
        }

        static bool Inside(Pt p, List<Pt> poly)
        {
            bool c = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                if ((poly[i].Y > p.Y) != (poly[j].Y > p.Y) &&
                    p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X) c = !c;
            return c;
        }

        public static List<CutPath> TestSquare()
        {
            return new List<CutPath> { new CutPath { Points = new List<Pt> { new Pt(0, 0), new Pt(10, 0), new Pt(10, 10), new Pt(0, 10), new Pt(0, 0) } } };
        }
    }
}

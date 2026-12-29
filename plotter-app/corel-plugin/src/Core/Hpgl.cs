using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CutterPlugin.Core
{
    public struct Pt
    {
        public double X, Y;
        public Pt(double x, double y) { X = x; Y = y; }
        public double DistanceTo(Pt o) { double a = X - o.X, b = Y - o.Y; return Math.Sqrt(a * a + b * b); }
    }

    /// <summary>One continuous knife-down line, in millimetres.</summary>
    public class CutPath
    {
        public List<Pt> Points = new List<Pt>();
        public bool IsClosed
        {
            get { return Points.Count > 3 && Points[0].DistanceTo(Points[Points.Count - 1]) < 0.03; }
        }
    }

    /// <summary>Reads the plain HPGL that CorelDRAW's PLT export writes.</summary>
    public static class HpglReader
    {
        // Commands that change how a drawing looks on paper but not where the knife goes.
        static readonly HashSet<string> Ignored = new HashSet<string> {
            "IN", "DF", "SP", "VS", "FS", "PW", "LT", "PT", "WU", "PG", "AF", "AH", "FT", "TR", "CO", "LA", "MC", "PS", "NP", "IP", "IW", "DT", "EC", "UL" };

        public static List<CutPath> Parse(string text, double unitsPerMm)
        {
            var paths = new List<CutPath>();
            CutPath current = null;
            double x = 0, y = 0;
            bool down = false, relative = false;
            int i = 0;
            while (i < text.Length)
            {
                if (!IsLetter(text[i])) { i++; continue; }
                if (i + 1 >= text.Length || !IsLetter(text[i + 1])) { i++; continue; }
                string cmd = text.Substring(i, 2).ToUpperInvariant();
                i += 2;
                int start = i;
                while (i < text.Length && text[i] != ';' && !IsLetter(text[i])) i++;
                string args = text.Substring(start, i - start);

                if (cmd == "PU" || cmd == "PD" || cmd == "PA" || cmd == "PR")
                {
                    if (cmd == "PU") { down = false; current = null; }
                    if (cmd == "PD") down = true;
                    if (cmd == "PA") relative = false;
                    if (cmd == "PR") relative = true;
                    var n = Numbers(args);
                    if (n.Count % 2 != 0) throw new FormatException("Damaged plotter file: " + cmd + args);
                    for (int k = 0; k < n.Count; k += 2)
                    {
                        double nx = relative ? x + n[k] : n[k], ny = relative ? y + n[k + 1] : n[k + 1];
                        if (down)
                        {
                            if (current == null)
                            {
                                current = new CutPath();
                                current.Points.Add(new Pt(x / unitsPerMm, y / unitsPerMm));
                                paths.Add(current);
                            }
                            if (nx != x || ny != y) current.Points.Add(new Pt(nx / unitsPerMm, ny / unitsPerMm));
                        }
                        x = nx; y = ny;
                    }
                }
                else if (!Ignored.Contains(cmd) && !((cmd == "SC" || cmd == "RO") && args.Trim(' ', '0') == ""))
                {
                    // Never drop part of a design silently.
                    throw new FormatException("This plotter file uses the command " + cmd + ", which is not supported.");
                }
            }
            paths.RemoveAll(p => p.Points.Count < 2);
            return paths;
        }

        static bool IsLetter(char c) { return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'); }

        static List<double> Numbers(string s)
        {
            var r = new List<double>();
            foreach (var part in s.Split(new[] { ',', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                r.Add(double.Parse(part, NumberStyles.Float, CultureInfo.InvariantCulture));
            return r;
        }
    }

    public static class HpglWriter
    {
        public const double UnitsPerMm = 40; // standard HPGL: 1016 units per inch

        /// <summary>speed (cm/s) and force (g) are left to the plotter's own panel when 0.</summary>
        public static string Write(IEnumerable<CutPath> paths, int speed, int force, double feedAfterX)
        {
            var sb = new StringBuilder("IN;PA;SP1;");
            if (speed > 0) sb.Append("VS").Append(speed).Append(';');
            if (force > 0) sb.Append("FS").Append(force).Append(';');
            foreach (var p in paths)
            {
                sb.Append("PU").Append(Coord(p.Points[0])).Append(';');
                string last = Coord(p.Points[0]);
                for (int i = 1; i < p.Points.Count; i++)
                {
                    string c = Coord(p.Points[i]);
                    if (c == last) continue;
                    sb.Append("PD").Append(c).Append(';');
                    last = c;
                }
            }
            sb.Append("PU").Append(Coord(new Pt(feedAfterX, 0))).Append(";SP0;");
            return sb.ToString();
        }

        static string Coord(Pt p)
        {
            return ((long)Math.Round(p.X * UnitsPerMm)).ToString(CultureInfo.InvariantCulture) + "," +
                   ((long)Math.Round(p.Y * UnitsPerMm)).ToString(CultureInfo.InvariantCulture);
        }
    }
}

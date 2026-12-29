using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Text;
using System.Threading;
using CutterPlugin;
using CutterPlugin.Core;
using CutterPlugin.Setup;

// Stand-ins with the same member names as CorelDRAW's automation objects.
public class FakeCount { public int Count { get; set; } }
public class FakeFilter
{
    public string File; object units, scale; public Type UnitsType = typeof(short);
    // Like CorelDRAW, refuses a number of the wrong type instead of converting it.
    static object Strict(object v, Type t) { if (v.GetType() != t) throw new System.Runtime.InteropServices.COMException("Type mismatch.", unchecked((int)0x80020005)); return v; }
    public object PlotterUnits { get { return units; } set { units = Strict(value, UnitsType); } } public object ScaleFactor { get { return scale; } set { scale = Strict(value, typeof(double)); } } public double CurveResolution { get; set; }
    public void Finish() { System.IO.File.WriteAllText(File, "IN;SP1;PU0,0;PD400,0;PU;"); }
}
public class FakeDoc
{
    public FakeFilter Last; public int Filter, Range; public Type UnitsType = typeof(short); public bool RefuseOptions;
    public FakeFilter ExportEx(string f, int filter, int range) { Filter = filter; Range = range; return Last = new FakeFilter { File = f, UnitsType = UnitsType }; }
    public FakeFilter ExportEx(string f, int filter, int range, object o) { if (RefuseOptions) throw new System.Runtime.InteropServices.COMException("Type mismatch.", unchecked((int)0x80020005)); return ExportEx(f, filter, range); }
}
public class FakeApp
{
    public FakeCount Documents { get; set; } public FakeCount ActiveSelectionRange { get; set; } public FakeDoc ActiveDocument { get; set; }
    public object CreateStructExportOptions() { return new object(); }
}

static class Tests
{
    static int failed, passed;
    static void Check(string name, bool ok) { if (ok) passed++; else failed++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + name); }
    static bool Throws<T>(Action a) where T : Exception { try { a(); return false; } catch (T) { return true; } }
    static bool Near(double a, double b, double t = 0.03) { return Math.Abs(a - b) <= t; }
    static CutPath Path(params double[] v) { var p = new CutPath(); for (int i = 0; i < v.Length; i += 2) p.Points.Add(new Pt(v[i], v[i + 1])); return p; }

    static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "serial")
        {
            var data = Encoding.ASCII.GetBytes(CutJob.ToHpgl(CutJob.TestSquare(), new CutOptions()) );
            Ports.Send(new PortInfo { Kind = PortKind.Serial, Address = args[1] }, data, new SerialSettings { Flow = Handshake.None }, CancellationToken.None, n => { });
            return 0;
        }
        Reader(); Geometry(); Corel(); Setup();
        Console.WriteLine(passed + " passed, " + failed + " failed");
        return failed;
    }

    static void Reader()
    {
        var p = HpglReader.Parse("\x1b.I81;;17:IN;VS32,1;WU0;PW0.35,1;LT;SP1;PU400,400;PD800,400;PD800,800,400,800;PD400,400;PU;PU0,0;PD40 0;SP0;", 40);
        Check("reads two paths", p.Count == 2);
        Check("40 units is 1 mm", Near(p[0].Points[1].X, 20) && Near(p[0].Points[1].Y, 10));
        Check("closed square detected", p[0].IsClosed && p[0].Points.Count == 5);
        p = HpglReader.Parse("IN;PU100,100;PR;PD40,0,0,40;PA;PD0,0;", 40);
        Check("relative moves", p.Count == 1 && Near(p[0].Points[2].X, 3.5) && Near(p[0].Points[2].Y, 3.5) && Near(p[0].Points[3].X, 0));
        p = HpglReader.Parse("IN;PU0,0;PD;PA400,0;PU;", 40);
        Check("pen down then PA", p.Count == 1 && Near(p[0].Points[1].X, 10));
        Check("refuses scaling", Throws<FormatException>(() => HpglReader.Parse("IN;SC0,100,0,100;PD5,5;", 40)));
        Check("refuses arcs instead of dropping them", Throws<FormatException>(() => HpglReader.Parse("IN;PD;AA0,0,90;", 40)));
        Check("test square output", CutJob.ToHpgl(CutJob.TestSquare(), new CutOptions()) == "IN;PA;SP1;PU0,0;PD400,0;PD400,400;PD0,400;PD0,0;PU800,0;SP0;");
        Check("speed and force only when asked", CutJob.ToHpgl(CutJob.TestSquare(), new CutOptions { Speed = 20, Force = 80 }).StartsWith("IN;PA;SP1;VS20;FS80;"));
    }

    /// <summary>Drags a simulated blade behind the holder and reports how far its tip strays from the design.</summary>
    static double WorstTipError(CutPath holder, CutPath design, double d)
    {
        double tx = design.Points[0].X, ty = design.Points[0].Y, worst = 0;
        for (int i = 0; i + 1 < holder.Points.Count; i++)
        {
            Pt a = holder.Points[i], b = holder.Points[i + 1];
            int n = (int)(a.DistanceTo(b) / 0.005) + 1;
            for (int s = 1; s <= n; s++)
            {
                double hx = a.X + (b.X - a.X) * s / n, hy = a.Y + (b.Y - a.Y) * s / n, dist = Math.Sqrt((hx - tx) * (hx - tx) + (hy - ty) * (hy - ty));
                if (dist > d) { tx = hx - (hx - tx) * d / dist; ty = hy - (hy - ty) * d / dist; }
                worst = Math.Max(worst, Distance(new Pt(tx, ty), design));
            }
        }
        return worst;
    }
    static double Distance(Pt p, CutPath c)
    {
        double best = 1e9;
        for (int i = 0; i + 1 < c.Points.Count; i++)
        {
            Pt a = c.Points[i], b = c.Points[i + 1]; double l = a.DistanceTo(b);
            double t = l == 0 ? 0 : Math.Max(0, Math.Min(1, ((p.X - a.X) * (b.X - a.X) + (p.Y - a.Y) * (b.Y - a.Y)) / (l * l)));
            best = Math.Min(best, p.DistanceTo(new Pt(a.X + t * (b.X - a.X), a.Y + t * (b.Y - a.Y))));
        }
        return best;
    }

    static void Geometry()
    {
        var sq = CutJob.TestSquare()[0];
        double off = WorstTipError(sq, sq, 0.38), on = WorstTipError(CutJob.Compensate(sq, 0.38, 0), sq, 0.38);
        Console.WriteLine("      tip error on a square, mm: without offset " + off.ToString("0.000") + ", with " + on.ToString("0.000"));
        Check("blade offset keeps corners sharp", on < 0.03 && off > 0.1);
        var star = new CutPath(); for (int i = 0; i <= 10; i++) { double r = i % 2 == 0 ? 20 : 8, a = i * Math.PI / 5; star.Points.Add(new Pt(r * Math.Cos(a), r * Math.Sin(a))); }
        double st = WorstTipError(CutJob.Compensate(star, 0.38, 0), star, 0.38);
        Console.WriteLine("      tip error on a star, mm: " + st.ToString("0.000")); Check("blade offset on a star", st < 0.05);

        var oc = CutJob.Compensate(sq, 0, 0.85); var last = oc.Points[oc.Points.Count - 1];
        Check("overcut continues past the start", Near(last.X, 0.85) && Near(last.Y, 0));
        Check("no overcut on open lines", CutJob.Compensate(Path(0, 0, 10, 0), 0, 0.85).Points.Count == 2);

        var L = new List<CutPath> { Path(5, 5, 25, 5, 25, 15) };
        double w, h;
        var r90 = CutJob.Layout(L, new CutOptions { Rotate = 90 }); CutJob.Size(r90, out w, out h);
        Check("rotate 90 swaps size", Near(w, 10) && Near(h, 20));
        var m = CutJob.Layout(L, new CutOptions { Mirror = true });
        Check("mirror flips left to right at the origin", Near(m[0].Points[0].X, 20) && Near(m[0].Points[1].X, 0) && Near(m[0].Points[2].Y, 10));
        var c3 = CutJob.Layout(L, new CutOptions { Copies = 3 }); CutJob.Size(c3, out w, out h);
        Check("three copies with gaps", c3.Count == 3 && Near(w, 70));
        var outer = Path(0, 0, 50, 0, 50, 50, 0, 50, 0, 0); var hole = Path(20, 20, 30, 20, 30, 30, 20, 30, 20, 20);
        var o = CutJob.Layout(new List<CutPath> { outer, hole }, new CutOptions());
        CutJob.Size(new[] { o[0] }, out w, out h); Check("inside shape is cut first", Near(w, 10));
        foreach (int rot in new[] { 0, 90, 180, 270 })
        {
            string s = CutJob.ToHpgl(new List<CutPath> { star }, new CutOptions { Rotate = rot, BladeOffset = 1, OverCut = 1 });
            Check("no negative positions, rotation " + rot, !s.Contains("-"));
        }
        var back = HpglReader.Parse(CutJob.ToHpgl(new List<CutPath> { star }, new CutOptions()), 40); CutJob.Size(back, out w, out h);
        double w0, h0; CutJob.Size(new[] { star }, out w0, out h0); Check("size survives a round trip", Near(w, w0, 0.05) && Near(h, h0, 0.05));
    }

    static void Corel()
    {
        string f = System.IO.Path.GetTempFileName();
        Func<int, int, FakeApp> app = (docs, sel) => new FakeApp { Documents = new FakeCount { Count = docs }, ActiveSelectionRange = new FakeCount { Count = sel }, ActiveDocument = new FakeDoc() };
        Check("asks for a document", Throws<UserError>(() => CorelExport.ExportSelection(app(0, 0), f)));
        Check("asks for a selection", Throws<UserError>(() => CorelExport.ExportSelection(app(1, 0), f)));
        var a = app(1, 2); CorelExport.ExportSelection(a, f);
        Check("exports the selection as HPGL at 1016 units per inch", a.ActiveDocument.Range == 2 && Convert.ToInt32(a.ActiveDocument.Last.PlotterUnits) == 1016 && Convert.ToInt32(a.ActiveDocument.Last.ScaleFactor) == 100);
        foreach (var t in new[] { typeof(short), typeof(int), typeof(double) })
            foreach (bool refuse in new[] { false, true })
            {
                var b = app(1, 1); b.ActiveDocument.UnitsType = t; b.ActiveDocument.RefuseOptions = refuse;
                CorelExport.ExportSelection(b, f);
                Check("strict types: units as " + t.Name + (refuse ? ", options refused" : ""), Convert.ToInt32(b.ActiveDocument.Last.PlotterUnits) == 1016);
            }
        var bad = app(1, 1); bad.ActiveDocument.UnitsType = typeof(string); string msg = "";
        try { CorelExport.ExportSelection(bad, f); } catch (InvalidOperationException e) { msg = e.Message; }
        Check("a failure names the step", msg.Contains("setting the plotter units"));
        CorelExport.ExportSelection(a, f);
        Check("export can be read back", HpglReader.Parse(File.ReadAllText(f), 40).Count == 1);
    }

    static void Setup()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "corel-" + Guid.NewGuid());
        var versions = new Dictionary<string, int> { { "CorelDRAW Graphics Suite X6", 16 }, { "CorelDRAW Graphics Suite X7", 17 }, { "CorelDRAW Graphics Suite 2026", 27 }, { "CorelDRAW Graphics Suite 2030", 31 } };
        foreach (var v in versions) { string d = System.IO.Path.Combine(root, v.Key, "Programs64"); Directory.CreateDirectory(d); File.WriteAllText(System.IO.Path.Combine(d, "CorelDRW.exe"), v.Value.ToString()); }
        var found = Installer.Find(new[] { root, root + "-missing" }, e => new Version(int.Parse(File.ReadAllText(e)), 0));
        Check("finds X7, 2026 and a future version, skips X6", string.Join(",", found.Select(x => x.Version.Major)) == "31,27,17");
        Directory.Delete(root, true);
    }
}

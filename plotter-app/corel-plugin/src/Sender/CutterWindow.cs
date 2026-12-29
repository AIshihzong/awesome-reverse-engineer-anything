using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CutterPlugin.Core;
using Microsoft.Win32;
using PlotterLink;

namespace CutterPlugin
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool? dark = args.Contains("--dark") ? true : args.Contains("--light") ? false : (bool?)null;
            new Application().Run(new CutterWindow(args.FirstOrDefault(a => !a.StartsWith("--")), dark));
        }
    }

    /// <summary>Draws the job to scale, with a 10 mm grid.</summary>
    class Preview : FrameworkElement
    {
        public List<CutPath> Paths = new List<CutPath>();
        protected override void OnRender(DrawingContext g)
        {
            g.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            double w, h; CutJob.Size(Paths, out w, out h);
            const double m = 28;
            if (Paths.Count == 0 || ActualWidth < 3 * m || ActualHeight < 3 * m) return;
            double k = Math.Min((ActualWidth - 2 * m) / Math.Max(w, 0.1), (ActualHeight - 2 * m) / Math.Max(h, 0.1));
            double ox = (ActualWidth - w * k) / 2, oy = (ActualHeight + h * k) / 2;
            double step = 10; while (step * k < 14) step *= 10; // keep the grid readable for large jobs
            var grid = new Pen((Brush)FindResource("Line"), 1); g.PushOpacity(0.35);
            for (double x = 0; x <= w + 0.001; x += step) g.DrawLine(grid, new Point(ox + x * k, oy), new Point(ox + x * k, oy - h * k));
            for (double y = 0; y <= h + 0.001; y += step) g.DrawLine(grid, new Point(ox, oy - y * k), new Point(ox + w * k, oy - y * k));
            g.Pop();
            var pen = new Pen((Brush)FindResource("CutLine"), 1.6) { LineJoin = PenLineJoin.Round };
            var shape = new StreamGeometry();
            using (var c = shape.Open())
                foreach (var p in Paths)
                {
                    c.BeginFigure(new Point(ox + p.Points[0].X * k, oy - p.Points[0].Y * k), false, false);
                    c.PolyLineTo(p.Points.Skip(1).Select(q => new Point(ox + q.X * k, oy - q.Y * k)).ToList(), true, true);
                }
            shape.Freeze();
            g.DrawGeometry(null, pen, shape);
        }
    }

    public class CutterWindow : Window
    {
        List<CutPath> design = new List<CutPath>();
        readonly Preview preview = new Preview();
        readonly StackPanel empty = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        readonly TextBlock advice = Ui.Text("", "Dim"), trouble = Ui.Text("", "CutLine"), size = Ui.Text("", "Text", 20, true), detail = Ui.Text("", "Dim"), status = Ui.Text("", "Dim");
        readonly ComboBox port = new ComboBox(), baud = Combo("2400", "4800", "9600", "19200", "38400", "57600", "115200"), flow = Combo("Hardware (RTS/CTS)", "Software (XON/XOFF)", "None"), rotate = Combo("0", "90", "180", "270");
        readonly CheckBox mirror = Check("Mirror (for heat transfer)"), inner = Check("Cut inside shapes first"), useOffset = Check("Blade offset, mm"), useOver = Check("Overcut, mm"), useSpeed = Check("Speed, cm/s"), useForce = Check("Force, g");
        readonly NumBox copies = new NumBox(1, 500, 1, 1, 0), offset = new NumBox(0.05, 2, 0.38, 0.01, 2), over = new NumBox(0.1, 10, 0.85, 0.05, 2), speed = new NumBox(1, 100, 20, 1, 0), force = new NumBox(1, 500, 80, 5, 0);
        readonly Button cut = Ui.Button("Primary", Ui.Blade, "Cut now"), test = Ui.Button("Normal", Ui.Square, "Test square", "Cuts a 10 mm square, to check the size and the knife"), open = Ui.Button("Normal", Ui.Folder, "Open PLT"), refresh = Ui.Button("Flat", Ui.Refresh, "Refresh", "Look for plotters again");
        readonly ProgressBar bar = new ProgressBar { Maximum = 100, Visibility = Visibility.Hidden, Margin = new Thickness(0, 10, 0, 6) };
        readonly StackPanel serialBox = new StackPanel();
        CancellationTokenSource running;
        bool loading = true, dark = true;
        string lastUsed; // remembered only once something was sent to it
        static readonly string SettingsFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CutterPlugin", "settings.txt");

        static ComboBox Combo(params string[] items) { var c = new ComboBox(); foreach (var i in items) c.Items.Add(i); c.SelectedIndex = 0; return c; }
        static CheckBox Check(string t) { return new CheckBox { Content = Ui.Text(t) }; }

        public CutterWindow(string file, bool? darkLook)
        {
            Resources = Ui.Styles(); Ui.Paint(Resources, true);
            Title = "Cutter"; Width = 980; Height = 760; MinWidth = 720; MinHeight = 480; FontFamily = new FontFamily("Segoe UI"); FontSize = 12;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; UseLayoutRounding = true;
            SetResourceReference(BackgroundProperty, "Back");
            try { using (var i = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location)) Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(i.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions()); } catch (Exception) { /* cosmetic only */ }
            baud.SelectedItem = "9600"; inner.IsChecked = true; flow.SelectedItem = "None"; rotate.Width = copies.Width; rotate.Height = 28;

            var big = Ui.Icon(Ui.Shapes, "Dim", 56); big.Margin = new Thickness(0, 0, 0, 12); empty.Children.Add(big);
            var t = Ui.Text("Nothing to cut yet", "Text", 15, true); t.TextAlignment = TextAlignment.Center; empty.Children.Add(t);
            t = Ui.Text("Select a design in CorelDRAW and press Cut,\nor open a PLT file.", "Dim"); t.TextAlignment = TextAlignment.Center; empty.Children.Add(t);
            var stage = new Grid(); stage.Children.Add(preview); stage.Children.Add(empty);
            var left = new DockPanel { Margin = new Thickness(14, 14, 0, 14) };
            var head = new StackPanel { Margin = new Thickness(2, 0, 0, 10) }; head.Children.Add(size); head.Children.Add(detail);
            DockPanel.SetDock(head, Dock.Top); left.Children.Add(head);
            left.Children.Add(Box(stage, "Field", 0));

            var side = new StackPanel();
            var plotter = new StackPanel();
            plotter.Children.Add(Head(Ui.Plotter, "Plotter", refresh)); plotter.Children.Add(port);
            foreach (var n in new[] { advice, trouble }) { n.Margin = new Thickness(0, 6, 0, 4); n.FontSize = 11; plotter.Children.Add(n); }
            serialBox.Children.Add(Row(Ui.Text("Baud rate"), baud, 150)); serialBox.Children.Add(Row(Ui.Text("Flow control"), flow, 150)); plotter.Children.Add(serialBox);
            side.Children.Add(Box(plotter, "Panel", 12));
            var cuts = new StackPanel();
            cuts.Children.Add(Head(Ui.Sliders, "Cut settings", null));
            foreach (var r in new[] { Row(Ui.Text("Copies"), copies, 0), Row(Ui.Text("Rotate, degrees"), rotate, 0), Row(mirror, null, 0), Row(inner, null, 0), Row(useOffset, offset, 0), Row(useOver, over, 0), Row(useSpeed, speed, 0), Row(useForce, force, 0) }) cuts.Children.Add(r);
            side.Children.Add(Box(cuts, "Panel", 12));

            var act = new StackPanel { Margin = new Thickness(14, 0, 14, 14) };
            act.Children.Add(bar); status.MinHeight = 34; status.Margin = new Thickness(0, 0, 0, 8); act.Children.Add(status); act.Children.Add(cut);
            var pair = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 8, 0, 0) };
            test.Margin = new Thickness(0, 0, 4, 0); open.Margin = new Thickness(4, 0, 0, 0); pair.Children.Add(test); pair.Children.Add(open); act.Children.Add(pair);
            var right = new DockPanel { Width = 320 };
            DockPanel.SetDock(act, Dock.Bottom); right.Children.Add(act);
            right.Children.Add(new ScrollViewer { Content = side, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(14, 14, 14, 0) });
            var all = new DockPanel(); DockPanel.SetDock(right, Dock.Right); all.Children.Add(right); all.Children.Add(left); Content = all;

            LoadSettings();
            if (darkLook != null) dark = darkLook.Value;
            Ui.Paint(Resources, dark);
            foreach (var c in new[] { mirror, inner, useOffset, useOver, useSpeed, useForce }) { c.Checked += (s, e) => Changed(); c.Unchecked += (s, e) => Changed(); }
            foreach (var c in new[] { copies, offset, over, speed, force }) c.Changed += Changed;
            foreach (var c in new[] { port, baud, flow, rotate }) c.SelectionChanged += (s, e) => Changed();
            refresh.Click += (s, e) => FindPorts(SelectedKey());
            open.Click += (s, e) => { var d = new OpenFileDialog { Filter = "Plotter files|*.plt;*.hpgl;*.hpg|All files|*.*" }; if (d.ShowDialog(this) == true) Open(d.FileName); };
            cut.Click += (s, e) => { if (running != null) running.Cancel(); else Start(design, Options()); };
            test.Click += (s, e) => { var o = Options(); o.Copies = 1; Start(CutJob.TestSquare(), o); };
            Closing += (s, e) =>
            {
                if (running == null) { SaveSettings(); return; }
                e.Cancel = true;
                MessageBox.Show(this, "The job is still being sent. Press Stop first.", Title);
            };
            loading = false;
            if (file != null) Open(file);
            Changed();
        }

        static Border Box(UIElement child, string back, double pad)
        {
            var b = new Border { Child = child, Padding = new Thickness(pad), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, pad) };
            b.SetResourceReference(Border.BackgroundProperty, back); b.SetResourceReference(Border.BorderBrushProperty, "Line");
            return b;
        }
        static FrameworkElement Head(string icon, string text, UIElement extra)
        {
            var d = new DockPanel { Height = 26, Margin = new Thickness(0, 0, 0, 6), LastChildFill = false };
            d.Children.Add(Ui.IconText(icon, text, "Text", 18, 13, true));
            if (extra != null) { DockPanel.SetDock(extra, Dock.Right); d.Children.Add(extra); }
            return d;
        }
        static FrameworkElement Row(FrameworkElement a, FrameworkElement b, double width)
        {
            var d = new DockPanel { Height = 34, LastChildFill = false };
            d.Children.Add(a);
            if (b != null) { if (width > 0) b.Width = width; b.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(b, Dock.Right); d.Children.Add(b); }
            return d;
        }

        public void Open(string file)
        {
            try
            {
                design = HpglReader.Parse(File.ReadAllText(file, Encoding.ASCII), HpglWriter.UnitsPerMm);
                Say(design.Count == 0 ? "That file has no cut lines in it." : "Check the size, preview and plotter, then press Cut now.");
            }
            catch (Exception e) { design = new List<CutPath>(); Say("Could not read the design. " + e.Message); }
            Changed();
        }

        CutOptions Options()
        {
            return new CutOptions
            {
                Mirror = On(mirror), InnerFirst = On(inner), Copies = (int)copies.Value, Rotate = int.Parse((string)rotate.SelectedItem),
                BladeOffset = On(useOffset) ? offset.Value : 0, OverCut = On(useOver) ? over.Value : 0,
                Speed = On(useSpeed) ? (int)speed.Value : 0, Force = On(useForce) ? (int)force.Value : 0
            };
        }
        static bool On(CheckBox c) { return c.IsChecked == true; }

        void Changed()
        {
            if (loading) return;
            offset.IsEnabled = On(useOffset); over.IsEnabled = On(useOver); speed.IsEnabled = On(useSpeed); force.IsEnabled = On(useForce);
            var p = port.SelectedItem as PortInfo;
            serialBox.Visibility = p != null && p.Kind == PortKind.Serial ? Visibility.Visible : Visibility.Collapsed;
            preview.Paths = CutJob.Layout(design, Options());
            double w, h; CutJob.Size(preview.Paths, out w, out h);
            bool any = design.Count > 0;
            size.Text = any ? string.Format(CultureInfo.CurrentCulture, "{0:0.0} \u00d7 {1:0.0} mm", w, h) : "No design";
            detail.Text = any ? preview.Paths.Count + (preview.Paths.Count == 1 ? " cut line" : " cut lines") + ", width \u00d7 height as it will be cut" : "";
            empty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            bool canSend = p != null && p != NotChosen;
            string a;
            advice.Text = p == null ? "" : p == NotChosen ? "Switch the plotter on, plug it in and press Refresh. The new entry in this list is your plotter." : about.TryGetValue(p.Key, out a) ? a : "";
            advice.Visibility = advice.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            cut.IsEnabled = running != null || (any && canSend); test.IsEnabled = running == null && canSend;
            preview.InvalidateVisual();
        }

        string SelectedKey() { var p = port.SelectedItem as PortInfo; return p == null ? null : p.Key; }

        static readonly PortInfo NotChosen = new PortInfo { Kind = PortKind.File, Address = "none", Label = "Choose your plotter" };
        readonly Dictionary<string, string> about = new Dictionary<string, string>(); // advice for each entry in the list

        void FindPorts(string preferred)
        {
            var errors = new List<string>();
            var devices = Devices.Find(errors);
            var findings = Diagnosis.Explain(devices);
            var list = new List<PortInfo> { NotChosen };
            var likely = new List<PortInfo>();
            about.Clear();
            foreach (var f in findings.Where(f => f.Port != null))
            {
                list.Add(f.Port); about[f.Port.Key] = f.Advice;
                // A paper printer normally has a Windows printer installed; a built-in COM port is rarely the plotter.
                if (f.Port.Kind == PortKind.UsbPrinter ? f.Alternative == null : Diagnosis.Chip(Diagnosis.Id(devices.First(d => d.ComPort == f.Port.Address))) != null) likely.Add(f.Port);
            }
            try
            {
                foreach (string q in System.Drawing.Printing.PrinterSettings.InstalledPrinters)
                {
                    var w = new PortInfo { Kind = PortKind.WindowsPrinter, Address = q, Label = "Windows printer: " + q };
                    list.Add(w); about[w.Key] = "Use this only if this printer was set up for your plotter. An ordinary printer would print pages of text.";
                }
            }
            catch (Exception e) { errors.Add("Windows printers: " + e.Message); }
            list.Add(new PortInfo { Kind = PortKind.File, Address = "", Label = "Save to a file" });

            var problems = findings.Where(f => f.Level == Level.Problem).Select(f => f.Title + ". " + f.Advice).ToList();
            problems.AddRange(errors.Select(e => "Could not check " + e));
            trouble.Text = string.Join("\n\n", problems);
            trouble.Visibility = problems.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

            port.Items.Clear();
            foreach (var p in list) port.Items.Add(p);
            port.SelectedItem = list.FirstOrDefault(p => p.Key == preferred) ?? (likely.Count == 1 ? likely[0] : NotChosen);
        }

        void Start(List<CutPath> paths, CutOptions options)
        {
            var target = (PortInfo)port.SelectedItem;
            string where = target.Label;
            if (target.Kind == PortKind.File)
            {
                var d = new SaveFileDialog { Filter = "Plotter file|*.plt", FileName = "cut.plt" };
                if (d.ShowDialog(this) != true) return;
                target = new PortInfo { Kind = PortKind.File, Address = d.FileName };
                where = d.FileName;
            }
            byte[] data = Encoding.ASCII.GetBytes(CutJob.ToHpgl(paths, options));
            var serial = new SendSettings { Baud = int.Parse((string)baud.SelectedItem), Flow = new[] { Handshake.RequestToSend, Handshake.XOnXOff, Handshake.None }[flow.SelectedIndex] };
            if (target.Kind != PortKind.File) lastUsed = target.Key;
            SaveSettings();
            running = new CancellationTokenSource();
            var stop = running.Token;
            Busy(true);
            Say("Sending. If nothing moves, check that the plotter is on and online.");
            new Thread(() =>
            {
                string result;
                try
                {
                    Ports.Send(target, data, serial, stop, n => Dispatcher.BeginInvoke(new Action(() => bar.Value = 100.0 * n / data.Length)));
                    result = target.Kind == PortKind.File ? "Saved " + where : "All data was sent to " + where + ".";
                }
                catch (OperationCanceledException) { result = "Stopped. The plotter may still cut what it already received; press its reset button to stop it at once."; }
                catch (Exception e) { result = "Could not send to " + where + ". " + e.Message; }
                Dispatcher.BeginInvoke(new Action(() => { running.Dispose(); running = null; Busy(false); Changed(); Say(result); }));
            }) { IsBackground = true }.Start();
        }

        void Busy(bool on)
        {
            cut.Content = on ? Ui.IconText(Ui.Stop, "Stop", "OnAccent", 20, 14, true) : Ui.IconText(Ui.Blade, "Cut now", "OnAccent", 20, 14, true);
            cut.IsEnabled = true; test.IsEnabled = open.IsEnabled = refresh.IsEnabled = port.IsEnabled = !on;
            bar.Value = 0; bar.Visibility = on ? Visibility.Visible : Visibility.Hidden;
        }

        void Say(string s) { status.Text = s; }

        void LoadSettings()
        {
            var d = new Dictionary<string, string>();
            try { foreach (var l in File.ReadAllLines(SettingsFile)) { int i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i)] = l.Substring(i + 1); } }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            string v; double n;
            d.TryGetValue("plotter", out lastUsed);
            FindPorts(lastUsed);
            if (d.TryGetValue("dark", out v)) dark = v == "1";
            if (d.TryGetValue("baud", out v) && baud.Items.Contains(v)) baud.SelectedItem = v;
            if (d.TryGetValue("flow", out v) && flow.Items.Contains(v)) flow.SelectedItem = v;
            foreach (var c in Toggles()) if (d.TryGetValue(c.Key, out v)) c.Value.IsChecked = v == "1";
            foreach (var c in Numbers()) if (d.TryGetValue(c.Key, out v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out n)) c.Value.Value = n;
        }

        // Mirror, rotation and copies belong to one job, so they are not remembered.
        Dictionary<string, CheckBox> Toggles() { return new Dictionary<string, CheckBox> { { "inner", inner }, { "useOffset", useOffset }, { "useOver", useOver }, { "useSpeed", useSpeed }, { "useForce", useForce } }; }
        Dictionary<string, NumBox> Numbers() { return new Dictionary<string, NumBox> { { "offset", offset }, { "over", over }, { "speed", speed }, { "force", force } }; }

        void SaveSettings()
        {
            var l = new List<string> { "plotter=" + lastUsed, "baud=" + baud.SelectedItem, "flow=" + flow.SelectedItem, "dark=" + (dark ? "1" : "0") };
            l.AddRange(Toggles().Select(c => c.Key + "=" + (On(c.Value) ? "1" : "0")));
            l.AddRange(Numbers().Select(c => c.Key + "=" + c.Value.Value.ToString(CultureInfo.InvariantCulture)));
            try { Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)); File.WriteAllLines(SettingsFile, l); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}

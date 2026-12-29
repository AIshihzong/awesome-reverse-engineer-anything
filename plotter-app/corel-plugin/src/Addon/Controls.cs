using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace CutterPlugin
{
    static class Launcher
    {
        public static void Cut(object app, bool dark)
        {
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "CutterPlugin");
                Directory.CreateDirectory(dir);
                string plt = Path.Combine(dir, "job-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".plt");
                CorelExport.ExportSelection(app, plt);
                Open(dark, plt);
            }
            catch (UserError e) { MessageBox.Show(e.Message, "Cutter", MessageBoxButton.OK, MessageBoxImage.Information); }
            catch (Exception e)
            {
                MessageBox.Show("The design could not be sent to the cutter window.\n\n" + e.GetType().Name + ": " + e.Message +
                    "\n\nYou can still export it as an HPGL (PLT) file and open that in the cutter window.", "Cutter", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        public static void Open(bool dark, string plt)
        {
            string exe = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "CutterSend.exe");
            Process.Start(new ProcessStartInfo(exe, (dark ? "--dark" : "--light") + (plt == null ? "" : " \"" + plt + "\"")) { UseShellExecute = false });
        }
    }

    /// <summary>Keeps a control in the same light or dark look as CorelDRAW.</summary>
    public abstract class ThemedControl : UserControl
    {
        protected readonly object App;
        protected bool Dark = true;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };

        protected ThemedControl(object app)
        {
            App = app;
            Resources = Ui.Styles();
            Ui.Paint(Resources, Dark);
            timer.Tick += (s, e) => Refresh();
            // Only while on screen, so a hidden panel costs nothing.
            IsVisibleChanged += (s, e) => { if (IsVisible) { Dispatcher.BeginInvoke(new Action(Refresh), DispatcherPriority.Loaded); timer.Start(); } else timer.Stop(); };
            Unloaded += (s, e) => timer.Stop();
            Loaded += (s, e) => { if (IsVisible) timer.Start(); };
        }

        void Refresh()
        {
            bool dark = IsDark();
            if (dark != Dark) { Dark = dark; Ui.Paint(Resources, dark); }
            try { Update(); } catch (Exception) { /* CorelDRAW is busy; the next tick tries again */ }
        }

        protected virtual void Update() { }

        bool IsDark()
        {
            string scheme = null;
            try { scheme = Convert.ToString(CorelExport.Call(App, "GetApplicationPreferenceValue", "WindowScheme", "Colors")); } catch (Exception) { }
            if (scheme != null)
            {
                if (scheme.EndsWith("Black") || scheme.EndsWith("DarkGrey")) return true;
                if (scheme.EndsWith("LightestGrey") || scheme.EndsWith("MediumGrey")) return false;
            }
            return Dark = SampleIsDark(); // older versions, or a theme name we do not know
        }

        bool SampleIsDark()
        {
            try
            {
                Point p = PointToScreen(new Point(-3, ActualHeight / 2));
                IntPtr dc = GetDC(IntPtr.Zero);
                uint c = GetPixel(dc, (int)p.X, (int)p.Y);
                ReleaseDC(IntPtr.Zero, dc);
                return c == 0xFFFFFFFF ? Dark : (c & 255) + (c >> 8 & 255) + (c >> 16 & 255) < 384;
            }
            catch (InvalidOperationException) { return Dark; }
        }

        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr w);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr w, IntPtr dc);
        [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);
    }

    /// <summary>Button on CorelDRAW's standard toolbar.</summary>
    public class ToolbarButton : ThemedControl
    {
        public ToolbarButton(object app) : base(app)
        {
            var b = Ui.Button("Flat", Ui.Blade, "Cut", "Send the selection to the vinyl cutter");
            b.Click += (s, e) => Launcher.Cut(App, Dark);
            Content = b;
        }
    }

    /// <summary>Panel under Window > Dockers > Cutter.</summary>
    public class DockerPanel : ThemedControl
    {
        readonly TextBlock title = Ui.Text("Nothing selected", "Text", 13, true), hint = Ui.Text("", "Dim");
        readonly Button cut = Ui.Button("Primary", Ui.Blade, "Cut selection");

        public DockerPanel(object app) : base(app)
        {
            SetResourceReference(BackgroundProperty, "Panel");
            var card = new Border { CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 12) };
            card.SetResourceReference(Border.BackgroundProperty, "Field"); card.SetResourceReference(Border.BorderBrushProperty, "Line");
            var words = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
            words.Children.Add(title); words.Children.Add(hint);
            var row = new DockPanel(); var icon = Ui.Icon(Ui.Shapes, "Dim", 26); DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon); row.Children.Add(words); card.Child = row;

            cut.Click += (s, e) => Launcher.Cut(App, Dark);
            var open = Ui.Button("Normal", Ui.Window, "Open cutter window", "Choose the plotter, cut a test square or open a PLT file");
            open.Margin = new Thickness(0, 8, 0, 0);
            open.Click += (s, e) =>
            {
                try { Launcher.Open(Dark, null); }
                catch (Exception x) { MessageBox.Show("The cutter window could not be opened. " + x.Message, "Cutter"); }
            };
            var p = new StackPanel { Margin = new Thickness(12) };
            p.Children.Add(card); p.Children.Add(cut); p.Children.Add(open);
            Content = new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Show(0);
        }

        protected override void Update()
        {
            int n = 0;
            if (Convert.ToInt32(CorelExport.Get(CorelExport.Get(App, "Documents"), "Count")) > 0)
                n = Convert.ToInt32(CorelExport.Get(CorelExport.Get(CorelExport.Get(App, "ActiveSelection"), "Shapes"), "Count"));
            Show(n);
        }

        void Show(int n)
        {
            title.Text = n == 0 ? "Nothing selected" : n == 1 ? "1 object selected" : n + " objects selected";
            hint.Text = n == 0 ? "Select the design you want to cut." : "You see a preview before anything is cut.";
            // Stays clickable: if the count could not be read, pressing it still explains what to do.
            cut.Opacity = n == 0 ? 0.6 : 1;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Ports;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using PlotterLink;

namespace PlotterChecker
{
    public class MainForm : Form
    {
        public const string Version = "0.1";
        static readonly int[] Speeds = { 1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200 };
        static readonly Handshake[] Flows = { Handshake.None, Handshake.RequestToSend, Handshake.XOnXOff };

        readonly ListView list = new ListView { View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, Dock = DockStyle.Fill };
        readonly Label advice = Wrapped(), status = Wrapped();
        readonly Panel serialRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        readonly ComboBox speed = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
        readonly ComboBox flow = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
        readonly CheckBox viaPrinter = new CheckBox { AutoSize = true, Text = "Send through the Windows printer", Visible = false };
        readonly Button again = Btn("Check again"), cut = Btn("Cut test square"), stop = Btn("Stop"), save = Btn("Save report"), copy = Btn("Copy report");
        readonly StringBuilder log = new StringBuilder();
        List<Finding> findings = new List<Finding>();
        string found = "";
        CancellationTokenSource running;

        public MainForm()
        {
            Text = "Plotter connection checker " + Version;
            Font = new Font("Segoe UI", 10f);
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(720, 520);
            MinimumSize = new Size(560, 440);
            StartPosition = FormStartPosition.CenterScreen;

            list.Columns.Add("Status", 110); list.Columns.Add("What is connected", 560);
            foreach (int s in Speeds) speed.Items.Add(s.ToString());
            flow.Items.AddRange(new object[] { "None", "Hardware", "Software" });
            Choose(TestPlan.Serial[0]);
            serialRow.Controls.Add(Inline("COM port speed")); serialRow.Controls.Add(speed);
            serialRow.Controls.Add(Inline("Flow control")); serialRow.Controls.Add(flow);

            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            buttons.Controls.AddRange(new Control[] { cut, stop, again, save, copy });
            var top = Wrapped(); top.Text = "Switch the plotter on and connect it, then choose it below.";

            var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(12) };
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Control[] rows = { top, list, advice, serialRow, viaPrinter, buttons, status };
            foreach (var c in rows)
            {
                page.RowStyles.Add(c == list ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
                page.Controls.Add(c);
            }
            Controls.Add(page);

            list.SelectedIndexChanged += delegate { if (running == null) status.Text = ""; ShowChoice(); };
            again.Click += delegate { Check(); };
            cut.Click += delegate { Cut(); };
            stop.Click += delegate { if (running != null) running.Cancel(); };
            save.Click += delegate { SaveReport(); };
            copy.Click += delegate
            {
                try { Clipboard.SetText(Report()); status.Text = "Report copied. You can paste it into WhatsApp or an email."; }
                catch (Exception e) { status.Text = "Could not copy: " + e.Message; }
            };
            Shown += delegate { Check(); };
            FormClosing += (s, e) =>
            {
                if (running == null) return;
                running.Cancel(); e.Cancel = true; status.Text = "Stopping. Close the window again in a moment.";
            };
            ShowChoice();
        }

        static Label Wrapped() { return new Label { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(3, 6, 3, 6) }; }
        static Label Inline(string t) { return new Label { Text = t, AutoSize = true, Margin = new Padding(3, 7, 3, 0) }; }
        static Button Btn(string t) { return new Button { Text = t, AutoSize = true, Padding = new Padding(6, 2, 6, 2) }; }

        Finding Selected { get { return list.SelectedIndices.Count == 0 ? null : findings[list.SelectedIndices[0]]; } }

        void Choose(Attempt a)
        {
            speed.SelectedIndex = Array.IndexOf(Speeds, a.Baud);
            flow.SelectedIndex = Array.IndexOf(Flows, a.Flow);
        }

        void ShowChoice()
        {
            var f = Selected;
            advice.Text = f != null ? f.Advice : findings.Count > 0 ? "Choose a line above to see what to do." : "";
            serialRow.Visible = f != null && f.Port != null && f.Port.Kind == PortKind.Serial;
            viaPrinter.Visible = f != null && f.Alternative != null;
            if (!viaPrinter.Visible) viaPrinter.Checked = false;
            Enable();
        }

        void Enable()
        {
            bool busy = running != null;
            cut.Enabled = !busy && Selected != null && Selected.Port != null;
            stop.Enabled = busy;
            again.Enabled = list.Enabled = speed.Enabled = flow.Enabled = viaPrinter.Enabled = !busy;
        }

        // Windows can take seconds to answer when a device is faulty, so ask on another thread.
        void Check()
        {
            again.Enabled = cut.Enabled = false; list.Enabled = false; status.Text = "Checking...";
            Background(() =>
            {
                var errors = new List<string>();
                var devices = Devices.Find(errors);
                var result = Diagnosis.Explain(devices);
                Ui(() => ShowFindings(result, errors));
            });
        }

        internal void ShowFindings(List<Finding> result, List<string> errors)
        {
            findings = result;
            list.Items.Clear();
            var text = new StringBuilder();
            foreach (var f in findings)
            {
                string level = f.Level == Level.Ready ? "Ready" : f.Level == Level.Problem ? "Needs fixing" : "Note";
                list.Items.Add(new ListViewItem(new[] { level, f.Title }));
                text.AppendLine("[" + level + "] " + f.Title).AppendLine("    " + f.Technical);
            }
            if (findings.Count == 0) text.AppendLine("No plotter connection found.");
            foreach (var e in errors) text.AppendLine("Could not check " + e);
            found = text.ToString();
            status.Text = errors.Count > 0 ? "Part of the check failed: " + string.Join("; ", errors.ToArray()) : "";
            if (findings.Count > 0) list.Items[0].Selected = true;
            ShowChoice();
            if (findings.Count == 0 && errors.Count == 0)
                advice.Text = "Windows sees no plotter. Check that it is switched on. Try another USB cable, because some only carry power, "
                    + "and plug it straight into the computer without a hub.";
        }

        void Cut()
        {
            var f = Selected; if (f == null || f.Port == null) return;
            var port = viaPrinter.Checked && f.Alternative != null ? f.Alternative : f.Port;
            var a = new Attempt(Speeds[speed.SelectedIndex], Flows[flow.SelectedIndex]);
            if (MessageBox.Show(this,
                "This sends a 10 mm square to:\n\n" + port.Label + "\n\nThe blade will move. Load scrap vinyl, set the blade's start point on the plotter, and keep your hands clear."
                + "\n\nIf this is an ordinary printer, press Cancel, because it would print a page of text.",
                "Cut a test square", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;

            var settings = new SendSettings { Baud = a.Baud, Flow = a.Flow, StallSeconds = 10 };
            string how = port.Label + (port.Kind == PortKind.Serial ? " (" + TestPlan.Describe(a) + ")" : "");
            running = new CancellationTokenSource(); Enable(); status.Text = "Sending...";
            var token = running.Token;
            Background(() =>
            {
                string error = null; bool stopped = false;
                try { Ports.Send(port, TestPlan.SquareBytes, settings, token, n => { }); }
                catch (OperationCanceledException) { stopped = true; }
                catch (Exception e) { error = e.Message; }
                Ui(() => { running.Dispose(); running = null; Enable(); Finished(f, port, a, how, error, stopped); });
            });
        }

        void Finished(Finding f, PortInfo port, Attempt a, string how, string error, bool stopped)
        {
            if (stopped) { Log(how + ": stopped"); status.Text = "Stopped. If the plotter is still moving, use the pause or reset button on its panel."; return; }
            if (error != null)
            {
                Log(how + ": could not send: " + error);
                status.Text = "Could not send: " + error + (port.Kind == PortKind.Serial ? " Close Artcut, SignMaster or any other program that may be using this port." : "");
                return;
            }
            Outcome o;
            using (var q = new OutcomeForm()) { if (q.ShowDialog(this) != DialogResult.OK) { Log(how + ": sent, result not given"); status.Text = "Sent."; return; } o = q.Result; }
            Log(how + ": " + (o == Outcome.Good ? "GOOD, 10 mm square" : o == Outcome.WrongMove ? "moved, but not a 10 mm square" : "sent, no movement"));
            var next = port.Kind == PortKind.Serial && o != Outcome.Good ? TestPlan.Next(a.Baud, a.Flow) : null;
            if (next != null) Choose(next);
            status.Text = TestPlan.Advice(o, port.Kind, next, f.Alternative != null);
        }

        void Log(string s) { log.AppendLine(DateTime.Now.ToString("HH:mm:ss") + "  " + s); }

        public string Report()
        {
            var r = new StringBuilder();
            r.AppendLine("Plotter connection report").AppendLine("Checker " + Version + ", " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            r.AppendLine(WindowsName()).AppendLine().AppendLine("Connections").Append(found).AppendLine();
            r.AppendLine("Test cuts").Append(log.Length == 0 ? "None yet" + Environment.NewLine : log.ToString());
            return r.ToString();
        }

        static string WindowsName()
        {
            string bits = Environment.Is64BitOperatingSystem ? " 64-bit" : " 32-bit";
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    string name = k.GetValue("ProductName") as string ?? "Windows", build = k.GetValue("CurrentBuild") as string ?? "";
                    int b; if (int.TryParse(build, out b) && b >= 22000) name = name.Replace("Windows 10", "Windows 11"); // Windows 11 still calls itself 10 here
                    return name + " build " + build + bits;
                }
            }
            catch (Exception) { return Environment.OSVersion + bits; }
        }

        void SaveReport()
        {
            using (var d = new SaveFileDialog { FileName = "plotter-report.txt", Filter = "Text file|*.txt", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try { File.WriteAllText(d.FileName, Report(), Encoding.UTF8); status.Text = "Report saved."; }
                catch (Exception e) { status.Text = "Could not save: " + e.Message; }
            }
        }

        static void Background(ThreadStart work) { new Thread(work) { IsBackground = true }.Start(); }

        void Ui(MethodInvoker a)
        {
            try { BeginInvoke(a); } catch (InvalidOperationException) { /* the window was closed meanwhile */ }
        }
    }

    class OutcomeForm : Form
    {
        public Outcome Result;
        public OutcomeForm()
        {
            Text = "What did the plotter do?"; Font = new Font("Segoe UI", 10f); FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            var p = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Padding = new Padding(16) };
            p.Controls.Add(new Label { Text = "Wait for the plotter to finish, then measure the square.", AutoSize = true, Margin = new Padding(3, 3, 3, 10) });
            Add(p, "It cut a square of 10 mm", Outcome.Good);
            Add(p, "It moved, but the shape or size is wrong", Outcome.WrongMove);
            Add(p, "Nothing happened", Outcome.Nothing);
            Controls.Add(p);
        }
        void Add(Control p, string text, Outcome o)
        {
            var b = new Button { Text = text, Width = 340, Height = 36 };
            b.Click += delegate { Result = o; DialogResult = DialogResult.OK; };
            p.Controls.Add(b);
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}

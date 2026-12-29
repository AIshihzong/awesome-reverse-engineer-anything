using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace CutterPlugin.Setup
{
    static class Program
    {
        [STAThread]
        static void Main() { Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); Application.Run(new SetupForm()); }
    }

    public class SetupForm : Form
    {
        readonly CheckedListBox list = new CheckedListBox { CheckOnClick = true, IntegralHeight = false };
        public SetupForm()
        {
            Text = "Cutter plugin setup"; Font = new Font("Segoe UI", 9); ClientSize = new Size(500, 330); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            Controls.Add(new Label { Text = "Choose the CorelDRAW versions to add the cutter plugin to. Close CorelDRAW first.", Bounds = new Rectangle(14, 12, 470, 36) });
            list.Bounds = new Rectangle(14, 50, 472, 180); Controls.Add(list);
            var add = new Button { Text = "Install", Bounds = new Rectangle(396, 284, 90, 32) }; add.Click += (s, e) => Run(Installer.Install, "Installed. Start CorelDRAW and look for the Cut button on the standard toolbar, or Window > Dockers > Cutter.\n\nIf neither is there, hold F8 while CorelDRAW starts. This resets your workspace, so export any custom toolbars first.");
            var del = new Button { Text = "Remove", Bounds = new Rectangle(300, 284, 90, 32) }; del.Click += (s, e) => Run(c => { if (c.Installed) Installer.Remove(c); }, "Removed.");
            var browse = new Button { Text = "Not listed? Find CorelDRW.exe...", Bounds = new Rectangle(14, 238, 220, 28) }; browse.Click += (s, e) => Browse();
            Controls.AddRange(new Control[] { add, del, browse });
            Fill(Installer.Find());
        }

        void Fill(IEnumerable<CorelInstall> found)
        {
            list.Items.Clear();
            foreach (var c in found) list.Items.Add(c, true);
        }

        void Browse()
        {
            using (var d = new OpenFileDialog { Filter = "CorelDRAW|CorelDRW.exe" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var v = Installer.FileVersion(d.FileName);
                if (v.Major < Installer.FirstSupported) { MessageBox.Show(this, "This plugin needs CorelDRAW X7 or newer.", Text); return; }
                list.Items.Add(new CorelInstall { ProgramsDir = Path.GetDirectoryName(d.FileName), Version = v }, true);
            }
        }

        void Run(Action<CorelInstall> action, string done)
        {
            var chosen = list.CheckedItems.Cast<CorelInstall>().ToList();
            if (chosen.Count == 0) { MessageBox.Show(this, "Tick at least one CorelDRAW version.", Text); return; }
            if (Process.GetProcessesByName("CorelDRW").Length > 0) { MessageBox.Show(this, "CorelDRAW is running. Save your work, close it, then try again.", Text); return; }
            try { foreach (var c in chosen) action(c); }
            catch (Exception e) { MessageBox.Show(this, "That did not finish. " + e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); Fill(list.Items.Cast<CorelInstall>().ToList()); return; }
            Fill(list.Items.Cast<CorelInstall>().ToList());
            MessageBox.Show(this, done, Text);
        }
    }
}

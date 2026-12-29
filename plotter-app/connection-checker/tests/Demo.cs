using System; using System.Collections.Generic; using System.IO; using System.Windows.Forms; using PlotterLink; using PlotterChecker;
// Opens the real window with made-up devices; the "plotter" is a file, demo-out.txt.
static class Demo
{
    [STAThread] static void Main()
    {
        File.WriteAllText("demo-out.txt", "");
        var devices = new[] {
            new Device { InstanceId = @"USB\VID_0483&PID_5720\1", UsbPrinterPath = Path.GetFullPath("demo-out.txt"), UsbPort = "USB002", PrinterId = "Example Cutter", Queues = { "Cutter" } },
            new Device { InstanceId = @"USB\VID_1A86&PID_7523\5", Class = "Ports", ComPort = "COM77", Name = "USB-SERIAL CH340 (COM77)", Service = "CH341SER_A64" },
            new Device { InstanceId = @"USB\VID_0403&PID_6001\1", Problem = 28, Name = "FT232R USB UART" } };
        var f = new MainForm(); var t = new Timer { Interval = 1500 };
        t.Tick += delegate { t.Stop(); f.ShowFindings(Diagnosis.Explain(devices), new List<string>()); };
        f.Shown += delegate { t.Start(); }; f.FormClosed += delegate { File.WriteAllText("demo-report.txt", f.Report()); };
        Application.Run(f);
    }
}

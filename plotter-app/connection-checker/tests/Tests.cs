using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Text;
using System.Threading;
using PlotterLink;
using PlotterChecker;

static class Tests
{
    static int bad, count;
    static void Is(bool ok, string what) { count++; if (!ok) { bad++; Console.WriteLine("FAIL " + what); } }
    static Finding One(params Device[] d) { var r = Diagnosis.Explain(d); return r.Count == 1 ? r[0] : null; }
    static bool Has(Finding f, Level l, string title) { return f != null && f.Level == l && f.Title.Contains(title); }

    // Tests.exe COM9 job|stall|stop : run by serial_test.py, which plays the plotter
    static int Com(string name, string mode)
    {
        var port = new PortInfo { Kind = PortKind.Serial, Address = name };
        var job = new byte[mode == "job" ? 1500 : 400000]; for (int i = 0; i < job.Length; i++) job[i] = (byte)(32 + i % 90);
        var stop = new CancellationTokenSource(); Timer t = mode == "stop" ? new Timer(_ => stop.Cancel(), null, 1500, -1) : null;
        var start = DateTime.Now; string end = "sent";
        try { Ports.Send(port, job, new SendSettings { StallSeconds = mode == "stall" ? 2 : 0 }, stop.Token, n => { }); }
        catch (OperationCanceledException) { end = "stopped"; }
        catch (IOException e) { end = e.Message; }
        Console.WriteLine(end + " after " + (int)(DateTime.Now - start).TotalSeconds + "s"); GC.KeepAlive(t);
        return 0;
    }

    static int Main(string[] a)
    {
        if (a.Length == 2) return Com(a[0], a[1]);
        // devices
        var ch = new Device { InstanceId = @"USB\VID_1A86&PID_7523\5&1", Class = "Ports", ComPort = "COM5", Name = "USB-SERIAL CH340 (COM5)" };
        Is(Has(One(ch), Level.Ready, "COM5: CH340") && One(ch).Port.Address == "COM5", "CH340 ready");
        var none = new Device { InstanceId = @"USB\VID_1A86&PID_7523\5&1", Problem = 28, Name = "USB2.0-Serial" };
        Is(Has(One(none), Level.Problem, "Driver missing: CH340") && One(none).Advice.Contains("wch-ic.com") && One(none).Port == null, "CH340 no driver");
        var ftUsb = new Device { InstanceId = @"USB\VID_0403&PID_6001\A1", Service = "FTDIBUS" };
        var ftCom = new Device { InstanceId = @"FTDIBUS\VID_0403+PID_6001+A1A\0000", Class = "Ports", ComPort = "COM3", Name = "USB Serial Port (COM3)" };
        Is(Has(One(ftUsb, ftCom), Level.Ready, "COM3: FTDI"), "FTDI pair shows once");
        Is(Has(One(ftUsb), Level.Problem, "without a COM port"), "FTDI half installed");
        var up = new Device { InstanceId = @"USB\VID_0483&PID_5720\1", UsbPrinterPath = @"\\?\usb#x", UsbPort = "USB002", PrinterId = "Acme Cutter", Queues = { "Cutter" } };
        Is(Has(One(up), Level.Ready, "USB002: Acme Cutter") && One(up).Port.Kind == PortKind.UsbPrinter && One(up).Alternative.Address == "Cutter", "USB printer port");
        Is(Has(One(new Device { InstanceId = @"USB\VID_0000&PID_0002\1", Problem = 43 }), Level.Problem, "cannot read"), "bad cable");
        Is(One(new Device { InstanceId = @"USB\VID_067B&PID_2303\1", Problem = 10 }).Advice.Contains("Windows 11"), "old Prolific");
        Is(Diagnosis.Explain(new[] { new Device { InstanceId = @"USB\VID_046D&PID_C077\1", Name = "Mouse", Class = "Mouse" } }).Count == 0, "mouse ignored");
        Is(Has(One(new Device { InstanceId = @"ACPI\PNP0501\1", Class = "Ports", ComPort = "COM1" }), Level.Ready, "built-in"), "built-in port");
        var bt = new Device { InstanceId = @"BTHENUM\{1}\7", Class = "Ports", ComPort = "COM2" };
        var order = Diagnosis.Explain(new[] { none, bt, ch });
        Is(order[0].Title.StartsWith("COM5") && order[1].Title.Contains("Bluetooth") && order[2].Level == Level.Problem, "order");
        Is(!One(up).Technical.Contains(@"\1"), "no serial number in report");
        Is(Devices.ParsePrinterId("MFG:Acme;CMD:HPGL;MDL:X1;") == "Acme X1" && Devices.ParsePrinterId("junk") == "", "printer id");

        // plan
        Is(TestPlan.Next(9600, Handshake.None).Baud == 38400 && TestPlan.Next(38400, Handshake.RequestToSend) == null, "next settings");
        int minX = 0, maxX = 0, maxY = 0, x0 = -1, y0 = -1; bool down = false;
        foreach (var c in TestPlan.Square.Split(';').Where(c => c.Length > 2))
        {
            var n = c.Substring(2).Split(',').Select(int.Parse).ToArray(); down = c.StartsWith("PD");
            minX = Math.Min(minX, n[0]); maxX = Math.Max(maxX, n[0]); maxY = Math.Max(maxY, n[1]); x0 = n[0]; y0 = n[1];
        }
        Is(maxX == 400 && maxY == 400 && minX == 0 && x0 == 0 && y0 == 0 && !down, "square is 10 mm, closes, ends pen up");

        // USB write path, using a file in place of the device: Windows only
        if (Path.DirectorySeparatorChar == '\\')
        {
            string f = Path.GetTempFileName();
            Ports.Send(new PortInfo { Kind = PortKind.UsbPrinter, Address = f }, TestPlan.SquareBytes, new SendSettings { StallSeconds = 5 }, CancellationToken.None, n => { });
            Is(File.ReadAllText(f) == TestPlan.Square, "USB write");
            var errors = new List<string>(); var found = Devices.Find(errors);
            foreach (var e in errors) Console.WriteLine("search error: " + e);
            Is(errors.Count == 0, "device search runs"); Console.WriteLine("devices seen: " + found.Count);
            foreach (var x in Diagnosis.Explain(found)) Console.WriteLine("  " + x.Title);
        }
        Console.WriteLine(count - bad + " of " + count + " passed");
        return bad;
    }
}

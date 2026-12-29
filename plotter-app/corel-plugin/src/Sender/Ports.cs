using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace CutterPlugin
{
    public enum PortKind { Serial, UsbPrinter, WindowsPrinter, File }

    public class PortInfo
    {
        public PortKind Kind; public string Address, Label;
        public string Key { get { return Kind + "|" + Address; } }
        public override string ToString() { return Label; }
    }

    public class SerialSettings { public int Baud = 9600; public Handshake Flow = Handshake.None; } // None works on a real Redsail RS720C (RedsailCut project)

    /// <summary>Finds every way a plotter can be attached, and sends to it.</summary>
    public static class Ports
    {
        public static List<PortInfo> Find()
        {
            var r = new List<PortInfo>();
            Try(() => { foreach (var u in UsbPrinterPaths()) r.Add(new PortInfo { Kind = PortKind.UsbPrinter, Address = u, Label = "USB plotter, direct (" + UsbName(u) + ")" }); });
            Try(() => { foreach (var c in SerialPort.GetPortNames().Distinct().OrderBy(n => n.Length).ThenBy(n => n)) r.Add(new PortInfo { Kind = PortKind.Serial, Address = c, Label = c + " (serial or USB COM port)" }); });
            Try(() => { foreach (string p in System.Drawing.Printing.PrinterSettings.InstalledPrinters) r.Add(new PortInfo { Kind = PortKind.WindowsPrinter, Address = p, Label = "Windows printer: " + p }); });
            r.Add(new PortInfo { Kind = PortKind.File, Address = "", Label = "Save to a file" });
            return r;
        }

        static void Try(Action a) { try { a(); } catch (Exception) { /* one kind of port missing must not hide the others */ } }

        static string UsbName(string path)
        {
            // \\?\usb#vid_xxxx&pid_xxxx#serial#{guid}
            var p = path.Split('#');
            return p.Length > 1 ? p[1].ToUpperInvariant().Replace("&", " ") : "USB";
        }

        public static void Send(PortInfo port, byte[] data, SerialSettings serial, CancellationToken stop, Action<int> progress)
        {
            switch (port.Kind)
            {
                case PortKind.Serial: SendSerial(port.Address, data, serial, stop, progress); break;
                case PortKind.UsbPrinter: SendUsb(port.Address, data, stop, progress); break;
                case PortKind.WindowsPrinter: SendSpooler(port.Address, data); progress(data.Length); break;
                case PortKind.File: File.WriteAllBytes(port.Address, data); progress(data.Length); break;
            }
        }

        static void SendSerial(string name, byte[] data, SerialSettings s, CancellationToken stop, Action<int> progress)
        {
            using (var p = new SerialPort(name, s.Baud, Parity.None, 8, StopBits.One))
            {
                p.Handshake = s.Flow;
                p.WriteBufferSize = 4096;
                p.Open();
                p.DtrEnable = true;
                if (s.Flow == Handshake.None || s.Flow == Handshake.XOnXOff) p.RtsEnable = true;
                try
                {
                    // Keep little in Windows' own buffer so Stop takes effect quickly.
                    for (int i = 0; i < data.Length; i += 256)
                    {
                        WaitUntil(p, 512, stop);
                        int n = Math.Min(256, data.Length - i);
                        p.Write(data, i, n);
                        progress(i + n);
                    }
                    WaitUntil(p, 0, stop); // closing earlier would lose the end of the job
                }
                catch (OperationCanceledException) { p.DiscardOutBuffer(); throw; }
            }
        }

        static void WaitUntil(SerialPort p, int max, CancellationToken stop)
        {
            while (true)
            {
                stop.ThrowIfCancellationRequested();
                if (p.BytesToWrite <= max) return;
                Thread.Sleep(20);
            }
        }

        // ---- USB printer-class plotters, reached through Windows' built-in usbprint driver; no printer needs to be installed.

        static Guid usbPrint = new Guid("28d78fad-5a12-11d1-ae5b-0000f803a8c2");

        static List<string> UsbPrinterPaths()
        {
            var r = new List<string>();
            IntPtr set = SetupDiGetClassDevs(ref usbPrint, null, IntPtr.Zero, 0x12); // present, device interface
            if (set == new IntPtr(-1)) return r;
            try
            {
                var d = new InterfaceData(); d.Size = Marshal.SizeOf(typeof(InterfaceData));
                for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref usbPrint, i, ref d); i++)
                {
                    int need;
                    SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out need, IntPtr.Zero);
                    if (need <= 0) continue;
                    IntPtr buf = Marshal.AllocHGlobal(need);
                    try
                    {
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (SetupDiGetDeviceInterfaceDetail(set, ref d, buf, need, out need, IntPtr.Zero))
                            r.Add(Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4)));
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return r;
        }

        static void SendUsb(string path, byte[] data, CancellationToken stop, Action<int> progress)
        {
            using (var h = CreateFile(path, 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
                // A write waits while the plotter is busy cutting; cancelling unblocks it.
                using (stop.Register(() => { try { CancelIoEx(h, IntPtr.Zero); } catch (ObjectDisposedException) { } }))
                {
                    for (int i = 0; i < data.Length;)
                    {
                        stop.ThrowIfCancellationRequested();
                        int n = Math.Min(512, data.Length - i), done;
                        var part = new byte[n]; Buffer.BlockCopy(data, i, part, 0, n);
                        if (!WriteFile(h, part, n, out done, IntPtr.Zero))
                        {
                            int err = Marshal.GetLastWin32Error();
                            stop.ThrowIfCancellationRequested();
                            throw new Win32Exception(err);
                        }
                        if (done == 0) throw new IOException("The plotter stopped accepting data.");
                        i += done;
                        progress(i);
                    }
                }
            }
        }

        // ---- Any installed Windows printer, sent raw so the driver does not redraw the job.

        static void SendSpooler(string printer, byte[] data)
        {
            IntPtr h;
            if (!OpenPrinter(printer, out h, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var doc = new DocInfo { Name = "Cutter job", Type = "RAW" };
                if (StartDocPrinter(h, 1, doc) == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
                try
                {
                    int done;
                    if (!WritePrinter(h, data, data.Length, out done)) throw new Win32Exception(Marshal.GetLastWin32Error());
                    if (done != data.Length) throw new IOException("Windows accepted only part of the job.");
                }
                finally { EndDocPrinter(h); }
            }
            finally { ClosePrinter(h); }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct InterfaceData { public int Size; public Guid Class; public int Flags; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        class DocInfo { public string Name; public string Output; public string Type; }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, string e, IntPtr w, int f);
        [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref InterfaceData o);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetDeviceInterfaceDetailW")] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref InterfaceData d, IntPtr b, int n, out int need, IntPtr x);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFile(string n, uint a, int share, IntPtr s, int c, int f, IntPtr t);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteFile(SafeFileHandle h, byte[] b, int n, out int done, IntPtr o);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CancelIoEx(SafeFileHandle h, IntPtr o);
        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "OpenPrinterW")] static extern bool OpenPrinter(string n, out IntPtr h, IntPtr d);
        [DllImport("winspool.drv", SetLastError = true)] static extern bool ClosePrinter(IntPtr h);
        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "StartDocPrinterW")] static extern int StartDocPrinter(IntPtr h, int l, [In] DocInfo d);
        [DllImport("winspool.drv", SetLastError = true)] static extern bool EndDocPrinter(IntPtr h);
        [DllImport("winspool.drv", SetLastError = true)] static extern bool WritePrinter(IntPtr h, byte[] b, int n, out int done);
    }
}

// Shared by the connection checker, the cutting app and the CorelDRAW plugin.
// Started as Ports.cs in corel-cutter-plugin. Uses only .NET Framework 4.0 features.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace PlotterLink
{
    public enum PortKind { Serial, UsbPrinter, WindowsPrinter, File }

    public class PortInfo
    {
        public PortKind Kind; public string Address, Label;
        public string Key { get { return Kind + "|" + Address; } }
        public override string ToString() { return Label; }
    }

    public class SendSettings
    {
        // Used by COM ports only.
        public int Baud = 9600;
        public Handshake Flow = Handshake.None;
        /// <summary>Give up when the plotter accepts nothing for this long. 0 waits for ever: right for long
        /// jobs, because a plotter that is busy cutting accepts nothing until it catches up.</summary>
        public int StallSeconds = 0;
    }

    /// <summary>Sends HPGL bytes to a plotter over any kind of connection.</summary>
    public static class Ports
    {
        /// <summary>Returns when the job is sent. Throws OperationCanceledException after a stop. progress gets
        /// the number of bytes sent so far, on another thread. Call this away from the window's own thread.</summary>
        public static void Send(PortInfo port, byte[] data, SendSettings settings, CancellationToken stop, Action<int> progress)
        {
            // The sending has its own thread, because a poor driver can hold a write for ever even after it is
            // cancelled. Then that thread is left behind and the program stays usable.
            Exception failure = null; int last = Environment.TickCount;
            using (var inner = new CancellationTokenSource())
            {
                var token = inner.Token;
                var worker = new Thread(() =>
                {
                    try { SendNow(port, data, settings, token, n => { Thread.VolatileWrite(ref last, Environment.TickCount); progress(n); }); }
                    catch (Exception e) { failure = e; }
                }) { IsBackground = true };
                worker.Start();
                bool stalled = false;
                while (!worker.Join(50))
                {
                    stalled = settings.StallSeconds > 0 && Environment.TickCount - Thread.VolatileRead(ref last) > settings.StallSeconds * 1000;
                    if (!stalled && !stop.IsCancellationRequested) continue;
                    inner.Cancel();
                    bool ended = worker.Join(3000);
                    if (ended && failure == null) return; // the last bytes went out just in time
                    if (stalled) throw new IOException("The plotter is not accepting data. Check that it is switched on, online and not paused.");
                    throw new OperationCanceledException(stop);
                }
            }
            if (failure is Win32Exception || failure is IOException) throw new IOException(failure.Message, failure);
            if (failure != null) throw new InvalidOperationException(failure.Message, failure);
        }

        static void SendNow(PortInfo port, byte[] data, SendSettings settings, CancellationToken stop, Action<int> progress)
        {
            switch (port.Kind)
            {
                case PortKind.Serial: SendSerial(port.Address, data, settings, stop, progress); break;
                case PortKind.UsbPrinter: SendUsb(port.Address, data, stop, progress); break;
                case PortKind.WindowsPrinter: SendSpooler(port.Address, data); progress(data.Length); break;
                case PortKind.File: File.WriteAllBytes(port.Address, data); progress(data.Length); break;
            }
        }

        static void SendSerial(string name, byte[] data, SendSettings s, CancellationToken stop, Action<int> progress)
        {
            const int Chunk = 64; // small pieces: these plotters have little memory
            using (var p = new SerialPort(name, s.Baud, Parity.None, 8, StopBits.One))
            {
                p.Handshake = s.Flow;
                p.WriteBufferSize = 4096;
                p.Open();
                p.DtrEnable = true;
                if (s.Flow == Handshake.None || s.Flow == Handshake.XOnXOff) p.RtsEnable = true;
                Thread.Sleep(300); // an RS720C ignored data sent straight after these lines were raised
                try
                {
                    // Clearing the buffer also releases a write that is waiting for the plotter.
                    using (stop.Register(() => Discard(p)))
                    {
                        for (int i = 0; i < data.Length; i += Chunk)
                        {
                            WaitUntil(p, 2 * Chunk, stop);
                            int n = Math.Min(Chunk, data.Length - i);
                            p.Write(data, i, n);
                            progress(i + n);
                        }
                        WaitUntil(p, 0, stop);
                    }
                    // Windows can report an empty buffer while the USB chip still holds the last bytes.
                    Thread.Sleep(200 + 256 * 10 * 1000 / s.Baud);
                }
                catch (Exception)
                {
                    Discard(p);
                    stop.ThrowIfCancellationRequested();
                    throw;
                }
            }
        }

        static void Discard(SerialPort p)
        {
            try { p.DiscardOutBuffer(); } catch (Exception) { /* already closed or unplugged */ }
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

        // USB printer-class plotters, through the USB driver built into Windows. No printer needs to be installed.
        static void SendUsb(string path, byte[] data, CancellationToken stop, Action<int> progress)
        {
            using (var h = CreateFile(path, 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
                // A write waits while the plotter is busy; cancelling releases it. Repeated, in case a cancel
                // lands between two writes.
                using (new Timer(_ =>
                {
                    try { if (stop.IsCancellationRequested) CancelIoEx(h, IntPtr.Zero); } catch (ObjectDisposedException) { }
                }, null, 100, 100))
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

        // An installed Windows printer, sent raw so that its driver does not redraw the job.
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

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        class DocInfo { public string Name; public string Output; public string Type; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern SafeFileHandle CreateFile(string n, uint a, int share, IntPtr s, int c, int f, IntPtr t);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteFile(SafeFileHandle h, byte[] b, int n, out int done, IntPtr o);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CancelIoEx(SafeFileHandle h, IntPtr o);
        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "OpenPrinterW")] static extern bool OpenPrinter(string n, out IntPtr h, IntPtr d);
        [DllImport("winspool.drv", SetLastError = true)] static extern bool ClosePrinter(IntPtr h);
        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "StartDocPrinterW")] static extern int StartDocPrinter(IntPtr h, int l, [In] DocInfo d);
        [DllImport("winspool.drv", SetLastError = true)] static extern bool EndDocPrinter(IntPtr h);
        [DllImport("winspool.drv", SetLastError = true)] static extern bool WritePrinter(IntPtr h, byte[] b, int n, out int done);
    }
}

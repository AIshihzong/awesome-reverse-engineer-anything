using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace PlotterLink
{
    /// <summary>One device as Windows describes it.</summary>
    public class Device
    {
        public string InstanceId = "", HardwareId = "", Name = "", Service = "", Class = "";
        public int Problem;            // Device Manager problem code, 0 when working
        public string ComPort;         // COM3
        public string UsbPrinterPath;  // \\?\usb#vid_... : set for USB printer ports
        public string UsbPort;         // USB002
        public string PrinterId = "";  // the name the machine gives itself
        public List<string> Queues = new List<string>(); // Windows printers installed on UsbPort
    }

    /// <summary>Asks Windows which devices are plugged in now.</summary>
    public static class Devices
    {
        static Guid usbPrint = new Guid("28d78fad-5a12-11d1-ae5b-0000f803a8c2");

        /// <summary>errors receives any part of the search that failed, so it is never mistaken for "nothing found".</summary>
        public static List<Device> Find(List<string> errors)
        {
            var all = new List<Device>();
            Try(errors, "devices", () => all.AddRange(Present()));
            Try(errors, "USB printer ports", () =>
            {
                foreach (var p in UsbPrinters())
                {
                    var known = all.FirstOrDefault(d => Same(d.InstanceId, p.InstanceId));
                    if (known == null) { all.Add(p); continue; }
                    known.UsbPrinterPath = p.UsbPrinterPath; known.UsbPort = p.UsbPort; known.PrinterId = p.PrinterId;
                }
            });
            Try(errors, "Windows printers", () =>
            {
                foreach (var d in all.Where(d => d.UsbPort != null)) d.Queues = QueuesOn(d.UsbPort);
            });
            Try(errors, "COM ports", () =>
            {
                // Catches ports made by drivers that do not list themselves in the usual place.
                foreach (var c in SerialPort.GetPortNames().Distinct())
                    if (!all.Any(d => Same(d.ComPort, c))) all.Add(new Device { ComPort = c, Name = c, Class = "Ports" });
            });
            return all;
        }

        static void Try(List<string> errors, string what, Action a)
        {
            try { a(); } catch (Exception e) { errors.Add(what + ": " + e.Message); }
        }

        internal static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        static IEnumerable<Device> Present()
        {
            var r = new List<Device>();
            IntPtr set = SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, 0x2 | 0x4); // present, all classes
            if (set == new IntPtr(-1)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var info = NewInfo();
                for (int i = 0; SetupDiEnumDeviceInfo(set, i, ref info); i++)
                {
                    var d = new Device { InstanceId = InstanceId(set, ref info), Class = Text(set, ref info, 7) };
                    bool ports = Same(d.Class, "Ports");
                    if (!ports && !d.InstanceId.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase)) continue;
                    d.HardwareId = Text(set, ref info, 1);
                    d.Name = Text(set, ref info, 12);
                    if (d.Name == "") d.Name = Text(set, ref info, 0);
                    d.Service = Text(set, ref info, 4);
                    int status, problem;
                    if (CM_Get_DevNode_Status(out status, out problem, info.DevInst, 0) == 0 && (status & 0x400) != 0) d.Problem = problem;
                    if (ports)
                    {
                        string port = KeyText(SetupDiOpenDevRegKey(set, ref info, 1, 0, 1, 0x20019), "PortName");
                        if (port != null && port.StartsWith("COM", StringComparison.OrdinalIgnoreCase)) d.ComPort = port;
                    }
                    r.Add(d);
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return r;
        }

        static IEnumerable<Device> UsbPrinters()
        {
            var r = new List<Device>();
            IntPtr set = SetupDiGetClassDevsG(ref usbPrint, null, IntPtr.Zero, 0x12); // present, device interface
            if (set == new IntPtr(-1)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var face = new InterfaceData(); face.Size = Marshal.SizeOf(typeof(InterfaceData));
                for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref usbPrint, i, ref face); i++)
                {
                    int need;
                    var info = NewInfo();
                    SetupDiGetDeviceInterfaceDetail(set, ref face, IntPtr.Zero, 0, out need, ref info);
                    if (need <= 0) continue;
                    IntPtr buf = Marshal.AllocHGlobal(need);
                    try
                    {
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref face, buf, need, out need, ref info)) continue;
                        var d = new Device
                        {
                            UsbPrinterPath = Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4)),
                            InstanceId = InstanceId(set, ref info),
                            HardwareId = Text(set, ref info, 1),
                            Name = Text(set, ref info, 0),
                            Service = Text(set, ref info, 4)
                        };
                        d.UsbPort = UsbPortName(SetupDiOpenDeviceInterfaceRegKey(set, ref face, 0, 0x20019));
                        d.PrinterId = PrinterId(d.UsbPrinterPath);
                        r.Add(d);
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return r;
        }

        static string UsbPortName(IntPtr key)
        {
            using (var k = Open(key))
            {
                if (k == null) return null;
                object number = k.GetValue("Port Number");
                return number is int ? (k.GetValue("Base Name") as string ?? "USB") + ((int)number).ToString("000") : null;
            }
        }

        /// <summary>Printers have to name themselves (IEEE 1284). Asking does not print or move anything.</summary>
        static string PrinterId(string path)
        {
            using (var h = Ports.CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) return "";
                var b = new byte[1024]; int n;
                if (!DeviceIoControl(h, 0x220034, null, 0, b, b.Length, out n, IntPtr.Zero) || n <= 2) return "";
                return ParsePrinterId(Encoding.ASCII.GetString(b, 2, n - 2));
            }
        }

        /// <summary>"MFG:Acme;CMD:HPGL;MDL:X1;" becomes "Acme X1".</summary>
        public static string ParsePrinterId(string id)
        {
            string maker = "", model = "";
            foreach (var part in id.Split(';'))
            {
                int c = part.IndexOf(':'); if (c < 0) continue;
                string k = part.Substring(0, c).Trim().ToUpperInvariant(), v = part.Substring(c + 1).Trim(' ', '\0');
                if (k == "MFG" || k == "MANUFACTURER") maker = v;
                if (k == "MDL" || k == "MODEL") model = v;
            }
            return (maker + " " + model).Trim();
        }

        static List<string> QueuesOn(string port)
        {
            var r = new List<string>();
            using (var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Print\Printers"))
            {
                if (root == null) return r;
                foreach (var name in root.GetSubKeyNames())
                    using (var k = root.OpenSubKey(name))
                        if (k != null && ((k.GetValue("Port") as string) ?? "").Split(',').Any(p => Same(p.Trim().TrimEnd(':'), port)))
                            r.Add(k.GetValue("Name") as string ?? name);
            }
            return r;
        }

        static RegistryKey Open(IntPtr key)
        {
            return key == IntPtr.Zero || key == new IntPtr(-1) ? null : RegistryKey.FromHandle(new SafeRegistryHandle(key, true));
        }

        static string KeyText(IntPtr key, string value) { using (var k = Open(key)) return k == null ? null : k.GetValue(value) as string; }

        static InfoData NewInfo() { var i = new InfoData(); i.Size = Marshal.SizeOf(typeof(InfoData)); return i; }

        static string InstanceId(IntPtr set, ref InfoData info)
        {
            var sb = new StringBuilder(512); int n;
            return SetupDiGetDeviceInstanceId(set, ref info, sb, sb.Capacity, out n) ? sb.ToString() : "";
        }

        static string Text(IntPtr set, ref InfoData info, int property)
        {
            var b = new byte[4096]; int type, n;
            if (!SetupDiGetDeviceRegistryProperty(set, ref info, property, out type, b, b.Length, out n)) return "";
            string s = Encoding.Unicode.GetString(b, 0, n); int end = s.IndexOf('\0'); // first of a list is the most exact
            return end < 0 ? s : s.Substring(0, end);
        }

        [StructLayout(LayoutKind.Sequential)] struct InterfaceData { public int Size; public Guid Class; public int Flags; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)] struct InfoData { public int Size; public Guid Class; public int DevInst; public IntPtr Reserved; }

        const string S = "setupapi.dll";
        [DllImport(S, CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetClassDevsW")] static extern IntPtr SetupDiGetClassDevs(IntPtr g, string e, IntPtr w, int f);
        [DllImport(S, CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetClassDevsW")] static extern IntPtr SetupDiGetClassDevsG(ref Guid g, string e, IntPtr w, int f);
        [DllImport(S, SetLastError = true)] static extern bool SetupDiEnumDeviceInfo(IntPtr s, int i, ref InfoData d);
        [DllImport(S, SetLastError = true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref InterfaceData o);
        [DllImport(S, CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetDeviceInterfaceDetailW")] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref InterfaceData d, IntPtr b, int n, out int need, ref InfoData i);
        [DllImport(S, CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetDeviceInstanceIdW")] static extern bool SetupDiGetDeviceInstanceId(IntPtr s, ref InfoData d, StringBuilder b, int n, out int need);
        [DllImport(S, CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetDeviceRegistryPropertyW")] static extern bool SetupDiGetDeviceRegistryProperty(IntPtr s, ref InfoData d, int p, out int type, byte[] b, int n, out int need);
        [DllImport(S, SetLastError = true)] static extern IntPtr SetupDiOpenDevRegKey(IntPtr s, ref InfoData d, int scope, int profile, int type, int access);
        [DllImport(S, SetLastError = true)] static extern IntPtr SetupDiOpenDeviceInterfaceRegKey(IntPtr s, ref InterfaceData d, int reserved, int access);
        [DllImport(S)] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [DllImport("cfgmgr32.dll")] static extern int CM_Get_DevNode_Status(out int status, out int problem, int devInst, int flags);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] i, int ni, byte[] o, int no, out int n, IntPtr x);
    }
}

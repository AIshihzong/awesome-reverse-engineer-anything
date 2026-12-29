using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PlotterLink
{
    public enum Level { Ready, Problem, Note }

    /// <summary>What one device means for somebody trying to cut, in plain words.</summary>
    public class Finding
    {
        public Level Level; public string Title, Advice, Technical;
        public PortInfo Port;       // null when nothing can be sent
        public PortInfo Alternative; // the installed Windows printer on the same port, if any
        public override string ToString() { return Title; }
    }

    public static class Diagnosis
    {
        public static List<Finding> Explain(IList<Device> devices)
        {
            return devices.Select(d => One(d, devices)).Where(f => f != null)
                .OrderBy(f => f.Level).ThenBy(f => Unlikely(f) ? 1 : 0).ToList();
        }

        static bool Unlikely(Finding f) { return f.Title.Contains("Bluetooth") || f.Title.Contains("built-in"); }

        static Finding One(Device d, IList<Device> all)
        {
            string id = Id(d), chip = Chip(id);
            var f = new Finding { Technical = Technical(d, id, chip) };

            if (d.Problem != 0) return Broken(d, id, chip, f);

            if (d.UsbPrinterPath != null)
            {
                string name = d.PrinterId != "" ? d.PrinterId : "unnamed device";
                f.Title = "USB printer port" + (d.UsbPort != null ? " " + d.UsbPort : "") + ": " + name;
                f.Advice = "Windows can reach this device and no extra driver is needed. It could be your plotter or an ordinary printer, "
                    + "so check the name. If you are not sure, unplug the plotter and press Check again to see which one disappears.";
                f.Port = new PortInfo { Kind = PortKind.UsbPrinter, Address = d.UsbPrinterPath, Label = f.Title };
                if (d.Queues.Count > 0)
                    f.Alternative = new PortInfo { Kind = PortKind.WindowsPrinter, Address = d.Queues[0], Label = "Windows printer \"" + d.Queues[0] + "\"" };
                return f;
            }

            if (d.ComPort != null)
            {
                bool bluetooth = d.InstanceId.StartsWith("BTH", StringComparison.OrdinalIgnoreCase);
                bool usb = id != "";
                f.Title = d.ComPort + ": " + (bluetooth ? "Bluetooth port" : usb ? (chip ?? "USB serial port") : d.InstanceId == "" ? "serial port" : "built-in serial port");
                f.Advice = bluetooth ? "This belongs to a Bluetooth device, so it is probably not your plotter."
                    : usb ? "The driver is working. Your plotter can be used on " + d.ComPort + "."
                    : "If this port appears only when the plotter is plugged in, it is your plotter. Otherwise use it only for a plotter on a 9-pin serial cable.";
                f.Port = new PortInfo { Kind = PortKind.Serial, Address = d.ComPort, Label = f.Title };
                return f;
            }

            if (id.StartsWith("0403:") && Devices.Same(d.Service, "FTDIBUS"))
            {
                // The FTDI driver makes the COM port as a second device. Say nothing when that one exists.
                if (all.Any(o => o.ComPort != null && o.InstanceId.StartsWith("FTDIBUS", StringComparison.OrdinalIgnoreCase))) return null;
                f.Level = Level.Problem; f.Title = "FTDI USB chip without a COM port";
                f.Advice = "The first half of the driver is installed but the COM port is missing. Install the FTDI driver again from ftdichip.com, then unplug the plotter and plug it back in.";
                return f;
            }
            if (id == "1A86:5512")
            {
                f.Level = Level.Note; f.Title = "CH341 USB chip in a mode that has no COM port";
                f.Advice = "If this is your plotter, save the report and send it to the person who gave you this program. It needs a different way of sending.";
                return f;
            }
            if (id == "0483:5750")
            {
                f.Level = Level.Note; f.Title = "USB device using a plotter-type chip (ST), without a port";
                f.Advice = "Some plotters use this chip, and so do many other gadgets. If this is your plotter, save the report and send it to the person who gave you this program.";
                return f;
            }
            return null; // mice, cameras and so on
        }

        static Finding Broken(Device d, string id, string chip, Finding f)
        {
            f.Level = Level.Problem;
            string what = chip ?? (d.Name != "" ? d.Name : "USB device");
            if (id == "0000:0002" || d.Problem == 43)
            {
                f.Title = "Windows cannot read a USB device" + (chip != null ? " (" + chip + ")" : "");
                f.Advice = "This is usually the cable or the USB port. Use a short USB cable, plug it straight into the computer without a hub, and switch the plotter off and on.";
            }
            else if (d.Problem == 28 || d.Problem == 1 || d.Problem == 18)
            {
                f.Title = "Driver missing: " + what;
                f.Advice = DriverAdvice(id);
            }
            else if (d.Problem == 22)
            {
                f.Title = "Switched off in Windows: " + what;
                f.Advice = "Open Device Manager, right-click this device and choose Enable device.";
            }
            else if (d.Problem == 52)
            {
                f.Title = "Windows refused an unsigned driver: " + what;
                f.Advice = "Remove that driver in Device Manager. " + DriverAdvice(id);
            }
            else if (d.Problem == 14)
            {
                f.Title = "Restart needed: " + what;
                f.Advice = "Restart the computer, then check again.";
            }
            else
            {
                f.Title = "Not working (code " + d.Problem + "): " + what;
                f.Advice = id.StartsWith("067B:")
                    ? "Windows 11 does not support older Prolific chips, and copies fail too. The simplest fix is a USB to serial cable with an FTDI chip."
                    : "Unplug the plotter, plug it into another USB port and check again. If it still fails, reinstall the driver. " + DriverAdvice(id);
            }
            return f;
        }

        static string DriverAdvice(string id)
        {
            string windows = "Connect to the internet, open Windows Update, then Advanced options, Optional updates, and install any driver listed there.";
            switch (id.Length >= 4 ? id.Substring(0, 4) : "")
            {
                case "0403": return windows + " Or install the VCP driver from the chip maker, ftdichip.com.";
                case "1A86": case "4348": return windows + " Or install the CH341SER driver from the chip maker, wch-ic.com.";
                case "10C4": return windows + " Or install the CP210x driver from the chip maker, silabs.com.";
                case "067B": return windows + " Or install the driver from the chip maker, prolific.com.tw.";
                default: return windows + " If this is not your plotter, you can ignore it.";
            }
        }

        /// <summary>"1A86:7523", or "" when the device is not on USB.</summary>
        public static string Id(Device d)
        {
            var m = Regex.Match(d.InstanceId + " " + d.HardwareId, @"VID_([0-9A-F]{4})[&+]PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);
            return m.Success ? (m.Groups[1].Value + ":" + m.Groups[2].Value).ToUpperInvariant() : "";
        }

        /// <summary>Name of a USB chip that plotters and serial cables use, or null.</summary>
        public static string Chip(string id)
        {
            switch (id)
            {
                case "1A86:7522": case "1A86:7523": return "CH340 USB chip";
                case "1A86:5523": case "4348:5523": case "1A86:5512": return "CH341 USB chip";
                case "1A86:5584": case "1A86:7584": return "CH340/CH341 USB printer chip";
                case "0483:5740": return "ST USB chip";
            }
            if (id.StartsWith("0403:")) return "FTDI USB chip";
            if (id.StartsWith("10C4:")) return "CP210x USB chip";
            if (id.StartsWith("067B:")) return "Prolific USB chip";
            return null;
        }

        // No serial number: people will share this.
        static string Technical(Device d, string id, string chip)
        {
            var p = new List<string>();
            if (id != "") p.Add("USB ID " + id);
            if (chip != null) p.Add(chip);
            if (d.Name != "") p.Add("Windows name \"" + d.Name + "\"");
            if (d.Service != "") p.Add("driver " + d.Service);
            if (d.Queues.Count > 0) p.Add("Windows printers: " + string.Join(", ", d.Queues.ToArray()));
            if (d.Problem != 0) p.Add("problem code " + d.Problem);
            return string.Join("; ", p.ToArray());
        }
    }
}

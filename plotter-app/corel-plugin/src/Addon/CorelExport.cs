using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using ComTypes = System.Runtime.InteropServices.ComTypes;

namespace CutterPlugin
{
    /// <summary>
    /// Saves the current selection as HPGL. Everything goes through late binding, so one build
    /// works with every CorelDRAW version instead of being tied to one version's libraries.
    /// </summary>
    public static class CorelExport
    {
        public static string ExportSelection(object app, string file)
        {
            if (Convert.ToInt32(Get(Get(app, "Documents"), "Count")) == 0)
                throw new UserError("Open a design first, then select what you want to cut.");
            object doc = Get(app, "ActiveDocument");
            if (Convert.ToInt32(Get(Get(app, "ActiveSelectionRange"), "Count")) == 0)
                throw new UserError("Select what you want to cut, then press the button again.");

            if (File.Exists(file)) File.Delete(file);
            object options = null; // defaults are fine, so the export can go on without it
            Optional(() => options = Call(app, "CreateStructExportOptions"));
            object filter = Step("starting the export", () => StartExport(doc, file, Constant(app, "cdrHPGL", 1281), Constant(app, "cdrSelection", 2), options));
            // The filter is strict about number types. The first type listed is the one a VBA macro would send.
            // The cut would be the wrong size without the first two.
            Step("setting the plotter units", () => SetAny(filter, "PlotterUnits", (short)1016, 1016, 1016.0, 1016f));
            Step("setting the scale", () => SetAny(filter, "ScaleFactor", 100.0, 100f, (short)100, 100));
            Optional(() => SetAny(filter, "CurveResolution", 0.0004, 0.0004f)); // inches, about 0.01 mm
            Optional(() => SetAny(filter, "RemoveHiddenLines", false, 0));
            Optional(() => SetAny(filter, "AutomaticWeld", false, 0));
            Step("writing the plotter file", () => Call(filter, "Finish"));
            if (!File.Exists(file) || new FileInfo(file).Length == 0)
                throw new UserError("CorelDRAW did not export anything. Check that its HPGL (PLT) export filter is installed.");
            return file;
        }

        public static object Get(object o, string name) { return Invoke(o, name, BindingFlags.GetProperty); }
        public static object Call(object o, string name, params object[] a) { return Invoke(o, name, BindingFlags.InvokeMethod, a); }
        public static void Set(object o, string name, object v) { Invoke(o, name, BindingFlags.SetProperty, v); }

        const int TypeMismatch = unchecked((int)0x80020005);

        static object Step(string what, Func<object> f)
        {
            try { return f(); }
            catch (Exception e) { throw new InvalidOperationException("Problem while " + what + ": " + e.Message, e); }
        }

        static void Optional(Func<object> f)
        {
            try { f(); }
            catch (COMException) { }
            catch (MissingMemberException) { }
        }

        /// <summary>Sets a property, offering the same value in other number types if CorelDRAW rejects the first.</summary>
        static object SetAny(object o, string name, params object[] values)
        {
            for (int i = 0; ; i++)
                try { Set(o, name, values[i]); return null; }
                catch (COMException e) { if (e.ErrorCode != TypeMismatch || i == values.Length - 1) throw; }
        }

        static object StartExport(object doc, string file, int filter, int range, object options)
        {
            var ways = new Func<object>[] {
                () => Call(doc, "ExportEx", file, filter, range, options),
                () => Call(doc, "ExportEx", file, filter, range, new DispatchWrapper(options)),
                () => Call(doc, "ExportEx", file, filter, range),
                () => TypedExport(doc, file, filter, range, options) };
            COMException first = null;
            foreach (var way in ways)
                try { return way(); }
                catch (COMException e) { if (e.ErrorCode != TypeMismatch) throw; first = first ?? e; }
                catch (InvalidCastException) { }
            throw first;
        }

        /// <summary>Same call through the library that ships inside the running CorelDRAW.</summary>
        static object TypedExport(object doc, string file, int filter, int range, object options)
        {
            string dir = Path.GetDirectoryName(System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName);
            string dll = Path.Combine(dir, "Assemblies", "Corel.Interop.VGCore.dll");
            Type t = File.Exists(dll) ? Assembly.LoadFrom(dll).GetType("Corel.Interop.VGCore.IVGDocument") : null;
            MethodInfo m = t == null ? null : t.GetMethod("ExportEx");
            if (m == null) throw new InvalidCastException("CorelDRAW's own library was not found.");
            var p = m.GetParameters();
            var a = new object[p.Length];
            a[0] = file; a[1] = Enum.ToObject(p[1].ParameterType, filter); a[2] = Enum.ToObject(p[2].ParameterType, range); a[3] = options;
            try { return m.Invoke(doc, a); }
            catch (TargetInvocationException e) { throw e.InnerException ?? e; }
        }

        static object Invoke(object o, string name, BindingFlags kind, params object[] a)
        {
            try { return o.GetType().InvokeMember(name, kind, null, o, a, System.Globalization.CultureInfo.GetCultureInfo("en-US")); }
            catch (TargetInvocationException e) { throw e.InnerException ?? e; }
        }

        [ComImport, Guid("00020400-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDispatchInfo
        {
            [PreserveSig] int GetTypeInfoCount(out int count);
            [PreserveSig] int GetTypeInfo(int index, int lcid, out ComTypes.ITypeInfo info);
        }

        /// <summary>Asks the running CorelDRAW for the value of one of its named constants.</summary>
        static int Constant(object app, string name, int fallback)
        {
            try
            {
                var d = app as IDispatchInfo;
                ComTypes.ITypeInfo info;
                if (d == null || d.GetTypeInfo(0, 0, out info) != 0 || info == null) return fallback;
                ComTypes.ITypeLib lib; int index;
                info.GetContainingTypeLib(out lib, out index);
                for (int t = 0; t < lib.GetTypeInfoCount(); t++)
                {
                    ComTypes.TYPEKIND kind; lib.GetTypeInfoType(t, out kind);
                    if (kind != ComTypes.TYPEKIND.TKIND_ENUM) continue;
                    ComTypes.ITypeInfo e; lib.GetTypeInfo(t, out e);
                    IntPtr pa; e.GetTypeAttr(out pa);
                    int vars = ((ComTypes.TYPEATTR)Marshal.PtrToStructure(pa, typeof(ComTypes.TYPEATTR))).cVars;
                    e.ReleaseTypeAttr(pa);
                    for (int v = 0; v < vars; v++)
                    {
                        IntPtr pv; e.GetVarDesc(v, out pv);
                        try
                        {
                            var vd = (ComTypes.VARDESC)Marshal.PtrToStructure(pv, typeof(ComTypes.VARDESC));
                            var names = new string[1]; int got;
                            e.GetNames(vd.memid, names, 1, out got);
                            if (got == 1 && names[0] == name)
                                return Convert.ToInt32(Marshal.GetObjectForNativeVariant(vd.desc.lpvarValue));
                        }
                        finally { e.ReleaseVarDesc(pv); }
                    }
                }
            }
            catch (COMException) { }
            catch (InvalidCastException) { }
            return fallback;
        }
    }

    public class UserError : Exception { public UserError(string m) : base(m) { } }
}

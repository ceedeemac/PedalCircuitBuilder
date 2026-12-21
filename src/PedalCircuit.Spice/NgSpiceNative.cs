using System.Reflection;
using System.Runtime.InteropServices;

namespace PedalCircuit.Spice;

/// <summary>
/// Raw P/Invoke declarations for ngspice.dll, matching sharedspice.h from ngspice 47.
/// Only NgSpiceEngine should use these.
/// </summary>
internal static class NgSpiceNative
{
    const string Lib = "ngspice";

    // Callbacks (all cdecl). NG_BOOL is a C99 _Bool: one byte.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int SendChar(IntPtr text, int id, IntPtr user);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int SendStat(IntPtr text, int id, IntPtr user);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int ControlledExit(int status,
        [MarshalAs(UnmanagedType.I1)] bool immediate,
        [MarshalAs(UnmanagedType.I1)] bool onQuit,
        int id, IntPtr user);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int BGThreadRunning([MarshalAs(UnmanagedType.I1)] bool notRunning, int id, IntPtr user);

    [StructLayout(LayoutKind.Sequential)]
    public struct VectorInfo
    {
        public IntPtr Name;       // char*
        public int Type;
        public short Flags;
        public IntPtr RealData;   // double*
        public IntPtr CompData;   // ngcomplex_t*
        public int Length;
    }

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ngSpice_Init(SendChar printfcn, SendStat statfcn, ControlledExit ngexit,
        IntPtr sendData, IntPtr sendInitData, BGThreadRunning bgtrun, IntPtr userData);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ngSpice_Command([MarshalAs(UnmanagedType.LPUTF8Str)] string command);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr ngGet_Vec_Info([MarshalAs(UnmanagedType.LPUTF8Str)] string vecname);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ngSpice_Circ(IntPtr[] circarray);

    /// <summary>Name of the current plot, such as "tran1" or "op1". ngspice owns the string.</summary>
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr ngSpice_CurPlot();

    /// <summary>Null-terminated array of the vector names in a plot. ngspice owns the memory.</summary>
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr ngSpice_AllVecs([MarshalAs(UnmanagedType.LPUTF8Str)] string plotname);

    /// <summary>The ngspice folder copied next to this assembly, in its shipped layout.</summary>
    public static string NativeFolder =>
        Path.Combine(Path.GetDirectoryName(typeof(NgSpiceNative).Assembly.Location) ?? AppContext.BaseDirectory, "ngspice");

    static bool _resolverSet;

    /// <summary>
    /// Points the "ngspice" import at ngspice\dll-vs\ngspice.dll next to our assembly,
    /// so the DLL keeps its shipped folder layout.
    /// </summary>
    public static void EnsureResolver()
    {
        if (_resolverSet) return;
        _resolverSet = true;
        NativeLibrary.SetDllImportResolver(typeof(NgSpiceNative).Assembly, (name, asm, path) =>
        {
            if (name != Lib) return IntPtr.Zero;
            var full = Path.Combine(NativeFolder, "dll-vs", "ngspice.dll");
            if (!File.Exists(full))
                throw new DllNotFoundException($"ngspice.dll not found at {full}. Check that lib\\ngspice is in the repo and the project was built.");
            return NativeLibrary.Load(full);
        });
    }
}

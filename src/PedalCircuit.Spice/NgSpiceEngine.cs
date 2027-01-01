using System.Runtime.InteropServices;
using System.Text;
using PedalCircuit.Core;
using static PedalCircuit.Spice.NgSpiceNative;

namespace PedalCircuit.Spice;

/// <summary>
/// The only class that knows ngspice exists. ngspice is meant to be initialised once
/// per process, so this is a singleton and every run is serialised through one lock.
/// </summary>
public sealed class NgSpiceEngine : ISimulator
{
    static readonly Lazy<NgSpiceEngine> _instance = new(() => new NgSpiceEngine());
    public static NgSpiceEngine Instance => _instance.Value;

    readonly object _gate = new();
    readonly StringBuilder _log = new();

    // Keep the callback delegates in fields: if the GC collects one that ngspice
    // still holds, the app crashes at random.
    readonly SendChar _sendChar;
    readonly SendStat _sendStat;
    readonly ControlledExit _exit;
    readonly BGThreadRunning _bgRunning;
    readonly SendData _sendData;
    readonly SendInitData _sendInitData;
    readonly GetVsrcData _getVsrcData;

    /// <summary>The delays of the transient that is running. Empty the rest of the time.</summary>
    DelayRunner[] _delays = [];
    int _timeAt = -1;

    NgSpiceEngine()
    {
        EnsureResolver();
        _sendChar = OnSendChar;
        _sendStat = (_, _, _) => 0;
        _exit = OnExit;
        _bgRunning = (_, _, _) => 0;

        _sendData = OnSendData;
        _sendInitData = (_, _, _) => 0;   // ngspice sends no data at all unless this is set too
        _getVsrcData = OnGetVsrcData;

        int rc = ngSpice_Init(_sendChar, _sendStat, _exit, _sendData, _sendInitData, _bgRunning, IntPtr.Zero);
        if (rc != 0) throw new InvalidOperationException($"ngSpice_Init failed ({rc}).");
        int ident = 0;
        rc = ngSpice_Init_Sync(_getVsrcData, IntPtr.Zero, IntPtr.Zero, ref ident, IntPtr.Zero);
        if (rc != 0) throw new InvalidOperationException($"ngSpice_Init_Sync failed ({rc}).");
        LoadCodeModels();
    }

    /// <summary>
    /// The XSPICE code models this app loads, from ngspice\lib\ngspice next to ngspice.dll.
    /// spice2poly lets vendor models with POLY sources (most op-amp macromodels) run as
    /// published; analog holds the behavioural blocks that some of those models use.
    /// </summary>
    public static readonly IReadOnlyList<string> CodeModels = ["spice2poly.cm", "analog.cm"];

    /// <summary>Code models that loaded, so a test can check them. Empty if none did.</summary>
    public IReadOnlyList<string> LoadedCodeModels { get; private set; } = [];

    /// <summary>What ngspice printed while starting up and loading code models, for a failing test to show.</summary>
    public string StartupLog { get; private set; } = "";

    /// <summary>
    /// The shipped spinit names the code models by an absolute C:/Spice64 path, and the shared
    /// library looks for spinit under C:/Spice64 as well, so nothing loads them on its own.
    /// Load them here by their real path instead. A model that fails to load is left out
    /// (its error is in the log): the app still runs, only POLY models won't.
    /// </summary>
    void LoadCodeModels()
    {
        var dir = Path.Combine(NativeFolder, "lib", "ngspice");
        var loaded = new List<string>();
        foreach (var name in CodeModels)
        {
            var path = Path.Combine(dir, name);
            if (!File.Exists(path)) continue;
            // ngspice splits commands on spaces. Single quotes keep the path one word and are
            // dropped (double quotes would stay in the file name).
            // The command returns 0 even when the load fails, so read the log for the error.
            int before;
            lock (_log) before = _log.Length;
            ngSpice_Command($"codemodel '{path.Replace('\\', '/')}'");
            if (!Log()[before..].Contains("couldn't be loaded", StringComparison.OrdinalIgnoreCase)) loaded.Add(name);
        }
        LoadedCodeModels = loaded;
        StartupLog = Log();
    }

    int OnSendChar(IntPtr text, int id, IntPtr user)
    {
        var s = Marshal.PtrToStringUTF8(text);
        if (s is not null) lock (_log) _log.AppendLine(s);
        return 0;
    }

    int OnExit(int status, bool immediate, bool onQuit, int id, IntPtr user)
    {
        lock (_log) _log.AppendLine($"[ngspice exit request: status {status}]");
        return 0;
    }

    // ----- Delays: see DelayRunner. An exception must never leave a callback, as it would end the app. -----

    int OnSendData(IntPtr allValues, int count, int id, IntPtr user)
    {
        if (_delays.Length == 0) return 0;
        try
        {
            var all = Marshal.PtrToStructure<AllValues>(allValues);
            IntPtr Vector(int i) => Marshal.ReadIntPtr(all.Values, i * IntPtr.Size);
            double Value(int i) => i < 0 ? 0 : BitConverter.Int64BitsToDouble(Marshal.ReadInt64(Vector(i), IntPtr.Size));

            if (_timeAt < 0)
            {
                var names = Enumerable.Range(0, all.Count)
                    .Select(i => StripV(Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(Vector(i))) ?? "")).ToList();
                _timeAt = names.FindIndex(n => n.Equals("time", StringComparison.OrdinalIgnoreCase));
                if (_timeAt < 0) return 0;
                foreach (var d in _delays) d.FindNets(names);
            }
            double time = Value(_timeAt);
            foreach (var d in _delays) d.Record(time, Value);
        }
        catch (Exception ex) { lock (_log) _log.AppendLine("[delay: " + ex.Message + "]"); }
        return 0;
    }

    int OnGetVsrcData(ref double volts, double time, IntPtr source, int id, IntPtr user)
    {
        volts = 0;
        try
        {
            var name = Marshal.PtrToStringUTF8(source);
            foreach (var d in _delays)
                if (d.Source.Equals(name, StringComparison.OrdinalIgnoreCase)) volts = d.VoltsAt(time);
        }
        catch (Exception ex) { lock (_log) _log.AppendLine("[delay: " + ex.Message + "]"); }
        return 0;
    }

    /// <summary>
    /// A vector on the even 48 kHz grid that INTERP asks for. ngspice must never see that option: with it,
    /// ngspice tells a delay interpolated values instead of its real steps, which dulls the treble. And once
    /// one run has used it, every later run in the process does too, and nothing turns it off.
    /// </summary>
    /// <param name="cubic">For a deck with delays. Without, a straight line between steps, just as INTERP does it.</param>
    static double[] OnGrid(double[] time, double[] values, bool cubic)
    {
        var grid = new double[(int)Math.Floor(time[^1] * DeckWriter.SampleRate + 1e-6) + 1];
        for (int i = 0; i < grid.Length; i++)
            grid[i] = DelayRunner.Between(time, values, i / (double)DeckWriter.SampleRate, cubic);
        return grid;
    }

    public Task<SimResult> RunAsync(string deck, string outputNode, CancellationToken ct = default) =>
        Task.Run(() => Run(deck, outputNode, ct), ct);

    SimResult Run(string deck, string outputNode, CancellationToken ct)
    {
        lock (_gate)
        {
            ct.ThrowIfCancellationRequested();
            lock (_log) _log.Clear();

            var delays = DelayLine.In(deck).Select(d => new DelayRunner(d)).ToArray();
            bool evenGrid = deck.Contains(DeckWriter.EvenGrid);
            deck = deck.Replace(DeckWriter.EvenGrid, "*");   // never for ngspice itself: see OnGrid

            LoadCircuit(deck);
            try
            {
                (_delays, _timeAt) = (delays, -1);
                if (ngSpice_Command("run") != 0)
                    throw new SimulationException("ngspice 'run' failed.", Log());
            }
            finally { _delays = []; }

            try
            {
                var time = ReadVector("time");
                var output = ReadVector(outputNode);
                var input = TryReadVector("in") ?? new double[time.Length];
                if (evenGrid)
                    (time, output, input) = (OnGrid(time, time, false), OnGrid(time, output, delays.Length > 0), OnGrid(time, input, delays.Length > 0));
                var dc = ReadOperatingPoint();
                return new SimResult(time, output, input, Log())
                {
                    DcVoltages = dc,
                    DelayRanges = delays.ToDictionary(d => d.Source, d => (d.Shortest, d.Longest), StringComparer.OrdinalIgnoreCase),
                };
            }
            finally
            {
                // Clean up so the next run starts fresh.
                ngSpice_Command("remcirc");
                ngSpice_Command("destroy all");
            }
        }
    }

    void LoadCircuit(string deck)
    {
        var lines = deck.Replace("\r\n", "\n").Split('\n')
                        .Where(l => l.Length > 0).ToArray();
        var ptrs = new IntPtr[lines.Length + 1];   // last entry stays null
        try
        {
            for (int i = 0; i < lines.Length; i++)
                ptrs[i] = Marshal.StringToCoTaskMemUTF8(lines[i]);
            if (ngSpice_Circ(ptrs) != 0)
                throw new SimulationException("ngspice could not load the deck.", Log());
        }
        finally
        {
            foreach (var p in ptrs) if (p != IntPtr.Zero) Marshal.FreeCoTaskMem(p);
        }
    }

    /// <summary>
    /// Runs the DC operating point ("op") on the loaded circuit and reads every node voltage.
    /// Read after the transient vectors: op makes a new current plot. Branch currents
    /// (names with '#', such as vbat#branch) are left out. A failed op gives an empty map
    /// rather than failing the run, since the transient result is still good.
    /// </summary>
    Dictionary<string, double> ReadOperatingPoint()
    {
        var volts = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (ngSpice_Command("op") != 0) return volts;

        var plot = Marshal.PtrToStringUTF8(ngSpice_CurPlot());
        if (string.IsNullOrEmpty(plot) || !plot.StartsWith("op", StringComparison.OrdinalIgnoreCase)) return volts;

        var names = ngSpice_AllVecs(plot);
        if (names == IntPtr.Zero) return volts;
        for (int i = 0; ; i++)
        {
            var p = Marshal.ReadIntPtr(names, i * IntPtr.Size);
            if (p == IntPtr.Zero) break;
            var name = Marshal.PtrToStringUTF8(p);
            if (string.IsNullOrEmpty(name) || name.Contains('#')) continue;
            if (TryReadVector($"{plot}.{name}") is [var v, ..]) volts[StripV(name)] = v;
        }
        return volts;
    }

    /// <summary>Some ngspice builds name node vectors "v(n1)" rather than "n1".</summary>
    static string StripV(string name) =>
        name.StartsWith("v(", StringComparison.OrdinalIgnoreCase) && name.EndsWith(')') ? name[2..^1] : name;

    double[] ReadVector(string name) =>
        TryReadVector(name) ?? throw new SimulationException($"ngspice produced no vector '{name}'.", Log());

    static double[]? TryReadVector(string name)
    {
        var p = ngGet_Vec_Info(name);
        if (p == IntPtr.Zero) return null;
        var info = Marshal.PtrToStructure<VectorInfo>(p);
        if (info.RealData == IntPtr.Zero || info.Length <= 0) return null;
        var data = new double[info.Length];
        Marshal.Copy(info.RealData, data, 0, info.Length);
        return data;
    }

    string Log() { lock (_log) return _log.ToString(); }
}

public sealed class SimulationException(string message, string log) : Exception(message)
{
    public string Log { get; } = log;
}

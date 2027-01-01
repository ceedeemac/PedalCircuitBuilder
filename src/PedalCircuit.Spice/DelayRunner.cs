using System.Runtime.InteropServices;
using PedalCircuit.Core;

namespace PedalCircuit.Spice;

/// <summary>
/// Works out the output of one <see cref="Delay"/> while ngspice runs. ngspice reports the voltages of
/// each time step it accepts, and asks for the source's voltage at the next one.
/// </summary>
sealed class DelayRunner(DelayLine line)
{
    readonly List<double> _time = [], _input = [];
    double _rest, _seconds, _lastSeconds;
    int _inAt = -1, _modAt = -1, _groundAt = -1;

    public string Source { get; } = line.Source;
    public double Shortest { get; private set; } = double.PositiveInfinity;
    public double Longest { get; private set; }

    /// <summary>Finds this delay's nets among the vectors ngspice reports. Ground isn't one: it stays at -1, which reads as 0 V.</summary>
    public void FindNets(IReadOnlyList<string> vectors)
    {
        int At(string net)
        {
            for (int i = 0; i < vectors.Count; i++)
                if (vectors[i].Equals(net, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }
        (_inAt, _modAt, _groundAt) = (At(line.InNet), At(line.ModNet), At(line.GroundNet));
    }

    /// <summary>Remembers an accepted time step.</summary>
    public void Record(double time, Func<int, double> voltsAt)
    {
        if (_time.Count > 0 && time <= _time[^1]) return;
        double ground = voltsAt(_groundAt), input = voltsAt(_inAt) - ground;
        if (_time.Count == 0) _rest = input;
        _lastSeconds = _seconds;
        _seconds = Delay.SecondsAt(line.Seconds, voltsAt(_modAt) - ground);
        if (_time.Count == 0) _lastSeconds = _seconds;
        Shortest = Math.Min(Shortest, _seconds);
        Longest = Math.Max(Longest, _seconds);
        _time.Add(time);
        _input.Add(input - _rest);
    }

    /// <summary>The output at a time just after the last recorded step: the input, one delay earlier.</summary>
    public double VoltsAt(double time)
    {
        int n = _time.Count;
        if (n < 2) return 0;
        // Carry the sweep on in a straight line, so the delay doesn't move in steps.
        double seconds = _seconds + (_seconds - _lastSeconds) * (time - _time[^1]) / (_time[^1] - _time[^2]);
        double then = time - seconds;
        if (then <= _time[0]) return 0;
        return Between(CollectionsMarshal.AsSpan(_time), CollectionsMarshal.AsSpan(_input), then);
    }

    /// <summary>The value at a time between ngspice's uneven steps, or at the nearest end if it is outside them.</summary>
    public static double Between(ReadOnlySpan<double> times, ReadOnlySpan<double> values, double at, bool cubic = true)
    {
        int next = times.BinarySearch(at);
        if (next >= 0) return values[next];
        next = ~next;
        if (next == 0) return values[0];
        if (next == times.Length) return values[^1];
        if (!cubic || next < 2 || next + 1 >= times.Length)
            return values[next - 1] + (values[next] - values[next - 1]) * (at - times[next - 1]) / (times[next] - times[next - 1]);

        // A cubic through the four nearest steps. A straight line would dull the treble.
        double sum = 0;
        for (int i = next - 2; i < next + 2; i++)
        {
            double term = values[i];
            for (int j = next - 2; j < next + 2; j++)
                if (i != j) term *= (at - times[j]) / (times[i] - times[j]);
            sum += term;
        }
        return sum;
    }
}

namespace PedalCircuit.Core;

/// <summary>
/// Undo and redo as a list of snapshots of the whole design (the .pedal text). Circuits are
/// small, so a snapshot per edit costs nothing, and it can never drift out of step with what
/// is on screen the way a missed undo command can.
/// </summary>
public sealed class UndoHistory(int limit = 200)
{
    readonly List<string> _states = [];
    int _current = -1;

    /// <summary>The snapshot that matches what is on screen, or null before <see cref="Reset"/>.</summary>
    public string? Current => _current >= 0 ? _states[_current] : null;

    public bool CanUndo => _current > 0;
    public bool CanRedo => _current >= 0 && _current < _states.Count - 1;

    /// <summary>Forgets every step and starts again from this state, as after opening a file.</summary>
    public void Reset(string state)
    {
        _states.Clear();
        _states.Add(state);
        _current = 0;
    }

    /// <summary>
    /// Adds a step after an edit. Does nothing if the state didn't change. Drops any redo steps,
    /// and the oldest steps once there are more than the limit.
    /// </summary>
    public bool Record(string state)
    {
        if (_current < 0) { Reset(state); return true; }
        if (state == _states[_current]) return false;
        _states.RemoveRange(_current + 1, _states.Count - _current - 1);
        _states.Add(state);
        if (_states.Count > limit) _states.RemoveRange(0, _states.Count - limit);
        _current = _states.Count - 1;
        return true;
    }

    /// <summary>Steps back and returns the state to show, or null if there is nothing to undo.</summary>
    public string? Undo() => CanUndo ? _states[--_current] : null;

    /// <summary>Steps forward and returns the state to show, or null if there is nothing to redo.</summary>
    public string? Redo() => CanRedo ? _states[++_current] : null;
}

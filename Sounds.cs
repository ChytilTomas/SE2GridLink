namespace SE2GridLink;

/// <summary>The moments of the wrist terminal that can be heard. Closing the panel is not one of them: the game has a sound for every terminal that opens or closes.</summary>
internal enum Cue { ArmUp, ArmDown, Row, Scroll, Open, Refused, Weak, Lost }

/// <summary>
/// The game's own sounds, chosen by the user from three proposals. Volumes: the computer voice is about twenty times as strong as the paint tool's
/// menu, and what comes often is the quietest. Gap: seconds in which the same sound does not start again.
/// </summary>
internal sealed record Sound(string Event, float Volume, double Gap)
{
    public static readonly IReadOnlyDictionary<Cue, Sound> Of = new Dictionary<Cue, Sound>
    {
        [Cue.ArmUp] = new("event:/UI/colorTool_menu_appear", 1, .2),
        [Cue.ArmDown] = new("event:/UI/colorTool_menu_disappear", 1, .2),
        [Cue.Row] = new("event:/UI/colorTool_menu_over", .5f, .06),
        [Cue.Scroll] = new("event:/UI/gscreen_toolbar_swap", .5f, .12),
        [Cue.Open] = new("event:/UI/colorTool_menu_click", 1, .1),
        [Cue.Refused] = new("event:/UI/HudUnable", 1, .6),
        [Cue.Weak] = new("event:/UI/gps_generic", .7f, 20),       // at the edge of the range the signal comes and goes
        [Cue.Lost] = new("event:/UI/SoundBlock/SoundBlock_voc_ConnectionLost", .15f, 2),
    };
}

/// <summary>Holds back a sound that has only just been played.</summary>
internal sealed class SoundGaps
{
    private readonly Dictionary<Cue, double> _last = [];

    /// <summary>now: seconds of any clock that only goes forward.</summary>
    public bool Allows(Cue cue, double now)
    {
        if (_last.TryGetValue(cue, out double last) && now - last < Sound.Of[cue].Gap)
            return false;
        _last[cue] = now;
        return true;
    }
}

/// <summary>Says when the finger comes onto another row by the player's hand; not when the list changes under it.</summary>
internal sealed class RowTouch
{
    private int _last = -1;

    /// <summary>The player has moved: true when that led to another grid. The gap between two rows does not count.</summary>
    public bool Moved(int gridId)
    {
        bool other = gridId >= 0 && gridId != _last;
        Rests(gridId);
        return other;
    }

    /// <summary>It is there now, however it came there.</summary>
    public void Rests(int gridId)
    {
        if (gridId >= 0)
            _last = gridId;
    }
}

/// <summary>Says when the connection of the open panel turns weak; not when it already was when the panel opened.</summary>
internal sealed class SignalWatch
{
    private int _grid = -1;
    private LinkState _state;

    public bool TurnedWeak(int gridId, LinkState state)
    {
        bool turned = gridId == _grid && _state == LinkState.Good && state == LinkState.Weak;
        (_grid, _state) = (gridId, state);
        return turned;
    }

    public void Forget() => _grid = -1;
}

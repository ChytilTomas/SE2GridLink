namespace SE2GridLink;

/// <summary>A cell of a grid.</summary>
internal readonly record struct Cell(int X, int Y, int Z);

/// <summary>One antenna block. Cell is a cell it really fills (its box can have empty corners); with the box it identifies the block again on
/// the client. Distance: to the engineer, whose suit receives it; infinite without one. PartName: the name a player gave to the grid it sits on; null for a name the game gave.</summary>
internal sealed record AntennaReading(int GridId, Cell Cell, Cell Min, Cell Max, bool Working, bool Reaches,
    double Distance, double Range, string? PartName = null)
{
    public Spot At { get; init; }
}

/// <summary>
/// One machine: a base grid with everything that hangs on it by rotors, hinges and pistons. A ship docked by a connector is a machine of
/// its own. Ship numbers cover everything connected, docked ships included. Named: a player gave the name, not the game.
/// </summary>
internal sealed record MachineReading(int GridId, string Name, bool Named, string Owner, bool Owned, bool WholeShipOwned, int ShipGrids,
    IReadOnlyList<AntennaReading> Antennas)
{
    /// <summary>It is fixed in place. Only for its icon.</summary>
    public bool Station { get; init; }
    /// <summary>Null: not asked for.</summary>
    public Condition? Condition { get; init; }
}

/// <summary>What the game says at one moment. No judgement.</summary>
internal sealed record WorldReading(bool Engineer, bool Seated, IReadOnlyList<MachineReading> Machines);

/// <summary>Which grid a rotor, hinge or piston part belongs to.</summary>
internal static class Parts
{
    /// <summary>Part to carrier. A part can hang on two bases: the lowest ID wins, so that the answer does not depend on the order of reading.
    /// A carrier of another owner does not count, or its part would vanish from the player's list together with it.</summary>
    public static Dictionary<int, int> Carriers(IEnumerable<(int Part, int Carrier, bool SameOwner)> links)
    {
        var carriers = new Dictionary<int, int>();
        foreach (var (part, carrier, sameOwner) in links)
            if (sameOwner && part >= 0 && carrier >= 0 && part != carrier && (!carriers.TryGetValue(part, out int known) || carrier < known))
                carriers[part] = carrier;
        return carriers;
    }

    public static int BaseOf(int grid, Dictionary<int, int> carriers)
    {
        // The game does not build closed loops of parts; the count only makes sure this ends.
        for (int i = 0; i < carriers.Count && carriers.TryGetValue(grid, out int carrier); i++)
            grid = carrier;
        return grid;
    }
}

/// <summary>
/// Answers that take the game long when there are many antennas: as many as fit in the time, the oldest first, the rest from the turns before. What was
/// never answered is a no. What is no longer there is forgotten.
/// </summary>
internal sealed class Answers<T> where T : notnull
{
    private readonly Dictionary<T, (bool Yes, long Turn)> _known = [];
    private long _turn;

    /// <summary>now: everything to know about; true: must be answered now, whatever it takes. At least one other is asked each time.</summary>
    public Dictionary<T, bool> Take(IReadOnlyDictionary<T, bool> now, Func<T, bool> ask, Func<bool> timeLeft)
    {
        _turn++;
        foreach (var gone in _known.Keys.Where(k => !now.ContainsKey(k)).ToList())
            _known.Remove(gone);
        bool one = false;
        foreach (var (item, must) in now.OrderByDescending(n => n.Value).ThenBy(n => _known.GetValueOrDefault(n.Key).Turn))
        {
            if (!must && one && !timeLeft())
                break;
            one |= !must;
            _known[item] = (ask(item), _turn);
        }
        Pending = _known.Count < now.Count;
        return now.Keys.ToDictionary(k => k, k => _known.GetValueOrDefault(k).Yes);
    }

    /// <summary>Some were never answered.</summary>
    public bool Pending { get; private set; }

    public void Forget()
    {
        _known.Clear();
        Pending = false;
    }
}

/// <summary>One line of the grid list. GridId is the base grid; the antenna can sit on another part (Antenna.GridId).</summary>
internal sealed record GridEntry(int GridId, string Name, string Owner, AntennaReading Antenna, IReadOnlyList<int> AntennaGrids,
    int Antennas, int ShipGrids, Refusal Refusal)
{
    public bool Available => Refusal == Refusal.None;
    public bool Station { get; init; }
    public Condition? Condition { get; init; }

    /// <summary>The name for the player, with the ID when several listed grids share it (both halves of a split grid do).</summary>
    public string Label { get; init; } = Name;

    /// <summary>1 next to the antenna, near 0 at the edge of its range, 0 without a connection. The game has no signal strength of its own.</summary>
    public double Signal => !Antenna.Reaches || Antenna.Range <= 0 ? 0 : Math.Clamp(1 - Antenna.Distance / Antenna.Range, 0.01, 1);

    /// <summary>0 to 4; at least 1 while connected.</summary>
    public int Bars => (int)Math.Ceiling(Signal * 4);

    /// <summary>The connection in words.</summary>
    public string Link => $"{Antenna.Distance:F0} m · signal {Bars}/4";

    /// <summary>The label, short enough for one line.</summary>
    public string Title => Label.Length <= MaxTitle ? Label : Label[..(MaxTitle - 1)].TrimEnd() + "…";
    private const int MaxTitle = 36;
}

/// <summary>
/// The connections of one moment. Made anew by every scan and never added to: a grid that cannot be reached now is not in the list, and nothing
/// remembers it. Immutable, so any thread may read it.
/// </summary>
internal sealed class GridList
{
    public static readonly GridList Empty = new([], true, false);

    private readonly GridEntry[] _all;
    private readonly Dictionary<int, GridEntry> _byGrid = [];
    private readonly bool _engineer, _seated;

    private GridList(GridEntry[] all, bool engineer, bool seated)
    {
        _engineer = engineer;
        _seated = seated;
        var shared = all.Where(e => e.Available).GroupBy(e => e.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        _all = [.. all.Select(e => e.Available && shared.Contains(e.Name) ? e with { Label = $"{e.Name} #{e.GridId}" } : e)];
        Reachable = [.. _all.Where(e => e.Available)];
        foreach (var entry in _all)
            _byGrid.TryAdd(entry.GridId, entry);
    }

    /// <summary>All the player may see: own grids, authorized, with a working antenna in range. The nearest first.</summary>
    public IReadOnlyList<GridEntry> Reachable { get; }

    /// <summary>Every grid with an antenna right now, reachable or not. Only for the log and for <see cref="Recheck"/>, never for the player.</summary>
    public IReadOnlyList<GridEntry> All => _all;

    /// <summary>The whole list in one message, until there is a display for it. An empty one gives only reasons about the engineer: it must
    /// not tell anything about a grid that is not listed.</summary>
    public Notice Summary()
    {
        const int shown = 3;
        int count = Reachable.Count;
        if (_engineer && _seated)
            return new Notice("GridLink is not available in a seat", "stand up to reach your grids");
        if (count == 0)
            return new Notice("No grid in range", !_engineer ? Access.Text(Refusal.NoEngineer) : "no working antenna of yours reaches you");
        return new Notice(count == 1 ? "1 grid in range" : $"{count} grids in range",
            string.Join(", ", Reachable.Take(shown).Select(e => e.Label)) + (count > shown ? $" +{count - shown}" : ""));
    }

    public static GridList From(WorldReading world) => new([.. world.Machines
        .Where(m => m.GridId >= 0 && m.Antennas.Count > 0)          // no stable ID: nothing to find it by later
        .Select(m => Judge(world, m))
        .OrderBy(e => !e.Available).ThenBy(e => e.Antenna.Distance).ThenBy(e => e.GridId)], world.Engineer, world.Seated);

    private static GridEntry Judge(WorldReading world, MachineReading m)
    {
        // The best antenna: working and reaching the engineer, then working, then any; the nearest of equals.
        var best = m.Antennas.OrderByDescending(a => a.Working && a.Reaches).ThenByDescending(a => a.Working).ThenBy(a => a.Distance).First();
        best = best with { Reaches = best.Working && best.Reaches && world.Engineer && !world.Seated };
        var refusal = Access.Judge(world.Engineer, world.Seated, m.Owned, m.WholeShipOwned, best.Working, best.Reaches);
        return new GridEntry(m.GridId, NameOf(m), m.Owner, best, [.. m.Antennas.Select(a => a.GridId).Distinct()], m.Antennas.Count, m.ShipGrids, refusal)
            { Station = m.Station, Condition = refusal == Refusal.None ? m.Condition : null };
    }

    /// <summary>The base grid's name and those of its named parts: a ship hanging on a crane must be found by its own name. A part
    /// whose own antenna does not reach is not named.</summary>
    private static string NameOf(MachineReading m)
    {
        string[] parts = [.. m.Antennas.Where(a => a.Working && a.Reaches && a.GridId != m.GridId && a.PartName != null && a.PartName != m.Name)
            .OrderBy(a => a.GridId).Select(a => a.PartName!).Distinct()];
        string text = string.Join(", ", parts.Take(2)) + (parts.Length > 2 ? $" +{parts.Length - 2}" : "");
        return parts.Length == 0 ? m.Name : m.Named ? $"{m.Name} ({text})" : text;
    }

    /// <summary>The reachable grids in an order that stays while the player moves.</summary>
    public IReadOnlyList<GridEntry> ById => _byId ??= [.. Reachable.OrderBy(e => e.GridId)];

    private IReadOnlyList<GridEntry>? _byId;

    public GridEntry? FindReachable(int gridId) => Find(gridId) is { Available: true } entry ? entry : null;

    public GridEntry? Find(int gridId) => _byGrid.GetValueOrDefault(gridId);

    /// <summary>The next reachable grid after this one; the nearest when this one is no longer there. Goes round
    /// by ID: the list itself is sorted anew while the player moves, and grids would be skipped.</summary>
    public GridEntry? Next(int gridId) => Step(gridId, 1, round: true);

    /// <summary>The same for any number of steps, also back. Not round: it stops at the ends, like a list under a finger.</summary>
    public GridEntry? Step(int gridId, int by, bool round)
    {
        if (FindReachable(gridId) == null)
            return Reachable.FirstOrDefault();
        var all = ById;
        int to = Position(all.First(e => e.GridId == gridId)) - 1 + by;
        return all[round ? (to % all.Count + all.Count) % all.Count : Math.Clamp(to, 0, all.Count - 1)];
    }

    /// <summary>1 for the first grid of that round.</summary>
    public int Position(GridEntry entry) => Reachable.Count(e => e.GridId <= entry.GridId);

    /// <summary>May a panel that was opened with this entry stay open? The part that carries its antenna must still belong to the machine.</summary>
    public Refusal Recheck(GridEntry opened) =>
        Find(opened.GridId) is { } now && now.AntennaGrids.Contains(opened.Antenna.GridId) ? now.Refusal : Refusal.GridGone;

    /// <summary>What a player would call a change since the earlier list; distance alone is none.</summary>
    public IEnumerable<string> ChangesSince(GridList earlier)
    {
        foreach (var now in _all)
        {
            if (earlier.Find(now.GridId) is not { } before)
            {
                yield return $"new: {now.GridId} \"{now.Name}\" {Access.Text(now.Refusal)}";
                continue;
            }
            if (before.Name != now.Name)
                yield return $"renamed: {now.GridId} \"{before.Name}\" -> \"{now.Name}\"";
            if (before.Refusal != now.Refusal)
                yield return $"status: {now.GridId} \"{now.Name}\" {Access.Text(before.Refusal)} -> {Access.Text(now.Refusal)}";
            if (before.ShipGrids != now.ShipGrids)
                yield return $"connected grids: {now.GridId} \"{now.Name}\" {before.ShipGrids} -> {now.ShipGrids}";
            if (before.Antennas != now.Antennas)
                yield return $"antennas: {now.GridId} \"{now.Name}\" {before.Antennas} -> {now.Antennas}";
        }
        foreach (var before in earlier._all)
            if (Find(before.GridId) == null)
                yield return $"gone: {before.GridId} \"{before.Name}\"";
    }
}

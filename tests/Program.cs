using System.Numerics;
using System.Text.Json;
using SE2GridLink;

if (args is ["speed"])      // GridLink's own rules with many grids; what the game does is not in it
{
    var chance = new Random(1);
    WorldReading Many(int n) => new(true, false, [.. Enumerable.Range(1, n).Select(i => new MachineReading(i, $"Grid {i % (n / 2 + 1)}", true, "1", true, true, 1,
        [.. Enumerable.Range(0, 3).Select(k => new AntennaReading(i, new(k, 0, 0), new(k, 0, 0), new(k, 0, 0), true, true, chance.NextDouble() * 9000, 10000))]))]);
    Console.WriteLine("grids | list ms | changes ms | frame, same list us | frame, new list ms");
    foreach (int n in new[] { 7, 100, 500, 2000 })
    {
        var world = Many(n);
        GridList before = GridList.From(world), now = before;
        var pointer = new ListPointer();
        double Ms(int times, Action what)
        {
            what();
            var each = new List<double>();
            for (int i = 0; i < times; i++) { long t = System.Diagnostics.Stopwatch.GetTimestamp(); what(); each.Add(System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds); }
            each.Sort();
            return each[each.Count / 2];
        }
        for (int i = 0; i < 40; i++) { GridList.From(Many(50)); }
        double list = Ms(15, () => now = GridList.From(world)), changes = Ms(5, () => now.ChangesSince(before).Count());
        int[] ids = [.. now.ById.Select(e => e.GridId)];
        double fresh = Ms(15, () => { var l = GridList.From(world); ids = [.. l.ById.Select(e => e.GridId)]; pointer.Show(ids); PillView.From(l, n / 2, n / 3, new Bearing()); }) - list;
        double same = Ms(200, () => { pointer.Show(ids); now.FindReachable(n / 2); });
        double view = Ms(50, () => PillView.From(now, n / 2, n / 3, new Bearing()));
        Console.WriteLine(FormattableString.Invariant($"{n,5} | {list,7:F3} | {changes,7:F3} | {(same + view) * 1000,7:F1} | {fresh,7:F3}"));
    }
    return 0;
}

if (args is ["mesh", var file])      // the strip as the plugin builds it, for art\emitter_sketch.py
{
    var m = Strip.Build();
    float[] Flat(IEnumerable<Vector3> v) => [.. v.SelectMany(p => new[] { p.X, p.Y, p.Z })];
    File.WriteAllText(file, JsonSerializer.Serialize(new { positions = Flat(m.Vertices.Select(v => v.Position)), indices = m.Indices, parts = m.Parts.Select(p => new { name = $"{p.Surface}", start = p.Start, count = p.Count }) }));
    return 0;
}

if (args is ["pill", var widths, var output])      // what the plugin draws on the hologram and where, for art\pill_preview.py
{
    var em = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, float>>>(File.ReadAllText(widths))!;
    var views = Samples().Append(("six-pressed", Samples().First().View with { Pressed = true })).ToDictionary(v => v.Item1, v => { var p = new Recorder(em); Pill.Draw(p, v.Item2); return new { height = Pill.Heights[v.Item2.Rows.Count], plate = v.Item2.Rows.Count, shapes = p.Shapes }; });
    var tuning = new WristTuning();
    var mesh = Projection.Build(Projection.FirstPerson(tuning, tuning.Default));
    var facing = Projection.StripTurn(tuning, tuning.Default) * Projection.OnStrip(tuning, tuning.Default);       // own axes -> camera
    var session = new[] { ("good", Link(127) with { Place = 2, Count = 6 }, LinkButton.None), ("next", Link(1240) with { Place = 3, Count = 6 }, LinkButton.Next), ("one", Link(127), LinkButton.None),
            ("weak", Link(9410) with { Place = 4, Count = 6 }, LinkButton.None), ("lost", LinkView.Lost, LinkButton.None) }
        .ToDictionary(s => s.Item1, s => { var p = new Recorder(em); float width = LinkPill.Draw(p, s.Item2, s.Item3).Width; return new { width, shapes = p.Shapes }; });
    var arms = new (string Row, bool Down)[] { ("six", false), ("six", true), ("three", false), ("page", false) }.Select(a =>
    {
        var view = Samples().First(s => s.Name == a.Row).View;
        var tip = Finger(view, a.Down);
        var stand = Projection.FirstPerson(tuning, tuning.Default);
        Vector3 at = Projection.StripFromEye + Vector3.Transform(Projection.On(stand, tip), stand.Turn), from = new(tuning.RightShoulder[0], tuning.RightShoulder[1], tuning.RightShoulder[2]);
        return new { row = a.Row, down = a.Down, tip = new[] { at.X, at.Y, at.Z }, bones = Bones(from, Reach(from, at, stand.Turn)) };
    }).ToArray();
    var icons = new Recorder(em);
    Icons.Ship(icons, 12, 12, 1, new Ink(238, 248, 250));
    Icons.Station(icons, 36, 12, 1, new Ink(238, 248, 250));
    File.WriteAllText(output, JsonSerializer.Serialize(new { views, session, light = Seen(Projection.BuildLight(Projection.FirstPerson(tuning, tuning.Default))), beam = new { opacity = Beam.Opacity, brightness = tuning.HologramBeam, frames = Enumerable.Range(0, 60).Select(i => Enumerable.Range(0, Beam.Sheets).Select(k => { var (turn, bright) = Beam.Sheet(k, 40 + i / 20d); return new[] { turn, bright }; })) },
        opening = Enumerable.Range(0, 12).Select(i => { var (l, o) = Beam.Opening(i * .05f / Beam.UnfoldSeconds); return new[] { l, o }; }), strip = new[] { Projection.StripFromEye.X, Projection.StripFromEye.Y, Projection.StripFromEye.Z }, turn = new[] { facing.X, facing.Y, facing.Z, facing.W },
         arms, fingers = PointingArm.Fingers.ToDictionary(f => f.Bone, f => new[] { f.Turn.X, f.Turn.Y, f.Turn.Z, f.Turn.W }), icons = icons.Shapes,
        plate = Seen(mesh), opacity = tuning.HologramOpacity, opacityBright = Projection.Opacity(tuning, -1), brightness = tuning.HologramBrightness }));
    return 0;

    static object Seen(Projection.Mesh m) => new { at = m.Vertices.Select(v => new[] { v.Position.X, v.Position.Y, v.Position.Z }), uv = m.Vertices.Select(v => new[] { v.Uv.X, v.Uv.Y }), indices = m.Indices, parts = m.Parts.Select(q => new[] { q.Start, q.Count }) };
}

int failed = 0, passed = 0;

// ---------------------------------------------------------------------------------------------- a small world to change

AntennaReading Antenna(int grid, bool working = true, double distance = 500, double range = 10000, bool? reaches = null) =>
    new(grid, new Cell(1, 2, 3), new Cell(0, 0, 0), new Cell(2, 4, 6), working, reaches ?? (working && distance <= range), distance, range);
MachineReading Machine(int id, string name = "Alpha", bool owned = true, bool wholeShip = true, int ship = 1, params AntennaReading[] antennas) =>
    new(id, name, true, owned ? "me" : "other", owned, wholeShip && owned, ship, antennas.Length > 0 ? antennas : [Antenna(id)]);
GridList World(params MachineReading[] machines) => GridList.From(new WorldReading(true, false, machines));
string[] Changes(GridList before, GridList after) => [.. after.ChangesSince(before)];

// ------------------------------------------------------------------------------------------------------- the Phase 1 gate

Test("own grid with a working antenna in range is available", () =>
    Same(Refusal.None, World(Machine(1)).Find(1)!.Refusal));

Test("grid without an antenna is not listed", () =>
    Same(0, GridList.From(new WorldReading(true, false, [new(1, "Beta", true, "me", true, true, 1, [])])).All.Count));

Test("antenna switched off: leaves the list, and comes back", () =>
{
    var on = World(Machine(1));
    var off = World(Machine(1, antennas: Antenna(1, working: false)));
    Same(Refusal.AntennaOff, off.Find(1)!.Refusal);
    Same(0, off.Reachable.Count);
    Same(1, on.Reachable.Count);
    Same(0, off.Find(1)!.Bars);
    Same("status: 1 \"Alpha\" available -> antenna is off or not working", Changes(on, off).Single());
    Same("status: 1 \"Alpha\" antenna is off or not working -> available", Changes(off, on).Single());
});

Test("an antenna that is off never counts as connected, whatever the game says", () =>
{
    var entry = World(Machine(1, antennas: Antenna(1, working: false, reaches: true))).Find(1)!;
    Same(Refusal.AntennaOff, entry.Refusal);
    Same(0.0, entry.Signal);
});

Test("rename: same grid, new name, one change", () =>
    Same("renamed: 1 \"Alpha\" -> \"Omega\"", Changes(World(Machine(1)), World(Machine(1, "Omega"))).Single()));

Test("split: the part with the antenna gets a new ID, the old grid is gone", () =>
{
    var before = World(Machine(1));
    var after = World(Machine(2));
    True(Changes(before, after).SequenceEqual(["new: 2 \"Alpha\" available", "gone: 1 \"Alpha\""]));
    Same(Refusal.GridGone, after.Recheck(before.Find(1)!));
});

Test("split: both parts have an antenna, both are listed", () =>
{
    var after = World(Machine(1), Machine(2));
    Same(2, after.Reachable.Count);
    Same("new: 2 \"Alpha\" available", Changes(World(Machine(1)), after).Single());
});

Test("docked to an own ship: two lines, both available", () =>
{
    var docked = World(Machine(1, ship: 2), Machine(5, "Miner", ship: 2));
    Same(2, docked.Reachable.Count);
    True(Changes(World(Machine(1), Machine(5, "Miner")), docked).All(c => c.StartsWith("connected grids: ")));
});

Test("docked to someone else's ship: neither is listed", () =>
{
    var docked = World(Machine(1, wholeShip: false, ship: 2), Machine(7, "Stranger", owned: false, ship: 2));
    Same(Refusal.ForeignShipPart, docked.Find(1)!.Refusal);
    Same(0, docked.Reachable.Count);
});

Test("flown out of range, and back", () =>
{
    var near = World(Machine(1, antennas: Antenna(1, distance: 9999)));
    var far = World(Machine(1, antennas: Antenna(1, distance: 10001)));
    Same(1, near.Find(1)!.Bars);
    Same(Refusal.OutOfRange, far.Find(1)!.Refusal);
    Same(0, far.Find(1)!.Bars);
    Same(0, far.Reachable.Count);
    Same(1, near.Reachable.Count);
    Same(1, Changes(near, far).Length);
});

Test("distance alone is no change", () =>
    Same(0, Changes(World(Machine(1)), World(Machine(1, antennas: Antenna(1, distance: 800)))).Length));

// ------------------------------------------------------------------------------------------------------ owner and engineer

Test("someone else's grid is never shown, but a panel learns the reason", () =>
{
    var mine = World(Machine(1));
    var theirs = World(Machine(1, owned: false));
    Same(0, theirs.Reachable.Count);
    True(theirs.Next(-1) == null);
    Same(Refusal.NotOwned, theirs.Recheck(mine.Find(1)!));
});

Test("no living engineer: nothing is available or connected", () =>
{
    var entry = GridList.From(new WorldReading(false, false, [Machine(1)])).Find(1)!;
    Same(Refusal.NoEngineer, entry.Refusal);
    Same(0, entry.Bars);
});

Test("no living engineer: someone else's grid is still not shown", () =>
    Same(0, GridList.From(new WorldReading(false, false, [Machine(1, owned: false)])).Reachable.Count));

Test("in a seat nothing is available, whatever antenna there is", () =>
{
    var opened = World(Machine(1)).Find(1)!;
    var seated = GridList.From(new WorldReading(true, true, [Machine(1), Machine(7, "Stranger", owned: false)]));
    Same(0, seated.Reachable.Count);
    Same(0, seated.Find(1)!.Bars);
    Same(Refusal.Seated, seated.Recheck(opened));
    Same(Refusal.NotOwned, seated.Find(7)!.Refusal);
    Same("GridLink is not available in a seat", seated.Summary().Title);
    Same("Alpha: not available in a seat", new SessionEnd(opened, false, null).Judge(seated)!.Single().Text);
});

Test("sitting down empties the list, standing up brings it back", () =>
{
    var standing = World(Machine(1));
    var seated = GridList.From(new WorldReading(true, true, [Machine(1)]));
    True(seated.Next(1) == null);
    Same("status: 1 \"Alpha\" available -> not available in a seat", Changes(standing, seated).Single());
    Same("status: 1 \"Alpha\" not available in a seat -> available", Changes(seated, standing).Single());
});

// ------------------------------------------------------------------------------------------------- several antennas and parts

Test("antenna on a rotor part: listed once, under the base grid", () =>
{
    var entry = World(Machine(1, "Crane", ship: 2, antennas: Antenna(9))).Reachable.Single();
    Same(1, entry.GridId);
    Same("Crane", entry.Name);
    Same(9, entry.Antenna.GridId);
});

Test("the working antenna that reaches wins over nearer ones", () =>
{
    var entry = World(Machine(1, antennas: [Antenna(1, working: false, distance: 10), Antenna(1, distance: 20, range: 5), Antenna(1, distance: 30)])).Find(1)!;
    Same(30.0, entry.Antenna.Distance);
    Same(3, entry.Antennas);
    True(entry.Available);
});

Test("the part with the panel's antenna comes off: the panel must close although the base is still available", () =>
{
    var opened = World(Machine(1, antennas: [Antenna(9, distance: 10), Antenna(1, distance: 20)])).Find(1)!;
    Same(9, opened.Antenna.GridId);
    var after = World(Machine(1), Machine(9, "Arm"));
    True(after.Find(1)!.Available);
    Same(Refusal.GridGone, after.Recheck(opened));
});

Test("another antenna becomes the best one: the panel stays", () =>
{
    var opened = World(Machine(1, antennas: [Antenna(9, distance: 10), Antenna(1, distance: 20)])).Find(1)!;
    Same(Refusal.None, World(Machine(1, antennas: [Antenna(9, distance: 30), Antenna(1, distance: 20)])).Recheck(opened));
});

Test("a named ship hanging on a crane is found by its own name", () =>
{
    GridEntry Entry(string name, bool named, string? part) => GridList.From(new WorldReading(true, false,
        [new(1, name, named, "me", true, true, 2, [Antenna(9) with { PartName = part }])])).Find(1)!;
    Same("Station (Red Ship)", Entry("Station", true, "Red Ship").Name);
    Same("Red Ship", Entry("Grid", false, "Red Ship").Name);
    Same("Station", Entry("Station", true, null).Name);
    Same("Station", Entry("Station", true, "Station").Name);
});

Test("the name does not depend on which antenna is nearest", () =>
{
    GridList At(double first, double second) => World(Machine(1, "Station",
        antennas: [Antenna(8, distance: first) with { PartName = "A" }, Antenna(9, distance: second) with { PartName = "B" }]));
    Same("Station (A, B)", At(1, 2).Find(1)!.Name);
    Same(0, Changes(At(1, 2), At(2, 1)).Length);
});

Test("grids with the same name are told apart; one that is not listed does not count", () =>
{
    True(World(Machine(1, "Red"), Machine(2, "Red"), Machine(3, "Blue"), Machine(4, "Blue", owned: false), Machine(5, "Blue", antennas: Antenna(5, working: false)))
        .Reachable.Select(e => e.Label).SequenceEqual(["Red #1", "Red #2", "Blue"]));
});

Test("a request to open is answered only for a grid that can be reached now", () =>
{
    var list = World(Machine(1, "Red"), Machine(2, "Red", antennas: Antenna(2, working: false)), Machine(3, "Red", owned: false));
    Same("Red", list.FindReachable(1)!.Label);
    Same(Refusal.None, list.FindReachable(1)!.Refusal);
    True(list.FindReachable(2) == null && list.FindReachable(3) == null && list.FindReachable(4) == null);
});

Test("an open panel learns every reason to close", () =>
{
    var opened = World(Machine(1)).Find(1)!;
    Same(Refusal.AntennaOff, World(Machine(1, antennas: Antenna(1, working: false))).Recheck(opened));
    Same(Refusal.OutOfRange, World(Machine(1, antennas: Antenna(1, distance: 10001))).Recheck(opened));
    Same(Refusal.ForeignShipPart, World(Machine(1, wholeShip: false, ship: 2)).Recheck(opened));
    Same(Refusal.NoEngineer, GridList.From(new WorldReading(false, false, [Machine(1)])).Recheck(opened));
    Same(Refusal.GridGone, GridList.Empty.Recheck(opened));
    // One antenna off, another of the same grid still reaches: the connection holds.
    Same(Refusal.None, World(Machine(1, antennas: [Antenna(1, working: false), Antenna(1, distance: 900)])).Recheck(opened));
});

Test("joined to another base: the panel closes, the grid is listed under the new base", () =>
{
    var opened = World(Machine(5, "Arm")).Find(5)!;
    var after = World(Machine(3, "Crane", ship: 2, antennas: Antenna(5) with { PartName = "Arm" }));
    Same(Refusal.GridGone, after.Recheck(opened));
    Same("Crane (Arm)", after.Reachable.Single().Name);
});

Test("parts: chains lead to the base, in any order of reading", () =>
{
    (int, int, bool)[] links = [(3, 2, true), (2, 1, true), (5, 9, true), (5, 4, true)];
    foreach (var order in new[] { links, [.. Enumerable.Reverse(links)] })
    {
        var carriers = Parts.Carriers(order);
        Same(1, Parts.BaseOf(3, carriers));
        Same(4, Parts.BaseOf(5, carriers));     // hangs on two bases: the lowest ID
        Same(7, Parts.BaseOf(7, carriers));
    }
});

Test("parts: a base of another owner is no base, nor is one without an ID", () =>
{
    Same(2, Parts.BaseOf(2, Parts.Carriers([(2, 1, false), (2, -1, true)])));
    Same(8, Parts.BaseOf(2, Parts.Carriers([(2, 1, false), (2, 8, true)])));
});

Test("parts: a loop ends", () => True(Parts.BaseOf(1, Parts.Carriers([(1, 2, true), (2, 1, true)])) is 1 or 2));

Test("a grid without a stable ID is not listed", () => Same(0, World(Machine(-1)).All.Count));

// ------------------------------------------------------------------------------------------------------ signal, order, choice

Test("signal: 4 bars near, falling, at least 1 while connected", () =>
{
    int[] bars = [.. new double[] { 0, 2000, 2600, 5100, 7600, 10000 }.Select(d => World(Machine(1, antennas: Antenna(1, distance: d))).Find(1)!.Bars)];
    True(bars.SequenceEqual([4, 4, 3, 2, 1, 1]));
});

Test("order: the nearest first; one that is off is not listed", () =>
    True(World(Machine(1, antennas: Antenna(1, distance: 900)), Machine(2, antennas: Antenna(2, working: false, distance: 1)), Machine(3, antennas: Antenna(3, distance: 5)))
        .Reachable.Select(e => e.GridId).SequenceEqual([3, 1])));

Test("next goes round, and starts again when the chosen grid is gone", () =>
{
    var list = World(Machine(1, antennas: Antenna(1, distance: 1)), Machine(2, antennas: Antenna(2, distance: 2)));
    Same(1, list.Next(-1)!.GridId);
    Same(2, list.Next(1)!.GridId);
    Same(1, list.Next(2)!.GridId);
    Same(1, list.Next(99)!.GridId);
    True(GridList.Empty.Next(1) == null);
});

Test("next visits every grid once although the order changes while the player flies", () =>
{
    GridList At(double a, double b, double c) => World(Machine(1, antennas: Antenna(1, distance: a)),
        Machine(2, antennas: Antenna(2, distance: b)), Machine(3, antennas: Antenna(3, distance: c)));
    int first = At(1, 5, 9).Next(-1)!.GridId, second = At(5, 1, 9).Next(first)!.GridId, third = At(9, 5, 1).Next(second)!.GridId;
    True(new[] { first, second, third }.Order().SequenceEqual([1, 2, 3]));
    Same(3, At(9, 5, 1).Position(At(9, 5, 1).Find(3)!));
});

Test("live: a grid leaves the round when its connection ends, and joins again without being remembered", () =>
{
    var both = World(Machine(1), Machine(2, "Beta"));
    var one = World(Machine(1), Machine(2, "Beta", antennas: Antenna(2, distance: 10001)));
    Same(2, both.Next(1)!.GridId);
    Same(1, one.Next(1)!.GridId);
    Same(1, one.Next(2)!.GridId);           // it was selected when it left
    Same(1, one.Position(one.Next(2)!));
    Same(2, both.Reachable.Count);
    Same(0, World().Reachable.Count);
});

Test("an empty list gives only reasons about the engineer, whatever the state of any grid", () =>
{
    MachineReading[] states = [Machine(1, antennas: Antenna(1, reaches: false)), Machine(1, antennas: Antenna(1, working: false)),
        Machine(1, owned: false, antennas: Antenna(1, reaches: false)), Machine(1, wholeShip: false, ship: 2, antennas: Antenna(1, reaches: false))];
    foreach (var (engineer, text) in new[] { (false, "no living engineer"), (true, "no working antenna of yours reaches you") })
        foreach (var state in states)
            Same(new Notice("No grid in range", text), GridList.From(new WorldReading(engineer, false, [state])).Summary());
});

Test("the header of the panel: name and connection", () =>
{
    var entry = World(Machine(1, "Blue_Ship", antennas: Antenna(1, distance: 9741))).Find(1)!;
    Same("Blue_Ship", entry.Title);
    Same("9741 m · signal 1/4", entry.Link);
    Same(new string('x', 36), World(Machine(1, new string('x', 36))).Find(1)!.Title);
    Same(new string('x', 35) + "…", World(Machine(1, new string('x', 37))).Find(1)!.Title);
});

Test("the list in one message", () =>
{
    MachineReading At(int id) => Machine(id, $"G{id}", antennas: Antenna(id, distance: id));
    Same(new Notice("1 grid in range", "G1"), World(At(1)).Summary());
    Same(new Notice("3 grids in range", "G1, G2, G3"), World(At(3), At(1), At(2)).Summary());
    Same(new Notice("5 grids in range", "G1, G2, G3 +2"), World(At(1), At(2), At(3), At(4), At(5)).Summary());
});

Test("a part whose own antenna is off is not named", () =>
{
    string Name(bool working) => World(Machine(1, "Station", antennas: [Antenna(1), Antenna(9, working: working) with { PartName = "Red Ship" }])).Find(1)!.Name;
    Same("Station (Red Ship)", Name(true));
    Same("Station", Name(false));
});

Test("the number behind a name goes when the namesake leaves", () =>
{
    Same("Red #1", World(Machine(1, "Red"), Machine(2, "Red")).Find(1)!.Label);
    Same("Red", World(Machine(1, "Red"), Machine(2, "Red", antennas: Antenna(2, working: false))).Find(1)!.Label);
});

// ------------------------------------------------------------------------------------------------------- the end of a session

Test("closed by the player: nothing is said, but only a newer list may decide that", () =>
{
    var open = World(Machine(1));
    var end = new SessionEnd(open.Find(1)!, false, open);
    True(end.Judge(open) == null);
    Same(0, end.Judge(World(Machine(1)))!.Count);
});

Test("connection lost: one message with the reason, then the list without the grid", () =>
{
    var target = World(Machine(1), Machine(2, "Beta")).Find(1)!;
    foreach (var (now, reason) in new (GridList, string)[]
    {
        (World(Machine(1, antennas: Antenna(1, working: false)), Machine(2, "Beta")), "antenna is off or not working"),
        (World(Machine(1, antennas: Antenna(1, distance: 10001)), Machine(2, "Beta")), "out of antenna range"),
        (World(Machine(1, owned: false), Machine(2, "Beta")), "not your grid"),
        (World(Machine(1, wholeShip: false, ship: 2), Machine(2, "Beta")), "connected to a grid that is not yours"),
        (World(Machine(2, "Beta")), "the grid or its antenna is gone, or part of another grid now"),
    })
        foreach (bool antennaGone in new[] { false, true })
        {
            var said = new SessionEnd(target, antennaGone, now).Judge(now)!;     // GridLink closed it because of this very list
            True(said.SequenceEqual([new Notice("Connection lost", $"Alpha: {reason}"), new Notice("1 grid in range", "Beta")]));
        }
});

Test("the last grid is lost: back at an empty list", () =>
    Same("No grid in range", new SessionEnd(World(Machine(1)).Find(1)!, true, null).Judge(GridList.Empty)![1].Title));

Test("the game closed the panel before the server's list knew: wait, then say it once", () =>
{
    var old = World(Machine(1), Machine(2, "Beta"));
    var end = new SessionEnd(old.Find(1)!, true, old);
    True(end.Judge(old) == null);
    Same("Connection lost", end.Judge(World(Machine(2, "Beta")))![0].Title);
});

Test("the engineer dies: the loss is said, no list", () =>
    Same("Alpha: no living engineer", new SessionEnd(World(Machine(1)).Find(1)!, false, null)
        .Judge(GridList.From(new WorldReading(false, false, [Machine(1)])))!.Single().Text));

Test("the antenna in use is gone, the grid is still reached: not called a lost connection", () =>
{
    var old = World(Machine(1, antennas: [Antenna(9, distance: 10), Antenna(1, distance: 20)]));
    var target = old.Find(1)!;
    foreach (var now in new[] { World(Machine(1)), World(Machine(1), Machine(9, "Arm")), World(Machine(1, antennas: [Antenna(9, distance: 10), Antenna(1, distance: 20)])) })
        Same("Remote panel closed", new SessionEnd(target, true, old).Judge(now)![0].Title);
});

Test("whatever is said after a session, the list never has a grid that cannot be reached", () =>
{
    var random = new Random(2);
    for (int i = 0; i < 20000; i++)
    {
        MachineReading Any(int id) => Machine(id, $"G{id}", owned: random.Next(4) > 0, wholeShip: random.Next(4) > 0,
            antennas: Antenna(id, random.Next(3) > 0, random.Next(14000)));
        var target = World(Machine(1, "G1")).Find(1)!;
        var now = GridList.From(new WorldReading(random.Next(5) > 0, random.Next(5) == 0, [.. Enumerable.Range(1, 3).Where(_ => random.Next(4) > 0).Select(Any)]));
        var said = new SessionEnd(target, random.Next(2) == 0, null).Judge(now)!;
        True(said.Count <= 2 && said.Count(n => n.Title == "Connection lost") <= 1);
        if (now.FindReachable(1) == null)
            Same("Connection lost", said[0].Title);
        if (said.Count == 2)
            foreach (var entry in now.All)
                Same(entry.Available, said[1].Text.Contains(entry.Name));
    }
});

Test("20,000 random worlds: available only when every condition holds", () =>
{
    var random = new Random(1);
    bool Coin() => random.Next(2) == 0;
    for (int i = 0; i < 20000; i++)
    {
        bool engineer = random.Next(5) > 0, seated = random.Next(5) == 0, owned = Coin(), ship = Coin();
        var antennas = Enumerable.Range(0, random.Next(1, 4)).Select(_ => Antenna(1, Coin(), random.Next(20000), reaches: Coin())).ToArray();
        var list = GridList.From(new WorldReading(engineer, seated, [Machine(1, owned: owned, wholeShip: ship, antennas: antennas)]));
        var entry = list.Find(1)!;
        Same(entry.Available ? 1 : 0, list.Reachable.Count);
        Same(entry.Available, list.FindReachable(1) != null && list.Next(-1) != null);
        Same(engineer && !seated && owned && ship && antennas.Any(a => a.Working && a.Reaches), entry.Available);
        True(!entry.Available || entry.Bars >= 1);
    }
});

Test("the strip is one pill of 46 x 12 mm, closed, and faces outward everywhere", () =>
{
    var strip = Strip.Build();
    var at = strip.Vertices.Select(v => v.Position * 1000).ToArray();
    True(Math.Abs(at.Max(p => p.X) - 6) < 0.01 && Math.Abs(at.Min(p => p.X) + 6) < 0.01);
    True(at.Max(p => p.Y) is > 21.5f and < 23.1f && Math.Abs(at.Max(p => p.Y) + at.Min(p => p.Y)) < 0.01);
    True(at.Max(p => p.Z) is > 0 and < 0.5f && at.Min(p => p.Z) > -15);
    // Round ends: the outermost point is on the middle line, and there the strip has no straight edge across the arm.
    Same(1, at.Where(p => p.Y > at.Max(q => q.Y) - 0.02f).Select(p => MathF.Round(p.X, 1)).Distinct().Count());
    foreach (var v in strip.Vertices)
        True(Math.Abs(v.Normal.Length() - 1) < 1e-3 && Math.Abs(v.Tangent.Length() - 1) < 1e-3 && Math.Abs(Vector3.Dot(v.Normal, v.Tangent)) < 0.02);
    for (int i = 0; i < strip.Indices.Length; i += 3)
    {
        var (a, b, c) = (strip.Vertices[strip.Indices[i]], strip.Vertices[strip.Indices[i + 1]], strip.Vertices[strip.Indices[i + 2]]);
        True(Vector3.Dot(Vector3.Cross(b.Position - a.Position, c.Position - a.Position), a.Normal + b.Normal + c.Normal) < 0);     // clockwise from outside
    }
    Same(strip.Indices.Length, strip.Parts.Sum(p => p.Count));
    True(strip.Parts.Select(p => p.Surface).SequenceEqual(Enum.GetValues<Strip.Surface>()) && strip.Indices.Length / 3 < 3000);
});

Test("on every suit the strip starts at the end of the display and lies on the outside of the arm", () =>
{
    foreach (var place in new[] { StripPlace.Default, StripPlace.Pioneer, StripPlace.Veteran })
    {
        var m = Strip.OnBone(place);
        True(Math.Abs(m.GetDeterminant() - 1) < 1e-3);
        var points = Strip.Build().Vertices.Select(v => Vector3.Transform(v.Position, m) * 1000).ToArray();
        // In the bone's axes the hand is at -X, the bone is 133.9 mm from the elbow and the forearm 267.9 mm long.
        float start = points.Min(p => -p.X) + 133.9f, end = points.Max(p => -p.X) + 133.9f;
        True(Math.Abs(start - place.DisplayEnd) < 0.6 && end < 271);
        var back = new Vector3(0, -.5547f, -.83205f);
        True(points.All(p => Vector3.Dot(p, back) > 25) && points.Max(p => new Vector2(p.Y, p.Z).Length()) < place.Top + 1);
    }
});

Test("the arm goes up and down softly, turns round on the way and drops at once", () =>
{
    var lift = new ArmLift();
    Same(0f, lift.Weight);
    float before = 0;
    for (int i = 0; i < 30; i++)
    {
        lift.Move(true, 1 / 60f, 0.35f);
        True(lift.Weight >= before && lift.Weight - before < 0.08f);
        before = lift.Weight;
    }
    Same(1f, lift.Weight);
    lift.Move(false, 0.1f, 0.35f);
    True(lift.Weight is > 0.5f and < 1);
    lift.Move(true, 0.05f, 0.35f);
    True(lift.Weight < 1);
    lift.Drop();
    Same(0f, lift.Weight);
    lift.Move(false, 1, 0.35f);
    Same(0f, lift.Weight);
});

Test("a wrist.json changes only what it names, and a broken one is refused", () =>
{
    var t = WristTuning.Parse("""{ "Emitter": -20, "Veteran": { "DisplayEnd": 258, "Around": 2, "Top": 67 }, }""");
    Same(-20f, t.Emitter);
    Same(-22f, t.TwistFor(t.Veteran));
    Same(new StripPlace(258, 2, 67), t.Veteran);
    Same(StripPlace.Pioneer, t.Pioneer);
    Same(0.35f, t.RaiseSeconds);
    foreach (string bad in new[] { "", "null", "{", """{ "Shoulder": [1, 2] }""", """{ "ElbowTurn": [0, 0, 0, 0] }""", """{ "RaiseSeconds": 0 }""", """{ "Default": null }""", """{ "Veteran": { "Around": 2 } }""" })
    {
        bool refused = false;
        try { WristTuning.Parse(bad); }
        catch (Exception ex) when (ex is JsonException or FormatException) { refused = true; }
        True(refused);
    }
});

Test("the raised hand moves in the same slow circle as the game's hand with a welder: 4.5 mm wide and high in 3.3 s", () =>
{
    var t = new WristTuning();
    var at = Enumerable.Range(0, 200).Select(i => Vector3.Transform(ArmSway.Reach, ArmSway.Turn(t, i * t.SwaySeconds / 200)) - ArmSway.Reach).ToArray();
    float wide = at.Max(p => p.X) - at.Min(p => p.X), high = at.Max(p => p.Y) - at.Min(p => p.Y), step = at.Zip(at.Skip(1).Append(at[0])).Max(p => Vector3.Distance(p.First, p.Second));
    if (MathF.Abs(wide - .0045f) > .0002f || MathF.Abs(high - .0045f) > .0002f || step > .0002f)
        throw new Exception($"{wide * 1000:F2} x {high * 1000:F2} mm, largest step {step * 1000:F3} mm");
    if (ArmSway.Turn(WristTuning.Parse("{ \"Sway\": 0 }"), 1) != Quaternion.Identity)
        throw new Exception("does not stand still at 0");
});

Test("in the raised pose the emitter points up, and its light can still be seen from the eye", () =>
{
    var t = new WristTuning();
    Quaternion Q(float[] q) => Quaternion.Normalize(new Quaternion(q[0], q[1], q[2], q[3]));
    foreach (var place in new[] { t.Default, t.Pioneer, t.Veteran })
    {
        var arm = Q(t.ShoulderTurn) * Q(t.ElbowTurn) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, t.TwistFor(place) * MathF.PI / 180);
        var m = Strip.OnBone(place);
        var emitter = Vector3.Transform(Vector3.TransformNormal(Vector3.UnitZ, m), arm);            // seen from the camera: right, up, back
        var hand = Vector3.Transform(-Vector3.UnitX, arm);
        var up = Vector3.Normalize(Vector3.UnitY - hand * hand.Y);                                  // as far up as this arm allows
        var toEye = Vector3.Normalize(-(new Vector3(-.173f, -.226f, -.301f) + hand * .24f));
        float Angle(Vector3 a, Vector3 b) => MathF.Acos(Vector3.Dot(a, b)) * 180 / MathF.PI;
        if (Angle(emitter, up) > 5 || Angle(emitter, toEye) is < 55 or > 80)
            throw new Exception($"{place}: {Angle(emitter, up):F0} degrees from up, {Angle(emitter, toEye):F0} from the eye");
    }
});

Test("the hologram shows only reachable grids, five at a time, in an order that stays", () =>
{
    var far = Machine(9, "Far", antennas: Antenna(9, distance: 20000));
    var list = World([.. Enumerable.Range(1, 7).Select(i => Machine(i, $"Grid {i}", antennas: Antenna(i, distance: 8000 - i * 1000))), far, Machine(8, "Other", owned: false)]);
    var none = PillView.From(list, -1, 0);
    Same("7 GRIDS IN RANGE", none.Head);
    True(none.Rows.Count == 5 && none.Rows.All(r => !r.Pointed) && none.Count == 7);
    for (int first = -1; first < 9; first++)
    {
        var v = PillView.From(list, 4, first);
        Same(Math.Clamp(first, 0, 2), v.First);
        True(v.Rows.Select(r => r.Name).SequenceEqual(Enumerable.Range(v.First + 1, 5).Select(i => $"Grid {i}")) && v.Rows.Single(r => r.Pointed).Name == "Grid 4");
    }
    Same("1 GRID IN RANGE", PillView.From(World(Machine(1)), 1, 0).Head);
    Same("500 m", PillView.From(World(Machine(1)), 1, 0).Rows[0].Distance);
    Same("1.24 km", PillView.From(World(Machine(1, antennas: Antenna(1, distance: 1240))), 1, 0).Rows[0].Distance);
    foreach (var empty in new[] { null, GridList.Empty, World(far, Machine(8, "Other", owned: false)) })
    {
        var v = PillView.From(empty, 9, 3);
        True(v.Rows.Count == 0 && v.Text != "" && !v.Text.Contains("Far") && !v.Text.Contains("Other"));
    }
    True(PillView.From(list, 1, 0).Key != PillView.From(list, 2, 0).Key && PillView.From(list, 1, 0).Key == PillView.From(list, 1, 0).Key);
});

Test("everything on the hologram lies inside its plate, also with very long names", () =>
{
    foreach (var (name, view) in Samples())
        foreach (float wide in new[] { .45f, .62f, .9f })
        {
            var p = new Recorder(wide);
            Pill.Draw(p, view);
            float top = Pill.Height - Pill.Heights[view.Plate];
            foreach (var s in p.Shapes.Skip(1))
                if (s.X < 0 || s.X + s.W > Pill.Width - (s.Kind == "text" ? 8 : 0) || s.Y < top || s.Y + s.H > Pill.Height)
                    throw new Exception($"{name}: {s}");
            var texts = p.Shapes.Where(s => s.Kind == "text").ToArray();
            foreach (var a in texts)
                foreach (var b in texts)
                    if (!ReferenceEquals(a, b) && a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H)
                        throw new Exception($"{name}: \"{a.Text}\" over \"{b.Text}\"");
        }
});

Test("the hologram stands over the strip, faces the eye, and is the same on every suit", () =>
{
    var t = new WristTuning();
    // From the Blender scene of the approved pose (art\\holo_scene.py): the direction of the line of light.
    var line = Vector3.Transform(Vector3.UnitY, Projection.StripTurn(t, t.Default));
    if (MathF.Abs(Vector3.Dot(line, Vector3.Normalize(new Vector3(-.2563f, .0009f, -.9666f)))) < .995f)
        throw new Exception($"line of light {line}");
    foreach (var place in new[] { t.Default, t.Pioneer, t.Veteran })
    {
        var mesh = Projection.Build(Projection.FirstPerson(t, place));
        var toCamera = Projection.StripTurn(t, place) * Projection.OnStrip(t, place);
        Vector3 Seen(Vector3 v) => Projection.StripFromEye + Vector3.Transform(v, toCamera);
        var (start, count) = mesh.Parts[^1];
        var full = mesh.Indices.Skip(start).Take(count).Select(i => Seen(mesh.Vertices[i].Position)).ToArray();
        var middle = new Vector3((full.Min(p => p.X) + full.Max(p => p.X)) / 2, (full.Min(p => p.Y) + full.Max(p => p.Y)) / 2, (full.Min(p => p.Z) + full.Max(p => p.Z)) / 2);
        True(Vector3.Distance(middle, Projection.StripFromEye + new Vector3(.010f, .1075f + (t.HologramSize - 1) * Pill.Height / 2000, -.010f)) < .001f);
        True(Vector3.Dot(Vector3.Transform(Vector3.UnitZ, toCamera), Vector3.Normalize(-middle)) > .999f);
        Same(Pill.Heights.Length, mesh.Parts.Length);
        for (int i = 0; i < Pill.Heights.Length; i++)       // every plate has its height, and all stand on the same edge
        {
            var y = mesh.Indices.Skip(mesh.Parts[i].Start).Take(mesh.Parts[i].Count).Select(k => mesh.Vertices[k]).ToArray();
            True(Math.Abs((y.Max(v => v.Position.Y) - y.Min(v => v.Position.Y)) * 1000 - Pill.Heights[i] * t.HologramSize) < .1 && Math.Abs(y.Max(v => v.Uv.Y) - 1) < 1e-4 && y.All(v => v.Uv.X is > -1e-4f and < 1.0001f));
        }
        var light = Projection.BuildLight(Projection.FirstPerson(t, place));
        Same(Beam.Sheets, light.Parts.Length);
        foreach (var (from, n) in light.Parts)      // every sheet starts on the line of light and ends at the lower edge of the plate
        {
            var sheet = light.Indices.Skip(from).Take(Math.Min(n, 24 * 12 * 6)).Select(k => light.Vertices[k].Position).ToArray();
            float top = sheet.Max(v => v.Y);
            True(sheet.Any(v => v.Length() < .001f) && sheet.Where(v => v.Y < .001f && v.Length() > .02f).Count() == 0);
            True(sheet.Where(v => v.Y > top - 1e-5f).All(v => Math.Abs(Seen(v).Y - full.Min(p => p.Y)) < .004f));
        }
        True(light.Vertices.All(v => v.Uv is { X: > 0 and < 1, Y: > 0 and < 1 }));      // the picture repeats beyond its edges
        for (int i = 0; i < mesh.Indices.Length; i += 3)       // clockwise seen from the eye, as all run-time meshes
        {
            Vector3 a = mesh.Vertices[mesh.Indices[i]].Position, b = mesh.Vertices[mesh.Indices[i + 1]].Position, c = mesh.Vertices[mesh.Indices[i + 2]].Position;
            True(Vector3.Cross(b - a, c - a).Z <= 1e-12f);
        }
    }
    Same(Pill.Height, Pill.Heights[^1]);
});

Test("the session pill warns in the last quarter of the range and shows no button once the connection is lost", () =>
{
    Same(LinkState.Good, Link(0).State);
    Same(LinkState.Good, Link(7499).State);
    Same(LinkState.Weak, Link(7501).State);
    Same("9.99 km", Link(9990).Distance);
    True(Link(9990).Bars == 1);
    foreach (var view in new[] { Link(3), Link(9410), Link(888), Link(7510), LinkView.Lost })
        foreach (float each in new[] { .4f, .62f, .9f })
            foreach (int count in new[] { 0, 1, 2, 12 })
            foreach (var hover in Enum.GetValues<LinkButton>())
            {
                var p = new Recorder(each);
                var shown = view with { Place = count, Count = count };
                var layout = LinkPill.Draw(p, shown, hover);
                float width = layout.Width, button = layout.End;
                True(view.State == LinkState.Lost ? button == width : width - button is > 35 and < 60);
                bool others = count > 1 && view.State != LinkState.Lost;
                Same(others ? LinkButton.Previous : LinkButton.None, layout.At(20, 20));
                Same(others ? LinkButton.Next : LinkButton.None, layout.At(layout.NextTo - 5, 20));
                Same(view.State != LinkState.Lost ? LinkButton.End : LinkButton.None, layout.At(width - 5, 20));
                Same(LinkButton.None, layout.At((layout.NextTo + layout.End) / 2, 20));
                Same(LinkButton.None, layout.At(width + 1, 20));
                // The arrows stay where they are when the distance, the state or the place changes.
                if (others)
                    True(LinkPill.Draw(new Recorder(each), Link(9410) with { Place = 1, Count = count }, LinkButton.None) is var o && (o.Previous, o.NextFrom, o.NextTo) == (layout.Previous, layout.NextFrom, layout.NextTo));
                True(p.Shapes.All(s => s.X >= 0 && s.Y >= 0 && s.X + s.W <= width + 1e-3f && s.Y + s.H <= LinkPill.Height + 1e-3f));
                var parts = p.Shapes.Where(s => s.Kind == "text" || s.Kind == "line" && s.Ink[3] == 1).ToArray();       // texts must not touch icons or each other
                foreach (var a in parts.Where(s => s.Kind == "text"))
                    True(parts.All(b => ReferenceEquals(a, b) || a.X >= b.X + b.W || b.X >= a.X + a.W));
                True(LinkPill.Draw(new Recorder(each), shown, LinkButton.None) == layout);      // nothing moves under the mouse
            }
    True(GridList.From(new WorldReading(true, false, [Machine(1) with { Station = true }])).Find(1)!.Station && !World(Machine(1)).Find(1)!.Station);
});

Test("the wheel stops at the ends of the list, the buttons of the panel go round", () =>
{
    var list = World(Machine(1), Machine(5), Machine(9));
    Same(5, list.Step(1, 1, false)!.GridId);
    Same(9, list.Step(1, 7, false)!.GridId);
    Same(1, list.Step(5, -4, false)!.GridId);
    Same(1, list.Step(9, 1, true)!.GridId);
    Same(9, list.Step(1, -1, true)!.GridId);
    Same(5, list.Step(1, -5, true)!.GridId);
    True(list.Step(77, -1, true) == list.Reachable[0] && GridList.Empty.Step(1, -1, true) == null);
});

Test("a tap presses the button once, a stroke never does, and the finger always comes back", () =>
{
    foreach (float tick in new[] { 1 / 60f, .1f, .004f })
    {
        var pad = new Touchpad();
        var button = new Vector2(204, 100);
        int acts = 0, frames = (int)(1 / tick);
        for (int i = 0; i < frames; i++)
            acts += pad.Move(button, tick) ? 1 : 0;
        Same(0, acts);
        True(pad.Tip.Z > 12 && !pad.Pressed);
        True(pad.Tap() && !pad.Tap());
        float lowest = 99;
        for (int i = 0; i < frames; i++)
        {
            if (pad.Move(button, tick))
            {
                acts++;
                True(pad.Tip.Z == 0 && (pad.Tip - new Vector3(204, 100, 0)).Length() < .01f);        // it acts while it is on the button
            }
            lowest = Math.Min(lowest, pad.Tip.Z);
        }
        Same(1, acts);
        True(lowest == 0 && pad.Tip.Z > 12 && !pad.Pressed && pad.Tap());
        for (int i = 0; i < frames; i++)
            pad.Move(button, tick);
        foreach (int way in new[] { 1, 1, -1 })
            for (int i = 0; i < 3; i++)
            {
                pad.Swipe(way);
                acts += pad.Move(button, tick) ? 1 : 0;
                True(pad.Tip.Z >= 0 && MathF.Abs(pad.Tip.Y - 100) < 32);
            }
        for (int i = 0; i < frames; i++)
            acts += pad.Move(button, tick) ? 1 : 0;
        Same(1, acts);
        True(pad.Tip.Z > 12);
    }
});

Test("the upper line tells about the grid under the finger, and only about that one", () =>
{
    MachineReading With(int id, int? battery, int damaged, double distance = 500, bool owned = true) => Machine(id, $"Grid {id}", owned, antennas: Antenna(id, distance: distance)) with { Condition = new Condition(battery, damaged) };
    var list = World(With(1, 80, 0), With(2, 19, 0), With(3, 20, 1), With(4, 5, 9, distance: 20000), With(5, 5, 9, owned: false));
    True(list.Find(4)!.Condition == null && list.Find(5)!.Condition == null);        // nothing is told about a grid that is not listed
    var view = PillView.From(list, 2, 0, new Bearing(30, Slope.Level));
    Same(new Details(new Bearing(30, Slope.Level), new Condition(19, 0), 2, 3), view.Details);
    True(view.Rows.Select(r => r.Trouble).SequenceEqual([false, true, true]));
    True(PillView.From(list, -1, 0).Details == null && PillView.From(World(Machine(1)), 1, 0).Details == null);
    True(PillView.From(list, 2, 0, new Bearing(35, Slope.Level)).Key != view.Key && PillView.From(list, 3, 0).Key != PillView.From(list, 1, 0).Key);
    Same(null, Condition.From(0, 0, 0).Battery);
    Same(0, Condition.From(0, 50, 0).Battery);
    Same(100, Condition.From(51, 50, 0).Battery);
    True(!Condition.From(0, 0, 0).Trouble && !Condition.From(0, 0, null).Trouble && Condition.From(1, 50, null).Trouble);
});

Test("settings: what is set is what comes back, whatever is in the file", () =>
{
    True(!new WristSettings().Changed && new WristSettings { Size = 105 }.Changed);
    foreach (Setting s in Enum.GetValues<Setting>().Skip(1))
    {
        Same(.5f, new WristSettings().PlaceOf(s));
        var (low, high, step) = WristSettings.RangeOf(s);
        Same(low, new WristSettings().Slide(s, 0).Of(s));
        Same(high, new WristSettings().Slide(s, 1).Of(s));
        Same(100 + step, new WristSettings().Turn(s, 1).Of(s));
        Same(high, new WristSettings().Turn(s, 99).Of(s));
        for (float at = 0; at <= 1; at += .01f)
        {
            var set = new WristSettings { Key = "Keyboard::F6" }.Slide(s, at);
            Same(set, WristSettings.Parse(set.ToJson()));
            Same(0, (set.Of(s) - low) % step);
            True(MathF.Abs(set.PlaceOf(s) - at) <= .51f * step / (high - low));
            var tuning = set.Apply(new WristTuning());      // always within what wrist.json may have
            True(tuning.HologramSize is >= .5f and <= 2 && tuning.HologramBrightness is > 0 and <= 100 && tuning.PointerSpeed is > 0 and <= 10 && tuning.SoundVolume is >= 0 and <= 2);
        }
    }
    var made = new WristTuning();
    True(new WristSettings().Apply(made) == made && new WristSettings { Sounds = 0 }.Apply(made).SoundVolume == 0);
    True(MathF.Abs(new WristSettings { Size = 130 }.Apply(made).HologramSize - 1.69f) < 1e-4f);
    Same(new WristSettings { Size = 130, Sounds = 0, Finger = 50 }, WristSettings.Parse("""{ "Size": 9999, "Sounds": -5, "Finger": 52, "Other": 1, "Key": "" }"""));
    string folder = Path.Combine(Path.GetTempPath(), "GridLinkTest" + Environment.ProcessId), file = Path.Combine(folder, "settings.json");
    try
    {
        var store = new SettingsFile(file);
        True(store.Load(out var none) == new WristSettings() && none == null);
        var wanted = new WristSettings { Key = "Keyboard::NumpadSubtract", Brightness = 70 };
        Same(null, store.Save(wanted));
        Same(null, store.Save(wanted with { Size = 90 }));
        Same(wanted with { Size = 90 }, store.Load(out _));
        File.WriteAllText(file, "{ broken");
        True(store.Load(out var why) == new WristSettings() && why != null);
    }
    finally
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, true);
    }
});

Test("keys have names a player knows, and some cannot be chosen", () =>
{
    foreach (var (name, label) in new[] { ("Keyboard::O", "O"), ("Keyboard::NumpadSubtract", "Numpad −"), ("Keyboard::Numpad5", "Numpad 5"), ("Keyboard::D1", "1"), ("Keyboard::D", "D"), ("Keyboard::Capital", "Caps Lock"), ("Keyboard::F12", "F12"), ("Keyboard::Oem102", "Key 102"), ("Mouse::Middle", "Middle mouse") })
        Same(label, WristSettings.KeyLabel(name));
    True(new[] { "O", "F6", "D1", "Tab", "Insert", "Numpad0", "OemComma" }.All(k => WristSettings.KeyAllowed("Keyboard::" + k)));
    True(new[] { "Keyboard::Escape", "Keyboard::Shift", "Keyboard::LWin", "Keyboard::VolumeUp", "Mouse::Left", "" }.All(k => !WristSettings.KeyAllowed(k)));
});

Test("the upper line's buttons lie where they are drawn, apart from each other and from the rows", () =>
{
    for (int plate = 0; plate <= Pill.MaxRows; plate++)
    {
        float line = Pill.Height - Pill.Heights[plate] + 9.8f;
        Same(Knob.Gear, Pill.KnobAt(plate, new(162, line), false));
        Same(Knob.None, Pill.KnobAt(plate, new(30, line), false));
        for (float y = 0; y <= Pill.Height; y += .5f)
            for (float x = 3; x <= Pill.Width - 3; x += 5)
                True(Pill.RowAt(plate, new(x, y)) < 0 || Pill.KnobAt(plate, new(x, y), true) == Knob.None);
    }
    Same(Knob.Back, Pill.KnobAt(5, new(162, 9.8f), true));
    Same(Knob.Reset, Pill.KnobAt(5, new(131, 9.8f), true));
    True(Pill.SliderAt(Pill.SliderFrom) == 0 && Pill.SliderAt(Pill.SliderFrom + Pill.SliderWide) == 1 && Pill.SliderAt(90) == null);
});

Test("a held finger stays on the plate, acts once, and lifts when the button is let go", () =>
{
    var pad = new Touchpad();
    pad.Move(new(120, 50), .01f);
    True(pad.Tap());
    int acts = 0;
    for (int i = 0; i < 300; i++)
    {
        acts += pad.Move(new(120, 50), 1 / 60f, hold: acts > 0) ? 1 : 0;
        True(i < 10 || pad.Pressed && pad.Tapping && pad.Tip.Z < .01f);
    }
    Same(1, acts);
    for (int i = 0; i < 40; i++)
        acts += pad.Move(new(120, 50), 1 / 60f) ? 1 : 0;
    True(acts == 1 && !pad.Tapping && pad.Tip.Z > 10);
});

Test("the finger also reaches everything on the smallest and the largest hologram", () =>
{
    foreach (int size in new[] { WristSettings.RangeOf(Setting.Size).Low, 100, WristSettings.RangeOf(Setting.Size).High })
    {
        var t = new WristSettings { Size = size }.Apply(new WristTuning());
        var stand = Projection.FirstPerson(t, t.Default);
        Vector3 shoulder = new(t.RightShoulder[0], t.RightShoulder[1], t.RightShoulder[2]);
        foreach (var at in new Vector2[] { new(14, 9.8f), new(162, 9.8f), new(109, 100), new(163, 100), new(14, 100) })
        {
            var tip = Projection.StripFromEye + Vector3.Transform(Projection.On(stand, new(at, 0)), stand.Turn);
            var pose = Reach(shoulder, tip, stand.Turn);
            var hand = Bones(shoulder, pose)["Wrist_R"];
            float off = (new Vector3(hand[12], hand[13], hand[14]) + Vector3.Transform(PointingArm.TipOfHand, pose.Shoulder * pose.Elbow * pose.Wrist) - tip).Length();
            float up = MathF.Atan2(tip.Y, -tip.Z) * 180 / MathF.PI, side = MathF.Atan2(tip.X, -tip.Z) * 180 / MathF.PI;
            if (off > .002f || up > 30 || MathF.Abs(side) > 40)
                throw new Exception($"size {size}, place {at}: {off * 1000:F0} mm away, {up:F0} up, {side:F0} aside");
        }
    }
});

Test("the direction is the one on the screen, however the engineer stands and wherever he looks down", () =>
{
    foreach (var body in new[] { Quaternion.Identity, Quaternion.CreateFromYawPitchRoll(1, .7f, 2), Quaternion.CreateFromYawPitchRoll(-2, -1.2f, .4f) })
        foreach (float pitch in new[] { 0, -.6f, -1.2f, .8f })
        {
            Vector3 up = Vector3.Transform(Vector3.UnitY, body), forward = Vector3.Transform(Vector3.Transform(-Vector3.UnitZ, Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch)), body);
            Bearing To(float x, float y, float z) => Bearing.From(Vector3.Transform(new Vector3(x, y, z), body), forward, up);
            Same("ahead", To(0, 0, -900).Text);
            Same("90° right", To(500, 20, 0).Text);
            Same("45° left", To(-500, 0, -500).Text);
            Same("135° right", To(500, -100, 500).Text);
            Same("behind", To(0, 0, 300).Text);
            Same("above", To(10, 900, -20).Text);
            Same("below", To(10, -900, -20).Text);
        }
    var at = Bearing.From(new(0, 0, -1), -Vector3.UnitZ, Vector3.UnitY);
    Bearing Turned(float degrees, Bearing? before) => Bearing.From(new(MathF.Sin(degrees * MathF.PI / 180), 0, -MathF.Cos(degrees * MathF.PI / 180)), -Vector3.UnitZ, Vector3.UnitY, before);
    True(Turned(2.6f, at) == at && Turned(4.5f, at).Degrees == 5 && Turned(2.4f, Turned(4.5f, at)).Degrees == 5);       // no flicker at the border of two steps
    for (int d = -180; d <= 180; d++)
        True(Turned(d, null) is { Degrees: > -180 and <= 180 } b && MathF.Abs(MathF.IEEERemainder(b.Degrees - d, 360)) <= 2.6f);
    True(float.IsFinite(Bearing.From(default, -Vector3.UnitZ, Vector3.UnitY).Degrees) && Bearing.From(new(5, 0, 0), Vector3.UnitY, Vector3.UnitY) == default);
});

Test("a row is a button from edge to edge, exactly where it is drawn", () =>
{
    foreach (var (_, view) in Samples())
    {
        var p = new Recorder(.6f);
        Pill.Draw(p, view);
        var drawn = p.Shapes.Where(s => s.Kind == "frame" && s.W > 100).Skip(1).ToArray();
        Same(view.Plate, drawn.Length);
        for (int i = 0; i < drawn.Length; i++)
        {
            True(drawn[i].H == drawn[0].H && drawn[i].W == drawn[0].W);
            foreach (float x in new[] { 0, .5f, 1 })
                foreach (float y in new[] { .02f, .5f, .98f })
                    Same(i, Pill.RowAt(drawn.Length, new Vector2(drawn[i].X + x * drawn[i].W, drawn[i].Y + y * drawn[i].H)));
        }
        Same(-1, Pill.RowAt(drawn.Length, new Vector2(80, Pill.Height - Pill.Heights[drawn.Length] + 6)));
        Same(-1, Pill.RowAt(drawn.Length, new Vector2(80, Pill.Height - 1)));
    }
});

Test("the pointer: moves over the rows, gives back what goes beyond the plate, scrolls with the wheel", () =>
{
    var pointer = new ListPointer();
    pointer.Start(-1);
    True(pointer.Push(new Vector2(30, -12)) == Vector2.Zero && pointer.GridId == -1);       // no list: the gear can still be reached
    Same(Knob.Gear, Pill.KnobAt(0, pointer.At, false));
    pointer.Show([1, 2, 3, 4, 5, 6, 7]);
    pointer.Start(3);
    Same(3, pointer.GridId);
    Same(Vector2.Zero, pointer.Push(new Vector2(-30, 18)));
    Same(4, pointer.GridId);
    var rest = pointer.Push(new Vector2(500, -500));
    True(rest.X > 400 && rest.Y < -400 && pointer.GridId == -1);
    True(pointer.Push(new Vector2(5, -2)) == new Vector2(5, -2));       // at the edge all of it turns the view
    True(!pointer.Step(1) && pointer.GridId == 1);
    bool[] scrolled = [.. Enumerable.Range(0, 8).Select(_ => pointer.Step(1))];
    True(scrolled.SequenceEqual([false, false, false, false, true, true, false, false]) && pointer.GridId == 7 && pointer.First == 2);
    True(pointer.Step(-20) && pointer.GridId == 1 && pointer.First == 0);
    pointer.Held = true;
    True(pointer.Push(new Vector2(0, 40)) == Vector2.Zero && !pointer.Step(1) && pointer.GridId == 1);
});

Test("with little time every grid is still asked in turn, the open one each time, and an unknown one is refused", () =>
{
    var random = new Random(3);
    var answers = new Answers<int>();
    var world = Enumerable.Range(0, 200).ToDictionary(i => i, i => i == 150);
    var told = new Dictionary<int, bool>();
    int most = 0;
    for (int turn = 0; turn < 60; turn++)
    {
        int left = 5;
        var asked = new List<int>();
        bool truth(int i) => (i + turn / 45) % 2 == 0;
        var said = answers.Take(world, i => { asked.Add(i); left--; return told[i] = truth(i); }, () => left > 0);
        True(asked[0] == 150 && asked.Distinct().Count() == asked.Count && said.Count == world.Count);
        True(said.All(s => s.Value == told.GetValueOrDefault(s.Key)));      // never asked: no
        most = Math.Max(most, asked.Count);
        Same(told.Count < 200, answers.Pending);
        if (turn == 49)
            Same(200, told.Count);
    }
    True(most <= 6);
    int only = 0;
    var none = new Answers<int>();
    for (int i = 0; i < 200; i++)       // no time at all: one other each turn
        none.Take(world, _ => { only++; return true; }, () => false);
    Same(400, only);
    True(none.Take(world, _ => true, () => false).Values.All(y => y));
    none.Take(new Dictionary<int, bool>(), _ => true, () => true);      // out of range, and back: the old yes does not count
    Same(2, none.Take(world, _ => true, () => false).Values.Count(y => y));
});

Test("a finger on the gear stays there when grids come and go, and no row slides under a waiting finger", () =>
{
    for (int from = 0; from <= 7; from++)
        for (int to = 0; to <= 7; to++)
        {
            var pointer = new ListPointer();
            pointer.Show([.. Enumerable.Range(1, from)]);
            pointer.Put(new(162, Pill.Height - Pill.Heights[Math.Min(from, Pill.MaxRows)] + 9.8f));
            pointer.Show([.. Enumerable.Range(1, to)]);
            True(pointer.GridId == -1 && Pill.KnobAt(Math.Min(to, Pill.MaxRows), pointer.At, false) == Knob.Gear);
        }
    var empty = new ListPointer();
    empty.Start(-1);
    empty.Show([1, 2]);
    Same(-1, empty.GridId);
    empty.Push(new(1, 0));
    True(empty.GridId > 0);
});

Test("the pointer stays on its grid when others come and go, and on none when its own leaves", () =>
{
    var random = new Random(5);
    var pointer = new ListPointer();
    int[] now = [1, 2, 3];
    pointer.Show(now);
    for (int i = 0; i < 20000; i++)
    {
        switch (random.Next(4))
        {
            case 0: pointer.Push(new Vector2(random.Next(-60, 60), random.Next(-60, 60))); break;
            case 1: pointer.Step(random.Next(-3, 4)); break;
            case 2: pointer.Start(random.Next(12)); break;
            default:
                int before = pointer.GridId;
                now = [.. Enumerable.Range(1, 11).Where(_ => random.Next(3) > 0)];
                if (random.Next(10) == 0)
                    now = [];
                pointer.Show(now);
                if (before >= 0)
                    Same(now.Contains(before) ? before : -1, pointer.GridId);
                break;
        }
        int rows = Math.Min(now.Length, Pill.MaxRows);
        True(pointer.First >= 0 && pointer.First <= Math.Max(0, now.Length - rows) && (pointer.GridId == -1 || now.Contains(pointer.GridId)));
        True(pointer.At.X is > 0 and < Pill.Width && pointer.At.Y < Pill.Height && pointer.At.Y > Pill.Height - Pill.Heights[rows]);
        if (pointer.GridId >= 0)
            Same(pointer.First + Pill.RowAt(rows, pointer.At), Array.IndexOf(now, pointer.GridId));
    }
});

Test("the right fingertip reaches every place on the hologram with an arm that bends like an arm", () =>
{
    var tuning = new WristTuning();
    var stand = Projection.FirstPerson(tuning, tuning.Default);
    Vector3 shoulder = new(tuning.RightShoulder[0], tuning.RightShoulder[1], tuning.RightShoulder[2]);
    // Third person: strip, eyes and shoulder as the game logged them, the right shoulder from its standing pose.
    Vector3 strip = new(-.09f, 1.35f, -.35f), eyes = new(0, 1.68f, -.08f), body = new(.193f, 1.383f, .045f);
    var level = Projection.Face(tuning, strip, Quaternion.Identity, eyes);
    foreach (var (_, view) in Samples())
        foreach (bool down in new[] { false, true })
            for (int row = 0; row < Math.Max(1, view.Plate); row++)
                foreach (float x in new[] { 3f, Pill.Width / 2, Pill.Width - 3 })
                {
                    var tip = Finger(view, down, row, x);
                    Check(shoulder, Projection.StripFromEye + Vector3.Transform(Projection.On(stand, tip), stand.Turn), stand.Turn);
                    Check(body, strip + Vector3.Transform(Projection.On(level, tip), level.Turn), level.Turn);
                }
    // Too far: stretched towards it, and still a valid pose.
    var far = Reach(shoulder, new Vector3(3, 1, -4), stand.Turn);
    True(new[] { far.Shoulder, far.Elbow, far.Forearm, far.Wrist }.All(q => MathF.Abs(q.Length() - 1) < 1e-3f));

    void Check(Vector3 from, Vector3 tip, Quaternion plate)
    {
        var pose = Reach(from, tip, plate);
        var bones = Bones(from, pose);
        var hand = bones["Wrist_R"];
        var end = new Vector3(hand[12], hand[13], hand[14]) + Vector3.Transform(PointingArm.TipOfHand, pose.Shoulder * pose.Elbow * pose.Wrist);
        True((end - tip).Length() < .001f);
        True(MathF.Abs(pose.Elbow.X) < .01f && MathF.Abs(pose.Elbow.Y) < .01f);                 // a hinge...
        float bend = 2 * MathF.Atan2(pose.Elbow.Z, pose.Elbow.W) * 180 / MathF.PI;
        True(bend is > 5 and < 150);                                                            // ...that opens the right way
        True(bones["Elbow_R"][13] < tip.Y);                                                     // the elbow hangs down
        float wrist = MathF.Acos(Math.Clamp(Vector3.Transform(Vector3.UnitX, pose.Wrist).X, -1, 1)) * 180 / MathF.PI, sleeve = 2 * MathF.Atan2(pose.Forearm.X, pose.Forearm.W) * 180 / MathF.PI;
        True(wrist < 70 && MathF.Abs(sleeve) < 60);
    }
});

Test("in third person the hologram stands level over the strip and faces the eyes", () =>
{
    // Logged by the game on 2026-12-25 with the arm up (Default suit). Fixed to the strip, it was 32 degrees askew and 49 degrees away from the eyes.
    var t = new WristTuning();
    var strip = new Vector3(-.0684f, 1.3505f, -.3690f);
    var turn = Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(.7f, .3f, -.6f));
    foreach (var eye in new Vector3[] { new(.005f, 1.595f, -.118f), new(-.1f, 1.62f, -.15f), new(.1f, 1.5f, -.1f), new(-.0684f, 1.8f, -.369f), new(-.06f, 1.7f, -.36f) })
    {
        var s = Projection.Face(t, strip, turn, eye);
        Vector3 centre = strip + Vector3.Transform(s.Centre, s.Turn), right = Vector3.Transform(Vector3.UnitX, s.Turn), up = Vector3.Transform(Vector3.UnitY, s.Turn), back = Vector3.Transform(Vector3.UnitZ, s.Turn);
        True(MathF.Abs(right.Y) < 1e-4f && up.Y > .45f && MathF.Abs(s.Turn.Length() - 1) < 1e-4f);
        True(MathF.Abs(centre.Y - strip.Y - .1075f - (t.HologramSize - 1) * Pill.Height / 2000) < 1e-3f && new Vector2(centre.X - strip.X, centre.Z - strip.Z).Length() < .02f);
        if (new Vector2(eye.X - strip.X, eye.Z - strip.Z).Length() > .1f)
            True(Vector3.Dot(back, Vector3.Normalize(eye - centre)) > .999f);
        True(Vector3.Distance(Vector3.Transform(s.Line, s.Turn), Vector3.Transform(Vector3.UnitY, turn)) < 1e-4f);      // the fan starts on the real line of light
    }
});

Test("in third person the eyes look at the hologram, whatever the head did before, and the neck has its limits", () =>
{
    // Head joint and eyes from the game's skeleton, strip as the game logged it.
    var straight = Gaze.Straight;
    Vector3 joint = new(0, 1.544f, .005f), own = new(0, .056f, -.111f);
    var t = new WristTuning();
    foreach (var before in new[] { Quaternion.Identity, Quaternion.CreateFromYawPitchRoll(.8f, -.2f, .1f), Quaternion.CreateFromYawPitchRoll(-1.2f, .3f, 0) })
    {
        Quaternion head = before * straight;
        Vector3 strip = new(-.0684f, 1.3505f, -.369f), eyes = joint + Vector3.Transform(own, before);
        var stand = Projection.Face(t, strip, Quaternion.Identity, eyes);
        var target = strip + Vector3.Transform(stand.Centre, stand.Turn);
        var turned = Gaze.Toward(head, straight, joint, eyes, target) * Quaternion.Inverse(straight);
        Vector3 look = Vector3.Transform(-Vector3.UnitZ, turned), up = Vector3.Transform(Vector3.UnitY, turned), from = joint + Vector3.Transform(own, turned);
        True(Vector3.Dot(look, Vector3.Normalize(target - from)) > .9998f && MathF.Abs(Vector3.Dot(up, Vector3.Cross(look, Vector3.UnitY))) < 1e-3f);       // at it, and the head is not tilted
        True(look.Y is < -.2f and > -.75f && MathF.Abs(look.X) < .6f);       // a natural turn: down and a little to the side
    }
    foreach (var target in new Vector3[] { new(0, 1.5f, 3), new(-3, 1.5f, .1f), new(0, -3, -.1f), new(0, 5, -.1f), joint })
    {
        var q = Gaze.Toward(straight, straight, joint, joint + own, target);
        var look = Vector3.Transform(-Vector3.UnitZ, q * Quaternion.Inverse(straight));
        True(MathF.Abs(q.Length() - 1) < 1e-4f && look.Z < -.2f && look.Y is > -.79f and < .49f);
    }
});

Test("in third person two rounds are enough for eyes and plate, which move with each other", () =>
{
    var straight = Gaze.Straight;
    Vector3 joint = new(0, 1.544f, .005f), own = new(0, .056f, -.111f), strip = new(-.0684f, 1.3505f, -.369f);
    var t = new WristTuning();
    foreach (var before in new[] { Quaternion.Identity, Quaternion.CreateFromYawPitchRoll(.8f, -.2f, .1f), Quaternion.CreateFromYawPitchRoll(-1.2f, .3f, 0) })
    {
        var turn = before;
        for (int i = 0; i < 2; i++)     // as ArmRaise.Look does it
            turn = Gaze.Toward(turn * straight, straight, joint, Eyes(), Target()) * Quaternion.Inverse(straight);
        True(Vector3.Dot(Vector3.Transform(-Vector3.UnitZ, turn), Vector3.Normalize(Target() - Eyes())) > .9995f);      // 1.8 degrees

        Vector3 Eyes() => joint + Vector3.Transform(own, turn);
        Vector3 Target()
        {
            var stand = Projection.Face(t, strip, Quaternion.Identity, Eyes());
            return strip + Vector3.Transform(Projection.On(stand, new Vector3(Pill.Width / 2, Pill.Height / 2, 0)), stand.Turn);
        }
    }
});

Test("the light moves a little and steadily, comes before the plate and goes after it", () =>
{
    for (int sheet = 0; sheet < Beam.Sheets; sheet++)
    {
        var values = Enumerable.Range(0, 5000).Select(i => Beam.Sheet(sheet, 1e6 + i / 60d)).ToArray();
        True(values.All(v => MathF.Abs(v.Turn) < .04f && v.Light is > .6f and <= 1.0001f));
        True(values.Zip(values.Skip(1), (a, b) => MathF.Abs(a.Turn - b.Turn) < .001f && MathF.Abs(a.Light - b.Light) < .02f).All(x => x));       // no flicker
    }
    True(Beam.Opening(0) == (0, 0) && Beam.Opening(1) == (1, 1));
    for (float way = .01f; way < 1; way += .01f)
        True(Beam.Opening(way) is var (light, plate) && light >= plate && light >= Beam.Opening(way - .01f).Light && plate >= Beam.Opening(way - .01f).Plate);
});

Test("moved nearer, the hologram gets the depth the game gives the arm there, and it is equally bright in every light", () =>
{
    var t = new WristTuning();
    float away = .3558f, arm = .05f / (.9f * .05f / away + .1f) * 1;        // the arm's depth 0.9 d + 0.1, turned back into a distance
    float own = Projection.Nearer(t) * away;
    if (own > arm || own < arm * .95f)
        throw new Exception($"{own:F4} m, the arm is drawn as at {arm:F4} m");
    Same(.5f, Projection.Nearer(new WristTuning { HologramNearer = .5f }));
    foreach (float exposure in new[] { -9f, -3, 0, 6 })
    {
        float onScreen = Projection.Strength(1.2f, exposure, .8f) * 5 * .8f * MathF.Pow(2, exposure);
        True(MathF.Abs(onScreen - 1.2f) < .001f);
    }
    float[] cover = [.. new[] { 6, 1.4f, 1, 0, -2, -9 }.Select(e => Projection.Opacity(t, e))];
    True(cover[0] == t.HologramOpacity && cover[1] == t.HologramOpacity && cover.SequenceEqual(cover.Order()) && MathF.Abs(cover[^1] - .94f) < 1e-5f && Projection.Opacity(new WristTuning { HologramOpacity = 1 }, -9) == 1);
    foreach (string bad in new[] { """{ "PointerSpeed": 0 }""", """{ "HologramSize": 3 }""", """{ "Hologram": [1, 2] }""", """{ "HologramOpacity": 0 }""", """{ "HologramNearer": 2 }""", """{ "HologramBrightness": -1 }""", """{ "Hologram": null }""" })
    {
        bool refused = false;
        try { WristTuning.Parse(bad); }
        catch (FormatException) { refused = true; }
        True(refused);
    }
});

Test("sounds: every moment has one, what comes often is quieter, and none runs into itself", () =>
{
    foreach (var cue in Enum.GetValues<Cue>())
        if (!Sound.Of.TryGetValue(cue, out var sound) || !sound.Event.StartsWith("event:/UI/") || sound.Volume is <= 0 or > 1 || sound.Gap <= 0)
            throw new Exception($"{cue}: no usable sound");
    if (Sound.Of[Cue.Row].Volume >= Sound.Of[Cue.Open].Volume)
        throw new Exception("the row tick must be quieter than the click");
    var gaps = new SoundGaps();
    int played = Enumerable.Range(0, 100).Count(i => gaps.Allows(Cue.Row, 50 + i * .01));       // a second of fast rows
    if (played is < 10 or > 17 || !gaps.Allows(Cue.Open, 50.99))
        throw new Exception($"{played} ticks in a second, or another sound was held back");
});

Test("sounds: a row ticks once when the player gets to it, not over gaps and not when the list changes", () =>
{
    var touch = new RowTouch();
    touch.Rests(7);                                 // the arm went up with the finger on it
    bool[] heard = [touch.Moved(7), touch.Moved(-1), touch.Moved(7), touch.Moved(8), touch.Moved(8), touch.Moved(-1)];
    touch.Rests(9);                                 // came under the finger by itself
    if (!heard.SequenceEqual([false, false, false, true, false, false]) || touch.Moved(9) || !touch.Moved(7))
        throw new Exception(string.Join(" ", heard));
});

Test("sounds: a signal turns weak only on the connection that was good before", () =>
{
    var watch = new SignalWatch();
    bool[] heard = [watch.TurnedWeak(1, LinkState.Weak), watch.TurnedWeak(1, LinkState.Good), watch.TurnedWeak(1, LinkState.Weak), watch.TurnedWeak(1, LinkState.Weak),
        watch.TurnedWeak(1, LinkState.Good), watch.TurnedWeak(2, LinkState.Weak)];
    watch.TurnedWeak(2, LinkState.Good);
    watch.Forget();
    if (!heard.SequenceEqual([false, false, true, false, false, false]) || watch.TurnedWeak(2, LinkState.Weak))
        throw new Exception(string.Join(" ", heard));
});

Test("sounds: the volume can be set from none to double, nothing else", () =>
{
    if (WristTuning.Parse("{}").SoundVolume != 1 || WristTuning.Parse("{\"SoundVolume\": 0}").SoundVolume != 0)
        throw new Exception("not read");
    foreach (string bad in new[] { "-1", "3" })
    {
        bool refused = false;
        try { WristTuning.Parse($"{{\"SoundVolume\": {bad}}}"); }
        catch (FormatException) { refused = true; }
        if (!refused)
            throw new Exception(bad + " was taken");
    }
});

Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

void Test(string name, Action body)
{
    try { body(); passed++; Console.WriteLine($"  ok    {name}"); }
    catch (Exception ex) { failed++; Console.WriteLine($"  FAIL  {name}: {ex.Message}"); }
}
static void Same<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"expected {expected}, got {actual}");
}
static void True(bool condition)
{
    if (!condition)
        throw new Exception("condition is false");
}

Vector3 Finger(PillView view, bool down, int row = -1, float x = Pill.Width * .72f)
{
    int rows = view.Plate;
    bool over = row < 0;
    if (row < 0)
        row = view.Settings != null ? Math.Max(0, view.Settings.Pointed) : Math.Max(0, view.Rows.ToList().FindIndex(r => r.Pointed));
    var at = new Vector2(x, rows == 0 ? Pill.Height - 10 : Pill.RowMiddle(rows, row));
    if (over && view.Knob == Knob.Back)
        at = new(162, 9.8f);
    var pad = new Touchpad();
    pad.Move(at, .01f);
    if (down)
        pad.Tap();
    for (int i = 0; i < 8; i++)
        pad.Move(at, 1 / 60f);
    return pad.Tip;
}

PointingArm.Pose Reach(Vector3 shoulder, Vector3 tip, Quaternion plate) => PointingArm.Reach(shoulder, tip, Vector3.Transform(Vector3.UnitX, plate), Vector3.Transform(Vector3.UnitY, plate), Vector3.Transform(Vector3.UnitZ, plate));

// The arm as the game puts it together from the turns: row vectors, for checks and for the picture.
Dictionary<string, float[]> Bones(Vector3 shoulder, PointingArm.Pose pose)
{
    var bones = new Dictionary<string, Matrix4x4> { ["Shoulder_R"] = At(pose.Shoulder, shoulder) };
    Add("Elbow_R", "Shoulder_R", pose.Elbow, new(PointingArm.Upper, 0, 0));
    Add("ElbowPart1_R", "Elbow_R", pose.Forearm, new(.1339f, 0, 0));
    Add("Wrist_R", "Elbow_R", pose.Wrist, new(PointingArm.Fore, 0, 0));
    return bones.ToDictionary(b => b.Key, b => Enumerable.Range(0, 16).Select(i => b.Value[i / 4, i % 4]).ToArray());

    void Add(string name, string on, Quaternion turn, Vector3 at) => bones[name] = At(turn, at) * bones[on];
    static Matrix4x4 At(Quaternion turn, Vector3 at) => Matrix4x4.CreateFromQuaternion(turn) with { Translation = at };
}

LinkView Link(double metres) => LinkView.From(World(Machine(1, antennas: Antenna(1, distance: metres))).Find(1)!);

static IEnumerable<(string Name, PillView View)> Samples()
{
    PillRow Row(string name, string far, int bars, bool on = false, bool bad = false) => new(name, far, bars, on) { Trouble = bad };
    Details About(int degrees, int? battery, int damaged, int place, int count, Slope slope = Slope.Level) => new(new Bearing(degrees, slope), new Condition(battery, damaged), place, count);
    PillRow[] six = [Row("Blue Ship", "487 m", 4), Row("Red Ship", "48 m", 4, true), Row("Blue Fighter", "1.27 km", 3), Row("Concordia Research Station", "87 m", 4), Row("Alphasd #8366", "9.12 km", 1)];
    yield return ("six", new("6 GRIDS IN RANGE", "", [.. six.Select(r => r with { Trouble = r.Pointed || r.Name.StartsWith("Alpha") })], 0, 6) { Details = About(60, 14, 3, 2, 6) });
    yield return ("good", new("6 GRIDS IN RANGE", "", six, 0, 6) { Details = About(-35, 82, 0, 2, 6) });
    yield return ("above", new("6 GRIDS IN RANGE", "", six, 0, 6) { Details = About(0, null, 1, 2, 6, Slope.Above) });
    yield return ("widest", new("48 GRIDS IN RANGE", "", [.. six.Select(r => r with { Trouble = true })], 30, 48) { Details = About(-170, 100, 1234, 32, 48) });
    yield return ("count", new("6 GRIDS IN RANGE", "", [.. six.Select(r => r with { Pointed = false })], 0, 6));
    yield return ("three", new("3 GRIDS IN RANGE", "", [Row("Orbital Refinery", "1.24 km", 4), Row("Hauler 07", "3.80 km", 3, bad: true), Row("Outpost Alpha", "7.65 km", 1, true)], 0, 3) { Details = About(180, 55, 0, 3, 3) });
    yield return ("cover", new("5 GRIDS IN RANGE", "", [Row("Orbital Refinery", "240 m", 4), Row("Hauler 07", "1.24 km", 4, true), Row("Mining Outpost", "3.80 km", 3, bad: true), Row("Blue Fighter", "6.45 km", 2), Row("Outpost Alpha", "8.90 km", 1)], 0, 5) { Details = About(25, 82, 0, 2, 5) });
    yield return ("long", new("12 GRIDS IN RANGE", "", [.. six.Take(3).Select(r => r with { Pointed = false }), Row("Mining Outpost with a very long name number twelve", "999 m", 2), Row("Příliš žluťoučký kůň úpěl ďábelské ódy na skládce", "12.34 km", 1, true)], 7, 12));
    PillView page = new("6 GRIDS IN RANGE", "", six, 0, 6);
    yield return ("page", page with { Settings = new(new WristSettings(), "O", -1, false), Knob = Knob.Back });
    yield return ("page changed", page with { Settings = new(new WristSettings { Size = 120, Brightness = 40, Finger = 160, Sounds = 0 }, "Caps Lock", 0, true), Knob = Knob.Reset });
    yield return ("page long key", page with { Settings = new(new WristSettings { Sounds = 200 }, "LaunchMediaSelect 99", 0, false), Knob = Knob.Back, Pressed = true });
    yield return ("lost", new("6 GRIDS IN RANGE", "", six, 0, 6) { Alert = new("Connection lost", "Red Ship: out of range"), Knob = Knob.Gear });
    yield return ("lost, long", new("6 GRIDS IN RANGE", "", six, 0, 6) { Alert = new("Could not open the control panel", "Mining Outpost with a very long name number twelve: no antenna"), Knob = Knob.Gear, Pressed = true });
    yield return ("one", new("1 GRID IN RANGE", "", [Row("Orbital Refinery", "1.24 km", 4)], 0, 1));
    yield return ("none", PillView.From(GridList.From(new WorldReading(true, false, [])), -1, 0));
}

sealed record Shape(string Kind, float X, float Y, float W, float H, float R, float Line, string Text, float Size, bool Bold, float[] Ink, float[]? Points = null);

/// <summary>Writes down what is drawn. Widths: of each letter at size 1, or one for all.</summary>
sealed class Recorder(Dictionary<string, Dictionary<string, float>>? widths, float each) : IPane
{
    public Recorder(Dictionary<string, Dictionary<string, float>> widths) : this(widths, 0) { }
    public Recorder(float each) : this(null, each) { }
    public readonly List<Shape> Shapes = [];
    public void Fill(float x, float y, float width, float height, float radius, Ink ink) => Shapes.Add(new("fill", x, y, width, height, radius, 0, "", 0, false, [ink.R, ink.G, ink.B, ink.A]));
    public void Frame(float x, float y, float width, float height, float radius, float line, Ink ink) => Shapes.Add(new("frame", x, y, width, height, radius, line, "", 0, false, [ink.R, ink.G, ink.B, ink.A]));
    public void Text(float x, float y, float size, bool bold, string text, Ink ink) => Shapes.Add(new("text", x, y - .36f * size, Width(text, size, bold), .72f * size, 0, 0, text, size, bold, [ink.R, ink.G, ink.B, ink.A]));
    public void Area(Vector2[] corners, Ink ink) => Shapes.Add(new("area", corners.Min(p => p.X), corners.Min(p => p.Y), corners.Max(p => p.X) - corners.Min(p => p.X), corners.Max(p => p.Y) - corners.Min(p => p.Y), 0, 0, "", 0, false, [ink.R, ink.G, ink.B, ink.A], [.. corners.SelectMany(p => new[] { p.X, p.Y })]));
    public void Line(Vector2[] points, float width, Ink ink) => Shapes.Add(new("line", points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X) - points.Min(p => p.X), points.Max(p => p.Y) - points.Min(p => p.Y), 0, width, "", 0, false, [ink.R, ink.G, ink.B, ink.A], [.. points.SelectMany(p => new[] { p.X, p.Y })]));
    public float Width(string text, float size, bool bold) => size * text.Sum(c => widths == null ? each : widths[bold ? "bold" : "regular"].GetValueOrDefault(c.ToString(), .6f));
}

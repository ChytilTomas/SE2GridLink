using System.Diagnostics;
using System.Globalization;
using Keen.Game2.Simulation.GameSystems.Antennas;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.GameSystems.Identities;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.GameSystems.Permissions;
using Keen.Game2.Simulation.Utils;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.Shared;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Localization;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Physics.Data;
using Keen.VRage.Physics.Components;
using SE2Core;

namespace SE2GridLink.Game;

/// <summary>
/// Reads grids, owners and antennas from the server session, for <see cref="GridList"/> to judge. Server thread only (Scene.Tick of the server scene): the native
/// antenna service keeps its data there. Read-only.
/// </summary>
internal static class GridScan
{
    /// <summary>The local player's living character on the server.</summary>
    private static Entity? Engineer(Session server, IdentitiesSessionComponent identities)
    {
        var characters = new List<Entity>();
        server.TryFillAliveCharacters(characters);
        long me = identities.LocalIdentity;
        return characters.FirstOrDefault(c => c.TryGetOwner() is { } owner && (long)owner == me);
    }

    /// <summary>In any cockpit, seat or bed.</summary>
    private static bool IsSeated(Entity? engineer) => engineer?.Components.OfType<SeatableComponent>().FirstOrDefault()?.CurrentSeat != null;

    private static readonly WorldReading Nothing = new(true, false, []);

    private const double AskMs = 2;             // for the questions to the game in one scan
    private const double Margin = 100;          // m: the suit's antenna is not exactly where the engineer is
    private static readonly Answers<Entity> Reached = new();        // server thread

    /// <summary>The game was not asked about every grid yet: scan again soon.</summary>
    public static bool Pending => Reached.Pending;

    /// <summary>Every machine that has an antenna. now: a grid that must not be judged by an earlier answer. conditions: asks for batteries and damage of
    /// those that can be reached.</summary>
    public static WorldReading Read(Session server, Func<int, bool> now, Func<Dictionary<int, List<CubeGridComponent>>, Dictionary<int, Condition>?>? conditions = null)
    {
        var identities = server.SessionComponents.TryGet<IdentitiesSessionComponent>();
        var permissions = server.SessionComponents.TryGet<PermissionsSessionComponent>();
        var connections = server.SessionComponents.TryGet<AntennaConnectionsSessionComponent>();
        if (identities == null || permissions == null || connections == null)
            return Nothing;
        IdentityId me = identities.LocalIdentity;
        // The game's debug screen can switch the player to another identity; LocalIdentity then still names the old one, without a client.
        if (identities.TryGetClientFromIdentity(me) == null)
            return Nothing;
        var engineer = Engineer(server, identities);
        Vector3D eye = PositionOf(engineer);

        var grids = new Dictionary<int, Entity>();
        var carriers = Parts.Carriers(Links(server, grids));
        var machines = new Dictionary<int, List<(AntennaComponent Antenna, CubeBlockComponent Block)>>();
        foreach (var entity in server.GetEntitiesOfType<AntennaComponent>())
        {
            if (entity.TryGet<CubeBlockComponent>() is not { Grid: { } grid } block || entity.TryGet<AntennaComponent>() is not { } antenna)
                continue;       // the engineer's own suit antenna is not on a grid
            int id = GridHelper.GetGridId(grid.Data);
            if (id < 0)
                continue;       // only just being added
            grids[id] = grid.Entity;
            int machine = Parts.BaseOf(id, carriers);
            if (!machines.TryGetValue(machine, out var list))
                machines[machine] = list = [];
            list.Add((antenna, block));
        }

        bool seated = IsSeated(engineer);

        // The game answers per grid, and goes through all antennas around the engineer each time: ask once per grid, only for grids of the player with a
        // working antenna near enough, and not longer than a small part of a tick.
        var asked = new Dictionary<Entity, Entity>();       // root -> one of its antennas
        var wanted = new Dictionary<Entity, bool>();
        var roots = new Dictionary<int, Entity[]>();
        var readings = new List<MachineReading>();
        foreach (var (id, list) in machines)
        {
            try
            {
                var grid = grids[id];
                bool owned = permissions.IsOwner(grid, me);
                var ship = grid.Get<CubeGridComponent>().GetAllGridsInShip().ToList();
                roots[id] = [.. list.Select(a => a.Block.Entity.GetRoot())];
                var reading = new MachineReading(id, NameOf(grid) ?? DefaultName(grid), NameOf(grid) != null, grid.TryGetOwner()?.ToString() ?? "none",
                    owned, ship.All(g => permissions.IsOwner(g, me)), ship.Count,
                    list.Select(a =>
                    {
                        bool working = Works(a.Antenna);
                        var at = PositionOf(a.Block.Entity);
                        return new AntennaReading(GridHelper.GetGridId(a.Block.Grid.Data), ToCell(a.Block.GetFirstOccupiedCell()),
                            ToCell(a.Block.AABB.Min), ToCell(a.Block.AABB.Max), working,
                            working && owned && engineer != null && !seated && Vector3D.Distance(at, eye) <= a.Antenna.Definition.MaxBroadcastRange + Margin,
                            engineer == null ? double.PositiveInfinity : Vector3D.Distance(at, eye),
                            a.Antenna.Definition.MaxBroadcastRange, NameOf(a.Block.Grid.Entity)) { At = new Spot(at.X, at.Y, at.Z) };
                    }).ToList()) { Station = grid.AsInterface<IPhysicsMotionProvider>()?.Motion == BodyArgs.Motion.Static };
                for (int i = 0; i < list.Count; i++)
                    if (reading.Antennas[i].Reaches)
                    {
                        var root = roots[id][i];
                        asked.TryAdd(root, list[i].Block.Entity);
                        wanted[root] = wanted.GetValueOrDefault(root) || now(id);
                    }
                readings.Add(reading);
            }
            catch (Exception ex)
            {
                // One odd grid must not take the others with it. Not listed means refused.
                if (Skipped.Add(id))
                    Log.Write($"SCAN skips grid id={id}: {ex}");
            }
        }
        long start = Stopwatch.GetTimestamp();
        var reached = Reached.Take(wanted, root =>
        {
            try { return connections.IsConnected(asked[root], engineer!); }
            catch (Exception ex)
            {
                if (Skipped.Add(-1))
                    Log.Write($"SCAN: the game did not say whether an antenna reaches: {ex}");
                return false;
            }
        }, () => Stopwatch.GetElapsedTime(start).TotalMilliseconds < AskMs);
        readings = [.. readings.Select(m => m with { Antennas = [.. m.Antennas.Select((a, i) => a with { Reaches = a.Reaches && reached[roots[m.GridId][i]] })] })];

        if (conditions != null)
        {
            var listed = readings.Where(m => m.Owned && m.WholeShipOwned && m.Antennas.Any(a => a.Reaches)).ToDictionary(m => m.GridId, _ => new List<CubeGridComponent>());
            foreach (var (id, grid) in grids)
                if (listed.TryGetValue(Parts.BaseOf(id, carriers), out var parts) && grid.TryGet<CubeGridComponent>() is { } part)
                    parts.Add(part);
            if (conditions(listed) is { } known)
                readings = [.. readings.Select(m => m with { Condition = known.GetValueOrDefault(m.GridId) })];
        }
        return new WorldReading(engineer != null, seated, readings);
    }

    private static readonly HashSet<int> Skipped = [];      // already in the log; server thread

    /// <summary>Another world: the same IDs are other grids.</summary>
    public static void NewWorld()
    {
        Skipped.Clear();
        Reached.Forget();
    }

    /// <summary>The moving parts of rotors, hinges and pistons, each with the grid that carries it. Connectors are no such blocks.</summary>
    private static List<(int Part, int Carrier, bool SameOwner)> Links(Session server, Dictionary<int, Entity> grids)
    {
        var links = new List<(int, int, bool)>();
        foreach (var top in server.GetEntitiesOfType<MechanicalTopComponent>())
        {
            if (top.TryGet<MechanicalTopComponent>()?.ConnectedEntity?.TryGet<CubeBlockComponent>()?.Grid is not { } carrier
                || top.TryGet<CubeBlockComponent>()?.Grid is not { } part)
                continue;
            int carrierId = GridHelper.GetGridId(carrier.Data);
            int partId = GridHelper.GetGridId(part.Data);
            grids[carrierId] = carrier.Entity;
            grids[partId] = part.Entity;
            links.Add((partId, carrierId, (long?)part.Entity.TryGetOwner() == (long?)carrier.Entity.TryGetOwner()));
        }
        return links;
    }

    private static bool Works(AntennaComponent antenna) => !antenna.Data.Has<DisabledTag>();
    private static Vector3D PositionOf(Entity? entity) => entity?.Data.GetWorldTransform().Position ?? default;
    private static Cell ToCell(Vector3I v) => new(v.X, v.Y, v.Z);

    /// <summary>Everything a tester needs to compare with what is in the world.</summary>
    public static void Report(Session server, HashSet<int> clientGrids)
    {
        const int cap = 60;
        var identities = server.Get<IdentitiesSessionComponent>();
        var engineer = Engineer(server, identities);
        Log.Write($"REPORT server: me={identities.LocalIdentity} engineer={(engineer == null ? "none" : At(engineer))} " +
            $"seated={IsSeated(engineer)}");
        int count = 0, missing = 0;
        foreach (var grid in server.GetEntitiesOfType<CubeGridComponent>())
        {
            int id = GridHelper.GetGridId(grid.Data);
            bool onClient = clientGrids.Contains(id);
            missing += onClient ? 0 : 1;
            if (count++ < cap)
                Log.Write($"REPORT server grid id={id} \"{NameOf(grid) ?? DefaultName(grid)}\" owner={grid.TryGetOwner()?.ToString() ?? "none"} at={At(grid)} onClient={onClient}");
        }
        Log.Write($"REPORT server: {count} grids, {missing} of them not on the client{(count > cap ? $" (first {cap} listed)" : "")}");
        long start = Stopwatch.GetTimestamp();
        var list = GridList.From(Read(server, _ => false));
        Log.Write($"REPORT list: {list.Reachable.Count} of {list.All.Count} grids with an antenna can be reached, read in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F2} ms");
        foreach (var entry in list.All.Take(cap))
            Log.Write("REPORT antenna " + Describe(entry));
    }

    public static string Describe(GridEntry e) => string.Create(CultureInfo.InvariantCulture,
        $"grid id={e.GridId} \"{e.Name}\" owner={e.Owner} distance={e.Antenna.Distance:F0} m range={e.Antenna.Range:F0} m signal={e.Signal:F2} bars={e.Bars} antennas={e.Antennas} antennaGrid={e.Antenna.GridId} shipGrids={e.ShipGrids} -> {Access.Text(e.Refusal)}");

    private const string GameGivenName = "{Loc:DefaultGridName}";      // Content\System\Grid\Grid_Server.def

    /// <summary>The name a player gave the grid, or null.</summary>
    private static string? NameOf(Entity grid)
    {
        string? raw = grid.TryGetDisplayName()?.RawText;
        return string.IsNullOrWhiteSpace(raw) || raw == GameGivenName ? null : Readable(raw);
    }

    private static string DefaultName(Entity grid) => grid.TryGetDisplayName()?.RawText == GameGivenName ? Readable(GameGivenName) : "(no name)";

    /// <summary>
    /// The game reads {...} in a name as a command: it throws at a single brace, and warns in its log at an unknown command each time it is
    /// asked. The game does not escape what a player types as a grid name, so ask once per text, and take the text as it is when that fails.
    /// </summary>
    private static string Readable(string raw)
    {
        if (!raw.AsSpan().ContainsAny('{', '}'))
            return raw;
        int culture = Singleton<LocalizationManager>.Instance.CultureVersion;
        if (culture != _culture)        // the player changed the language
        {
            _culture = culture;
            Texts.Clear();
        }
        if (Texts.TryGetValue(raw, out string? text))
            return text;
        if (Texts.Count > 500)
            Texts.Clear();
        try { text = new LocalizableText(raw).EvaluateText(); }
        catch (ArgumentException) { text = raw; }
        return Texts[raw] = text;
    }

    private static readonly Dictionary<string, string> Texts = [];      // server thread
    private static int _culture;

    private static string At(Entity entity)
    {
        var p = entity.Data.GetWorldTransform().Position;
        return string.Create(CultureInfo.InvariantCulture, $"({p.X:F0}, {p.Y:F0}, {p.Z:F0})");
    }
}

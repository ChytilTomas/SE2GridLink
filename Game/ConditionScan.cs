using System.Diagnostics;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.StreamedUI;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Utils;
using SE2Core;

namespace SE2GridLink.Game;

/// <summary>
/// Batteries and damage of the listed grids, with the same sums as the game's own display of a piloted ship (GridStatusModelServer). Server
/// thread, once a second, and only while the hologram is shown. Read-only.
/// </summary>
internal static class ConditionScan
{
    private const double CountMs = 2;           // the rest has its turn in the next scan; one grid is always counted whole
    private static readonly Dictionary<int, (int Damaged, long Turn)> Counted = [];
    private static long _turn;
    private static int _logged;

    /// <summary>Some were not counted yet: scan again soon.</summary>
    public static bool Pending { get; private set; }

    /// <summary>The arm went down.</summary>
    public static void Forget()
    {
        Counted.Clear();
        Pending = false;
    }

    /// <summary>machines: all grids of each machine that is in the list. first: the one under the finger. Damage is null until a machine was counted.</summary>
    public static Dictionary<int, Condition> Read(Session server, Dictionary<int, List<CubeGridComponent>> machines, int first)
    {
        long started = Stopwatch.GetTimestamp();
        var machineOf = new Dictionary<int, int>();
        foreach (var (id, grids) in machines)
            foreach (var grid in grids)
                machineOf[GridHelper.GetGridId(grid.Data)] = id;

        var charge = new Dictionary<int, (double Is, double Can)>();
        var energy = Singleton<DefinitionManager>.Instance.GetConfiguration<GridHUDStatusConfiguration>().EnergyResourceType;
        foreach (var entity in server.GetEntitiesOfType<ResourceContainerComponent>())
        {
            if (entity.TryGet<CubeBlockComponent>()?.Grid is not { } grid || !machineOf.TryGetValue(GridHelper.GetGridId(grid.Data), out int id)
                || entity.TryGet<ResourceContainerComponent>() is not { } store || store.ResourceType != energy)
                continue;
            var sum = charge.GetValueOrDefault(id);
            charge[id] = (sum.Is + (float)store.CurrentChargeValue, sum.Can + (float)store.MaxChargeValue);
        }

        _turn++;
        foreach (int gone in Counted.Keys.Where(id => !machines.ContainsKey(id)).ToList())
            Counted.Remove(gone);
        int seen = 0;
        long counting = Stopwatch.GetTimestamp();
        bool other = false;     // at least one besides the first, or a huge one under the finger would keep all others waiting
        foreach (var (id, grids) in machines.OrderBy(m => m.Key != first).ThenBy(m => Counted.GetValueOrDefault(m.Key).Turn).ThenBy(m => m.Key))
        {
            if (id != first && other && Stopwatch.GetElapsedTime(counting).TotalMilliseconds > CountMs)
                break;
            other |= id != first;
            int damaged = 0;
            foreach (var grid in grids)
            {
                var blocks = grid.CubeBlockStorage.GetAllCubeBlocks();
                seen += blocks.Length;
                foreach (var block in blocks)
                    if (block != null && block.HealthIntegrity < Condition.Scratch)
                        damaged++;
            }
            Counted[id] = (damaged, _turn);
        }
        Pending = Counted.Count < machines.Count;
        if (_logged < 3)        // the first also compiles the code
        {
            _logged++;
            Log.Write($"CONDITION of {machines.Count} machines read: {seen} blocks, {charge.Count} with batteries, {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms");
        }
        return machines.Keys.ToDictionary(id => id, id =>
        {
            var (now, full) = charge.GetValueOrDefault(id);
            return Condition.From(now, full, Counted.TryGetValue(id, out var count) ? count.Damaged : null);
        });
    }
}

using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Keen.Game2.Client.GameSystems.Interaction;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Client.UI.InGame;
using Keen.Game2.Client.UI.Library;
using Keen.Game2.Client.UI.Library.Dialogs;
using Keen.Game2.Client.UI.Library.Dialogs.TextInputDialog;
using Keen.Game2.Client.UI.TerminalScreen;
using Keen.Game2.Client.WorldObjects.Shared;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.StreamedUI.Terminal;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Weapons;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Threading;
using Keen.VRage.Library.Utils;
using Keen.VRage.UI.Screens;
using SE2Core;

namespace SE2GridLink.Game;

/// <summary>
/// The game's own terminal, opened on a remote grid's antenna block. Client thread only (Scene.Tick of the client scene).
/// No interactor is given: the game's 5 m interaction check applies only when there is one.
/// Only the Control Panel tab is left. The game does not check distance for inventory transfers, so the other tabs would move
/// items over any distance; a terminal whose tabs could not be limited is closed at once.
/// </summary>
internal static class RemotePanel
{
    public static readonly TerminalScreenId ControlPanel = TerminalScreenId.From(GridScreenMode.ControlPanel);
    private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CloseRetry = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan TurretGrace = TimeSpan.FromSeconds(2);     // a click can reach the server after the panel is gone
    private static readonly ConditionalWeakTable<TerminalScreenViewModel, object> Limited = [];

    private static FieldInfo? _subVisible, _categoryVisible, _screen, _viewModel;
    private static Entity? _block;          // the antenna block the terminal is opened on
    private static long _requestedAt, _closingAt;
    private static long _endedAt;           // read by the server thread, as is:
    private static int _endedGrid = -1;
    private static bool _shown, _closing;

    /// <summary>The grid that is open or opening; read by the server thread to recheck it.</summary>
    public static GridEntry? Target => Volatile.Read(ref _target);
    private static GridEntry? _target;

    public static void Declare(Feature f)
    {
        f.Postfix(typeof(TerminalScreenViewModel), ".ctor", typeof(RemotePanel), nameof(TerminalCreated), allOverloads: true);
        _subVisible = f.NeedField(typeof(TerminalSubScreen), "<IsVisible>k__BackingField");
        _categoryVisible = f.NeedField(typeof(TerminalCategoryTab), "<IsVisible>k__BackingField");
        f.Postfix(typeof(SharedUIComponent), nameof(SharedUIComponent.ShowDialog), typeof(RemotePanel), nameof(DialogShown));
        f.Prefix(typeof(AutoTargetingComponent), nameof(AutoTargetingComponent.SetControl), typeof(RemotePanel), nameof(TurretControl));
        _screen = f.NeedField(typeof(SessionInGameUISessionComponent), "_terminalScreen");
        _viewModel = f.NeedField(typeof(SessionInGameUISessionComponent), "_terminalScreenViewModel");
    }

    /// <summary>Opens the panel of a grid the server has just authorized. Returns what went wrong, or null.</summary>
    public static string? Open(Session client, GridEntry entry)
    {
        if (Target != null)
            return "a remote panel is already open";
        if (_screen!.GetValue(client.Get<SessionInGameUISessionComponent>()) != null)
            return "another terminal is open";
        if (FindAntenna(client, entry, out var problem) is not { } block)
            return problem;
        _block = block;
        _shown = _closing = false;
        PanelHeader.Begin();
        _requestedAt = Stopwatch.GetTimestamp();
        Volatile.Write(ref _target, entry);
        try
        {
            client.Get<TerminalControllerSessionComponent>()
                .OpenTerminal(new PlayerKeybindsInputHandlerDefinition.GridScreenSelection { Panel = GridScreenMode.ControlPanel }, block)
                .SkipWait();
        }
        catch
        {
            Forget();
            throw;
        }
        return null;
    }

    private static Entity? FindAntenna(Session client, GridEntry entry, out string? problem)
    {
        var grid = client.GetEntitiesOfType<CubeGridComponent>().FirstOrDefault(g => GridHelper.GetGridId(g.Data) == entry.Antenna.GridId);
        if (grid == null)
        {
            problem = "the grid is not loaded on the client";
            return null;
        }
        var block = grid.Get<CubeGridComponent>().GetBlock(ToVector(entry.Antenna.Cell));
        if (block?.TryGet<CubeBlockComponent>() is not { } cube || cube.AABB.Min != ToVector(entry.Antenna.Min) || cube.AABB.Max != ToVector(entry.Antenna.Max))
        {
            problem = "the antenna block was not found on the client";
            return null;
        }
        problem = null;
        return block;
    }

    private static Vector3I ToVector(Cell cell) => new(cell.X, cell.Y, cell.Z);

    /// <summary>What happened in this tick. Text: a line for the player. Closed: the panel is gone, whoever closed it; Hooks finds out why.</summary>
    public sealed record Event(string? Text = null, bool Closed = false, bool AntennaGone = false);

    /// <summary>The view model of the terminal on screen, if it is the one GridLink opened.</summary>
    private static TerminalScreenViewModel? OnScreen(Session client)
    {
        var ui = client.Get<SessionInGameUISessionComponent>();
        return _block != null && _screen!.GetValue(ui) != null && _viewModel!.GetValue(ui) is TerminalScreenViewModel { Interactor: null } viewModel
            && ReferenceEquals(viewModel.Interacted, _block) ? viewModel : null;
    }

    /// <summary>Follows the open terminal.</summary>
    public static Event? Tick(Session client)
    {
        var viewModel = OnScreen(client);
        if (Target is not { } target)
        {
            if (viewModel != null)      // it came after GridLink had given up: nothing would check its connection
            {
                Log.Write("PANEL came too late: closing");
                client.Get<SessionInGameUISessionComponent>().CloseTerminalScreen();
            }
            return null;
        }
        if (viewModel != null)
        {
            if (!_shown)
            {
                _shown = true;
                Log.Write($"PANEL shown after {Stopwatch.GetElapsedTime(_requestedAt).TotalMilliseconds:F0} ms: grid id={target.GridId} " +
                    $"tab={viewModel.SelectedSubScreen?.Id} interactor=none");
            }
            if (_closing && Stopwatch.GetElapsedTime(_closingAt) > CloseRetry)
                _closing = false;       // the game ignored it: the checks below and the caller ask again
            if (!_closing && !Limited.TryGetValue(viewModel, out _))
            {
                Close(client, "tabs could not be limited to the control panel");
                return new Event("Closed: tabs could not be limited");
            }
            if (!_closing && viewModel.SelectedSubScreen is { } selected && selected.Id != ControlPanel)
            {
                Close(client, $"tab {selected.Id} is not allowed remotely");
                return new Event("Closed: only the control panel is available remotely");
            }
            // The grid split and the antenna went with the other part: the server judges the old ID, so this block is no longer authorized.
            int gridNow = _block?.TryGet<CubeBlockComponent>()?.Grid is { } grid ? GridHelper.GetGridId(grid.Data) : -1;
            if (gridNow != target.Antenna.GridId)
                Close(client, $"the antenna is now on grid id={gridNow}");
            return null;
        }
        if (_shown)
        {
            // The game itself closes the terminal of a block that is gone, sooner than the server's next check and without a word.
            bool gone = FindAntenna(client, target, out _) == null;
            Log.Write($"PANEL closed: grid id={target.GridId}{(gone ? ", the antenna block is gone" : "")}{(_closing ? "" : " (by the player or the game)")}");
            Forget();
            return new Event(Closed: true, AntennaGone: gone);
        }
        if (Stopwatch.GetElapsedTime(_requestedAt) < OpenTimeout)
            return null;
        Log.Write($"PANEL did not open within {OpenTimeout.TotalSeconds:F0} s: grid id={target.GridId}");
        var block = _block;
        Forget();
        _block = block;         // to know the terminal if it still comes
        return new Event("The control panel did not open");
    }

    /// <summary>The terminal on screen, while it is a remote panel.</summary>
    public static TerminalScreen? Screen(Session client) =>
        _shown && !_closing && OnScreen(client) != null && _screen!.GetValue(client.Get<SessionInGameUISessionComponent>()) is ScreenHandle { ScreenView: TerminalScreen screen } ? screen : null;

    /// <summary>False when there is nothing to close now (not on screen yet: ask again at the next tick).</summary>
    public static bool Close(Session client, string reason)
    {
        if (_closing || !_shown)
            return false;
        _closing = true;
        _closingAt = Stopwatch.GetTimestamp();
        Log.Write($"PANEL closing: {reason}");
        client.Get<SessionInGameUISessionComponent>().CloseTerminalScreen();
        return true;
    }

    /// <summary>A GridLink feature switched itself off: nothing would check the connection any more, so the panel goes too.</summary>
    public static void Abandon(Session? client)
    {
        Log.Write("PANEL abandoned: a GridLink feature is off");
        bool close = client != null && OnScreen(client) != null;      // the player may have another terminal open by now
        Forget();
        if (close)
            client!.Get<SessionInGameUISessionComponent>().CloseTerminalScreen();
    }

    /// <summary>Drops every game reference (panel closed, or world left).</summary>
    public static void Forget()
    {
        if (Target is { } ended)
        {
            Volatile.Write(ref _endedGrid, ended.Antenna.GridId);
            Volatile.Write(ref _endedAt, Stopwatch.GetTimestamp());
        }
        _block = null;
        _shown = _closing = false;
        Volatile.Write(ref _target, null);
        PanelHeader.Hide();
        var dialog = _dialog;
        _dialog = null;
        try { dialog?.Dispose(); }
        catch (Exception ex) { Log.Write($"PANEL text box did not close: {ex}"); }     // the panel itself must still be closed and reported
    }

    /// <summary>The panel's text and number boxes are screens of their own. The game keeps no hold of them, so without this one would stay on
    /// screen after the panel is gone, and what is typed there would go nowhere.</summary>
    private static void DialogShown(DialogViewModel dialogViewModel, IObservableDisposable __result)
    {
        if (!_shown || dialogViewModel is not TextInputDialogViewModel)
            return;
        _dialog = __result;
        __result.OnDisposed += closed =>
        {
            if (ReferenceEquals(_dialog, __result))
                _dialog = null;
        };
    }

    private static IObservableDisposable? _dialog;

    /// <summary>Hides every tab but the Control Panel, only in a terminal GridLink opened.</summary>
    private static void TerminalCreated(TerminalScreenViewModel __instance, InteractionInfo interactionInfo)
    {
        if (_block == null || !ReferenceEquals(interactionInfo.InteractedEntity.Value, _block) || interactionInfo.InteractorEntity.Value != null)
            return;
        if (__instance.SelectedSubScreen?.Id != ControlPanel)
        {
            Log.Write($"PANEL: the game selected {__instance.SelectedSubScreen?.Id.ToString() ?? "no tab"} instead of the control panel");
            return;             // not limited: Tick closes it
        }
        foreach (var screen in __instance.SubScreens)
            if (screen.Id != ControlPanel)
                _subVisible!.SetValue(screen, false);
        foreach (var category in __instance.Categories)
            if (category.Id != ControlPanel.Category)
                _categoryVisible!.SetValue(category, false);
        Limited.AddOrUpdate(__instance, true);
        Log.Write($"PANEL tabs limited: visible={string.Join(",", __instance.SubScreens.Where(s => s.IsVisible).Select(s => s.Id.ToString()))}");
    }

    /// <summary>Server thread. Taking control of a turret from the panel would leave GridLink's checks behind, and from the turret the game opens a
    /// terminal with every tab. Refused only on the ship whose panel is, or just was, open; every other turret stays as the game has it.</summary>
    private static bool TurretControl(AutoTargetingComponent __instance, bool control)
    {
        int remote = Target?.Antenna.GridId ?? (Stopwatch.GetElapsedTime(Volatile.Read(ref _endedAt)) > TurretGrace ? -1 : Volatile.Read(ref _endedGrid));
        if (!control || remote < 0)
            return true;
        if (__instance.Entity.TryGet<CubeBlockComponent>()?.Grid is { } grid && grid.GetAllGridsInShip().All(g => GridHelper.GetGridId(g.Data) != remote))
            return true;
        Log.Write("TURRET control refused: not available remotely");
        return false;
    }
}

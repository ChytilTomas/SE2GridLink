using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Client.UI.HUD.Toolbar;
using Keen.Game2.Simulation.GameSystems.Toolbars;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;

namespace SE2GridLink.Game;

/// <summary>
/// What the engineer holds: a tool, a weapon, a block to place or something to paste. All of it follows the selection in the game's toolbar,
/// so clearing that puts it away as the game does. Client thread.
/// </summary>
internal static class Hands
{
    private static ToolbarSelection? _putAway;

    /// <summary>Puts away what is held and remembers its slot in the toolbar.</summary>
    public static void Empty(Session client)
    {
        var toolbar = client.Get<ClientPlayersSessionComponent>().TryGetActiveToolbarHandler()?.CurrentToolbar;
        _putAway = toolbar?.TryGetCurrentSelection() is { TileIndex: >= 0 } slot ? slot : null;
        toolbar?.ClearSelection();
    }

    /// <summary>Puts away what the game took in hand by itself. The slot to take back later stays the same.</summary>
    public static void EmptyAgain(Session client) => client.Get<ClientPlayersSessionComponent>().TryGetActiveToolbarHandler()?.CurrentToolbar.ClearSelection();

    /// <summary>Takes the item back in hand. A paste has no slot and does not come back.</summary>
    public static void TakeBack(Session client)
    {
        if (_putAway is { } slot)
            client.Get<ClientPlayersSessionComponent>().TryGetActiveToolbarHandler()?.CurrentToolbar.RestoreSelection(slot);
        _putAway = null;
    }

    public static void Forget() => _putAway = null;

    /// <summary>The part of the game that has something in hand, or null. Stays set while a tool is still being put away.</summary>
    public static string? Holding(Session client)
    {
        if (client.Get<ClientPlayersSessionComponent>().TryGetActiveToolbarHandler() is { } toolbar)
            foreach (var part in toolbar.Entity.Components)
                if (part is IToolbarHandler { Handling: true } or ICopyPasteToolbarHandler { IsActive: true })      // a paste is not "handled"
                    return part.GetType().Name;
        return null;
    }

    /// <summary>Whether a slot of the toolbar is selected. Emptying the hands clears that at once, so later it means a new choice.</summary>
    public static bool Chosen(Session client) =>
        client.Get<ClientPlayersSessionComponent>().TryGetActiveToolbarHandler()?.CurrentToolbar.TryGetCurrentSelection() is { TileIndex: >= 0 };
}

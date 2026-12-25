using Keen.Game2.Client.GameSystems;
using Keen.Game2.Client.UI.Library.Controls.ControlHints;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Core.Input;
using Keen.VRage.Input;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Localization;
using Keen.VRage.Library.Utils;
using SE2Core;

namespace SE2GridLink.Game;

/// <summary>
/// The game's own legend of controls at the bottom of the screen, where the paint gun has its keys. The game shows the legend of the uppermost active
/// input context, so GridLink adds an empty one of its own: it takes no key from anybody. Client thread.
/// </summary>
internal static class Legend
{
    /// <summary>What can be done with the hologram now.</summary>
    public readonly record struct State(bool Points, bool List, bool OnRow, bool Scrolls, bool Page, bool OnSlider, bool Presses, string Key);

    private static readonly Guid MouseLook = new("e886f672-5656-4d23-a4ba-77a14bb702be");
    private static InputContext? _context;
    private static InputContextControlHints? _hints;
    private static State? _state;

    /// <summary>Null: no legend.</summary>
    public static void Show(Session client, State? wanted, DigitalInput wristKey)
    {
        if (wanted == _state)
            return;
        if (wanted is not { } now)
        {
            Remove();
            return;
        }
        if (_hints == null)
        {
            var context = new InputContext(new InputContextDefinition());
            _hints = client.Get<ControlHintsSessionComponent>().Attach(context, LocKey.FromString("GridLink"), []);
            _context = context;
        }
        _hints.Hints.Clear();
        if (now.Points && Singleton<DefinitionManager>.Instance.TryGetDefinition<InputActionDefinition>(MouseLook, out var move))
            _hints.Hints.AddAction(new BoundActionHint(move, "Point"));
        if (now.OnRow)
            _hints.Hints.AddAction(new KeyHint("Open Panel", new DigitalControl(MouseInputs.Left)));
        if (now.Presses)
            _hints.Hints.AddAction(new KeyHint("Select", new DigitalControl(MouseInputs.Left)));
        if (now.OnSlider)
            _hints.Hints.AddAction(new KeyHint("Change", new AnalogControl(MouseInputs.VerticalWheel)));
        if (now.List && !now.Page)
            _hints.Hints.AddAction(new KeyHint(now.Scrolls ? "Scroll" : "Next / Previous", new AnalogControl(MouseInputs.VerticalWheel)));
        if (now.Page)
        {
            _hints.Hints.AddAction(new KeyHint("Back", new DigitalControl(MouseInputs.Right)));
            _hints.Hints.AddAction(new KeyHint("Lower Arm", new DigitalControl(wristKey)));
        }
        else
            _hints.Hints.AddAction(new KeyHint("Lower Arm", new DigitalControl(MouseInputs.Right), new DigitalControl(wristKey)));
        _state = now;
        if (_context!.IsActive)
            _hints.AfterHintsChanged();
        else
            _context.Activate();
        Log.Write($"LEGEND {(now.Page ? "of the settings" : now.OnRow ? "with a grid under the finger" : now.List ? "with no grid under the finger" : "without grids")}");
    }

    public static void Remove()
    {
        var (context, hints) = (_context, _hints);
        (_context, _hints, _state) = (null, null, null);
        if (hints == null)
            return;
        try
        {
            context!.Deactivate();
        }
        finally
        {
            hints.Dispose();
        }
        Log.Write("LEGEND off");
    }

    /// <summary>For keys that are no actions of the game.</summary>
    private sealed class KeyHint : ActionHint
    {
        private readonly List<InputControl> _keys;

        public KeyHint(string name, params InputControl[] keys)
        {
            Name = name;
            _keys = [.. keys];
        }

        protected override List<InputControl> GetBoundControls(ActionControlMapping actionControlMappings) => _keys;
    }
}

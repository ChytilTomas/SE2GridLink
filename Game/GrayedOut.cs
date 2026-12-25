using System.Reflection;
using Keen.Game2.Simulation.StreamedUI.Terminal.ControlPanel.BlockDetails;
using Keen.VRage.UI.Shared.ObjectInspector.PropertyElements.Interfaces;
using Keen.VRage.UI.Shared.ObjectInspector.Strategies;
using SE2Core;

namespace SE2GridLink.Game;

/// <summary>
/// Looks only: a button that a remote panel does not allow is grayed out, with the game's own disabled style. UI (main) thread.
/// The blocking itself is in <see cref="RemotePanel"/> and does not depend on this: with this feature off, the button answers with a message.
/// </summary>
internal static class GrayedOut
{
    private static PropertyInfo? _element;

    public static void Declare(Feature f)
    {
        f.Postfix(typeof(WritableInInspectorWhenBehaviour), nameof(WritableInInspectorWhenBehaviour.Refresh), typeof(GrayedOut), nameof(WritableRefreshed));
        _element = f.NeedProperty(typeof(ConditionalInspectorBehaviour), "Element");
    }

    /// <summary>The game enables "Take control" when the turret is working. In a remote panel it stays disabled.</summary>
    private static void WritableRefreshed(WritableInInspectorWhenBehaviour __instance)
    {
        if (RemotePanel.Target != null && _element!.GetValue(__instance) is IValuePropertyElement element
            && element is IMethodPropertyElement { Method: { Name: nameof(AutomatedTurretBlockDetailModel.TakeControl) } method }
            && method.DeclaringType == typeof(AutomatedTurretBlockDetailModel))
            element.IsWritableInInspector = false;
    }
}

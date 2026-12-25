namespace SE2GridLink;

/// <summary>Why a grid may not be opened remotely. None: it may.</summary>
internal enum Refusal { None, NotOwned, ForeignShipPart, AntennaOff, OutOfRange, Seated, NoEngineer, GridGone }

internal static class Access
{
    /// <summary>The whole authorization rule. The game itself checks neither owner nor distance for a control panel, so everything is refused
    /// unless each condition is known to hold.</summary>
    public static Refusal Judge(bool engineer, bool seated, bool owned, bool wholeShipOwned, bool antennaWorking, bool reachesEngineer) =>
        !owned ? Refusal.NotOwned                       // first: the reason of a grid of others is never one about the player
        : !engineer ? Refusal.NoEngineer
        : seated ? Refusal.Seated                       // the wrist terminal needs the arm, and is not for use in flight
        : !wholeShipOwned ? Refusal.ForeignShipPart     // the native panel lists every grid of the ship
        : !antennaWorking ? Refusal.AntennaOff
        : !reachesEngineer ? Refusal.OutOfRange
        : Refusal.None;

    public static string Text(Refusal refusal) => refusal switch
    {
        Refusal.None => "available",
        Refusal.NotOwned => "not your grid",
        Refusal.ForeignShipPart => "connected to a grid that is not yours",
        Refusal.AntennaOff => "antenna is off or not working",
        Refusal.OutOfRange => "out of antenna range",
        Refusal.Seated => "not available in a seat",
        Refusal.NoEngineer => "no living engineer",
        _ => "the grid or its antenna is gone, or part of another grid now",
    };
}

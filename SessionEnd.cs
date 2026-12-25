namespace SE2GridLink;

/// <summary>A line for the player.</summary>
internal sealed record Notice(string Title, string Text);

/// <summary>
/// A remote panel has just closed, by GridLink, by the game or by the player: was the connection lost? Only a reading of the world made after
/// that can tell, so nothing is said before. antennaGone: the client no longer finds the antenna the panel was opened on. seen: the list
/// at that moment; it may be older than the loss.
/// </summary>
internal sealed class SessionEnd(GridEntry target, bool antennaGone, GridList? seen)
{
    public const string Lost = "Connection lost";
    public int GridId => target.GridId;

    /// <summary>What to tell the player: nothing after an ordinary close, else what happened and the list they are back at.
    /// Null: this list cannot tell yet, ask again with the next one.</summary>
    public IReadOnlyList<Notice>? Judge(GridList now)
    {
        var refusal = now.Recheck(target);
        if (refusal == Refusal.None && ReferenceEquals(now, seen))
            return null;
        if (refusal == Refusal.None && !antennaGone)
            return [];
        if (refusal == Refusal.None)
            refusal = Refusal.GridGone;

        // The panel hangs on one antenna, the connection does not: another one may still hold it.
        bool stillThere = now.Reachable.Any(e => e.GridId == target.GridId || e.AntennaGrids.Contains(target.Antenna.GridId));
        if (refusal == Refusal.GridGone && stillThere)
            return [new Notice("Remote panel closed", $"{target.Label} changed, but is still in range"), now.Summary()];
        var lost = new Notice(Lost, $"{target.Label}: {Access.Text(refusal)}");
        return refusal is Refusal.NoEngineer or Refusal.Seated ? [lost] : [lost, now.Summary()];
    }
}

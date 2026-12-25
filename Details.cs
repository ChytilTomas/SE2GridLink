using System.Numerics;

namespace SE2GridLink;

/// <summary>A place in the world.</summary>
internal readonly record struct Spot(double X, double Y, double Z)
{
    public Vector3 From(Spot eye) => new((float)(X - eye.X), (float)(Y - eye.Y), (float)(Z - eye.Z));
}

/// <summary>What is good to know about a grid before it is opened. Battery: how full all of them are together, in percent; null without one.</summary>
/// <param name="Damaged">Blocks that have lost more than a scratch; null while they are not counted yet.</param>
internal sealed record Condition(int? Battery, int? Damaged)
{
    public const int Low = 20;
    public const float Scratch = .95f;      // of a block's health

    public bool BatteryLow => Battery < Low;
    public bool Trouble => BatteryLow || Damaged > 0;

    public static Condition From(double charge, double capacity, int? damaged) =>
        new(capacity > 0 ? (int)Math.Round(Math.Clamp(charge / capacity, 0, 1) * 100) : null, damaged);
}

internal enum Slope { Level, Above, Below }

/// <summary>Which way a grid is, as the player looks: 0 = ahead, positive = to the right, in steps of 5 degrees.</summary>
internal readonly record struct Bearing(int Degrees, Slope Slope)
{
    private const int Step = 5;
    private const float Steep = 55;

    /// <summary>to: from the eye to the grid. up: of the engineer, so that looking down at the wrist changes nothing. before: is kept while the
    /// grid is close to it, or the number would flicker between two steps.</summary>
    public static Bearing From(Vector3 to, Vector3 forward, Vector3 up, Bearing? before = null)
    {
        up = Vector3.Normalize(up);
        float high = Vector3.Dot(to, up);
        Vector3 flat = to - high * up, ahead = forward - Vector3.Dot(forward, up) * up;
        float slope = MathF.Atan2(high, flat.Length()) * 180 / MathF.PI, steep = before is { Slope: not Slope.Level } ? Steep - 5 : Steep;
        if (MathF.Abs(slope) > steep)
            return new Bearing(0, slope > 0 ? Slope.Above : Slope.Below);
        if (flat.Length() < 1e-3f || ahead.Length() < 1e-3f)
            return default;
        float turn = MathF.Atan2(Vector3.Dot(flat, Vector3.Cross(ahead, up)), Vector3.Dot(flat, ahead)) * 180 / MathF.PI;
        if (before is { Slope: Slope.Level } b && MathF.Abs(MathF.IEEERemainder(turn - b.Degrees, 360)) < Step * .8f)
            return b;
        int steps = (int)MathF.Round(turn / Step) * Step;
        return new Bearing(steps == -180 ? 180 : steps, Slope.Level);
    }

    public string Text => Slope switch
    {
        Slope.Above => "above",
        Slope.Below => "below",
        _ => Math.Abs(Degrees) switch { <= 5 => "ahead", >= 175 => "behind", var d => $"{d}° {(Degrees > 0 ? "right" : "left")}" },
    };
}

/// <summary>The upper line of the hologram: about the grid under the finger.</summary>
internal sealed record Details(Bearing? Bearing, Condition? Condition, int Place, int Count);

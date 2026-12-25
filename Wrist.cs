using System.Numerics;
using System.Text.Json;

namespace SE2GridLink;

/// <summary>
/// Where the strip sits on one suit: at the wrist end of the suit's own display. Measured in the game's model files.
/// Lengths are in mm, angles in degrees.
/// </summary>
/// <param name="DisplayEnd">From the elbow along the forearm to the end of the display.</param>
/// <param name="Around">Which way the display faces: 0 = the back of the forearm, positive = toward the little finger.</param>
/// <param name="Top">Height of the top of the strip over the bone.</param>
internal sealed record StripPlace(float DisplayEnd, float Around, float Top)
{
    public static readonly StripPlace Default = new(234.5f, -5, 62), Pioneer = new(210, -23, 71.5f), Veteran = new(257, 1, 66);
}

/// <summary>What can be changed while the game runs, with a wrist.json next to the DLL. Rotations are x, y, z, w.</summary>
internal sealed record WristTuning
{
    /// <summary>First person, seen from the camera (right, up, back), in metres.</summary>
    public float[] Shoulder { get; init; } = [-0.20f, -0.25f, -0.05f];
    public float[] ShoulderTurn { get; init; } = [0.5973f, -0.3955f, 0.6299f, 0.2999f];
    public float[] ElbowTurn { get; init; } = [0, 0, 0.568f, 0.823f];
    /// <summary>
    /// Turns the forearm around its own axis until the emitter points this way, in degrees: -38 at the eye, 28 straight up. The user tried 10
    /// in game and wanted it turned further.
    /// </summary>
    public float Emitter { get; init; } = 28;
    public float[] WristTurn { get; init; } = [0.4403f, 0.0174f, 0.1815f, 0.8792f];
    public float RaiseSeconds { get; init; } = 0.35f;
    /// <summary>The right shoulder while the finger is at the hologram, as for the left one.</summary>
    public float[] RightShoulder { get; init; } = [0.20f, -0.25f, -0.05f];
    public StripPlace Default { get; init; } = StripPlace.Default;
    public StripPlace Pioneer { get; init; } = StripPlace.Pioneer;
    public StripPlace Veteran { get; init; } = StripPlace.Veteran;

    /// <summary>
    /// The slow circle of the raised hand, in metres from its middle, and the time for one round. Measured in the game's own animation of a
    /// hand that holds a welder (FPV_Welder_Idle); its empty hands do not move at all.
    /// </summary>
    public float Sway { get; init; } = 0.00225f;
    public float SwaySeconds { get; init; } = 10 / 3f;

    /// <summary>The middle of the full hologram at size 1, from the strip, seen from the eye: right, up, back, in mm.</summary>
    public float[] Hologram { get; init; } = [10, 107.5f, -10];
    /// <summary>1 = 176 x 111 mm. Text, rows, light and the finger's places grow with it.</summary>
    public float HologramSize { get; init; } = 1.3f;
    /// <summary>Of white letters, before the game fits the picture to the screen. Beam: of the light at its brightest place, compared with that.</summary>
    public float HologramBrightness { get; init; } = 1.2f;
    public float HologramBeam { get; init; } = 1.8f;
    /// <summary>0 = clear, 1 = nothing shows through.</summary>
    public float HologramOpacity { get; init; } = 0.8f;
    /// <summary>First person: how far it is moved towards the eye. 0 = worked out, see Projection.Nearer.</summary>
    public float HologramNearer { get; init; }

    /// <summary>How far the finger goes over the hologram, in mm for each step the mouse reports.</summary>
    public float PointerSpeed { get; init; } = .25f;

    /// <summary>Of all GridLink sounds, on top of the game's own volumes. 0 = none.</summary>
    public float SoundVolume { get; init; } = 1;

    /// <summary>The turn of the forearm for this suit; their displays do not all sit on the same side of the arm.</summary>
    public float TwistFor(StripPlace place) => Emitter - place.Around;

    /// <summary>Throws when the text is not usable, so that the caller keeps the values it has.</summary>
    public static WristTuning Parse(string json)
    {
        var t = JsonSerializer.Deserialize<WristTuning>(json, new JsonSerializerOptions { AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip })
            ?? throw new FormatException("empty");
        if (t.Shoulder is not { Length: 3 } || t.RightShoulder is not { Length: 3 } || new[] { t.ShoulderTurn, t.ElbowTurn, t.WristTurn }.Any(q => q is not { Length: 4 } || q.Sum(v => v * v) < 0.5f))
            throw new FormatException("Shoulder and RightShoulder need 3 numbers, each turn 4 (a rotation)");
        if (!(t.RaiseSeconds > 0.01f) || new[] { t.Default, t.Pioneer, t.Veteran }.Any(p => p is not { DisplayEnd: > 0, Top: > 0 }))
            throw new FormatException("RaiseSeconds, or DisplayEnd and Top of a suit, are missing");
        if (!(t.Sway is >= 0 and <= 0.05f) || !(t.SwaySeconds >= 0.5f))
            throw new FormatException("Sway must be 0 to 0.05 (metres), SwaySeconds at least 0.5");
        if (t.Hologram is not { Length: 3 } || !(t.HologramOpacity is >= 0.05f and <= 1) || !(t.HologramBrightness is >= 0 and <= 100) || !(t.HologramBeam is >= 0 and <= 100) || !(t.HologramNearer is >= 0 and <= 1))
            throw new FormatException("Hologram needs 3 numbers (mm), HologramOpacity 0.05 to 1, HologramNearer 0 to 1, brightness and beam 0 to 100");
        if (!(t.HologramSize is >= .5f and <= 2))
            throw new FormatException("HologramSize must be 0.5 to 2");
        if (!(t.PointerSpeed is > 0 and <= 10))
            throw new FormatException("PointerSpeed must be more than 0, at most 10 (mm)");
        if (!(t.SoundVolume is >= 0 and <= 2))
            throw new FormatException("SoundVolume must be 0 (none) to 2");
        return t;
    }
}

/// <summary>Keeps the raised arm alive: a small turn at the shoulder that leads the hand round a slow circle, as seen from the eye.</summary>
internal static class ArmSway
{
    /// <summary>From the shoulder to the wrist of the raised arm: right, up, back.</summary>
    public static readonly Vector3 Reach = new(0.249f, 0.158f, -0.312f);

    public static Quaternion Turn(WristTuning tuning, float seconds)
    {
        if (tuning.Sway <= 0)
            return Quaternion.Identity;
        var (sin, cos) = MathF.SinCos(seconds / tuning.SwaySeconds * MathF.Tau);
        float right = -sin * tuning.Sway, up = -cos * tuning.Sway;     // the game's right hand, mirrored
        var way = new Vector3(right, up, -(right * Reach.X + up * Reach.Y) / Reach.Z);     // the arm turns, it does not get longer
        var turn = Vector3.Cross(Reach, way) / Reach.LengthSquared();
        return Quaternion.CreateFromAxisAngle(Vector3.Normalize(turn), turn.Length());
    }
}

/// <summary>How far the arm is up: 0 = the game's own pose, 1 = raised. Starts and stops softly, and can turn round on the way.</summary>
internal struct ArmLift
{
    private float _way;

    public readonly float Weight => _way * _way * (3 - 2 * _way);

    public void Move(bool up, float seconds, float raiseSeconds) =>
        _way = Math.Clamp(_way + (up ? seconds : -seconds) / raiseSeconds, 0, 1);

    public void Drop() => _way = 0;
}

/// <summary>
/// The strip: a pill of 46 x 12 mm that bends with the arm, with one line of light. The same on every suit.
/// Its own axes: x to the hand, y to the little finger, z away from the arm; the origin is the middle of its top. In metres.
/// </summary>
internal static class Strip
{
    public const float Width = 46, Length = 12;                 // mm
    private const float Bend = 60, Radius = Length / 2;         // mm
    private const int EndSteps = 12, SideSteps = 10;

    public enum Surface { Body, Rim, Light }

    public readonly record struct Vertex(Vector3 Position, Vector3 Normal, Vector3 Tangent, Vector2 Uv);

    public sealed record Mesh(Vertex[] Vertices, int[] Indices, (Surface Surface, int Start, int Count)[] Parts);

    // From the middle of the bottom, up the outside and over the top to the middle: (distance in from the outline, height), in mm.
    private static readonly (Surface Surface, (float In, float Up)[] Line)[] Profile =
    [
        (Surface.Body, [(6, -9), (1.2f, -9), (.35f, -8.65f), (0, -7.8f), (0, -2.4f), (.18f, -1.5f), (.7f, -.7f), (1.5f, -.18f), (2.4f, 0), (2.9f, 0)]),
        (Surface.Rim, [(2.9f, -.2f), (2.9f, .2f), (3.05f, .35f), (3.4f, .35f), (3.55f, .2f), (3.55f, -.9f)]),
        (Surface.Light, [(3.55f, -.7f), (4.1f, -.35f), (5, -.1f), (6, 0)]),
    ];

    /// <summary>From the strip's axes to those of the bone the sleeve moves with (ElbowPart1_L, half way down the forearm).</summary>
    public static Matrix4x4 OnBone(StripPlace place)
    {
        const float boneFromElbow = 133.9f, overlap = 0.4f;
        Vector3 hand = -Vector3.UnitX, back = new(0, -.5547f, -.83205f), little = new(0, .83205f, -.5547f);
        var (sin, cos) = MathF.SinCos(place.Around * MathF.PI / 180);
        Vector3 y = little * cos - back * sin, z = back * cos + little * sin;
        var at = (hand * (place.DisplayEnd - overlap + Radius - boneFromElbow) + z * place.Top) / 1000;
        return new Matrix4x4(hand.X, hand.Y, hand.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, at.X, at.Y, at.Z, 1);
    }

    /// <summary>Triangles run clockwise seen from outside, as in the game's own run-time meshes.</summary>
    public static Mesh Build()
    {
        var outline = Outline();
        var vertices = new List<Vertex>();
        var indices = new List<int>();
        var parts = new List<(Surface, int, int)>();
        foreach (var (surface, line) in Profile)
        {
            int start = indices.Count;
            for (int i = 0; i + 1 < line.Length; i++)
            {
                int first = vertices.Count;
                AddRing(line[i], NormalAt(line, i, i));
                AddRing(line[i + 1], NormalAt(line, i, i + 1));
                for (int k = 0; k < outline.Count; k++)
                {
                    int next = (k + 1) % outline.Count, a = first + k, b = first + next, c = a + outline.Count, d = b + outline.Count;
                    AddTriangle(a, c, d);
                    AddTriangle(a, d, b);
                }
            }
            parts.Add((surface, start, indices.Count - start));
        }
        return new Mesh([.. vertices], [.. indices], [.. parts]);

        void AddRing((float In, float Up) at, Vector2 normal)
        {
            foreach (var (centre, outward) in outline)
            {
                var flat = new Vector3(centre + outward * (Radius - at.In), at.Up);
                var (sin, cos) = MathF.SinCos(flat.Y / Bend);
                Vector3 bentY = new(0, cos, -sin), bentZ = new(0, sin, cos);
                var position = new Vector3(flat.X, (Bend + flat.Z) * sin, (Bend + flat.Z) * cos - Bend) / 1000;
                var outside = Vector3.UnitX * outward.X + bentY * outward.Y;
                var n = Vector3.Normalize(outside * normal.X + bentZ * normal.Y);
                vertices.Add(new Vertex(position, n, Vector3.Normalize(-Vector3.UnitX * outward.Y + bentY * outward.X), new Vector2(flat.X, flat.Y + flat.Z) / 250));
            }
        }

        void AddTriangle(int a, int b, int c)
        {
            Vector3 p = vertices[a].Position, q = vertices[b].Position, r = vertices[c].Position;
            if (Vector3.Cross(q - p, r - p).Length() > 1e-11f)      // the innermost ring is a line, so some have no area
                indices.AddRange([a, b, c]);
        }
    }

    /// <summary>The middle line and the direction outward, once round, anticlockwise seen from above.</summary>
    private static List<(Vector2 Centre, Vector2 Outward)> Outline()
    {
        const float half = Width / 2 - Radius;
        var points = new List<(Vector2, Vector2)>();
        for (int side = 1; side >= -1; side -= 2)
        {
            for (int i = 0; i < SideSteps; i++)
                points.Add((new Vector2(0, side * half * (2f * i / SideSteps - 1)), new Vector2(side, 0)));
            for (int i = 0; i < EndSteps; i++)
            {
                var (sin, cos) = MathF.SinCos(MathF.PI * i / EndSteps);
                points.Add((new Vector2(0, side * half), new Vector2(cos, sin) * side));
            }
        }
        return points;
    }

    /// <summary>(outward, up) at one end of a piece of the profile; soft where the neighbour turns by less than 50 degrees.</summary>
    private static Vector2 NormalAt((float In, float Up)[] line, int piece, int end)
    {
        var own = Normal(piece);
        int other = end == piece ? piece - 1 : piece + 1;
        if (other < 0 || other + 1 >= line.Length || Vector2.Dot(own, Normal(other)) < 0.643f)
            return own;
        return Vector2.Normalize(own + Normal(other));

        Vector2 Normal(int i) => Vector2.Normalize(new Vector2(line[i + 1].Up - line[i].Up, line[i + 1].In - line[i].In));
    }
}

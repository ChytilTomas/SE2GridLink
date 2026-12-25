using System.Numerics;

namespace SE2GridLink;

/// <summary>
/// Where the mouse points on the list, in mm on the full plate, and how far the list is scrolled. The mouse moves come from the game's input step,
/// everything else from the client tick.
/// </summary>
internal sealed class ListPointer
{
    private const float Edge = 3, StartAt = Pill.Width * .72f;
    private readonly object _gate = new();
    private int[] _grids = [];
    private Vector2 _at = new(StartAt, Pill.Height);
    private int _first;
    private bool _lost;         // what it pointed at has left: nothing is pointed at until it moves, so that a click cannot hit another grid

    public Vector2 At { get { lock (_gate) return _at; } }
    public int First { get { lock (_gate) return _first; } }
    /// <summary>-1: no row.</summary>
    public int GridId { get { lock (_gate) return Index() is >= 0 and var i ? _grids[i] : -1; } }
    /// <summary>While the finger taps.</summary>
    public bool Held { get; set; }

    private int Rows => Math.Min(_grids.Length, Pill.MaxRows);

    /// <summary>The present list. The pointer stays on its grid when others come and go.</summary>
    public void Show(int[] grids)
    {
        lock (_gate)
        {
            if (grids.AsSpan().SequenceEqual(_grids))
                return;
            int before = Index(), grid = before < 0 ? -1 : _grids[before];
            float inRow = before < 0 ? 0 : _at.Y - Pill.RowMiddle(Rows, before - _first);
            int rows = Rows;
            float top = Pill.Height - Pill.Heights[rows];
            bool inHead = _at.Y < top + Pill.Head;
            _grids = grids;
            _first = Math.Clamp(_first, 0, Math.Max(0, grids.Length - Pill.MaxRows));
            int now = grid < 0 ? -1 : Array.IndexOf(grids, grid);
            if (now >= 0)
                PutOn(now, inRow);
            else
            {
                // The plate grows and shrinks at its top: the finger stays in the upper line, and no row slides under it.
                if (inHead)
                    _at.Y += Pill.Height - Pill.Heights[Rows] - top;
                _lost |= grid >= 0 || !inHead && Rows != rows;
                _at = Inside(_at);
            }
        }
    }

    /// <summary>Onto this grid, or the first one.</summary>
    public void Start(int gridId)
    {
        lock (_gate)
        {
            _at.X = StartAt;
            if (_grids.Length > 0)
                PutOn(Math.Max(0, Array.IndexOf(_grids, gridId)), 0);
            else
                _at.Y = Pill.Height - 10;
        }
    }

    /// <summary>To this place, when another page has taken over.</summary>
    public void Put(Vector2 at)
    {
        lock (_gate)
            (_at, _lost) = (Inside(at), false);
    }

    /// <summary>Moves it and gives back what went beyond the edge of the plate.</summary>
    public Vector2 Push(Vector2 mm)
    {
        lock (_gate)
        {
            if (Held || mm == Vector2.Zero)
                return Vector2.Zero;
            _lost = false;
            var wanted = _at + mm;
            _at = Inside(wanted);
            return wanted - _at;
        }
    }

    /// <summary>By rows, with the wheel; stops at the ends. True when the list had to scroll.</summary>
    public bool Step(int by)
    {
        lock (_gate)
        {
            if (_grids.Length == 0 || Held)
                return false;
            int now = Index(), first = _first;
            if (now < 0)        // the nearest row first
                (now, by) = (_first + Math.Clamp((int)MathF.Round((_at.Y - Pill.RowMiddle(Rows, 0)) / (Pill.RowTop(2, 1) - Pill.RowTop(2, 0))), 0, Rows - 1), 0);
            PutOn(Math.Clamp(now + by, 0, _grids.Length - 1), 0);
            return _first != first;
        }
    }

    private int Index() => !_lost && Pill.RowAt(Rows, _at) is >= 0 and var row ? _first + row : -1;

    private void PutOn(int index, float fromMiddle)
    {
        _lost = false;
        _first = Math.Clamp(_first, Math.Max(0, index - Pill.MaxRows + 1), index);
        _at.Y = Pill.RowMiddle(Rows, index - _first) + fromMiddle;
    }

    private Vector2 Inside(Vector2 at) => new(Math.Clamp(at.X, Edge, Pill.Width - Edge), Math.Clamp(at.Y, Pill.Height - Pill.Heights[Rows] + Edge, Pill.Height - Edge));
}

/// <summary>
/// The fingertip over the hologram: it hangs over the place the mouse points at, taps there with a click, and strokes the
/// plate when the wheel scrolls the list.
/// Millimetres on the plate from its top left corner; z is the way off the plate, towards the eye.
/// </summary>
internal sealed class Touchpad
{
    public const float LandSeconds = .08f, ActSeconds = LandSeconds + .03f, TapSeconds = .36f, StrokeSeconds = .26f;
    private const float Hover = 15, Stroke = 17, FollowSeconds = .035f;
    private static readonly Vector2 Aside = new(4, 5);     // while it waits it does not cover the place it points at

    private Vector2? _at;
    private float _tap = -1, _stroke = -1, _drift;
    private int _way;

    /// <summary>From the click until the finger is up again.</summary>
    public bool Tapping => _tap >= 0;

    /// <summary>The finger is on the row.</summary>
    public bool Pressed => _tap is >= LandSeconds and < TapSeconds - .1f;

    public Vector3 Tip { get; private set; }

    /// <summary>False while the tap before is not over.</summary>
    public bool Tap()
    {
        if (_tap >= 0)
            return false;
        _tap = 0;
        _stroke = -1;
        return true;
    }

    /// <summary>way: 1 = on to the next grid. The finger then moves up, as on a touchpad: it pushes the list.</summary>
    public void Swipe(int way)
    {
        if (_tap >= 0)
            return;
        _way = Math.Sign(way);
        _stroke = _stroke < 0 ? 0 : Math.Min(_stroke, StrokeSeconds - _stroke);        // another notch on the way back: down again from where it is
    }

    public void Forget() => (_at, _tap, _stroke) = (null, -1, -1);

    /// <summary>place: what a tap would press. hold: the button is still down, and the finger stays on the plate. True once for each tap, when it has pressed.</summary>
    public bool Move(Vector2 place, float seconds, bool hold = false)
    {
        var at = _at is { } before ? Vector2.Lerp(place, before, MathF.Exp(-seconds / FollowSeconds)) : place;
        _at = at;
        _drift = (_drift + seconds) % 5;
        var (sin, cos) = MathF.SinCos(_drift / 5 * MathF.Tau);
        float down = 0, before2 = _tap;
        if (_tap >= 0)
        {
            _tap += seconds;
            down = _tap < LandSeconds ? Soft(_tap / LandSeconds) : _tap < TapSeconds - .16f ? 1 : 1 - Soft((_tap - TapSeconds + .16f) / .16f);
        }
        float stroke = 0;
        if (_stroke >= 0)
        {
            _stroke += seconds;
            stroke = _stroke >= StrokeSeconds ? 0 : MathF.Sin(MathF.PI * _stroke / StrokeSeconds);
            down = Math.Max(down, MathF.Sqrt(Math.Max(0, stroke)));
        }
        // The hand is never quite still while it waits.
        var away = (Aside + new Vector2(sin, cos) * 1.3f) * (1 - down) - new Vector2(0, _way * Stroke * stroke);
        Tip = new Vector3(at + away, (Hover + 1.5f * sin) * (1 - down));
        bool acts = before2 is >= 0 and < ActSeconds && _tap >= ActSeconds;
        if (hold && _tap > ActSeconds)
            _tap = ActSeconds;
        if (_tap >= TapSeconds)
            _tap = -1;
        if (_stroke >= StrokeSeconds)
            _stroke = -1;
        return acts;
    }

    private static float Soft(float x) => Math.Clamp(x, 0, 1) is var t ? t * t * (3 - 2 * t) : 0;
}

/// <summary>Third person: the engineer looks at the hologram.</summary>
internal static class Gaze
{
    private const float Side = 1.2f, Down = .9f, Up = .5f;      // how far a neck turns, in radians

    /// <summary>The bone Head1_M when the head looks straight ahead (CharacterHeadAnimatorDefinition.def, agrees with the skeleton).</summary>
    public static readonly Quaternion Straight = new(-.5416752f, -.45451948f, .5416752f, .45451948f);

    /// <summary>
    /// How the head's bone must be turned so that the eyes look at the target; the same whatever the head did before. All in the axes of the body,
    /// which looks along -z with y up. straight: the bone when the head looks straight ahead. joint: where the head turns.
    /// </summary>
    public static Quaternion Toward(Quaternion head, Quaternion straight, Vector3 joint, Vector3 eyes, Vector3 target)
    {
        var turn = head * Quaternion.Inverse(straight);
        var own = Vector3.Transform(eyes - joint, Quaternion.Inverse(turn));
        for (int i = 0; i < 12; i++)     // the eyes move with the head
        {
            var way = target - joint - Vector3.Transform(own, turn);
            turn = Quaternion.CreateFromYawPitchRoll(Math.Clamp(MathF.Atan2(-way.X, -way.Z), -Side, Side),
                Math.Clamp(MathF.Atan2(way.Y, new Vector2(way.X, way.Z).Length()), -Down, Up), 0);
        }
        return Quaternion.Normalize(turn * straight);
    }
}

/// <summary>
/// The right arm with a pointing index finger. Every bone of the game's skeleton points along its own x; z is the axis the elbow bends about,
/// and at the hand the direction to the little finger. Lengths, in metres, are those of the skeleton file.
/// </summary>
internal static class PointingArm
{
    public const float Upper = .2533f, Fore = .2679f;
    private const float WristAtRest = 64.5f;        // degrees the hand is turned about the forearm in the skeleton's own pose
    private static readonly Vector3 IndexRoot = new(.1037f, -.0115f, -.0256f), ToLittle = new(-.0184f, .0087f, .079f);
    private const float Skin = .012f;               // from the last joint to the end of the glove

    /// <summary>Of the finger joints, from the bone before. The index finger is nearly straight, the others are closed.</summary>
    public static readonly (string Bone, Quaternion Turn)[] Fingers =
    [
        ("IndexFinger1_R", Bent(-.7818f, .0937f, -.1407f, .6002f, 6)), ("IndexFinger2_R", Bent(-.0011f, .0916f, .0087f, .9958f, 5)), ("IndexFinger3_R", Bent(.0027f, -.0049f, -.005f, 1, 5)),
        ("MiddleFinger1_R", Bent(-.7558f, .0464f, -.1856f, .6262f, 52)), ("MiddleFinger2_R", Bent(-.0219f, .0907f, .0057f, .9956f, 72)), ("MiddleFinger3_R", Bent(-.0315f, .115f, -.0046f, .9929f, 34)),
        ("RingFinger1_R", Bent(-.7482f, .0043f, -.2251f, .6242f, 60)), ("RingFinger2_R", Bent(.0078f, .2247f, -.0263f, .974f, 62)), ("RingFinger3_R", Bent(-.0119f, -.0447f, .0117f, .9989f, 45)),
        ("PinkyFinger1_R", Bent(-.7024f, -.0581f, -.3115f, .6373f, 62)), ("PinkyFinger2_R", Bent(.0092f, .0785f, -.0316f, .9964f, 74)), ("PinkyFinger3_R", Bent(.0019f, .0743f, -.011f, .9972f, 38)),
        ("ThumbFinger2_R", Bent(.0214f, .1657f, -.0206f, .9857f, 34)), ("ThumbFinger3_R", Bent(.0808f, -.0337f, -.0221f, .9959f, 40)),
    ];

    /// <summary>From the wrist to the end of the index finger, in the axes of the hand.</summary>
    public static readonly Vector3 TipOfHand = Along();

    /// <summary>Shoulder: in the axes everything was given in. The others: from the bone before.</summary>
    public readonly record struct Pose(Quaternion Shoulder, Quaternion Elbow, Quaternion Forearm, Quaternion Wrist);

    /// <summary>
    /// Puts the fingertip on tip; when that is too far away the arm is stretched towards it. right, up, back: the axes of the plate.
    /// </summary>
    public static Pose Reach(Vector3 shoulder, Vector3 tip, Vector3 right, Vector3 up, Vector3 back)
    {
        Vector3 point = Vector3.Normalize(-.37f * right + .48f * up - .80f * back), side = .93f * right - .36f * up, pole = Vector3.Normalize(new Vector3(.75f, -.65f, .1f));
        var hand = Frame(point, side) * Quaternion.Inverse(Frame(TipOfHand, ToLittle));
        var wrist = tip - Vector3.Transform(TipOfHand, hand);

        var way = wrist - shoulder;
        float far = Math.Clamp(way.Length(), .08f, (Upper + Fore) * .998f);
        way = way.LengthSquared() > 1e-8f ? Vector3.Normalize(way) : -back;
        var outward = pole - way * Vector3.Dot(pole, way);
        outward = outward.LengthSquared() > 1e-6f ? Vector3.Normalize(outward) : Vector3.Normalize(Vector3.Cross(way, Vector3.UnitZ));
        float along = (Upper * Upper + far * far - Fore * Fore) / (2 * far), high = MathF.Sqrt(Math.Max(0, Upper * Upper - along * along));
        Vector3 elbow = way * along + outward * high, hinge = Vector3.Normalize(Vector3.Cross(outward, way));     // the elbow opens away from "outward"

        Quaternion upper = Axes(elbow, hinge), fore = Axes(way * far - elbow, hinge), turned = Quaternion.Normalize(Quaternion.Inverse(fore) * hand);
        // The sleeve takes half of the hand's turn, as in the game's own poses.
        float twist = (2 * MathF.Atan2(turned.X, turned.W) * 180 / MathF.PI - WristAtRest + 540) % 360 - 180;
        return new Pose(upper, Quaternion.Normalize(Quaternion.Inverse(upper) * fore), Quaternion.CreateFromAxisAngle(Vector3.UnitX, twist / 2 * MathF.PI / 180), turned);
    }

    /// <summary>x exactly along the first, z as near as possible to the second.</summary>
    private static Quaternion Frame(Vector3 x, Vector3 z)
    {
        x = Vector3.Normalize(x);
        return Axes(x, Vector3.Normalize(z - x * Vector3.Dot(x, z)));
    }

    private static Quaternion Axes(Vector3 x, Vector3 z)
    {
        x = Vector3.Normalize(x);
        return Projection.FromAxes(x, Vector3.Cross(z, x), z);
    }

    private static Quaternion Bent(float x, float y, float z, float w, float degrees) =>
        Quaternion.Normalize(new Quaternion(x, y, z, w)) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees * MathF.PI / 180);

    private static Vector3 Along()
    {
        var at = IndexRoot;
        var turn = Quaternion.Identity;
        float[] lengths = [.0328f, .0299f, .0241f + Skin];
        for (int i = 0; i < 3; i++)
        {
            turn *= Fingers[i].Turn;
            at += Vector3.Transform(Vector3.UnitX * lengths[i], turn);
        }
        return at;
    }
}

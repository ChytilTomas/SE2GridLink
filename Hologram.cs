using System.Globalization;
using System.Numerics;

namespace SE2GridLink;

/// <summary>One line of the hologram's list, and as a whole the button that opens this grid's panel. Pointed: the finger is over it.</summary>
internal sealed record PillRow(string Name, string Distance, int Bars, bool Pointed)
{
    /// <summary>Damaged, or its batteries are nearly empty: a dot after the name.</summary>
    public bool Trouble { get; init; }
}

/// <summary>What can be pressed in the upper line. Back and Reset: only on the page of the settings.</summary>
internal enum Knob { None, Gear, Back, Reset }

/// <summary>What the hologram shows at one moment: the present connections and nothing else.</summary>
/// <param name="First">How far the list is scrolled.</param>
/// <param name="Count">Of all grids in range.</param>
internal sealed record PillView(string Head, string Text, IReadOnlyList<PillRow> Rows, int First, int Count)
{
    /// <summary>The finger presses the row it points at.</summary>
    public bool Pressed { get; init; }
    /// <summary>Of the grid under the finger; null: the upper line says how many grids there are.</summary>
    public Details? Details { get; init; }
    /// <summary>Something has just happened: for a few seconds in the upper line, before everything else.</summary>
    public Notice? Alert { get; init; }
    /// <summary>The page of the settings, in place of the list.</summary>
    public SettingsView? Settings { get; init; }
    /// <summary>Under the finger, in the upper line.</summary>
    public Knob Knob { get; init; }

    /// <summary>Which of <see cref="Pill.Heights"/> it needs.</summary>
    public int Plate => Settings != null ? WristSettings.Count : Rows.Count;

    /// <summary>Equal keys look the same.</summary>
    public string Key => string.Join('\n', Rows.Select(r => $"{r.Name}\t{r.Distance}\t{r.Bars}\t{r.Pointed}\t{r.Trouble}").Prepend($"{Head}\t{Text}\t{First}\t{Count}\t{Pressed}\t{Details}\t{Alert}\t{Settings}\t{Knob}"));

    /// <summary>In the order of <see cref="GridList.ById"/>, which does not change while the player moves. Null: no list, for example in a joined game.</summary>
    public static PillView From(GridList? list, int pointed, int first, Bearing? bearing = null)
    {
        var all = list?.ById ?? [];
        if (all.Count == 0)
            return new PillView("NO GRID IN RANGE", list?.Summary().Text ?? "no server session (joined game?)", [], 0, 0);
        first = Math.Clamp(first, 0, Math.Max(0, all.Count - Pill.MaxRows));
        var at = list!.FindReachable(pointed);
        return new PillView(all.Count == 1 ? "1 GRID IN RANGE" : $"{all.Count} GRIDS IN RANGE", "",
            [.. all.Skip(first).Take(Pill.MaxRows).Select(e => new PillRow(e.Label, Far(e.Antenna.Distance), e.Bars, e.GridId == pointed) { Trouble = e.Condition?.Trouble == true })], first, all.Count)
        {
            Details = at != null && (bearing != null || at.Condition != null) ? new Details(bearing, at.Condition, list.Position(at), all.Count) : null,
        };
    }

    public static string Far(double metres) => metres < 999.5 ? string.Create(CultureInfo.InvariantCulture, $"{metres:F0} m")
        : string.Create(CultureInfo.InvariantCulture, $"{metres / 1000:F2} km");
}

/// <summary>A flat picture to draw on. Millimetres from the top left corner; colours as on screen (sRGB).</summary>
internal interface IPane
{
    void Fill(float x, float y, float width, float height, float radius, Ink ink);
    void Frame(float x, float y, float width, float height, float radius, float line, Ink ink);
    /// <summary>y: the middle of the capital letters. size: the font's size.</summary>
    void Text(float x, float y, float size, bool bold, string text, Ink ink);
    /// <summary>A filled shape with these corners.</summary>
    void Area(Vector2[] corners, Ink ink);
    /// <summary>An open line through the points.</summary>
    void Line(Vector2[] points, float width, Ink ink);
    float Width(string text, float size, bool bold);
}

internal readonly record struct Ink(byte R, byte G, byte B, float A = 1)
{
    public Ink At(float a) => this with { A = a };
}

/// <summary>The plate with the list: equal rows, each of them a button from edge to edge.</summary>
internal static class Pill
{
    public const int MaxRows = 5;
    public const float Width = 176, Height = 111, Corner = 11.5f;      // mm
    internal const float Side = 4, Head = 18, Row = 15, Gap = 3, Foot = 6, Empty = 36;      // the plate's corner = a row's round end + Side
    private static readonly Ink Dark = new(4, 34, 42), Cyan = new(64, 214, 232), White = new(214, 250, 255), Dim = new(150, 214, 224), Amber = LinkPill.Colour(LinkState.Weak);

    /// <summary>Of the plates: no grid, then 1 to 5 rows. All stand on the same lower edge.</summary>
    public static readonly float[] Heights = [Empty, .. Enumerable.Range(1, MaxRows).Select(n => Head + n * Row + (n - 1) * Gap + Foot)];

    /// <summary>The upper edge of a row, from the top of the full plate.</summary>
    public static float RowTop(int rows, int row) => Height - Heights[rows] + Head + row * (Row + Gap);

    public static float RowMiddle(int rows, int row) => RowTop(rows, row) + Row / 2;

    /// <summary>The row at this place, also in the narrow space between two; -1 = none.</summary>
    public static int RowAt(int rows, Vector2 at)
    {
        int row = (int)MathF.Floor((at.Y - RowTop(rows, 0) + Gap / 2) / (Row + Gap));
        return rows > 0 && row >= 0 && row < rows && at.X is >= 0 and <= Width ? row : -1;
    }

    public const float SliderFrom = 109, SliderWide = 54;

    /// <summary>0 = left end of a slider on the page, 1 = right end; null when this place is not on one, with some room at both ends.</summary>
    public static float? SliderAt(float x) => x is >= SliderFrom - 7 and <= SliderFrom + SliderWide + 7 ? Math.Clamp((x - SliderFrom) / SliderWide, 0, 1) : null;

    /// <summary>What the upper line has at this place.</summary>
    public static Knob KnobAt(int plate, Vector2 at, bool settings)
    {
        float top = Height - Heights[plate];
        if (at.Y < top || at.Y >= top + Head - Gap / 2)
            return Knob.None;
        return at.X >= 152 ? settings ? Knob.Back : Knob.Gear : !settings ? Knob.None : at.X is >= 112 and <= 150 ? Knob.Reset : Knob.None;
    }

    public static void Draw(IPane p, PillView view, Action<Action>? guard = null)
    {
        int rows = view.Plate;
        float height = Heights[rows], top = Height - height;
        p.Fill(0, 0, Width, Height, 0, Dark);
        p.Frame(.3f, top + .3f, Width - .6f, height - .6f, Corner - .3f, .6f, Cyan.At(.45f));
        float line = top + 9.8f;
        if (view.Settings is { } page)
        {
            Page(p, line, view, page);
            return;
        }
        Gear(p, 162, line, view);
        if (view.Alert is { } alert)
        {
            Warning(p, 14.6f, line, 1);
            float end = Fit(p, 21, line, 6.6f, true, alert.Title, Amber, 80);
            Fit(p, end + 3.5f, line, 6.6f, false, alert.Text, Dim, 153 - end - 3.5f);
        }
        else if (view.Details is { } details)
        {
            if (guard == null)
                About(p, line, details);
            else
                guard(() => About(p, line, details));
        }
        else
        {
            p.Fill(12, line - 1.5f, 3, 3, 1.5f, rows > 0 ? Cyan : Dim.At(.5f));
            p.Text(18, line, 6, true, view.Head, Dim);
        }
        if (view.Text != "")
            Fit(p, 12, top + 23, 7, false, view.Text, Dim, Width - 24);
        for (int i = 0; i < rows; i++)
        {
            var row = view.Rows[i];
            bool pressed = row.Pointed && view.Pressed;
            float y = RowTop(rows, i), middle = y + Row / 2, wide = Width - 2 * Side;
            p.Fill(Side, y, wide, Row, Row / 2, Cyan.At(pressed ? .8f : row.Pointed ? .24f : .07f));
            p.Frame(Side, y, wide, Row, Row / 2, .5f, row.Pointed ? Cyan.At(.9f) : Dim.At(.22f));
            Ink strong = pressed ? Dark : White, weak = pressed ? Dark : Dim;
            float far = Right(p, 141, middle, 7.4f, false, row.Distance, weak);
            float end = Fit(p, 14, middle, 8.6f, true, row.Name, strong, far - 5 - 14 - (row.Trouble ? 7 : 0));
            if (row.Trouble)
                p.Fill(end + 4, middle - 1.5f, 3, 3, 1.5f, pressed ? Dark : Amber);
            Bars(p, 147, middle + 4.1f, 8.2f, row.Bars, pressed ? Dark : Cyan);
        }
        if (view.Count > rows && rows > 0)      // how much of the list is above and below
        {
            float from = RowMiddle(rows, 0), all = RowMiddle(rows, rows - 1) - from;
            p.Fill(Width - 2.9f, from, 1.2f, all, .6f, Dim.At(.15f));
            p.Fill(Width - 2.9f, from + all * view.First / view.Count, 1.2f, all * rows / view.Count, .6f, Cyan.At(.7f));
        }
    }

    /// <summary>Everything has its fixed place, so that nothing jumps when a number changes. The right end stays free of what the hand could hide.</summary>
    private static void About(IPane p, float y, Details about)
    {
        const float size = 6.6f;
        string place = $"{about.Place} / {about.Count}";
        float end = Right(p, 153, y, size, true, place, Dim) - 4;
        if (about.Bearing is { } way)
        {
            if (way.Slope == Slope.Level)
                Pointer(p, 14.6f, y, 3.1f, way.Degrees);
            else
                Upright(p, 14.6f, y, 3, way.Slope == Slope.Above ? -1 : 1);
            Fit(p, 21, y, size, false, way.Text, Dim, 32);
        }
        if (about.Condition?.Battery is { } full)
        {
            Ink ink = about.Condition.BatteryLow ? Amber : Cyan;
            p.Frame(56, y - 2.4f, 9.4f, 4.8f, 1.1f, .5f, ink.At(.9f));
            p.Fill(65.9f, y - 1.1f, .9f, 2.2f, .3f, ink.At(.9f));
            if (full > 0)
                p.Fill(57.1f, y - 1.3f, 7.2f * Math.Max(.08f, full / 100f), 2.6f, .4f, ink);
            Fit(p, 69, y, size, false, $"{full} %", about.Condition.BatteryLow ? Amber : Dim, 20);
        }
        if (about.Condition is { Damaged: > 0 and var damaged })
        {
            Warning(p, 93, y, 1);
            string many = damaged > 99 ? "99+" : $"{damaged}", said = many + " damaged";
            Fit(p, 98, y, size, false, p.Width(said, size * .75f, false) <= end - 98 ? said : many, Amber, end - 98);
        }
    }

    private static void Warning(IPane p, float x, float y, float size)
    {
        p.Area([new(x, y - 2.9f * size), new(x - 3.1f * size, y + 2.4f * size), new(x + 3.1f * size, y + 2.4f * size)], Amber);
        p.Fill(x - .4f, y - 1.1f, .8f, 1.8f, .3f, Dark);
        p.Fill(x - .4f, y + 1.1f, .8f, .8f, .4f, Dark);
    }

    /// <summary>To the settings. It lights up under the finger. On the page the way back is at the same place: on the left the hand would cover it.</summary>
    private static void Gear(IPane p, float x, float y, PillView view)
    {
        bool on = view.Knob == Knob.Gear, pressed = on && view.Pressed;
        if (on)
            p.Fill(x - 6.5f, y - 6.5f, 13, 13, 6.5f, Cyan.At(pressed ? .8f : .24f));
        var corners = new Vector2[32];
        for (int i = 0; i < corners.Length; i++)
        {
            var (turn, far) = (i % 4) switch { 0 => (-.26f, .74f), 1 => (-.17f, 1f), 2 => (.17f, 1f), _ => (.26f, .74f) };
            var (sin, cos) = MathF.SinCos(i / 4 * MathF.PI / 4 + turn);
            corners[i] = new Vector2(x + 3.5f * far * sin, y - 3.5f * far * cos);
        }
        p.Area(corners, pressed ? Dark : on ? White : Dim);
        p.Fill(x - 1.2f, y - 1.2f, 2.4f, 2.4f, 1.2f, pressed ? Cyan : Dark);
    }

    private static void Page(IPane p, float line, PillView view, SettingsView page)
    {
        bool leave = view.Knob == Knob.Back;
        Ink back = leave ? view.Pressed ? Dark : White : Cyan, reset = view.Knob == Knob.Reset ? White : Dim;
        if (leave)
            p.Fill(155.5f, line - 6.5f, 13, 13, 6.5f, Cyan.At(view.Pressed ? .8f : .24f));
        p.Line([new(161.3f, line - 2.9f), new(158.4f, line), new(161.3f, line + 2.9f)], 1, back);
        p.Line([new(158.4f, line), new(165.6f, line)], 1, back);
        p.Text(14, line, 6, true, "SETTINGS", Dim);
        if (page.Values.Changed)
        {
            float wide = p.Width("RESET", 6, true);
            if (view.Knob == Knob.Reset)
                p.Fill(131 - wide / 2 - 5, line - 5.5f, wide + 10, 11, 5.5f, Cyan.At(view.Pressed ? .8f : .24f));
            p.Text(131 - wide / 2, line, 6, true, "RESET", reset);
        }
        for (int i = 0; i < WristSettings.Count; i++)
        {
            var each = (Setting)i;
            bool on = page.Pointed == i, pressed = on && view.Pressed && each == Setting.Key;
            float y = RowTop(WristSettings.Count, i), middle = y + Row / 2, wide = Width - 2 * Side;
            p.Fill(Side, y, wide, Row, Row / 2, Cyan.At(pressed ? .8f : on ? .24f : .07f));
            p.Frame(Side, y, wide, Row, Row / 2, .5f, on ? Cyan.At(.9f) : Dim.At(.22f));
            Ink strong = pressed ? Dark : White, weak = pressed ? Dark : Dim;
            if (each == Setting.Key)
            {
                Fit(p, 14, middle, 7.4f, true, WristSettings.NameOf(each), strong, 88);
                string text = page.Asking ? "press a key" : page.Key;
                float wide2 = Math.Min(p.Width(text, 6.6f, page.Asking), 47), box = Math.Max(wide2 + 9, 16);
                p.Frame(164 - box, middle - 4.7f, box, 9.4f, 2.3f, .5f, page.Asking ? Amber : pressed ? Dark : Dim.At(.8f));
                Fit(p, 164 - (box + wide2) / 2, middle, 6.6f, page.Asking, text, page.Asking ? Amber : strong, wide2 + .01f);
                continue;
            }
            float far = Right(p, 103, middle, 6.6f, false, $"{page.Values.Of(each)} %", weak), at = page.Values.PlaceOf(each) * SliderWide;
            Fit(p, 14, middle, 7.4f, true, WristSettings.NameOf(each), strong, far - 4 - 14);
            p.Fill(SliderFrom, middle - .8f, SliderWide, 1.6f, .8f, Dim.At(.35f));
            if (at > 0)
                p.Fill(SliderFrom, middle - .8f, at, 1.6f, .8f, Cyan);
            p.Fill(SliderFrom + at - 2.3f, middle - 2.3f, 4.6f, 4.6f, 2.3f, White);
        }
    }

    /// <summary>Which way to turn: up is ahead.</summary>
    private static void Pointer(IPane p, float x, float y, float size, int degrees)
    {
        var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180);
        p.Area([.. new Vector2[] { new(0, -1), new(-.78f, .85f), new(0, .42f), new(.78f, .85f) }.Select(v => new Vector2(x + size * (v.X * cos - v.Y * sin), y + size * (v.X * sin + v.Y * cos)))], Cyan);
    }

    /// <summary>way: -1 = above the engineer, 1 = below. An arrow with a line, not to be taken for "ahead".</summary>
    private static void Upright(IPane p, float x, float y, float size, int way)
    {
        p.Line([new(x, y - way * size), new(x, y + way * size)], .8f, Cyan);
        p.Line([new(x - size * .7f, y + way * size * .3f), new(x, y + way * size), new(x + size * .7f, y + way * size * .3f)], .8f, Cyan);
        p.Line([new(x - size * .7f, y - way * size), new(x + size * .7f, y - way * size)], .8f, Cyan);
    }

    /// <summary>Four bars like the signal of <see cref="GridEntry.Bars"/>; y is their foot.</summary>
    private static void Bars(IPane p, float x, float y, float height, int lit, Ink ink)
    {
        for (int i = 0; i < 4; i++)
        {
            float high = height * (.34f + .22f * i);
            p.Fill(x + i * 4.4f, y - high, 3, high, .4f, i < lit ? ink : ink.At(.2f));
        }
    }

    private static float Right(IPane p, float x, float y, float size, bool bold, string text, Ink ink)
    {
        float left = x - p.Width(text, size, bold);
        p.Text(left, y, size, bold, text, ink);
        return left;
    }

    /// <summary>A long text first gets smaller, down to three quarters, and then loses its end. Gives back where it ends.</summary>
    private static float Fit(IPane p, float x, float y, float size, bool bold, string text, Ink ink, float room)
    {
        size *= Math.Clamp(room / Math.Max(1, p.Width(text, size, bold)), .75f, 1);
        string shown = text;
        for (int keep = text.Length - 1; keep > 0 && p.Width(shown, size, bold) > room + .01f; keep--)
            shown = text[..keep].TrimEnd() + "…";
        p.Text(x, y, size, bold, shown, ink);
        return x + p.Width(shown, size, bold);
    }
}

/// <summary>
/// The light between the emitter and the plate: thin sheets, nearly clear, which only add light. Two of them carry fine rays and turn slowly against
/// each other about the emitter, so that the rays shimmer; the third is the soft light around them, with the glow at the emitter itself.
/// Their picture is in the mod (art\beam_export.py): rays in its left half, soft light at the upper right, glow at the lower right.
/// </summary>
internal static class Beam
{
    /// <summary>A material that is so clear hardly shades what is behind it; it shines that much stronger instead.</summary>
    public const float Opacity = .12f;
    public const int Sheets = 3;
    public const float UnfoldSeconds = .45f, FoldSeconds = .22f;

    /// <summary>Turn about the emitter in radians, and how bright.</summary>
    public static (float Turn, float Light) Sheet(int sheet, double seconds)
    {
        if (sheet == Sheets - 1)
            return (0, .93f + .07f * Wave(seconds, 3.7));
        int way = sheet == 0 ? 1 : -1;
        return (way * (.022f * Wave(seconds, 7.3 + sheet) + .009f * Wave(seconds, 2.9 + sheet)), .82f + .18f * Wave(seconds, 4.1 - 1.3 * sheet));
    }

    /// <summary>way: 0 = off, 1 = on. First the light grows out of the emitter, then the plate appears in it; back the other way round.</summary>
    public static (float Light, float Plate) Opening(float way) => (Soft(way / .55f), Soft((way - .4f) / .6f));

    private static float Wave(double seconds, double period) => (float)Math.Sin(seconds % period / period * 2 * Math.PI);

    private static float Soft(float x) => Math.Clamp(x, 0, 1) is var t ? t * t * (3 - 2 * t) : 0;
}

/// <summary>
/// Where the hologram stands and how it is shaped. Its own axes: x right, y up, z to the eye of the raised pose; the origin is the top of
/// the strip, where the light comes from. In first person it is fixed to the strip, so it moves with the arm like a real projection. In third
/// person the arm is held differently; there it stands level over the strip and turns to the engineer's eyes.
/// </summary>
internal static class Projection
{
    /// <summary>The strip in the raised pose, seen from the eye: right, up, back, in metres (Blender scene of the approved pose).</summary>
    public static readonly Vector3 StripFromEye = new(-.0036f, -.0507f, -.3458f);

    public readonly record struct Vertex(Vector3 Position, Vector2 Uv);

    /// <summary>Parts: the plates of <see cref="Pill.Heights"/>, or the sheets of <see cref="Beam"/>. The picture lies on the plates with Uv 0 to 1.</summary>
    public sealed record Mesh(Vertex[] Vertices, int[] Indices, (int Start, int Count)[] Parts);

    /// <summary>Turn: from the hologram's axes to those the strip and the eye were given in. Centre of the full plate and direction of the strip's line of light: in its own axes. Size: of a mm on the plate.</summary>
    public readonly record struct Stand(Quaternion Turn, Vector3 Centre, Vector3 Line, float Size);

    /// <summary>Level over the strip and facing the eye. Up is y.</summary>
    public static Stand Face(WristTuning tuning, Vector3 strip, Quaternion stripTurn, Vector3 eye)
    {
        var level = new Vector3(eye.X - strip.X, 0, eye.Z - strip.Z);
        level = level.Length() > .02f ? Vector3.Normalize(level) : Vector3.UnitZ;
        var offset = Offset(tuning);
        var centre = offset.X * Vector3.Cross(Vector3.UnitY, level) + offset.Y * Vector3.UnitY + offset.Z * level;
        var back = eye - strip - centre;
        // Never flatter than 60 degrees, also when the head is right above it.
        float flat = MathF.Max(.02f, new Vector2(back.X, back.Z).Length());
        back = Vector3.Normalize(new Vector3(back.X, Math.Clamp(back.Y, -1.7f * flat, 1.7f * flat), back.Z) + (flat <= .02f ? level * .02f : Vector3.Zero));
        var right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, back));
        var turn = FromAxes(right, Vector3.Cross(back, right), back);
        var own = Quaternion.Inverse(turn);
        return new Stand(turn, Vector3.Transform(centre, own), Vector3.Transform(Vector3.Transform(Vector3.UnitY, stripTurn), own), tuning.HologramSize);
    }

    /// <summary>In the raised pose of the first person, in the axes of the camera.</summary>
    public static Stand FirstPerson(WristTuning tuning, StripPlace place) => Face(tuning, StripFromEye, StripTurn(tuning, place), Vector3.Zero);

    /// <summary>The strip's axes in the axes of the camera while the arm is up; the same on every suit but for a few degrees.</summary>
    public static Quaternion StripTurn(WristTuning tuning, StripPlace place)
    {
        var arm = Turn(tuning.ShoulderTurn) * Turn(tuning.ElbowTurn) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, tuning.TwistFor(place) * MathF.PI / 180);
        return Quaternion.Normalize(arm * Quaternion.CreateFromRotationMatrix(Strip.OnBone(place)));
    }

    /// <summary>From the hologram's axes to those of the strip.</summary>
    public static Quaternion OnStrip(WristTuning tuning, StripPlace place) =>
        Quaternion.Normalize(Quaternion.Inverse(StripTurn(tuning, place)) * FirstPerson(tuning, place).Turn);

    /// <summary>
    /// The game draws first-person arms as if they were much nearer than they are, but not see-through things, which would then vanish behind
    /// the arm. Moved towards the eye and made smaller by this factor the hologram looks the same and has the depth the arm would have there.
    /// </summary>
    public static float Nearer(WristTuning tuning)
    {
        if (tuning.HologramNearer > 0)
            return tuning.HologramNearer;
        const float near = .05f, squeeze = .1f, margin = .97f;       // FirstPersonLogic.hlsli
        float away = -(StripFromEye + Offset(tuning)).Z;
        return margin * near / ((1 - squeeze) * near + squeeze * away);
    }

    /// <summary>
    /// How strong the material must shine to look equally bright in the sun and in the dark. exposure: the game's, a power of two.
    /// The shader multiplies by 5 and by the opacity.
    /// </summary>
    public static float Strength(float brightness, float exposure, float opacity) =>
        Math.Clamp(brightness * MathF.Pow(2, -exposure) / (5 * opacity), 1e-4f, 1e6f);

    /// <summary>In bright surroundings, where the game's exposure is low, less shows through the plate: else the text would be lost in front of the sky.</summary>
    public static float Opacity(WristTuning tuning, float exposure) =>
        tuning.HologramOpacity + Math.Max(0, .94f - tuning.HologramOpacity) * Math.Clamp((1 - exposure) / 3, 0, 1);

    /// <summary>A place on the full plate, in the hologram's own axes. at: mm of the layout from the top left corner, z off the plate in real mm.</summary>
    public static Vector3 On(Stand stand, Vector3 at) => stand.Centre + new Vector3((at.X - Pill.Width / 2) * stand.Size, (Pill.Height / 2 - at.Y) * stand.Size, at.Z) / 1000;

    public static Mesh Build(Stand stand)
    {
        var corner = On(stand, new Vector3(0, Pill.Height, 0));     // lower left
        var vertices = new List<Vertex>();
        var indices = new List<int>();
        var parts = new List<(int, int)>();
        foreach (float height in Pill.Heights)
        {
            int start = indices.Count, middle = vertices.Count;
            Add(Pill.Width / 2, height / 2);
            const int steps = 10;
            for (int c = 0; c < 4; c++)
                for (int i = 0; i <= steps; i++)
                {
                    var (sin, cos) = MathF.SinCos(MathF.PI / 2 * (c + (float)i / steps));
                    Add((c is 0 or 3 ? Pill.Width - Pill.Corner : Pill.Corner) + cos * Pill.Corner, (c is 0 or 1 ? height - Pill.Corner : Pill.Corner) + sin * Pill.Corner);
                }
            int rim = vertices.Count - middle - 1;
            for (int i = 0; i < rim; i++)
                indices.AddRange([middle, middle + 1 + (i + 1) % rim, middle + 1 + i]);
            parts.Add((start, indices.Count - start));
        }
        return new Mesh([.. vertices], [.. indices], [.. parts]);

        void Add(float x, float up) => vertices.Add(new Vertex(corner + new Vector3(x, up, 0) * stand.Size / 1000, new Vector2(x / Pill.Width, 1 - up / Pill.Height)));
    }

    /// <summary>The sheets of light. They stand on the emitter's line of light and end at the lower edge of the plate, a few mm apart there.</summary>
    public static Mesh BuildLight(Stand stand)
    {
        var edge = On(stand, new Vector3(Pill.Width / 2, Pill.Height, 0));
        var line = stand.Line * .016f;
        if (line.X < 0)
            line = -line;
        var vertices = new List<Vertex>();
        var indices = new List<int>();
        var parts = new List<(int, int)>();
        for (int sheet = 0; sheet < Beam.Sheets; sheet++)
        {
            int start = indices.Count;
            float half = Pill.Width * .43f * stand.Size / 1000, deep = (sheet - 1) * .007f;
            var (left, right, high, low) = sheet switch { 0 => (.01f, .49f, .01f, .99f), 1 => (.49f, .01f, .01f, .99f), _ => (.51f, .99f, .01f, .49f) };
            Grid(24, 12, (u, v) => new Vertex(Vector3.Lerp(line * (2 * u - 1), edge + new Vector3(half * (2 * u - 1), 0, deep), v),
                new Vector2(left + (right - left) * u, low + (high - low) * v)));
            if (sheet == Beam.Sheets - 1)       // the glow, flat before the emitter
                Grid(1, 1, (u, v) => new Vertex(new Vector3(.030f * (2 * u - 1), .017f * (2 * v - 1) + .002f, .004f), new Vector2(.51f + .48f * u, .99f - .48f * v)));
            parts.Add((start, indices.Count - start));
        }
        return new Mesh([.. vertices], [.. indices], [.. parts]);

        void Grid(int across, int along, Func<float, float, Vertex> at)
        {
            int first = vertices.Count;
            for (int j = 0; j <= along; j++)
                for (int i = 0; i <= across; i++)
                    vertices.Add(at((float)i / across, (float)j / along));
            for (int j = 0; j < along; j++)
                for (int i = 0; i < across; i++)
                {
                    int a = first + j * (across + 1) + i, b = a + across + 1;
                    indices.AddRange([a, b, b + 1, a, b + 1, a + 1]);
                }
        }
    }

    /// <summary>A larger plate grows upwards and to the sides: its lower edge keeps its distance from the emitter.</summary>
    private static Vector3 Offset(WristTuning t) => new Vector3(t.Hologram[0], t.Hologram[1] + (t.HologramSize - 1) * Pill.Height / 2, t.Hologram[2]) / 1000;

    private static Quaternion Turn(float[] q) => Quaternion.Normalize(new Quaternion(q[0], q[1], q[2], q[3]));

    public static Quaternion FromAxes(Vector3 x, Vector3 y, Vector3 z) =>
        Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1));
}

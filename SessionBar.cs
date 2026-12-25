using System.Numerics;

namespace SE2GridLink;

internal enum LinkState { Good, Weak, Lost }

/// <summary>The connection of a remote session, as the pill beside the panel's tab shows it.</summary>
internal sealed record LinkView(LinkState State, string Distance, int Bars)
{
    public static readonly LinkView Lost = new(LinkState.Lost, "", 0);

    /// <summary>Which of the grids in range this is, in the order of the buttons; 0 of 0: not known.</summary>
    public int Place { get; init; }
    public int Count { get; init; }

    public static LinkView From(GridEntry entry, GridList list) => From(entry) with { Place = list.Position(entry), Count = list.Reachable.Count };

    /// <summary>One bar is the last quarter of the antenna's range: time to turn back.</summary>
    public static LinkView From(GridEntry entry) => new(entry.Bars <= 1 ? LinkState.Weak : LinkState.Good, PillView.Far(entry.Antenna.Distance), entry.Bars);

    public string Word => State switch { LinkState.Good => "REMOTE", LinkState.Weak => "WEAK SIGNAL", _ => "LINK LOST" };
}

internal enum LinkButton { None, Previous, Next, End }

/// <summary>How wide the pill is and where its buttons are, from left to right. Without buttons they are empty.</summary>
internal readonly record struct LinkLayout(float Width, float Previous, float NextFrom, float NextTo, float End)
{
    public LinkButton At(double x, double y) => x < 0 || y < 0 || x >= Width || y >= LinkPill.Height ? LinkButton.None
        : x < Previous ? LinkButton.Previous : x >= NextFrom && x < NextTo ? LinkButton.Next : x >= End ? LinkButton.End : LinkButton.None;
}

/// <summary>
/// The pill: buttons to the other grids, antenna, state, distance, signal, and a button that ends the session. Units are those of the game's
/// terminal screen. The buttons to the other grids come first, so that they stay in place under the mouse whatever the rest says.
/// </summary>
internal static class LinkPill
{
    public const float Height = 44;
    private const float Middle = Height / 2;
    private static readonly Ink Back = new(4, 34, 42, .9f), White = new(238, 248, 250), Dim = new(150, 200, 210);

    public static Ink Colour(LinkState state) => state switch { LinkState.Good => new(64, 214, 232), LinkState.Weak => new(255, 178, 48), _ => new(255, 92, 80) };

    /// <summary>Also measures: nothing depends on the pane but the width of texts, and nothing moves with the hover.</summary>
    public static LinkLayout Draw(IPane p, LinkView view, LinkButton hover)
    {
        const float wordSize = 14.5f, farSize = 15.5f, bars = 18, arrow = 42;
        var ink = Colour(view.State);
        bool alive = view.State != LinkState.Lost, others = alive && view.Count > 1;
        float room = others ? p.Width($"{view.Count}/{view.Count}", farSize, false) + 8 : 0, start = others ? 2 * arrow + room : 0,
            word = start + 50, first = word + p.Width(view.Word, wordSize, true) + 14, second = first + 43 + p.Width(view.Distance, farSize, false) + 14,
            third = second + 14 + bars * 1.32f + 10, width = alive ? third + 46 : first + 8;
        var layout = new LinkLayout(width, others ? arrow : 0, others ? arrow + room : 0, start, alive ? third : width);

        p.Fill(0, 0, width, Height, Middle, Back);
        p.Fill(0, 0, width, Height, Middle, ink.At(.16f));
        if (alive && hover != LinkButton.None && (others || hover == LinkButton.End))
            p.Fill(hover switch { LinkButton.Previous => 5, LinkButton.Next => start - arrow + 3, _ => third + 4 }, 5, 34, 34, 17, ink.At(.45f));
        p.Frame(.8f, .8f, width - 1.6f, Height - 1.6f, Middle - .8f, 1.6f, ink);
        if (others)
        {
            Icons.Chevron(p, 21, Middle, 1, -1, hover == LinkButton.Previous ? White : ink);
            Icons.Chevron(p, start - arrow + 21, Middle, 1, 1, hover == LinkButton.Next ? White : ink);
            string place = $"{view.Place}/{view.Count}";
            p.Text(arrow + (room - p.Width(place, farSize, false)) / 2, Middle, farSize, false, place, White);
        }
        Icons.Antenna(p, start + 28, Middle, 1, ink);
        p.Text(word, Middle, wordSize, true, view.Word, ink);
        if (!alive)
            return layout;
        foreach (float x in others ? new[] { start, first, second, third } : [first, second, third])
            p.Line([new(x, 12), new(x, Height - 12)], 1.2f, ink.At(.35f));
        Icons.Distance(p, first + 24, Middle, .85f, Dim);
        p.Text(first + 43, Middle, farSize, false, view.Distance, White);
        for (int i = 0; i < 4; i++)
        {
            float high = bars * (.34f + .22f * i);
            p.Fill(second + 14 + i * bars * .36f, Middle + bars / 2 - high, bars * .24f, high, .8f, i < view.Bars ? ink : Dim.At(.24f));
        }
        Icons.Power(p, third + 21, Middle, .95f, hover == LinkButton.End ? White : ink);
        return layout;
    }
}

/// <summary>Simple line icons, about 24 wide around their middle at size 1.</summary>
internal static class Icons
{
    public static void Antenna(IPane p, float x, float y, float k, Ink ink)
    {
        p.Line([new(x, y - 2 * k), new(x, y + 10 * k)], 2 * k, ink);
        p.Line([new(x - 5 * k, y + 10 * k), new(x + 5 * k, y + 10 * k)], 2 * k, ink);
        p.Fill(x - 2.6f * k, y - 6 * k, 5.2f * k, 5.2f * k, 2.6f * k, ink);
        foreach (float r in new[] { 6.5f, 10.5f })
            foreach (float from in new[] { -48f, 132f })
                p.Line(Arc(x, y - 3.4f * k, r * k, from, from + 96, 8), 1.9f * k, ink);
    }

    public static void Distance(IPane p, float x, float y, float k, Ink ink)
    {
        p.Line([new(x - 9 * k, y), new(x + 9 * k, y)], 1.9f * k, ink);
        foreach (int d in new[] { -1, 1 })
        {
            p.Line([new(x + d * 5 * k, y - 4 * k), new(x + d * 9 * k, y), new(x + d * 5 * k, y + 4 * k)], 1.9f * k, ink);
            p.Line([new(x + d * 12 * k, y - 6 * k), new(x + d * 12 * k, y + 6 * k)], 1.9f * k, ink);
        }
    }

    /// <summary>way: 1 points right, -1 left.</summary>
    public static void Chevron(IPane p, float x, float y, float k, int way, Ink ink) =>
        p.Line([new(x - way * 3.5f * k, y - 7 * k), new(x + way * 3.5f * k, y), new(x - way * 3.5f * k, y + 7 * k)], 2.2f * k, ink);

    public static void Power(IPane p, float x, float y, float k, Ink ink)
    {
        p.Line(Arc(x, y + k, 8 * k, -55, 235, 18), 2 * k, ink);
        p.Line([new(x, y - 9 * k), new(x, y - k)], 2 * k, ink);
    }

    public static void Ship(IPane p, float x, float y, float k, Ink ink)
    {
        (float X, float Y)[] half = [(11, 0), (2, -4), (-3, -10), (-7, -10), (-5, -3), (-10, -3)];
        p.Line([.. half.Concat(half.Skip(1).Reverse().Select(v => (v.X, Y: -v.Y))).Append(half[0]).Select(v => new Vector2(x + v.X * k, y + v.Y * k))], 1.8f * k, ink);
    }

    public static void Station(IPane p, float x, float y, float k, Ink ink)
    {
        p.Line(Arc(x, y, 6 * k, 0, 360, 24), 1.8f * k, ink);
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            p.Line([new(x + dx * 6 * k, y + dy * 6 * k), new(x + dx * 11 * k, y + dy * 11 * k)], 1.8f * k, ink);
    }

    /// <summary>Degrees; y points down.</summary>
    private static Vector2[] Arc(float x, float y, float radius, float from, float to, int steps) =>
        [.. Enumerable.Range(0, steps + 1).Select(i => (from + (to - from) * i / steps) * MathF.PI / 180).Select(a => new Vector2(x + MathF.Cos(a) * radius, y + MathF.Sin(a) * radius))];
}

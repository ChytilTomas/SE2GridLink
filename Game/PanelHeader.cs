using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.TextFormatting;
using Avalonia.Rendering;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Keen.Game2.Client.UI.TerminalScreen;
using SE2Core;

namespace SE2GridLink.Game;

/// <summary>
/// The header of a remote panel: an icon and the grid's name in the game's tab instead of "Grid", and beside it the pill with the connection.
/// Client thread, which is also the UI thread. The game makes new tabs for every terminal, but keeps the screen itself and uses it again,
/// also for terminals that are not GridLink's; so the pill is only visible while the remote panel is, and RemotePanel.Forget hides it.
/// </summary>
internal static class PanelHeader
{
    private const double Gap = 16, LostSeconds = 1.6, LongestName = 460;

    private static Pill? _pill;             // beside the tab of the game's terminal screen
    private static Pill? _lost;             // for a moment after a lost connection, where the pill was
    private static (TopLevel Window, Matrix At)? _place;
    private static int _asked;              // a LinkButton
    private static (string Names, double Width) _widest;

    public static void Show(TerminalScreen screen, GridEntry entry, GridList list)
    {
        var category = screen.ViewModel?.Categories.FirstOrDefault(c => c.Id == RemotePanel.ControlPanel.Category);
        if (category == null || screen.FindControl<TabControl>("PART_Tier1Menu") is not { } menu || menu.ContainerFromItem(category) is not HeaderedContentControl tab
            || tab.GetVisualDescendants().OfType<ContentPresenter>().FirstOrDefault(p => p.Name == "PART_ContentPresenter") is not { } label)
            return;         // not laid out yet: the next tick asks again
        if (tab.Header is not StackPanel { Tag: nameof(PanelHeader) } line)
        {
            // A text block, not a string: in a string the tab would take "_" for a shortcut key and hide it. It has a look of its own in the
            // game, so it follows the tab's; the colour of a selected tab is set on the part that shows the text.
            var name = new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = LongestName,
                TextTrimming = TextTrimming.CharacterEllipsis,
                [!TextBlock.FontSizeProperty] = tab[!TemplatedControl.FontSizeProperty],
                [!TextBlock.FontWeightProperty] = tab[!TemplatedControl.FontWeightProperty],
                [!TextBlock.ForegroundProperty] = label[!ContentPresenter.ForegroundProperty],
            };
            tab.Header = line = new StackPanel { Tag = nameof(PanelHeader), Orientation = Orientation.Horizontal, Spacing = 10, Children = { new Icon(name, entry.Station), name } };
        }
        var title = (TextBlock)line.Children[1];
        title.Text = entry.Title;
        // As wide as the longest name, so that the buttons stay under the mouse while the player goes through the grids.
        string names = string.Join('\n', list.Reachable.Select(e => e.Title).Order(StringComparer.Ordinal).Prepend($"{tab.FontFamily} {title.FontSize} {title.FontWeight}"));
        if (names != _widest.Names)
            _widest = (names, Math.Min(LongestName, list.Reachable.Max(e => Measure(e.Title, title, tab.FontFamily))));
        if (title.MinWidth != _widest.Width)
            title.MinWidth = _widest.Width;

        if (menu.Parent is not Canvas canvas || tab.TranslatePoint(new Point(tab.Bounds.Width, tab.Bounds.Height / 2), canvas) is not { } edge || tab.Bounds.Width < 1)
            return;
        if (_pill == null || !ReferenceEquals(_pill.Parent, canvas))
        {
            if (_pill?.Parent is Panel old)
                old.Children.Remove(_pill);
            _pill = new Pill(tab.FontFamily) { Asked = button => Volatile.Write(ref _asked, (int)button) };
            canvas.Children.Add(_pill);
        }
        if (!_pill.IsVisible)
            Volatile.Write(ref _asked, 0);
        _pill.Set(LinkView.From(entry, list));
        Move(_pill, edge.X + Gap, edge.Y - LinkPill.Height / 2);
        _pill.IsVisible = true;
        _place = TopLevel.GetTopLevel(_pill) is { } window && _pill.TransformToVisual(window) is { } at ? (window, at) : null;
    }

    /// <summary>A new session begins: nothing of the last one counts any more.</summary>
    public static void Begin()
    {
        _place = null;
        Volatile.Write(ref _asked, 0);
    }

    /// <summary>The button of the pill that was clicked, once for each click.</summary>
    public static LinkButton Asked() => (LinkButton)Interlocked.Exchange(ref _asked, 0);

    private static double Measure(string text, TextBlock like, FontFamily family)
    {
        using var layout = new TextLayout(text, new Typeface(family, like.FontStyle, like.FontWeight), like.FontSize, Brushes.White);
        return Math.Ceiling(layout.WidthIncludingTrailingWhitespace) + 1;
    }

    /// <summary>The remote panel is gone.</summary>
    public static void Hide() => OnUi(() =>
    {
        if (_pill != null)
            _pill.IsVisible = false;
    });

    /// <summary>The panel itself closes at once, so that nothing can be done without a connection; only the pill stays for a moment, in red.</summary>
    public static void Lost() => OnUi(() =>
    {
        if (_place is not { } place)
            return;
        if (OverlayLayer.GetOverlayLayer(place.Window) is not { } layer)
        {
            Log.Write("HEADER: no place for the red pill");
            return;
        }
        _place = null;      // once for each session
        DropLost();
        var red = _lost = new Pill(_pill?.Font ?? FontFamily.Default) { IsHitTestVisible = false, RenderTransformOrigin = RelativePoint.TopLeft, RenderTransform = new MatrixTransform(place.At) };
        red.Set(LinkView.Lost);
        Move(red, 0, 0);
        layer.Children.Add(red);
        DispatcherTimer.RunOnce(() =>
        {
            if (ReferenceEquals(_lost, red))
                DropLost();
        }, TimeSpan.FromSeconds(LostSeconds));
    });

    private static void DropLost()
    {
        if (_lost != null)
            (_lost.Parent as Panel)?.Children.Remove(_lost);
        _lost = null;
    }

    private static void Move(Control control, double x, double y)
    {
        if (Canvas.GetLeft(control) != x)
            Canvas.SetLeft(control, x);
        if (Canvas.GetTop(control) != y)
            Canvas.SetTop(control, y);
    }

    private static void OnUi(Action action)
    {
        void Safely()
        {
            try { action(); }
            catch (Exception ex) { Log.Write($"HEADER: {ex}"); }       // only looks: must not stop the panel from being closed
        }
        if (Dispatcher.UIThread.CheckAccess())
            Safely();
        else
            Dispatcher.UIThread.Post(Safely);
    }

    /// <summary>An exception while the game draws its UI would end the game. After the first one nothing of this is drawn any more.</summary>
    private static void DrawSafely(Action draw)
    {
        if (_broken)
            return;
        try { draw(); }
        catch (Exception ex)
        {
            _broken = true;
            Log.Write($"HEADER cannot be drawn: {ex}");
        }
    }

    private static bool _broken;

    /// <summary>Ship or station, in the colour of the name.</summary>
    private sealed class Icon : Control
    {
        private readonly TextBlock _name;
        private readonly bool _station;

        public Icon(TextBlock name, bool station)
        {
            (_name, _station, Width, Height, VerticalAlignment) = (name, station, 24, 24, VerticalAlignment.Center);
            name.PropertyChanged += (_, e) =>
            {
                if (e.Property == TextBlock.ForegroundProperty)
                    InvalidateVisual();
            };
        }

        public override void Render(DrawingContext context)
        {
            var colour = (_name.Foreground as ISolidColorBrush)?.Color ?? Colors.White;
            var ink = new Ink(colour.R, colour.G, colour.B, colour.A / 255f);
            DrawSafely(() =>
            {
                var pane = new UiPane(context, FontFamily.Default);
                if (_station)
                    Icons.Station(pane, 12, 12, 1, ink);
                else
                    Icons.Ship(pane, 12, 12, 1, ink);
            });
        }
    }

    private sealed class Pill(FontFamily font) : Control, ICustomHitTest
    {
        private LinkView _view = LinkView.Lost;
        private LinkLayout _layout;
        private LinkButton _hover, _pressed;

        public FontFamily Font => font;
        public Action<LinkButton>? Asked { get; init; }

        public void Set(LinkView view)
        {
            if (view == _view && Width > 0)
                return;
            _view = view;
            _layout = LinkPill.Draw(new UiPane(null, font), view, LinkButton.None);
            Width = _layout.Width;
            Height = LinkPill.Height;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context) => DrawSafely(() => LinkPill.Draw(new UiPane(context, font), _view, _hover));

        public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

        protected override void OnPointerMoved(PointerEventArgs e) => Hover(Under(e));

        protected override void OnPointerExited(PointerEventArgs e) => Hover(LinkButton.None);

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            _pressed = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ? Under(e) : LinkButton.None;
            e.Handled = true;
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            if (_pressed != LinkButton.None && Under(e) == _pressed)
                Asked?.Invoke(_pressed);
            _pressed = LinkButton.None;
            e.Handled = true;
        }

        private LinkButton Under(PointerEventArgs e) => e.GetPosition(this) is var at ? _layout.At(at.X, at.Y) : LinkButton.None;

        private void Hover(LinkButton now)
        {
            if (now == _hover)
                return;
            _hover = now;
            InvalidateVisual();
        }
    }

    /// <summary>Draws on the game's UI, or only measures when there is nothing to draw on.</summary>
    private sealed class UiPane(DrawingContext? context, FontFamily family) : IPane
    {
        private const float Capitals = 0.714f;      // height of a capital letter of Noto Sans

        public void Fill(float x, float y, float width, float height, float radius, Ink ink) =>
            context?.DrawRectangle(Brush(ink), null, new RoundedRect(new Rect(x, y, width, height), radius));

        public void Frame(float x, float y, float width, float height, float radius, float line, Ink ink) =>
            context?.DrawRectangle(null, new ImmutablePen(Brush(ink), line), new RoundedRect(new Rect(x, y, width, height), radius));

        public void Area(System.Numerics.Vector2[] corners, Ink ink) { }       // only the hologram has such shapes

        public void Line(System.Numerics.Vector2[] points, float width, Ink ink)
        {
            if (context == null)
                return;
            var shape = new StreamGeometry();
            using (var draw = shape.Open())
            {
                draw.BeginFigure(new Point(points[0].X, points[0].Y), isFilled: false);
                foreach (var p in points.Skip(1))
                    draw.LineTo(new Point(p.X, p.Y));
                draw.EndFigure(isClosed: false);
            }
            context.DrawGeometry(null, new ImmutablePen(Brush(ink), width), shape);
            if (ink.A < 1)
                return;         // a dot would show through
            // The game draws every line with flat ends and open corners, whatever the pen says: round them with dots.
            for (int i = 0; i < points.Length; i++)
                if (i == 0 || i == points.Length - 1 || System.Numerics.Vector2.Dot(System.Numerics.Vector2.Normalize(points[i] - points[i - 1]), System.Numerics.Vector2.Normalize(points[i + 1] - points[i])) < .8f)
                    context.DrawEllipse(Brush(ink), null, new Point(points[i].X, points[i].Y), width / 2, width / 2);
        }

        public void Text(float x, float y, float size, bool bold, string text, Ink ink)
        {
            if (context == null)
                return;
            using var layout = Layout(text, size, bold, Brush(ink));
            layout.Draw(context, new Point(x, y - layout.Baseline + Capitals / 2 * size));
        }

        public float Width(string text, float size, bool bold)
        {
            if (text == "")
                return 0;
            using var layout = Layout(text, size, bold, Brushes.White);
            return (float)layout.WidthIncludingTrailingWhitespace;
        }

        private TextLayout Layout(string text, float size, bool bold, IBrush brush) => new(text, new Typeface(family, weight: bold ? FontWeight.Bold : FontWeight.Normal), size, brush);

        private static ImmutableSolidColorBrush Brush(Ink ink) => new(Color.FromArgb((byte)MathF.Round(ink.A * 255), ink.R, ink.G, ink.B));
    }
}

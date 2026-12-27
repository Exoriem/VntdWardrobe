using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace VntdWardrobe;

/// <summary>Kafelek podniesiony myszką. Leci dokładnie za kursorem, a po puszczeniu płynnie ląduje na miejscu.</summary>
public sealed class Lift
{
    /// <summary>Warstwa nad całym oknem. Przejmuje mysz na czas przeciągania.</summary>
    public static Canvas Layer { get; set; } = null!;
    static Lift? now;
    public static bool Active => now is not null;

    readonly FrameworkElement tile;
    readonly Vector grab;
    readonly TranslateTransform at = new();
    readonly ScaleTransform size;
    readonly DispatcherTimer timer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
    readonly ScrollViewer? scroll;
    readonly Action<Lift> moved;
    readonly Action<Lift, bool> ended;
    bool over;

    /// <summary>Położenie kursora na warstwie.</summary>
    public Point Pointer { get; private set; }
    public Point Center => new(Pointer.X - grab.X + tile.Width / 2, Pointer.Y - grab.Y + tile.Height / 2);

    Lift(FrameworkElement tile, Vector grab, Point pointer, ScrollViewer? scroll, Action<Lift> moved, Action<Lift, bool> ended)
    {
        (this.tile, this.grab, this.scroll, this.moved, this.ended) = (tile, grab, scroll, moved, ended);
        size = new ScaleTransform(1, 1, grab.X, grab.Y);
        tile.RenderTransform = new TransformGroup { Children = { size, at } };
        tile.IsHitTestVisible = false;
        Layer.Children.Add(tile);
        Layer.MouseMove += Mouse_Move;
        Layer.MouseLeftButtonUp += Mouse_Up;
        Layer.LostMouseCapture += Mouse_Lost;
        timer.Tick += (_, _) => ScrollAtEdge();
        MoveTo(pointer);
        Resize(1.03);
    }

    /// <param name="grab">Punkt kafelka, za który trzyma go kursor.</param>
    /// <param name="ended">Dostaje true po puszczeniu, false po rezygnacji. Ma wywołać Land.</param>
    public static void Start(FrameworkElement tile, Vector grab, Point pointer, ScrollViewer? scroll, Action<Lift> moved, Action<Lift, bool> ended)
    {
        if (Active) return;
        now = new Lift(tile, grab, pointer, scroll, moved, ended);
        Layer.CaptureMouse();
        now?.timer.Start();
    }

    /// <summary>Esc albo utrata myszy: kafelek wraca. Zwraca false, gdy nic nie jest przeciągane.</summary>
    public static bool Cancel() { if (now is not { over: false } l) return false; l.Finish(false); return true; }

    void Mouse_Move(object s, MouseEventArgs e) { if (e.LeftButton == MouseButtonState.Pressed) MoveTo(e.GetPosition(Layer)); else Finish(false); }
    void Mouse_Up(object s, MouseButtonEventArgs e) { MoveTo(e.GetPosition(Layer)); Finish(true); }
    void Mouse_Lost(object s, MouseEventArgs e) => Finish(false);

    void MoveTo(Point p)
    {
        if (over) return;
        Pointer = p;
        (at.X, at.Y) = (p.X - grab.X, p.Y - grab.Y);
        moved(this);
    }

    void Finish(bool dropped)
    {
        if (over) return;
        over = true;
        timer.Stop();
        Layer.MouseMove -= Mouse_Move;
        Layer.MouseLeftButtonUp -= Mouse_Up;
        Layer.LostMouseCapture -= Mouse_Lost;
        Layer.ReleaseMouseCapture();
        ended(this, dropped);
    }

    double wanted = 1;
    public void Resize(double to) { if (wanted != to) { wanted = to; Glide(size, ScaleTransform.ScaleXProperty, to); Glide(size, ScaleTransform.ScaleYProperty, to); } }

    /// <summary>Dolatuje lewym górnym rogiem w podane miejsce i znika, a potem wykonuje resztę.</summary>
    public void Land(Point corner, Action done, double scale = 1, double opacity = 1)
    {
        Resize(scale);
        if (opacity < 1) tile.BeginAnimation(UIElement.OpacityProperty, Ease(opacity));
        Glide(at, TranslateTransform.XProperty, corner.X);
        Glide(at, TranslateTransform.YProperty, corner.Y, () =>
        {
            now = null;
            try { done(); }
            finally { Layer.Children.Remove(tile); }
        });
    }

    void ScrollAtEdge()
    {
        if (scroll is null) return;
        var p = Layer.TranslatePoint(Pointer, scroll);
        if (p.X < 0 || p.X > scroll.ActualWidth) return;
        var by = p.Y < 34 ? -7 : p.Y > scroll.ActualHeight - 34 ? 7 : 0;
        if (by == 0 || (by < 0 ? scroll.VerticalOffset <= 0 : scroll.VerticalOffset >= scroll.ScrollableHeight)) return;
        scroll.ScrollToVerticalOffset(scroll.VerticalOffset + by);
        scroll.UpdateLayout();
        moved(this);
    }

    static DoubleAnimation Ease(double to) => new(to, TimeSpan.FromMilliseconds(170)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };

    /// <summary>Płynna zmiana wartości, a przy wyłączonych animacjach w Windows natychmiastowa.</summary>
    public static void Glide(Animatable on, DependencyProperty p, double to, Action? done = null)
    {
        if (!SystemParameters.ClientAreaAnimation) { on.BeginAnimation(p, null); on.SetValue(p, to); done?.Invoke(); return; }
        var a = Ease(to);
        if (done is not null) a.Completed += (_, _) => done();
        on.BeginAnimation(p, a);
    }

    /// <summary>Wierny obraz elementu. Szerszy niż podana szerokość jest przycięty i zanika przy krawędzi.</summary>
    public static FrameworkElement Picture(FrameworkElement of, double maxWidth = double.PositiveInfinity)
    {
        var area = new Rect(0, 0, Math.Min(of.ActualWidth, maxWidth), of.ActualHeight);
        var dpi = VisualTreeHelper.GetDpi(of);
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
            // Wycinek liczy się od rodzica, więc trzeba dodać położenie elementu.
            dc.DrawRectangle(new VisualBrush(of) { Viewbox = Rect.Offset(area, VisualTreeHelper.GetOffset(of)), ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill }, null, area);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(area.Width * dpi.DpiScaleX), (int)Math.Ceiling(area.Height * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        bitmap.Freeze();
        var image = new Image { Source = bitmap, Stretch = Stretch.Fill };
        if (area.Width < of.ActualWidth)
            image.OpacityMask = new LinearGradientBrush(new GradientStopCollection { new(Colors.Black, 0.82), new(Colors.Transparent, 1) }, new Point(0, 0), new Point(1, 0));
        // Tło w kolorze wiersza: zanika tylko ucięty tekst, a kafelek ma pełny kształt.
        return new Border { Width = area.Width, Height = area.Height, CornerRadius = new CornerRadius(10), Background = area.Width < of.ActualWidth ? (of as Control)?.Background : null, Child = image, Effect = Shadow() };
    }

    public static Effect Shadow() => new DropShadowEffect { BlurRadius = 24, ShadowDepth = 8, Opacity = 0.5, Direction = 270 };
}

/// <summary>Układanie kafelków przeciąganiem: reszta płynnie się rozsuwa i od razu widać, gdzie kafelek wyląduje.</summary>
public static class SlotDrag
{
    /// <param name="first">Pierwszy ruchomy kafelek na liście.</param>
    /// <param name="drop">Dostaje nową pozycję liczoną od pierwszego ruchomego.</param>
    public static void Start(ItemsControl list, int first, int count, int from, Point pointer, ScrollViewer? scroll, Action<int> drop)
    {
        var tiles = Enumerable.Range(first, count).Select(i => list.ItemContainerGenerator.ContainerFromIndex(i) as FrameworkElement).ToList();
        if (Lift.Active || from < 0 || from >= count || tiles.Contains(null) || VisualTreeHelper.GetParent(tiles[from]!) is not UIElement panel) return;
        // Miejsca liczone względem panelu przewijają się razem z nim.
        var slots = tiles.Select(t => t!.TranslatePoint(default, panel)).ToList();
        var middle = new Vector(tiles[from]!.ActualWidth / 2, tiles[from]!.ActualHeight / 2);
        var moves = tiles.Select(_ => new TranslateTransform()).ToList();
        var to = from;
        var picture = Lift.Picture(tiles[from]!);
        var grab = pointer - tiles[from]!.TranslatePoint(default, Lift.Layer);
        for (var i = 0; i < count; i++) tiles[i]!.RenderTransform = moves[i];
        tiles[from]!.Opacity = 0;

        void Arrange()
        {
            for (var i = 0; i < count; i++)
            {
                if (i == from) continue;
                var slot = i < from && i >= to ? i + 1 : i > from && i <= to ? i - 1 : i;
                Lift.Glide(moves[i], TranslateTransform.XProperty, slots[slot].X - slots[i].X);
                Lift.Glide(moves[i], TranslateTransform.YProperty, slots[slot].Y - slots[i].Y);
            }
        }

        Lift.Start(picture, grab, pointer, scroll, lift =>
        {
            var c = Lift.Layer.TranslatePoint(lift.Center, panel);
            var near = Enumerable.Range(0, count).MinBy(i => (slots[i] + middle - c).LengthSquared);
            if (near == to) return;
            to = near;
            Arrange();
        },
        (lift, dropped) =>
        {
            if (!dropped && to != from) { to = from; Arrange(); }
            lift.Land(panel.TranslatePoint(slots[to], Lift.Layer), () =>
            {
                foreach (var t in tiles) { t!.ClearValue(UIElement.RenderTransformProperty); t.ClearValue(UIElement.OpacityProperty); }
                if (to != from) drop(to);
            });
        });
    }
}

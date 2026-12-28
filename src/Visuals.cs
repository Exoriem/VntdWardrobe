using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace VntdWardrobe;

/// <summary>Ikona po lewej stronie pola tekstowego.</summary>
public static class Hint
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached("Icon", typeof(string), typeof(Hint), new PropertyMetadata(""));
    public static string GetIcon(DependencyObject o) => (string)o.GetValue(IconProperty);
    public static void SetIcon(DependencyObject o, string v) => o.SetValue(IconProperty, v);
}

/// <summary>Dolicza do szerokości rozwijanej listy miejsce na jej cień.</summary>
public class Plus(double extra) : IValueConverter
{
    public static readonly Plus Shadow = new(28);
    public object Convert(object v, Type t, object p, CultureInfo c) => (double)v + extra;
    public object ConvertBack(object v, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public static class Motion
{
    /// <summary>Krótkie wejście ekranu. Szanuje wyłączone animacje w Windows.</summary>
    public static void Enter(UIElement e, double from = 10)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var time = TimeSpan.FromMilliseconds(220);
        var move = new TranslateTransform();
        e.RenderTransform = move;
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, time) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, 0, time) { EasingFunction = ease });
    }
}

/// <summary>Kółko myszy przewija listę płynnie, zamiast przeskakiwać o całe wiersze.</summary>
public static class SmoothWheel
{
    /// <param name="rows">O ile wierszy przesuwa jeden ruch kółka. Zero to ustawienie z Windows.</param>
    public static void Attach(ListBox list, Func<int> rows) => list.Loaded += (_, _) =>
    {
        if (Find(list) is not { Content: UIElement inside } scroll || Attached.Contains(scroll)) return;
        Attached.Add(scroll);
        double target = 0, at = 0;
        TimeSpan last = default;
        var moving = false;

        void Stop() { if (moving) { moving = false; CompositionTarget.Rendering -= Frame; } }
        void Frame(object? s, EventArgs e)
        {
            var time = ((RenderingEventArgs)e).RenderingTime;
            if (time == last) return;
            var step = last == default ? 0.016 : Math.Min(0.05, (time - last).TotalSeconds);
            last = time;
            at += (target - at) * (1 - Math.Exp(-step / 0.055));
            if (Math.Abs(target - at) < 0.5) { at = target; Stop(); }
            scroll.ScrollToVerticalOffset(at);
        }

        inside.MouseWheel += (_, e) =>
        {
            e.Handled = true;
            var lines = SystemParameters.WheelScrollLines;
            var turns = -e.Delta / 120.0;
            if (!moving) at = target = scroll.VerticalOffset;
            if (rows() is > 0 and var n && Row(inside) is { } row)
            {
                var height = row.ActualHeight + row.Margin.Top + row.Margin.Bottom;
                // Pełny ruch kółka ustawia wiersz równo przy górnej krawędzi. Drobne ruchy płytki dotykowej idą płynnie.
                if (e.Delta % 120 == 0) target = turns > 0 ? Math.Floor(target / height + 0.02) * height : Math.Ceiling(target / height - 0.02) * height;
                target += turns * n * height;
            }
            else target += turns * (lines < 0 ? scroll.ViewportHeight * 0.9 : lines * 38);
            target = Math.Clamp(target, 0, scroll.ScrollableHeight);
            if (!SystemParameters.ClientAreaAnimation) { Stop(); scroll.ScrollToVerticalOffset(target); return; }
            if (moving) return;
            moving = true;
            last = default;
            CompositionTarget.Rendering += Frame;
        };
        // Chwycenie paska albo klawisz przejmuje przewijanie.
        scroll.PreviewMouseDown += (_, _) => Stop();
        scroll.PreviewKeyDown += (_, _) => Stop();
    };

    static readonly HashSet<ScrollViewer> Attached = [];

    static ScrollViewer? Find(DependencyObject o) => First<ScrollViewer>(o, _ => true);
    static ListBoxItem? Row(DependencyObject o) => First<ListBoxItem>(o, i => i.ActualHeight > 0);

    static T? First<T>(DependencyObject o, Predicate<T> fits) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            if (VisualTreeHelper.GetChild(o, i) is var c && (c is T t && fits(t) ? t : First(c, fits)) is { } hit) return hit;
        return null;
    }
}

/// <summary>Wspólne kolory i pisanie dla rysowanych elementów.</summary>
public abstract class Drawn : FrameworkElement
{
    static DependencyProperty Brush(string name) => DependencyProperty.Register(name, typeof(Brush), typeof(Drawn),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    static readonly DependencyProperty InkProperty = Brush("Ink"), MutedProperty = Brush("Quiet"), MainProperty = Brush("Main"), BadProperty = Brush("Bad"), TrackProperty = Brush("Track"), PaperProperty = Brush("Paper");
    protected Brush Ink => (Brush)GetValue(InkProperty);
    protected Brush Quiet => (Brush)GetValue(MutedProperty);
    protected Brush Main => (Brush)GetValue(MainProperty);
    protected Brush Bad => (Brush)GetValue(BadProperty);
    protected Brush Track => (Brush)GetValue(TrackProperty);
    protected Brush Paper => (Brush)GetValue(PaperProperty);

    protected Drawn()
    {
        foreach (var (p, key) in new[] { (InkProperty, "Text"), (MutedProperty, "Muted"), (MainProperty, "Accent"), (BadProperty, "Danger"), (TrackProperty, "Line"), (PaperProperty, "Panel") })
            SetResourceReference(p, key);
    }

    protected FormattedText Write(string text, double size, Brush brush, bool strong = false) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily(strong ? "Bahnschrift, Segoe UI" : "Segoe UI"), FontStyles.Normal, strong ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
            size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
}

/// <summary>Zysk w kolejnych miesiącach. Najechanie na słupek pokazuje jego kwotę.</summary>
public class ProfitChart : Drawn
{
    IReadOnlyList<(DateTime Month, decimal Profit)> data = [];
    string currency = "zł";
    int hover = -1;

    public void Show(IReadOnlyList<(DateTime, decimal)> months, string unit) { data = months; currency = unit; hover = -1; InvalidateVisual(); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var i = data.Count == 0 ? -1 : (int)(e.GetPosition(this).X / (ActualWidth / data.Count));
        if (i != hover) { hover = i; InvalidateVisual(); }
    }
    protected override void OnMouseLeave(MouseEventArgs e) { hover = -1; InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // łapie mysz także między słupkami
        if (data.Count == 0 || w < 60 || h < 60) return;
        double top = 26, bottom = h - 24, slot = w / data.Count, bar = Math.Min(40, slot * 0.58);
        double max = Math.Max(0, (double)data.Max(d => d.Profit)), min = Math.Min(0, (double)data.Min(d => d.Profit));
        var empty = max == 0 && min == 0;
        var scale = empty ? 0 : (bottom - top) / (max - min);
        var zero = empty ? bottom : top + max * scale;
        var focus = hover >= 0 && hover < data.Count ? hover : data.Count - 1;

        for (var i = 0; i < data.Count; i++)
        {
            var (month, profit) = data[i];
            double x = i * slot + (slot - bar) / 2, size = Math.Abs((double)profit) * scale;
            var on = i == focus;
            if (profit == 0) dc.DrawRoundedRectangle(Track, null, new Rect(x, zero - 3, bar, 3), 1.5, 1.5);
            else
            {
                size = Math.Max(4, size);
                dc.PushOpacity(on ? 1 : 0.42);
                dc.DrawRoundedRectangle(profit > 0 ? Main : Bad, null, new Rect(x, profit > 0 ? zero - size : zero, bar, size), 4, 4);
                dc.Pop();
            }
            var label = Write(month.ToString("MMM", CultureInfo.GetCultureInfo("pl-PL")), 12, on ? Ink : Quiet);
            dc.DrawText(label, new Point(i * slot + (slot - label.Width) / 2, h - 18));
            if (!on || (empty && hover < 0)) continue;
            var value = Write(Amount.Signed(profit, currency), 13, Ink, true);
            var y = profit > 0 ? zero - size - 19 : zero - 21;
            dc.DrawText(value, new Point(Math.Clamp(i * slot + (slot - value.Width) / 2, 0, w - value.Width), Math.Max(0, y)));
        }
        if (empty && hover < 0)
        {
            var text = Write("Tu pojawi się zysk z kolejnych miesięcy", 13, Quiet);
            dc.DrawText(text, new Point((w - text.Width) / 2, (h - 24 - text.Height) / 2));
        }
    }
}



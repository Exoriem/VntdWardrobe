using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace VntdWardrobe;

/// <summary>Przeciąganie: przedmiot na grupę przenosi go tam, a grupy układa się w dowolnej kolejności.</summary>
public partial class StockView
{
    object? pressed;
    Point pressedAt;

    void InitDrag()
    {
        Watch<Purchase>(List, _ => true);
        Watch<GroupRow>(groupList, g => !string.IsNullOrEmpty(g.Key));
    }

    void Watch<T>(ListBox list, Predicate<T> movable) where T : class
    {
        list.PreviewMouseLeftButtonDown += (_, e) =>
        {
            pressed = !Lift.Active && RowUnder(e.OriginalSource) is T row && movable(row) ? row : null;
            pressedAt = e.GetPosition(list);
        };
        list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            // Zwykłe kliknięcie przedmiotu, bez przeciągania, otwiera jego kartę.
            var clicked = pressed as Purchase;
            pressed = null;
            // Nazwa i grupa mają własne kliknięcie.
            if (clicked is not null && !OnInline(e.OriginalSource) && ReferenceEquals(RowUnder(e.OriginalSource), clicked)) Dispatcher.BeginInvoke(() => Opened?.Invoke(clicked));
        };
        list.PreviewMouseMove += (_, e) =>
        {
            if (pressed is not T row || e.LeftButton != MouseButtonState.Pressed) return;
            e.Handled = true; // inaczej lista zaznaczałaby po drodze kolejne wiersze
            var d = e.GetPosition(list) - pressedAt;
            if (Math.Abs(d.X) + Math.Abs(d.Y) < 6) return;
            pressed = null;
            // Kafelek jest trzymany za miejsce, w którym został naciśnięty.
            Drag(row, list.TranslatePoint(pressedAt, Lift.Layer));
        };
    }

    /// <summary>Rzecz pod kursorem. Pola i przyciski w wierszu działają po swojemu, bez przeciągania.</summary>
    static object? RowUnder(object source)
    {
        for (var o = source as DependencyObject; o is not null; o = o is Visual ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o))
        {
            if (o is TextBoxBase or ComboBox or ButtonBase or ScrollBar) return null;
            if (o is ListBoxItem i) return i.DataContext;
        }
        return null;
    }

    static bool OnInline(object source)
    {
        for (var o = source as DependencyObject; o is not null and not ListBoxItem; o = o is Visual ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o))
            if (o is InlineName or GroupChip) return true;
        return false;
    }

    void Drag(object row, Point pointer)
    {
        if (row is Purchase p) DragItem(p, pointer);
        else if (row is GroupRow g)
        {
            var names = Shown();
            var from = names.IndexOf(g.Key!);
            // Pierwszy wiersz to „Cały towar”, a ostatni „Bez grupy”. Oba stoją w miejscu.
            SlotDrag.Start(groupList, 1, names.Count, from, pointer, Inside<ScrollViewer>(groupList), to => Reorder(g.Key!, to > from ? to + 1 : to));
        }
    }

    // ---------- Przedmiot na grupę ----------

    void DragItem(Purchase p, Point pointer)
    {
        if (Lift.Active || List.ItemContainerGenerator.ContainerFromItem(p) is not FrameworkElement row) return;
        var home = row.TranslatePoint(default, Lift.Layer);
        // Wiersz jest bardzo szeroki, więc leci jego początek ze zdjęciem i nazwą.
        var tile = Lift.Picture(row, 270);
        var grab = new Vector(Math.Min(pointer.X - home.X, 34), pointer.Y - home.Y);
        row.Opacity = 0.35;
        (GroupRow Row, Rect Place)? target = null;
        // Podświetlenie grupy, do której trafi przedmiot. Leży pod lecącym kafelkiem.
        var accent = (SolidColorBrush)Application.Current.Resources["Accent"];
        var mark = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(2.5), BorderBrush = accent, Background = new SolidColorBrush(accent.Color) { Opacity = 0.22 }, Visibility = Visibility.Collapsed };
        Lift.Layer.Children.Add(mark);
        void Light(Rect? on)
        {
            mark.Visibility = on is null ? Visibility.Collapsed : Visibility.Visible;
            if (on is not { } r) return;
            var corner = groupList.TranslatePoint(r.TopLeft, Lift.Layer);
            Canvas.SetLeft(mark, corner.X); Canvas.SetTop(mark, corner.Y);
            (mark.Width, mark.Height) = (r.Width, r.Height);
        }

        Lift.Start(tile, grab, pointer, Inside<ScrollViewer>(groupList), lift =>
        {
            target = TargetAt(Lift.Layer.TranslatePoint(lift.Pointer, groupList)) is { } t && CanMove(p, t.Row) ? t : null;
            Light(target?.Place);
            lift.Resize(target is null ? 1 : 0.72); // mniejszy kafelek nie zasłania grupy
        },
        (lift, dropped) =>
        {
            Lift.Layer.Children.Remove(mark);
            void Done(Action? then) { row.ClearValue(OpacityProperty); then?.Invoke(); }
            if (dropped && target is { } t)
                lift.Land(groupList.TranslatePoint(new Point(t.Place.Left + 28, t.Place.Top + t.Place.Height / 2), Lift.Layer) - grab, () => Done(() => MoveToGroup(p, t.Row.Key!)), 0.15, 0.2);
            else lift.Land(home, () => Done(null));
        });
    }

    static bool CanMove(Purchase p, GroupRow to) => to.Key is not null && !to.Key.Equals(p.Group, StringComparison.CurrentCultureIgnoreCase);

    (GroupRow Row, Rect Place)? TargetAt(Point at)
    {
        if (at.X < 0 || at.X > groupList.ActualWidth || at.Y < 0 || at.Y > groupList.ActualHeight) return null;
        foreach (GroupRow r in groupList.Items)
            if (groupList.ItemContainerGenerator.ContainerFromItem(r) is ListBoxItem { IsVisible: true } i)
            {
                var place = i.TransformToAncestor(groupList).TransformBounds(new Rect(i.RenderSize));
                if (at.Y >= place.Top - 3 && at.Y < place.Bottom + 3) return (r, place);
            }
        return null;
    }

    static T? Inside<T>(DependencyObject o) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = VisualTreeHelper.GetChild(o, i);
            if (c as T is { } hit || (hit = Inside<T>(c)!) is not null) return hit;
        }
        return null;
    }

}

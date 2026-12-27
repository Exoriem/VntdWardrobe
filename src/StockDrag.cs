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
        List.PreviewMouseLeftButtonDown += Pick_Down;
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
            // Nazwa, grupa i cena sprzedaży mają własne kliknięcie.
            if (clicked is null || !ReferenceEquals(RowUnder(e.OriginalSource), clicked)) return;
            if (!OnInline(e.OriginalSource)) Dispatcher.BeginInvoke(() => Opened?.Invoke(clicked));
            else if (List.SelectedItems.Count > 1) List.SelectedItem = clicked; // zmiana dotyczy tylko klikniętej rzeczy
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

    /// <summary>Ctrl i Shift zaznaczają wiele rzeczy, gdziekolwiek w wierszu się kliknie. Samo zaznaczanie robi lista.</summary>
    void Pick_Down(object s, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(List, (DependencyObject)e.OriginalSource) is not ListBoxItem row)
        {
            if (!Under<ScrollBar>(e.OriginalSource)) Unpick(); // puste miejsce listy
            return;
        }
        var typing = Keyboard.FocusedElement is TextBox box && row.IsAncestorOf(box) && box.IsMouseOver;
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0 && !typing)
        {
            // Pola, nazwa i status w wierszu nie dostają tego kliknięcia.
            pressed = null;
            e.Handled = true;
            row.RaiseEvent(new MouseButtonEventArgs(e.MouseDevice, e.Timestamp, MouseButton.Left) { RoutedEvent = MouseLeftButtonDownEvent });
            List.ReleaseMouseCapture(); // ruch myszy nie zaznacza dalszych wierszy
        }
        // Naciśnięcie jednej z zaznaczonych może zaczynać przeciąganie wszystkich, więc zaznaczenie zostaje.
        else if (pressed is not null && row.IsSelected && List.SelectedItems.Count > 1 && !OnInline(e.OriginalSource)) e.Handled = true;
    }

    /// <summary>Czy element leży w jednym z kilku zaznaczonych wierszy. Naciśnięcie nazwy albo grupy nie może wtedy odznaczyć reszty, bo może zaczynać przeciąganie.</summary>
    public static bool OneOfMany(DependencyObject inside)
    {
        for (var o = inside; o is not null; o = VisualTreeHelper.GetParent(o))
            if (o is ListBoxItem row) return row.IsSelected && ItemsControl.ItemsControlFromItemContainer(row) is ListBox { SelectedItems.Count: > 1 };
        return false;
    }

    static bool Under<T>(object source)
    {
        for (var o = source as DependencyObject; o is not null; o = o is Visual ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o)) if (o is T) return true;
        return false;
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
            if (o is InlineEdit { Active: true } or GroupChip) return true;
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
        var own = Together(p);
        if (own.Count > 1) tile = Pile(tile, own.Count);
        var rows = own.Select(x => List.ItemContainerGenerator.ContainerFromItem(x)).OfType<FrameworkElement>().ToList();
        var grab = new Vector(Math.Min(pointer.X - home.X, 34), pointer.Y - home.Y);
        foreach (var r in rows) r.Opacity = 0.35;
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
            target = TargetAt(Lift.Layer.TranslatePoint(lift.Pointer, groupList)) is { } t && own.Exists(x => CanMove(x, t.Row)) ? t : null;
            Light(target?.Place);
            lift.Resize(target is null ? 1 : 0.72); // mniejszy kafelek nie zasłania grupy
        },
        (lift, dropped) =>
        {
            Lift.Layer.Children.Remove(mark);
            void Done(Action? then) { foreach (var r in rows) r.ClearValue(OpacityProperty); then?.Invoke(); }
            if (dropped && target is { } t)
                lift.Land(groupList.TranslatePoint(new Point(t.Place.Left + 28, t.Place.Top + t.Place.Height / 2), Lift.Layer) - grab, () => Done(() => MoveToGroup(own, t.Row.Key!)), 0.15, 0.2);
            else lift.Land(home, () => Done(null));
        });
    }

    /// <summary>Kilka rzeczy leci jako stosik z ich liczbą.</summary>
    static Grid Pile(FrameworkElement top, int count)
    {
        var pile = new Grid { Width = top.Width, Height = top.Height };
        foreach (var by in (double[])[10, 5])
        {
            var under = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Margin = new Thickness(by, by, -by, -by) };
            under.SetResourceReference(Border.BackgroundProperty, "Field");
            under.SetResourceReference(Border.BorderBrushProperty, "Accent");
            pile.Children.Add(under);
        }
        pile.Children.Add(top);
        var number = new TextBlock { Text = count.ToString(), FontWeight = FontWeights.Bold, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        number.SetResourceReference(TextBlock.ForegroundProperty, "Bg");
        var badge = new Border { MinWidth = 26, Height = 26, Padding = new Thickness(7, 0, 7, 0), CornerRadius = new CornerRadius(13), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-9, -9, 0, 0), Child = number };
        badge.SetResourceReference(Border.BackgroundProperty, "Accent");
        pile.Children.Add(badge);
        return pile;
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

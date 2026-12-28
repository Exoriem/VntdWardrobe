using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace VntdWardrobe;

/// <summary>Menu pod prawym przyciskiem dla rzeczy na liście. Prawy przycisk najpierw zaznacza rzecz, więc działania dotyczą zaznaczonej.</summary>
public class RowMenu
{
    readonly ContextMenu menu;
    readonly ItemsControl level; // menu główne albo rozwijana gałąź

    RowMenu() => level = menu = new ContextMenu();
    RowMenu(ContextMenu root, ItemsControl branch) => (menu, level) = (root, branch);

    /// <param name="fill">Układa menu dla wskazanej rzeczy przy każdym otwarciu.</param>
    public static void Attach<T>(ListBox list, Action<RowMenu, T> fill) where T : class
    {
        var m = new RowMenu();
        list.ContextMenu = m.menu;
        list.ContextMenuOpening += (_, e) =>
        {
            m.menu.Items.Clear();
            var row = e.OriginalSource is DependencyObject o ? ItemsControl.ContainerFromElement(list, o) as ListBoxItem : null;
            if (row?.DataContext is T item)
            {
                if (!row.IsSelected) list.SelectedItem = item; // zaznaczone razem zostają zaznaczone
                fill(m, item);
            }
            e.Handled = m.menu.Items.Count == 0; // puste miejsce listy nie ma menu
        };
    }

    /// <summary>Statusy z kolorową kropką. Obecny ma znaczek.</summary>
    public void Statuses(IEnumerable<string> all, string now, Action<string> set)
    {
        foreach (var s in all)
        {
            var i = new MenuItem { Header = s, HeaderTemplate = (DataTemplate)Application.Current.Resources["StatusItem"], Tag = s == now ? "\uE73E" : "" };
            AutomationProperties.SetName(i, T(s));
            i.Click += (_, _) => set(s);
            level.Items.Add(i);
        }
    }

    /// <summary>Próbki kolorów. Obecny ma znaczek.</summary>
    public void Colors(string now, Action<int> set)
    {
        var row = new WrapPanel { Width = 181 };
        for (var n = 0; n < GroupColors.Names.Length; n++)
        {
            var color = n;
            var b = Look.Swatch(n, "G" + n == now, 30);
            b.Click += (_, _) => { menu.IsOpen = false; set(color); };
            row.Children.Add(b);
        }
        var i = new MenuItem { Header = row, Tag = "\uE790", StaysOpenOnClick = true };
        AutomationProperties.SetName(i, T("Kolor grupy"));
        level.Items.Add(i);
    }

    /// <summary>Ikonki do wyboru. Obecna jest wypełniona kolorem akcentu.</summary>
    public void Icons(string now, string group, Action<string> set)
    {
        var row = new WrapPanel { Width = 181 };
        foreach (var name in GroupIcons.Names)
        {
            var b = Look.Icon(name, name == now, GroupColors.Peek(group), group, 30);
            b.Click += (_, _) => { menu.IsOpen = false; set(name); };
            row.Children.Add(b);
        }
        var i = new MenuItem { Header = row, Tag = "\uE8B9", StaysOpenOnClick = true };
        AutomationProperties.SetName(i, T("Ikonka grupy"));
        level.Items.Add(i);
    }

    /// <summary>To samo menu otwarte zwykłym przyciskiem.</summary>
    public static void Open(FrameworkElement button, Action<RowMenu> fill)
    {
        var m = new RowMenu();
        fill(m);
        m.menu.PlacementTarget = button;
        m.menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        m.menu.VerticalOffset = -6;
        m.menu.IsOpen = true;
    }

    /// <summary>Gałąź rozwijana w bok.</summary>
    public void Branch(string text, string icon, Action<RowMenu> fill)
    {
        var i = new MenuItem { Header = text, Tag = icon };
        fill(new RowMenu(menu, i));
        level.Items.Add(i);
    }

    /// <summary>Grupa ze swoją ikonką. Obecna ma znaczek.</summary>
    public void Group(string group, bool now, Action pick)
    {
        var text = new GroupItem(group).Text;
        var i = new MenuItem { Header = new StackPanel { Orientation = Orientation.Horizontal, Children = { new GroupBadge { Group = group, Margin = new Thickness(0, 0, 9, 0) }, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } } }, Tag = now ? "\uE73E" : "" };
        AutomationProperties.SetName(i, text);
        i.Click += (_, _) => pick();
        level.Items.Add(i);
    }

    public void Line() => level.Items.Add(new Separator());

    public void Add(string text, string icon, RoutedEventHandler click, bool danger = false)
    {
        var label = new TextBlock { Text = text };
        var i = new MenuItem { Header = label, Tag = icon };
        AutomationProperties.SetName(i, text);
        if (danger)
        {
            label.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
            i.SetResourceReference(Control.BorderBrushProperty, "Danger");
        }
        i.Click += click;
        level.Items.Add(i);
    }
}

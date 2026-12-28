using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace VntdWardrobe;

/// <summary>Wspólny wygląd ikonek i kolorów grup.</summary>
public static class Look
{
    /// <summary>Ikonka, która skaluje się razem z kaflem. Bez rysunku jest pierwsza litera nazwy.</summary>
    public static Viewbox Picture(string icon, string name, string ink)
    {
        var box = new Grid { Width = 38, Height = 38 };
        if (GroupIcons.Shape(icon) is { } shape)
        {
            var path = new Path { Data = shape, Width = 24, Height = 24, StrokeThickness = 1.8, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            path.SetResourceReference(Shape.StrokeProperty, ink);
            box.Children.Add(path);
        }
        else
        {
            var letter = new TextBlock { Text = name.Trim().Length > 0 ? name.Trim()[..1].ToUpper() : "A", FontSize = 18, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            letter.SetResourceReference(TextBlock.FontFamilyProperty, "Display");
            letter.SetResourceReference(TextBlock.ForegroundProperty, ink);
            box.Children.Add(letter);
        }
        return new Viewbox { Child = box };
    }

    static Button Tile(double size, string back, string over, string name, UIElement content)
    {
        var b = new Button { Width = size, Height = size, Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 6), BorderThickness = new Thickness(0), ToolTip = name, Content = content };
        b.SetResourceReference(Control.BackgroundProperty, back);
        b.SetResourceReference(FrameworkElement.TagProperty, over);
        return b;
    }

    public static Button Swatch(int color, bool on, double size)
    {
        var mark = new TextBlock { Text = on ? "\uE73E" : "", FontSize = size * 0.4, HorizontalAlignment = HorizontalAlignment.Center };
        mark.SetResourceReference(TextBlock.ForegroundProperty, "Bg");
        mark.SetResourceReference(TextBlock.FontFamilyProperty, "Icons");
        var b = Tile(size, "G" + color, "G" + color, T(GroupColors.Names[color]), mark);
        AutomationProperties.SetName(b, F($"Kolor {T(GroupColors.Names[color])}"));
        return b;
    }

    public static Button Icon(string icon, bool on, string color, string name, double size)
    {
        var picture = Picture(icon, name, on ? "Bg" : "Text");
        picture.Width = picture.Height = size;
        var b = Tile(size, on ? color : "Field", on ? color : "Hover", icon == GroupIcons.Letter ? T("Pierwsza litera nazwy") : T(icon), picture);
        AutomationProperties.SetName(b, F($"Ikonka {T(icon)}"));
        return b;
    }
}

/// <summary>Mały kafel grupy: jej kolor i ikonka.</summary>
public class GroupBadge : Border
{
    /// <summary>Pozycja „Nowa grupa…” na liście wyboru.</summary>
    public const string New = "\n";

    public static readonly DependencyProperty GroupProperty = DependencyProperty.Register(nameof(Group), typeof(string), typeof(GroupBadge), new PropertyMetadata(null, (o, _) => ((GroupBadge)o).Update()));
    public string? Group { get => (string?)GetValue(GroupProperty); set => SetValue(GroupProperty, value); }

    public GroupBadge() { CornerRadius = new CornerRadius(6); Width = Height = 22; VerticalAlignment = VerticalAlignment.Center; }

    /// <summary>Rysuje od nowa, gdy grupa zmieniła kolor albo ikonkę.</summary>
    public void Update()
    {
        if (Group == New)
        {
            var plus = new TextBlock { Text = "\uE710", FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            plus.SetResourceReference(TextBlock.FontFamilyProperty, "Icons");
            plus.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            Paint.SetSolid(this, "AccentSoft");
            Child = plus;
            return;
        }
        var name = Group ?? "";
        Paint.SetSolid(this, GroupColors.Peek(name));
        Child = Look.Picture(GroupIcons.Of(name), name, "Bg");
    }
}

/// <summary>Zdjęcie główne rzeczy. Bez zdjęcia: kafel w kolorze grupy z ikonką dobraną po nazwie rzeczy.</summary>
public class Cover : Grid
{
    static DependencyProperty Make(string name, bool photo) => DependencyProperty.Register(name, typeof(string), typeof(Cover), new PropertyMetadata("", (o, _) => { if (photo) ((Cover)o).ShowPhoto(); else ((Cover)o).ShowIcon(); }));
    public static readonly DependencyProperty IdProperty = Make(nameof(Id), true);
    public static readonly DependencyProperty PhotoProperty = Make(nameof(Photo), true);
    public static readonly DependencyProperty LabelProperty = Make(nameof(Label), false);
    public static readonly DependencyProperty GroupProperty = Make(nameof(Group), false);

    public string? Id { get => (string?)GetValue(IdProperty); set => SetValue(IdProperty, value); }
    public string? Photo { get => (string?)GetValue(PhotoProperty); set => SetValue(PhotoProperty, value); }
    /// <summary>Nazwa rzeczy, z której dobiera się ikonka.</summary>
    public string? Label { get => (string?)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public string? Group { get => (string?)GetValue(GroupProperty); set => SetValue(GroupProperty, value); }

    /// <summary>Skąd brać zdjęcia. Ustawiane raz przy starcie.</summary>
    public static Storage? Storage;

    int turn;
    readonly Border tile = new() { CornerRadius = new CornerRadius(8) }, picture = new() { CornerRadius = new CornerRadius(8), Visibility = Visibility.Collapsed };

    public Cover()
    {
        Children.Add(tile);
        Children.Add(picture);
        ShowIcon();
    }

    async void ShowPhoto()
    {
        var now = ++turn;
        var path = Storage is { } s && !string.IsNullOrEmpty(Id) && !string.IsNullOrEmpty(Photo) ? s.PhotoPath(Id, Photo) : null;
        var image = path is null ? null : Photos.Known(path);
        if (path is not null && image is null)
        {
            // Do czasu wczytania spokojne tło zamiast ikonki, która zaraz by zniknęła.
            Put(null, true);
            image = await Photos.Thumb(path, () => now == turn);
            if (now != turn) return;
        }
        Put(image, image is not null);
    }

    void Put(ImageSource? image, bool photo)
    {
        if (image is null) picture.SetResourceReference(Border.BackgroundProperty, "Field");
        else picture.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        picture.Visibility = photo ? Visibility.Visible : Visibility.Collapsed;
        tile.Visibility = photo ? Visibility.Collapsed : Visibility.Visible;
    }

    public void ShowIcon()
    {
        Paint.SetSolid(tile, GroupColors.Peek(Group ?? ""));
        tile.Child = Look.Picture(GroupIcons.ForItem(Label, Group), "", "Bg");
    }
}

/// <summary>Pozycja na liście wyboru grupy.</summary>
public class GroupItem(string key)
{
    public string Key { get; } = key;
    public string Text => Key switch { "" => T("Bez grupy"), GroupBadge.New => T("Nowa grupa…"), _ => Key };
    public override string ToString() => Text;
}

/// <summary>Wybór grupy z ikonkami i kolorami. Ostatnia pozycja tworzy nową grupę.</summary>
public class GroupPicker : ComboBox
{
    public static Func<IEnumerable<string>> Names = () => [];
    /// <summary>Otwiera okno nowej grupy i zwraca jej nazwę albo null.</summary>
    public static Func<string?> Create = () => null;

    public static readonly DependencyProperty GroupProperty = DependencyProperty.Register(nameof(Group), typeof(string), typeof(GroupPicker),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (o, _) => ((GroupPicker)o).Fill()));
    public string? Group { get => (string?)GetValue(GroupProperty); set => SetValue(GroupProperty, value); }

    /// <summary>Grupę wybrał użytkownik, a nie program.</summary>
    public event Action? Picked;

    bool filling;

    public GroupPicker()
    {
        SetResourceReference(StyleProperty, typeof(ComboBox));
        SetResourceReference(ItemTemplateProperty, "GroupItem");
        DropDownOpened += (_, _) => Fill();
        Loaded += (_, _) => Fill();
    }

    /// <summary>Układa listę od nowa, razem z aktualnymi kolorami i ikonkami.</summary>
    public void Fill()
    {
        filling = true;
        var now = Group ?? "";
        var rows = Names().Prepend("").ToList();
        if (!rows.Contains(now, StringComparer.CurrentCultureIgnoreCase)) rows.Add(now);
        var items = rows.Append(GroupBadge.New).Select(n => new GroupItem(n)).ToList();
        ItemsSource = items;
        SelectedItem = items.Find(i => i.Key.Equals(now, StringComparison.CurrentCultureIgnoreCase));
        filling = false;
    }

    protected override void OnSelectionChanged(SelectionChangedEventArgs e)
    {
        base.OnSelectionChanged(e);
        if (filling || SelectedItem is not GroupItem pick) return;
        if (pick.Key != GroupBadge.New) { SetCurrentValue(GroupProperty, pick.Key); Picked?.Invoke(); return; }
        IsDropDownOpen = false;
        // Okno otwiera się dopiero po zamknięciu listy, inaczej lista zostałaby na wierzchu.
        Dispatcher.BeginInvoke(() => { if (Create() is { } name) { SetCurrentValue(GroupProperty, name); Picked?.Invoke(); } Fill(); });
    }
}

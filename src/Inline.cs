using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace VntdWardrobe;

/// <summary>Tekst, który zmienia się na miejscu po kliknięciu. Enter albo kliknięcie obok zapisuje, Esc rezygnuje.</summary>
public abstract class InlineEdit : Grid
{
    static InlineEdit? editing;
    static object? pressed;

    TextBox? box;
    string before = "";

    /// <summary>Czy kliknięcie otwiera teraz pole. Gdy nie, wiersz zachowuje się jak zwykle.</summary>
    public virtual bool Active => true;
    /// <summary>Pole z ustawionym wyglądem i tekstem.</summary>
    protected abstract TextBox Make(Purchase p);
    /// <summary>Włącza i wyłącza zwykły widok na czas pisania.</summary>
    protected abstract void Swap(bool writing);

    protected InlineEdit()
    {
        Background = Brushes.Transparent;
        PreviewMouseLeftButtonDown += (_, _) => pressed = this;
        MouseLeftButtonDown += (_, e) => e.Handled |= StockView.OneOfMany(this);
        // Po przeciągnięciu wiersza puszczenie myszy tu nie dociera, więc pole się wtedy nie otwiera.
        MouseLeftButtonUp += (_, _) => { if (pressed == this && Active && box is null) Dispatcher.BeginInvoke(Edit, DispatcherPriority.Input); pressed = null; };
        Unloaded += (_, _) => Close(true);
        DataContextChanged += (_, _) => Close(true);
    }

    protected static TextBox Field(Purchase p, string property, string hint, string name)
    {
        var box = new TextBox { Tag = hint, MinHeight = 0, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(box, name);
        box.SetBinding(TextBox.TextProperty, new Binding(property) { Source = p, UpdateSourceTrigger = UpdateSourceTrigger.Explicit });
        return box;
    }

    public void Edit()
    {
        if (box is not null || !Active || DataContext is not Purchase p) return;
        Finish(true);
        editing = this;
        box = Make(p);
        before = box.Text;
        box.DataContext = null; // dopóki trwa pisanie, Ctrl+Z cofa litery
        box.LostFocus += (_, _) => Close(true);
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Finish(true); } };
        Swap(true);
        Children.Add(box);
        UpdateLayout();
        box.Focus();
        box.SelectAll();
    }

    /// <summary>Kończy pisanie, gdziekolwiek trwa. Zwraca false, gdy nic nie było otwarte.</summary>
    public static bool Finish(bool save)
    {
        if (editing is not { box: { } open } now) return false;
        var window = Window.GetWindow(open);
        now.Close(save);
        if (window is not null) App.Leave(window);
        return true;
    }

    void Close(bool save)
    {
        if (box is not { } old) return;
        box = null;
        if (editing == this) editing = null;
        var binding = old.GetBindingExpression(TextBox.TextProperty);
        if (save && old.Text != before) binding?.UpdateSource(); else binding?.UpdateTarget();
        Children.Remove(old);
        Swap(false);
    }
}

/// <summary>Nazwa przedmiotu.</summary>
public class InlineName : InlineEdit
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(InlineName), new PropertyMetadata("", (o, e) => ((InlineName)o).label.Text = (string?)e.NewValue ?? ""));
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    readonly TextBlock label = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock pencil = new() { Text = "\uE70F", FontSize = 11, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = 0 };
    readonly DockPanel view = new();

    public InlineName()
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        Cursor = Cursors.IBeam;
        ToolTip = T("Kliknij, aby zmienić nazwę");
        pencil.SetResourceReference(TextBlock.FontFamilyProperty, "Icons");
        pencil.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        DockPanel.SetDock(pencil, Dock.Right);
        view.Children.Add(pencil);
        view.Children.Add(label);
        Children.Add(view);
        MouseEnter += (_, _) => pencil.Opacity = 1;
        MouseLeave += (_, _) => pencil.Opacity = 0;
    }

    protected override TextBox Make(Purchase p)
    {
        var box = Field(p, nameof(Purchase.Name), p.DisplayName, T("Zmiana nazwy"));
        // Nazwa wzięta z tytułu ogłoszenia też jest do poprawienia, a nie do wpisania od zera.
        if (string.IsNullOrWhiteSpace(p.Name) && !string.IsNullOrWhiteSpace(p.Card?.Title)) box.Text = p.Card.Title;
        // Ujemny margines sprawia, że tekst zostaje w tym samym miejscu, a wiersz nie skacze.
        (box.Padding, box.Margin) = (new Thickness(3, 1, 3, 1), new Thickness(-6, -2, 0, -2));
        (box.FontFamily, box.FontSize, box.FontWeight) = (label.FontFamily, label.FontSize, label.FontWeight);
        box.Width = Math.Clamp((Parent as FrameworkElement)?.ActualWidth ?? 0, 120, 520);
        return box;
    }

    protected override void Swap(bool writing)
    {
        HorizontalAlignment = writing ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        view.Visibility = writing ? Visibility.Collapsed : Visibility.Visible;
    }
}

/// <summary>Zysk i cena sprzedaży na liście. U sprzedanych kliknięcie otwiera pole z ceną sprzedaży.</summary>
public class InlineSale : InlineEdit
{
    public static readonly DependencyProperty SoldProperty = DependencyProperty.Register(nameof(Sold), typeof(bool), typeof(InlineSale), new PropertyMetadata(false, (o, _) => ((InlineSale)o).Update()));
    public bool Sold { get => (bool)GetValue(SoldProperty); set => SetValue(SoldProperty, value); }

    readonly Border frame = new() { CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), Margin = new Thickness(-9, -5, 0, -5), IsHitTestVisible = false, Visibility = Visibility.Collapsed };

    public override bool Active => Sold;

    public InlineSale()
    {
        frame.SetResourceReference(Border.BorderBrushProperty, "Accent");
        Children.Add(frame);
        MouseEnter += (_, _) => frame.Visibility = Sold ? Visibility.Visible : Visibility.Collapsed;
        MouseLeave += (_, _) => frame.Visibility = Visibility.Collapsed;
    }

    void Update()
    {
        Cursor = Sold ? Cursors.IBeam : null;
        ToolTip = Sold ? T("Kliknij, aby wpisać cenę sprzedaży") : null;
        if (!Sold) frame.Visibility = Visibility.Collapsed;
    }

    protected override TextBox Make(Purchase p)
    {
        var box = Field(p, nameof(Purchase.SoldPrice), F($"Cena, {p.Currency}"), T("Cena sprzedaży na liście"));
        (box.Margin, box.Width, box.VerticalAlignment) = (new Thickness(-9, 0, 0, 0), 100, VerticalAlignment.Center);
        return box;
    }

    protected override void Swap(bool writing)
    {
        // Ukryte, a nie zwinięte: wiersz nie zmienia wysokości.
        foreach (UIElement c in Children) if (c != frame) c.Visibility = writing ? Visibility.Hidden : Visibility.Visible;
        if (writing) frame.Visibility = Visibility.Collapsed;
    }
}

/// <summary>Grupa przedmiotu. Kliknięcie otwiera listę grup.</summary>
public class GroupChip : Border
{
    /// <summary>Otwiera wybór grupy dla przedmiotu.</summary>
    public static Action<GroupChip, Purchase> Pick = (_, _) => { };

    public static readonly DependencyProperty GroupProperty = DependencyProperty.Register(nameof(Group), typeof(string), typeof(GroupChip), new PropertyMetadata(null, (o, _) => ((GroupChip)o).Update()));
    public string? Group { get => (string?)GetValue(GroupProperty); set => SetValue(GroupProperty, value); }

    static object? pressed;
    readonly GroupBadge badge = new() { Width = 17, Height = 17, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 6, 0) };
    readonly TextBlock text = new() { FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };

    public GroupChip()
    {
        CornerRadius = new CornerRadius(6);
        Padding = new Thickness(2, 1, 7, 1);
        BorderThickness = new Thickness(1);
        MaxWidth = 170;
        Cursor = Cursors.Hand;
        ToolTip = T("Kliknij, aby zmienić grupę");
        SetResourceReference(BackgroundProperty, "Bg");
        BorderBrush = System.Windows.Media.Brushes.Transparent;
        Child = new DockPanel { Children = { badge, text } };
        MouseEnter += (_, _) => SetResourceReference(BorderBrushProperty, "Accent");
        MouseLeave += (_, _) => BorderBrush = System.Windows.Media.Brushes.Transparent;
        PreviewMouseLeftButtonDown += (_, _) => pressed = this;
        MouseLeftButtonDown += (_, e) => e.Handled |= StockView.OneOfMany(this);
        MouseLeftButtonUp += (_, _) => { if (pressed == this && DataContext is Purchase p) Dispatcher.BeginInvoke(() => Pick(this, p), DispatcherPriority.Input); pressed = null; };
        Update();
    }

    /// <summary>Rysuje od nowa, gdy grupa zmieniła kolor albo ikonkę.</summary>
    public void Update()
    {
        badge.Group = Group ?? "";
        badge.Update();
        text.Text = new GroupItem(Group ?? "").Text;
        text.SetResourceReference(TextBlock.ForegroundProperty, GroupColors.Peek(Group ?? ""));
        AutomationProperties.SetName(this, F($"Grupa: {text.Text}"));
    }
}

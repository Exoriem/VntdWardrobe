using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace VntdWardrobe;

/// <summary>Nazwa przedmiotu, którą zmienia się na miejscu po kliknięciu. Enter albo kliknięcie obok zapisuje, Esc rezygnuje.</summary>
public class InlineName : Grid
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(InlineName), new PropertyMetadata("", (o, e) => ((InlineName)o).label.Text = (string?)e.NewValue ?? ""));
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    static InlineName? editing;
    static object? pressed;

    readonly TextBlock label = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock pencil = new() { Text = "\uE70F", FontSize = 11, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = 0 };
    readonly DockPanel view = new() { Background = System.Windows.Media.Brushes.Transparent };
    TextBox? box;
    string before = "";

    public InlineName()
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        Cursor = Cursors.IBeam;
        ToolTip = "Kliknij, aby zmienić nazwę";
        pencil.SetResourceReference(TextBlock.FontFamilyProperty, "Icons");
        pencil.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        DockPanel.SetDock(pencil, Dock.Right);
        view.Children.Add(pencil);
        view.Children.Add(label);
        Children.Add(view);
        MouseEnter += (_, _) => pencil.Opacity = 1;
        MouseLeave += (_, _) => pencil.Opacity = 0;
        PreviewMouseLeftButtonDown += (_, _) => pressed = this;
        // Po przeciągnięciu wiersza puszczenie myszy tu nie dociera, więc nazwa się wtedy nie otwiera.
        MouseLeftButtonUp += (_, _) => { if (pressed == this && box is null) Dispatcher.BeginInvoke(Edit, DispatcherPriority.Input); pressed = null; };
        Unloaded += (_, _) => Close(true);
        DataContextChanged += (_, _) => Close(true);
    }

    public void Edit()
    {
        if (box is not null || DataContext is not Purchase p) return;
        Finish(true);
        editing = this;
        // Ujemny margines sprawia, że tekst zostaje w tym samym miejscu, a wiersz nie skacze.
        box = new TextBox { Tag = p.DisplayName, Padding = new Thickness(3, 1, 3, 1), Margin = new Thickness(-6, -2, 0, -2), MinHeight = 0, FontFamily = label.FontFamily, FontSize = label.FontSize, FontWeight = label.FontWeight };
        AutomationProperties.SetName(box, "Zmiana nazwy");
        box.SetBinding(TextBox.TextProperty, new Binding(nameof(Purchase.Name)) { Source = p, UpdateSourceTrigger = UpdateSourceTrigger.Explicit });
        // Nazwa wzięta z tytułu ogłoszenia też jest do poprawienia, a nie do wpisania od zera.
        if (string.IsNullOrWhiteSpace(p.Name) && !string.IsNullOrWhiteSpace(p.Card?.Title)) box.Text = p.Card.Title;
        before = box.Text;
        box.DataContext = null; // dopóki trwa pisanie, Ctrl+Z cofa litery
        box.LostFocus += (_, _) => Close(true);
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Finish(true); } };
        box.HorizontalAlignment = HorizontalAlignment.Left;
        box.Width = Math.Clamp((Parent as FrameworkElement)?.ActualWidth ?? 0, 120, 520);
        HorizontalAlignment = HorizontalAlignment.Stretch;
        view.Visibility = Visibility.Collapsed;
        Children.Add(box);
        UpdateLayout();
        box.Focus();
        box.SelectAll();
    }

    /// <summary>Kończy pisanie nazwy, gdziekolwiek trwa. Zwraca false, gdy nic nie było otwarte.</summary>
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
        view.Visibility = Visibility.Visible;
        HorizontalAlignment = HorizontalAlignment.Left;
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
        ToolTip = "Kliknij, aby zmienić grupę";
        SetResourceReference(BackgroundProperty, "Bg");
        BorderBrush = System.Windows.Media.Brushes.Transparent;
        Child = new DockPanel { Children = { badge, text } };
        MouseEnter += (_, _) => SetResourceReference(BorderBrushProperty, "Accent");
        MouseLeave += (_, _) => BorderBrush = System.Windows.Media.Brushes.Transparent;
        PreviewMouseLeftButtonDown += (_, _) => pressed = this;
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
        AutomationProperties.SetName(this, "Grupa: " + text.Text);
    }
}

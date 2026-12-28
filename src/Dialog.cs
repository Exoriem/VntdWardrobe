using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace VntdWardrobe;

/// <summary>Własne okno dialogowe w kolorach motywu zamiast systemowego MessageBox.</summary>
public class Dialog : Window
{
    readonly TextBox? input;
    readonly StackPanel body;
    bool pickedOther;

    Dialog(Window? owner, string title, string text, string ok, string? cancel, bool withInput, string? line = null, string? other = null)
    {
        Title = title;
        Width = (withInput ? 640 : 480) + 48;
        static object Res(string key) => Application.Current.Resources[key];

        var p = new StackPanel { Margin = new Thickness(28, 26, 28, 24) };
        p.Children.Add(new TextBlock { Text = title, Style = (Style)Res("H1"), FontSize = 20, TextWrapping = TextWrapping.Wrap });
        if (text.Length > 0) p.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 22, Margin = new Thickness(0, 10, 0, 0) });
        body = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        p.Children.Add(body);
        if (withInput)
        {
            input = line is not null ? new TextBox { Text = line } : new TextBox { Style = (Style)Res("Area"), Height = 230 };
            input.Margin = new Thickness(0, 16, 0, 0);
            p.Children.Add(input);
            Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 24, 0, 0) };
        if (cancel is not null) row.Children.Add(new Button { Content = cancel, IsCancel = true, Style = (Style)Res("Ghost"), Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 8, 0) });
        if (other is not null)
        {
            var o = new Button { Content = other, Margin = new Thickness(0, 0, 8, 0) };
            o.Click += (_, _) => { pickedOther = true; DialogResult = true; };
            row.Children.Add(o);
        }
        var b = new Button { Content = ok, MinWidth = 76, IsDefault = !withInput || line is not null, IsCancel = cancel is null, Style = (Style)Res("Primary") };
        if (ok.StartsWith(T("Usuń"))) { b.Background = (Brush)Res("DangerSoft"); b.Foreground = b.BorderBrush = (Brush)Res("Danger"); b.Tag = Res("Hover"); }
        b.Click += (_, _) => DialogResult = true;
        row.Children.Add(b);
        p.Children.Add(row);
        Dress(this, owner, p);
    }

    /// <summary>Zaokrąglone okno z cieniem. Okno pod spodem przygasa, dopóki to jest otwarte.</summary>
    public static void Dress(Window w, Window? owner, UIElement content)
    {
        w.WindowStyle = WindowStyle.None;
        w.AllowsTransparency = true;
        w.Background = Brushes.Transparent;
        w.FontFamily = new FontFamily("Segoe UI");
        w.FontSize = 14;
        w.UseLayoutRounding = true;
        w.ResizeMode = ResizeMode.NoResize;
        w.SizeToContent = SizeToContent.Height;
        w.ShowInTaskbar = owner is null;
        if (owner is { IsLoaded: true }) { w.Owner = owner; w.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        static Brush Color(string key) => (Brush)Application.Current.Resources[key];
        var frame = new Grid { Margin = new Thickness(24, 18, 24, 30) };
        frame.Children.Add(new Border { CornerRadius = new CornerRadius(14), Background = Color("Panel"), Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Direction = 270, Opacity = 0.45 } });
        frame.Children.Add(new Border { CornerRadius = new CornerRadius(14), Background = Color("Panel"), BorderBrush = Color("Line"), BorderThickness = new Thickness(1), Child = content });
        w.Content = frame;
        w.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) w.DragMove(); };
        w.Loaded += (_, _) =>
        {
            Motion.Enter(frame, 14);
            if (w.Owner?.Content is UIElement under) under.Opacity = 0.45;
        };
        w.Closed += (_, _) => { if (w.Owner?.Content is UIElement under) under.Opacity = 1; };
    }

    /// <summary>Lista skrótów z narysowanymi klawiszami.</summary>
    public static void Keys(Window owner, string title, params (string Keys, string What)[] rows)
    {
        var d = new Dialog(owner, title, "", "OK", null, false);
        foreach (var (keys, what) in rows)
        {
            var caps = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            foreach (var k in keys.Split(' '))
            {
                var cap = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1, 1, 1, 2), Padding = new Thickness(9, 3, 9, 4), MinWidth = 30, Margin = new Thickness(5, 0, 0, 0),
                    Child = new TextBlock { Text = k, FontSize = 12.5, TextAlignment = TextAlignment.Center } };
                cap.SetResourceReference(Border.BackgroundProperty, "Field");
                cap.SetResourceReference(Border.BorderBrushProperty, "Line");
                caps.Children.Add(cap);
            }
            var row = new DockPanel { Margin = new Thickness(0, 9, 0, 0) };
            DockPanel.SetDock(caps, Dock.Right);
            row.Children.Add(caps);
            row.Children.Add(new TextBlock { Text = what, VerticalAlignment = VerticalAlignment.Center });
            d.body.Children.Add(row);
        }
        d.ShowDialog();
    }

    public static bool Show(Window? owner, string title, string text, string ok, string? cancel) =>
        new Dialog(owner, title, text, ok, cancel, false).ShowDialog() == true;

    /// <summary>Wybór z dwóch działań: true to pierwsze, false drugie, null to rezygnacja.</summary>
    public static bool? Choose(Window owner, string title, string text, string first, string second)
    {
        var d = new Dialog(owner, title, text, first, T("Anuluj"), false, null, second);
        return d.ShowDialog() == true ? !d.pickedOther : null;
    }

    /// <param name="line">Tekst początkowy jednej linijki. Bez niego okno ma duże pole na dłuższy tekst.</param>
    public static string? Ask(Window owner, string title, string text, string ok, string? line = null)
    {
        var d = new Dialog(owner, title, text, ok, T("Anuluj"), true, line);
        return d.ShowDialog() == true ? d.input!.Text : null;
    }
}

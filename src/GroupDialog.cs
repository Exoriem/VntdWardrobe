using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace VntdWardrobe;

/// <summary>Okno grupy: nazwa, ikonka i kolor z podglądem na żywo.</summary>
public class GroupDialog : Window
{
    public record Result(string Name, string Icon, int Color);

    readonly TextBox name = new() { FontSize = 16, VerticalContentAlignment = VerticalAlignment.Center, Tag = T("Nazwa, np. Buty") };
    readonly Border preview = new() { Width = 62, Height = 62, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 16, 0) };
    readonly WrapPanel icons = new() { Margin = new Thickness(0, 0, -6, 0) }, colors = new() { Margin = new Thickness(0, 0, -6, 0) };
    readonly TextBlock note = new() { Style = (Style)Application.Current.Resources["Note"], Margin = new Thickness(0, 6, 0, 0) };
    readonly Button ok;
    readonly string? editing;
    readonly Func<string, bool> exists;
    string icon;
    int color;
    bool picked;

    GroupDialog(Window owner, string? editing, Func<string, bool> exists)
    {
        (this.editing, this.exists) = (editing, exists);
        Title = editing is null ? T("Nowa grupa") : T("Edytuj grupę");
        Width = 566 + 48;
        icon = editing is null ? GroupIcons.Letter : GroupIcons.Of(editing);
        color = GroupColors.Index(editing ?? "");
        name.Text = editing ?? "";
        AutomationProperties.SetName(name, T("Nazwa grupy"));

        static object Res(string key) => Application.Current.Resources[key];
        static TextBlock Label(string text) => new() { Text = text, Style = (Style)Res("Label"), Margin = new Thickness(0, 18, 0, 8) };
        var head = new DockPanel { Margin = new Thickness(0, 18, 0, 0) };
        DockPanel.SetDock(preview, Dock.Left);
        head.Children.Add(preview);
        head.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, note } });

        ok = new Button { Content = editing is null ? T("Utwórz grupę") : T("Zapisz"), IsDefault = true, Padding = new Thickness(18, 8, 18, 8), Style = (Style)Res("Primary") };
        ok.Click += (_, _) => DialogResult = true;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        row.Children.Add(new Button { Content = T("Anuluj"), IsCancel = true, Style = (Style)Res("Ghost"), Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 8, 0) });
        row.Children.Add(ok);

        name.TextChanged += (_, _) =>
        {
            // Ikonka idzie za nazwą, dopóki nie zostanie wybrana ręcznie.
            if (!picked && GroupIcons.Guess(name.Text) is var g && (g != GroupIcons.Letter || editing is null)) icon = g;
            Draw();
        };
        Draw();
        Dialog.Dress(this, owner, new StackPanel
        {
            Margin = new Thickness(28, 26, 28, 24),
            Children = { new TextBlock { Text = Title, Style = (Style)Res("H1"), FontSize = 20 }, head, Label(T("Ikonka")), icons, Label(T("Kolor")), colors, row },
        });
        Loaded += (_, _) => { name.Focus(); name.SelectAll(); };
    }

    void Draw()
    {
        var text = name.Text.Trim();
        Paint.SetSolid(preview, "G" + color);
        preview.Child = Look.Picture(icon, text, "Bg");
        icons.Children.Clear();
        foreach (var i in GroupIcons.Names)
        {
            var b = Look.Icon(i, i == icon, "G" + color, text, 45);
            b.Click += (_, _) => { (icon, picked) = (i, true); Draw(); };
            icons.Children.Add(b);
        }
        colors.Children.Clear();
        for (var n = 0; n < GroupColors.Names.Length; n++)
        {
            var c = n;
            var b = Look.Swatch(c, c == color, 45);
            b.Click += (_, _) => { color = c; Draw(); };
            colors.Children.Add(b);
        }
        var taken = text.Length > 0 && !text.Equals(editing, StringComparison.CurrentCultureIgnoreCase) && exists(text);
        note.Text = taken ? editing is null ? T("Taka grupa już jest.") : T("Taka grupa już jest, więc obie się połączą.") : picked ? T("Ikonka wybrana ręcznie.") : T("Ikonka dobiera się po nazwie. Możesz też wybrać własną.");
        note.SetResourceReference(TextBlock.ForegroundProperty, taken ? "Warn" : "Muted");
        ok.IsEnabled = text.Length > 0 && !(taken && editing is null);
    }

    /// <param name="editing">Nazwa zmienianej grupy albo null dla nowej.</param>
    public static Result? Ask(Window owner, string? editing, Func<string, bool> exists)
    {
        var d = new GroupDialog(owner, editing, exists);
        return d.ShowDialog() == true ? new Result(d.name.Text.Trim(), d.icon, d.color) : null;
    }
}

using System.Windows;

namespace VntdWardrobe;

public partial class AboutWindow : Window
{
    public AboutWindow(Window owner)
    {
        InitializeComponent();
        Content = null;
        Dialog.Dress(this, owner, Page);
        VersionText.Text = F($"Wersja {typeof(AboutWindow).Assembly.GetName().Version!.ToString(3)}");
        Logo.Source = MainWindow.AppIcon(256);
    }

    void GitHub_Click(object s, RoutedEventArgs e) => MainWindow.Open("https://github.com/Exoriem");
}

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace VntdWardrobe;

public partial class App : Application
{
    /// <summary>Kółko myszy nad zamkniętą listą wyboru przewija stronę, zamiast po cichu zmieniać np. status.</summary>
    public static void KeepWheelOffLists()
    {
        EventManager.RegisterClassHandler(typeof(ComboBox), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler((s, e) =>
        {
            if (s is ComboBox { IsDropDownOpen: false } box) PassWheel(box, e);
        }));
        // Lista bez własnego przewijania (przyciski statusu, motywy) też zatrzymywałaby kółko.
        EventManager.RegisterClassHandler(typeof(ListBox), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler((s, e) =>
        {
            if (s is ListBox list && ScrollViewer.GetVerticalScrollBarVisibility(list) == ScrollBarVisibility.Disabled) PassWheel(list, e);
        }));
    }

    /// <summary>Kliknięcie poza polem tekstowym zabiera z niego kursor. WPF sam tego nie robi, gdy kliknięte miejsce nie przyjmuje klawiatury.</summary>
    public static void LeaveFieldsOnClick()
    {
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler((s, e) => LeaveField((Window)s, e.OriginalSource as DependencyObject)));
    }

    public static void LeaveField(Window window, DependencyObject? clicked)
    {
        if (Keyboard.FocusedElement is not TextBox box || Window.GetWindow(box) != window) return;
        for (var o = clicked; o is not null; o = o is Visual ? VisualTreeHelper.GetParent(o) ?? LogicalTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o))
            if (o == box || o == box.TemplatedParent) return;
        Leave(window);
    }

    /// <summary>Oddaje klawiaturę oknu, więc skróty takie jak Ctrl+Z i Esc dalej działają.</summary>
    public static void Leave(Window window)
    {
        // Okno pamięta ostatnie pole i oddałoby mu fokus, więc najpierw musi je zapomnieć.
        FocusManager.SetFocusedElement(window, null);
        FocusManager.SetFocusedElement(window, window);
        Keyboard.Focus(window);
    }

    static void PassWheel(UIElement from, MouseWheelEventArgs e)
    {
        e.Handled = true;
        (VisualTreeHelper.GetParent(from) as UIElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = from });
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        KeepWheelOffLists();
        LeaveFieldsOnClick();
        DispatcherUnhandledException += (_, a) =>
        {
            a.Handled = true;
            Dialog.Show(MainWindow, T("Coś poszło nie tak"), a.Exception.Message + (Log(a.Exception) ? F($"\n\nSzczegóły są w pliku {T("bledy.txt")} w folderze z danymi.") : ""), "OK", null);
        };
        try
        {
            var storage = new Storage();
            root = storage.Root;
            if (!OneCopy.Take(root, () => Dispatcher.BeginInvoke(ShowWindow))) { Shutdown(); return; }
            (MainWindow = new MainWindow(storage)).Show();
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(T("Nie można otworzyć folderu z danymi: ") + x.Message, "Vntd Wardrobe");
            Shutdown();
        }
    }

    string root = "";

    void ShowWindow()
    {
        if (MainWindow is not { } w) return;
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }

    /// <summary>Zapisuje błąd do pliku, żeby dało się potem znaleźć przyczynę.</summary>
    bool Log(Exception x)
    {
        try
        {
            var file = Path.Combine(root, T("bledy.txt"));
            if (File.Exists(file) && new FileInfo(file).Length > 500_000) File.Delete(file);
            File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}, wersja {GetType().Assembly.GetName().Version?.ToString(3)}\n{x}\n\n");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

using System.IO;
using System.Windows;

namespace VntdWardrobe;

/// <summary>Zmiana języka bez zamykania programu: nowe okno w nowym języku zajmuje miejsce starego.</summary>
public partial class MainWindow
{
    /// <summary>To okno zostało już zastąpione, więc nic nie zapisuje i tylko się zamyka.</summary>
    bool replaced;

    void ChangeLanguage(string code)
    {
        if (code == settings.UiLanguage || replaced) return;
        if (generating is not null || fileBusy || Photos.Busy)
        {
            SettingsPage.ShowLanguage();
            Say(T("Język zmienisz, gdy skończy się generowanie albo wczytywanie zdjęć"));
            return;
        }
        SettingsPage.Save();
        var before = settings.UiLanguage;
        try
        {
            if (!SaveAll()) { SettingsPage.ShowLanguage(); return; }
            settings.UiLanguage = code;
            storage.SaveSettings(settings); // nowe okno czyta je z dysku
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        {
            settings.UiLanguage = before;
            SettingsPage.ShowLanguage();
            Say(T("Nie udało się zapisać ustawień: ") + x.Message);
            return;
        }

        var place = RestoreBounds;
        var next = new MainWindow(storage)
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = place.Left, Top = place.Top, Width = place.Width, Height = place.Height,
            WindowState = WindowState, cloudRun = cloudRun, cloudAt = cloudAt,
        };
        next.ShowCloud();
        next.StockPage.UseDraft(StockPage.Draft.Item, StockPage.Draft.Card);
        next.Settings_Click(next, new RoutedEventArgs());
        replaced = true;
        foreach (var timer in (System.Windows.Threading.DispatcherTimer[])[saveTimer, toastTimer, progressTimer, cloudTimer]) timer.Stop();
        SettingsPage.Release();
        Application.Current.MainWindow = next;
        next.Show();
        Close();
    }
}

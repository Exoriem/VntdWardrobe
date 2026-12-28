using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace VntdWardrobe;

/// <summary>Automatyczna kopia w chmurze: kiedy ją robić, co pokazać i jak przywrócić.</summary>
public partial class MainWindow
{
    static readonly TimeSpan Soon = TimeSpan.FromSeconds(15), Retry = TimeSpan.FromMinutes(3);

    readonly DispatcherTimer cloudTimer = new() { Interval = Soon };
    /// <summary>Ostatni zapis do chmury. Kolejne czekają na poprzedni.</summary>
    Task cloudRun = Task.CompletedTask;
    /// <summary>Są zmiany, których nie ma jeszcze w kopii.</summary>
    bool cloudWaiting;
    bool cloudLeaving, cloudLetGo;
    DateTime? cloudAt;
    string? cloudError;

    bool CloudIsOn => !replaced && settings.CloudName.Length > 0;

    void InitCloud()
    {
        cloudTimer.Tick += (_, _) => { if (!fileBusy) _ = CloudNow(); };
        // Zamykanie Windows nie może czekać na chmurę. Kopia zrobi się przy następnym uruchomieniu.
        SessionEndingCancelEventHandler leaving = (_, _) => cloudLetGo = true;
        Application.Current.SessionEnding += leaving;
        Closed += (_, _) => Application.Current.SessionEnding -= leaving;
        SettingsPage.CloudOn += TurnCloudOn;
        SettingsPage.CloudOff += () => { settings.CloudName = settings.CloudRoot = ""; cloudTimer.Stop(); (cloudWaiting, cloudAt, cloudError) = (false, null, null); SettingsPage.Save(); ShowCloud(); LookForClouds(); Say(T("Kopia w chmurze wyłączona. Zapisane kopie zostają na dysku.")); };
        SettingsPage.CloudNow += async () => { await CloudNow(); if (cloudError is null) Say(F($"Kopia jest na dysku: {T(settings.CloudName)}")); };
        SettingsPage.CloudLoad += ChooseCopy;
        SettingsPage.IsVisibleChanged += (_, _) => { if (SettingsPage.IsVisible) LookForClouds(); };
        ShowCloud();
        CloudSoon();
    }

    async void LookForClouds() { if (!CloudIsOn) SettingsPage.ShowPlaces(await Task.Run(Cloud.Places)); }

    /// <summary>Coś się zmieniło, więc za chwilę powstanie kopia.</summary>
    void CloudSoon()
    {
        if (!CloudIsOn || cloudWaiting) return;
        cloudWaiting = true;
        cloudTimer.Interval = Soon;
        cloudTimer.Start();
    }

    Task CloudNow() => cloudRun = CloudAfter(cloudRun);

    async Task CloudAfter(Task before)
    {
        await before;
        await Photos.Idle();
        if (!CloudIsOn) return;
        cloudTimer.Stop();
        Flush();
        cloudWaiting = false;
        var (name, root, look) = (settings.CloudName, settings.CloudRoot, settings.Look());
        string? error = null;
        try { await Task.Run(() => Cloud.Save(storage, Cloud.Folder(name, root), look, Environment.MachineName, DateTime.Now)); }
        catch (Exception x) { error = x.Message; } // zapis w tle nigdy nie może zatrzymać programu ani następnych kopii
        if (!CloudIsOn) return; // wyłączona w trakcie
        if (error is null) cloudAt = DateTime.Now;
        else
        {
            if (cloudError is null) Say(T("Kopia w chmurze się nie udała. ") + error); // tylko raz, a potem próbuje po cichu
            cloudWaiting = true;
            cloudTimer.Interval = Retry;
            cloudTimer.Start();
        }
        cloudError = error;
        ShowCloud();
    }

    void ShowCloud()
    {
        var text = !CloudIsOn ? T("Wyłączona")
            : cloudError is not null ? F($"{T(settings.CloudName)}: nie udało się. {cloudError}")
            : cloudAt is { } at ? F($"{T(settings.CloudName)}: ostatnia kopia {When(at)}")
            : F($"{T(settings.CloudName)}: pierwsza kopia za chwilę");
        SettingsPage.ShowCloud(text, !CloudIsOn ? "Muted" : cloudError is null ? "Good" : "Danger");
        CloudButton.Visibility = CloudIsOn ? Visibility.Visible : Visibility.Collapsed;
        CloudButton.ToolTip = text;
        CloudButton.SetResourceReference(ForegroundProperty, cloudError is null ? "Muted" : "Danger");
    }

    static string When(DateTime t) => t.Date == DateTime.Today ? F($"dziś o {t:HH:mm}") : t.Date == DateTime.Today.AddDays(-1) ? F($"wczoraj o {t:HH:mm}") : F($"{t:dd.MM.yyyy} o {t:HH:mm}");

    void CloudButton_Click(object s, RoutedEventArgs e)
    {
        CommitField();
        Settings_Click(s, e);
        SettingsPage.ShowData();
    }

    async void TurnCloudOn(CloudPlace? place)
    {
        if (place is null)
        {
            var d = new Microsoft.Win32.OpenFolderDialog { Title = T("Folder, który sam wysyła się do chmury") };
            if (d.ShowDialog(this) != true) return;
            place = new(d.FolderName, d.FolderName);
        }
        (settings.CloudName, settings.CloudRoot, cloudAt, cloudError) = (place.Name, place.Folder, null, null);
        SettingsPage.Save();
        ShowCloud();
        // Nowy komputer: kopia już czeka w chmurze.
        if (purchases.Count == 0 && (await Task.Run(() => Copies(place.Name, place.Folder))).FirstOrDefault() is { } last
            && Dialog.Show(this, T("Znaleziono kopię"), F($"W chmurze są dane zapisane {When(last.At)} ({last.Computer}). Wczytać je?"), T("Wczytaj"), T("Nie teraz"))) { await LoadCopy(last, false); return; }
        await CloudNow();
        if (cloudError is null) Say(T("Kopia w chmurze włączona"));
    }

    static List<CloudCopy> Copies(string name, string root)
    {
        try { return Cloud.Copies(Cloud.Folder(name, root)); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return []; }
    }

    async void ChooseCopy(FrameworkElement button)
    {
        if (generating is not null) { Dialog.Show(this, T("Trwa generowanie"), T("Poczekaj na koniec albo je przerwij, a potem przywróć kopię."), "OK", null); return; }
        var (name, root) = (settings.CloudName, settings.CloudRoot);
        var copies = await Task.Run(() => Copies(name, root));
        if (copies.Count == 0) { Say(T("Nie ma jeszcze żadnej kopii w chmurze")); return; }
        var many = copies.Select(c => c.Computer).Distinct().Count() > 1;
        RowMenu.Open(button, m =>
        {
            foreach (var c in copies.Take(20))
                m.Add(When(c.At) + (many ? $" ({c.Computer})" : ""), "\uE81C", async (_, _) => { if (AskHow() is { } add) await LoadCopy(c, !add); });
        });
    }

    async Task LoadCopy(CloudCopy copy, bool replace)
    {
        var file = Path.Combine(storage.Root, $"z-chmury-{Guid.NewGuid():N}.zip");
        var missing = 0;
        try
        {
            Say(T("Pobieram kopię z chmury"));
            if (!await FileWork(() => missing = Cloud.Fetch(copy.File, file), T("Nie udało się pobrać kopii")) || !await LoadFrom(file, replace)) return;
        }
        finally { try { File.Delete(file); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { } }
        Dialog.Show(this, T("Wczytano"), F($"Przedmioty w programie: {purchases.Count}.") + (missing > 0 ? F($"\n\nBrakuje zdjęć: {missing}. Program dysku mógł ich jeszcze nie pobrać, więc spróbuj ponownie za jakiś czas.") : ""), "OK", null);
    }

    /// <summary>Przed zamknięciem dokańcza kopię, ale nie dłużej niż kilkanaście sekund.</summary>
    bool CloudHoldsClosing()
    {
        if (cloudLetGo || !CloudIsOn || (!cloudWaiting && cloudRun.IsCompleted)) return false;
        if (!cloudLeaving) Finish();
        return true;

        async void Finish()
        {
            cloudLeaving = true;
            Say(T("Zapisuję kopię w chmurze i zaraz zamknę program"));
            await Task.WhenAny(cloudWaiting ? CloudNow() : cloudRun, Task.Delay(12000));
            (cloudLetGo, cloudLeaving) = (true, false);
            Close();
            cloudLetGo = false; // gdyby zamknięcie jednak zostało przerwane
        }
    }
}

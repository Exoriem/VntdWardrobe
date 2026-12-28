using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace VntdWardrobe;

public partial class MainWindow : Window
{
    readonly Storage storage;
    readonly AppSettings settings;
    readonly ObservableCollection<Listing> all;
    readonly ObservableCollection<Purchase> purchases;
    readonly Ledger ledger;
    readonly History history;
    readonly HashSet<Observable> dirty = [];
    /// <summary>Przedmiot, którego karta jest otwarta.</summary>
    Purchase? card;
    bool fileBusy;
    readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromSeconds(4) };

    Listing? current;
    Listing? generating;
    CancellationTokenSource? cts;
    readonly DispatcherTimer progressTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Stopwatch elapsed = new();
    string progressStatus = "";
    Listing? noticeFor;
    Point dragStart;

    public MainWindow(Storage storage)
    {
        this.storage = storage;
        settings = storage.LoadSettings();
        if (settings.UiLanguage.Length == 0) settings.UiLanguage = Lang.Detect(System.Globalization.CultureInfo.CurrentUICulture);
        Lang.Use(settings.UiLanguage);
        Cover.Storage = storage;
        Theme.Apply(settings.Theme);
        GroupColors.Chosen = settings.GroupColors ??= [];
        GroupIcons.Chosen = settings.GroupIcons ??= [];
        GroupOrder.Chosen = settings.GroupOrder ??= [];
        settings.Groups ??= [];
        all = new ObservableCollection<Listing>(storage.LoadListings());
        purchases = new ObservableCollection<Purchase>(storage.LoadPurchases());
        ledger = new Ledger(purchases, all, settings);
        var unsaved = Cards.Prepare(purchases, all, storage);
        Purchase.StaleDays = settings.StaleDays;
        storage.EmptyBin();
        history = new History(purchases, all, settings, storage, ledger)
        {
            Later = work => Dispatcher.BeginInvoke(work, DispatcherPriority.Background), Save = MarkDirty,
            Stepped = () => { if (UndoLink.IsVisible && history!.Last != toastStep) UndoLink.Visibility = Visibility.Collapsed; },
        };
        InitializeComponent();
        Lift.Layer = DragLayer;
        // Pasek okna obsługuje system, więc jego kliknięcie trzeba złapać osobno (0xA1 to WM_NCLBUTTONDOWN).
        SourceInitialized += (_, _) => System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle)?.AddHook((nint _, int msg, nint _, nint _, ref bool _) =>
        {
            if (msg == 0xA1) App.LeaveField(this, null);
            return 0;
        });
        Logo.Source = AppIcon(32);
        StateChanged += (_, _) =>
        {
            // Zmaksymalizowane okno bez systemowej ramki wystaje poza ekran o jej grubość.
            Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : default;
            MaxButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        };

        foreach (var l in all) Track(l);
        foreach (var p in purchases) Track(p);
        foreach (var x in unsaved) MarkDirty(x);
        SettingsPage.Init(settings, storage);
        SettingsPage.Closed += () => ShowMain();
        SettingsPage.LanguagePicked += code => Dispatcher.BeginInvoke(() => ChangeLanguage(code)); // lista musi się najpierw zamknąć
        StockPage.LookChanged += () => { history.TouchLook(); CloudSoon(); };
        purchases.CollectionChanged += (_, _) => CloudSoon();
        ShowPin();
        InitCloud();
        StockPage.DraftReplaced += (old, fresh) =>
        {
            if (!all.Contains(old)) history.Forget(old);
            history.Watch(fresh);
            fresh.Photos.CollectionChanged += (_, _) => history.Touch(fresh);
        };
        StockPage.Done += SayUndoable;
        StockPage.Init(settings, storage, purchases, Groups);
        NewGroupButton.Click += (_, _) => { if (InSettings || card is not null) CloseCard(); StockPage.NewGroup(); };
        Groups.PreviewMouseLeftButtonUp += (_, _) => { if (InSettings || card is not null) CloseCard(); };
        StockPage.Added += (p, l) =>
        {
            Track(p);
            MarkDirty(p);
            if (!all.Contains(l)) { Track(l); all.Add(l); }
            history.Added(p, l);
            MarkDirty(l);
        };
        StockPage.Opened += OpenCard;
        StockPage.DeleteAsked += DeletePurchases;
        StockPage.PhotosAsked += p => { if (PickFiles() is { } f) Import(f, p.Card!); };
        PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.XButton1 && card is not null) { e.Handled = true; CloseCard(); } };
        StockPage.Said += Say;
        StockPage.MenuOpened += (m, p) =>
        {
            if (p.Card is not { } l) return;
            if (p.Status == Purchase.InStock) m.Add(T("Wystaw na Vinted"), "\uE8A7", (_, _) => Publish(l));
            m.Add(T("Kopiuj całe ogłoszenie"), "\uE8C8", (_, _) => CopyAll(l));
            m.Add(T("Folder ze zdjęciami"), "\uE8B9", (_, _) => OpenFolder(l));
        };
        SettingsPage.SaveFile += () => SaveFile_Click(this, new RoutedEventArgs());
        SettingsPage.LoadFile += () => LoadFile_Click(this, new RoutedEventArgs());

        progressTimer.Tick += (_, _) => UpdateProgressText();
        saveTimer.Tick += (_, _) => Flush();
        toastTimer.Tick += (_, _) => { toastTimer.Stop(); Snack.Visibility = Visibility.Collapsed; };
        Closing += (_, e) =>
        {
            if (replaced) return;
            if (fileBusy) { e.Cancel = true; return; }
            if (Photos.Busy)
            {
                e.Cancel = true;
                Say(T("Kończę wczytywać zdjęcia i zaraz zamknę program"));
                Photos.Idle().ContinueWith(_ => Dispatcher.BeginInvoke(Close));
                return;
            }
            if (generating is not null && !Dialog.Show(this, T("Trwa generowanie"), T("Zamknięcie programu przerwie tworzenie ogłoszenia."), T("Zamknij"), T("Zostań"))) { e.Cancel = true; return; }
            cts?.Cancel();
            CommitField();
            Flush();
            if (CloudHoldsClosing()) { e.Cancel = true; return; }
            StockPage.DropDraft();
            storage.EmptyBin();
            SettingsPage.Save();
        };
        AllowDrop = true;
        DragEnter += Files_DragOver;
        DragOver += Files_DragOver;
        DragLeave += (_, _) => DropHint.Visibility = Visibility.Collapsed;
        Drop += Files_Drop;
        PreviewKeyDown += Keys;

        ShowMain();
        history.Settle();
    }

    // ---------- Zapisywanie zmian ----------

    void Track(Listing l)
    {
        ledger.Watch(l);
        history.Watch(l);
        l.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(Listing.Owner) or nameof(Listing.DisplayTitle) or nameof(Listing.DisplayPrice)) return;
            MarkDirty(l);
            if (l == current && e.PropertyName == nameof(Listing.Price)) ShowDealSum();
            if (l == current && e.PropertyName == nameof(Listing.Valuation)) ShowValuation();
            if (l == current && e.PropertyName is nameof(Listing.Missing) or nameof(Listing.PhotoTips)) ShowTips();
        };
        l.Photos.CollectionChanged += (_, _) => { MarkDirty(l); if (l == current) ShowHero(); };
    }

    void Track(Purchase p)
    {
        ledger.Watch(p);
        history.Watch(p);
        p.PropertyChanged += (_, e) =>
        {
            // Pola wyliczane nie trafiają do pliku, więc nie wymagają zapisu.
            if (e.PropertyName is nameof(Purchase.Result) or nameof(Purchase.ResultNote) or nameof(Purchase.Tone) or nameof(Purchase.Meta)
                or nameof(Purchase.IsSold) or nameof(Purchase.Profit) or nameof(Purchase.DisplayName) or nameof(Purchase.Card)) { if (p == current?.Owner) ShowDealSum(); return; }
            MarkDirty(p);
            if (e.PropertyName == nameof(Purchase.ListingId)) ShowDeal();
            if (e.PropertyName == nameof(Purchase.Group) && p == current?.Owner) ShowDealSum();
            StockPage.TotalsLater();
        };
    }

    void MarkDirty(Observable l)
    {
        CloudSoon();
        dirty.Add(l);
        history.Touch(l);
        // Zmiana nazwy całej grupy to nie edycja jej przedmiotów.
        if (!StockPage.Regrouping && (l as Purchase ?? ((l as Listing)?.Owner)) is { } p) { p.Edited = DateTime.Now; dirty.Add(p); }
        saveTimer.Stop();
        saveTimer.Start();
    }

    void Flush()
    {
        saveTimer.Stop();
        // Usunięte rzeczy nie mogą wrócić na dysk przez spóźniony zapis.
        dirty.RemoveWhere(x => x is Purchase p ? !purchases.Contains(p) : !all.Contains((Listing)x));
        foreach (var l in dirty.ToList())
        {
            try { if (l is Purchase p) storage.Save(p); else storage.Save((Listing)l); dirty.Remove(l); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say(T("Nie udało się zapisać: ") + e.Message); saveTimer.Start(); }
        }
    }

    void Select(Listing? l)
    {
        current = l;
        Editor.DataContext = l;
        ShowHero();
        ShowValuation();
        ShowTips();
        ShowDeal();
        UpdateGenerating();
        Notice.Visibility = l is not null && noticeFor == l ? Visibility.Visible : Visibility.Collapsed;
        ShowMain();
    }

    void ShowMain()
    {
        SettingsPage.Save();
        SettingsPage.Visibility = Visibility.Collapsed;
        Editor.Visibility = card is null ? Visibility.Collapsed : Visibility.Visible;
        if (card is null && (StockPage.Visibility != Visibility.Visible || Purchase.StaleDays != settings.StaleDays))
        {
            // Liczba dni leżenia zmienia się tylko z nowym dniem albo ustawieniem.
            if (Purchase.StaleDays != settings.StaleDays || counted != DateTime.Today)
            {
                Purchase.StaleDays = settings.StaleDays;
                counted = DateTime.Today;
                foreach (var p in purchases) p.Recalc();
            }
            StockPage.Refresh(true);
        }
        StockPage.Visibility = card is null ? Visibility.Visible : Visibility.Collapsed;
        EnterPage(card is null ? StockPage : Editor, card);
    }

    DateTime counted = DateTime.Today;
    (UIElement? Page, object? Item) shown;

    void EnterPage(UIElement page, object? item)
    {
        if (shown == (page, item)) return;
        shown = (page, item);
        Motion.Enter(page);
    }

    void Minimize_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximize_Click(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    void Pin_Click(object s, RoutedEventArgs e)
    {
        settings.OnTop = !settings.OnTop;
        ShowPin();
        SettingsPage.Save();
        Say(settings.OnTop ? T("Program zostaje na wierzchu innych okien") : T("Program nie jest już na wierzchu"));
    }

    void ShowPin()
    {
        Topmost = settings.OnTop;
        PinButton.Content = settings.OnTop ? "\uE840" : "\uE718";
        PinButton.ToolTip = settings.OnTop ? T("Odepnij okno") : T("Trzymaj okno zawsze na wierzchu");
        PinButton.SetResourceReference(ForegroundProperty, settings.OnTop ? "Accent" : "Text");
    }

    /// <summary>Ikona programu w rozmiarze co najmniej takim, jaki jest potrzebny.</summary>
    public static System.Windows.Media.Imaging.BitmapSource AppIcon(int size)
    {
        var all = System.Windows.Media.Imaging.BitmapDecoder.Create(new Uri("pack://application:,,,/app.ico"), System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad)
            .Frames.OrderBy(f => f.PixelWidth).ToList();
        return all.FirstOrDefault(f => f.PixelWidth >= size) ?? all[^1];
    }

    // ---------- Karta przedmiotu ----------

    void OpenCard(Purchase p)
    {
        CommitField();
        card = p;
        StockPage.Mark(p);
        EditorScroll.ScrollToTop();
        PhotoScroll.ScrollToTop();
        Select(p.Card);
        ShowPlace();
    }

    void ShowPlace()
    {
        var rows = StockPage.Order;
        var at = card is null ? -1 : rows.IndexOf(card);
        CardPlace.Text = at < 0 ? "" : F($"{at + 1} z {rows.Count}");
        PrevButton.IsEnabled = at > 0;
        NextButton.IsEnabled = at >= 0 && at < rows.Count - 1;
    }

    void CloseCard() { CommitField(); card = null; Select(null); }
    void Back_Click(object s, RoutedEventArgs e) => CloseCard();
    void Prev_Click(object s, RoutedEventArgs e) => Step(-1);
    void Next_Click(object s, RoutedEventArgs e) => Step(1);

    void Step(int by)
    {
        var rows = StockPage.Order;
        var to = card is null ? -1 : rows.IndexOf(card) + by;
        if (to >= 0 && to < rows.Count) OpenCard(rows[to]);
    }

    // ---------- Menu ----------

    void MenuNewItem_Click(object s, RoutedEventArgs e)
    {
        CloseCard();
        // Menu oddaje klawiaturę dopiero po zamknięciu.
        Dispatcher.BeginInvoke(StockPage.FocusQuick, DispatcherPriority.Background);
    }
    void MenuEdit_Opened(object s, RoutedEventArgs e)
    {
        history.Commit();
        void Show(MenuItem m, string name, string? what) { m.IsEnabled = what is not null; m.Header = what is null ? name : $"{name}: {what.Replace("_", "__")}"; }
        Show(UndoItem, T("_Cofnij"), history.UndoText);
        Show(RedoItem, T("_Przywróć"), history.RedoText);
    }

    void MenuUndo_Click(object s, RoutedEventArgs e) => Undo(true);
    void MenuRedo_Click(object s, RoutedEventArgs e) => Undo(false);

    void MenuExport_Click(object s, RoutedEventArgs e) { CloseCard(); StockPage.Export(); }
    void MenuData_Click(object s, RoutedEventArgs e) => Open(storage.Root);
    void MenuExit_Click(object s, RoutedEventArgs e) => Close();
    void MenuAbout_Click(object s, RoutedEventArgs e) => new AboutWindow(this).ShowDialog();
    void MenuKeys_Click(object s, RoutedEventArgs e) => Dialog.Keys(this, T("Skróty klawiszowe"),
        ("Ctrl N", T("Nowy przedmiot")), ("Ctrl Z", T("Cofnij zmianę")), ("Ctrl Y", T("Przywróć cofniętą zmianę")), ("Ctrl F", T("Szukaj w towarze")), ("Ctrl V", T("Wklej zdjęcie")), ("Enter", T("Dodaj wpisany przedmiot")),
        (T("Ctrl klik"), T("Zaznacz kolejny przedmiot")), (T("Shift klik"), T("Zaznacz wszystkie po drodze")), ("Ctrl A", T("Zaznacz całą listę")), ("Delete", T("Usuń zaznaczone")), ("Esc", T("Wróć do listy albo odznacz")),
        ("Ctrl S", T("Zapisz do pliku")), ("Ctrl O", T("Wczytaj z pliku")), ("F1", T("Ta lista")));

    // ---------- Cofanie ----------

    void Undo(bool back)
    {
        if (fileBusy || Lift.Active) return;
        CommitField();
        string? done = null, failed = null;
        StockPage.Quietly(() =>
        {
            try { done = back ? history.Undo() : history.Redo(); }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { failed = x.Message; }
        });
        history.Settle();
        CloudSoon();
        if (generating is not null && !all.Contains(generating)) cts?.Cancel();
        if (card is { } p)
        {
            if (!purchases.Contains(p)) card = null;
            Select(card?.Card);
            ShowPlace();
        }
        if (Keyboard.FocusedElement is TextBox box) box.CaretIndex = box.Text.Length;
        Say(failed is not null ? T("Nie udało się: ") + failed : done is null ? back ? T("Nie ma już czego cofnąć") : T("Nie ma czego przywrócić") : (back ? T("Cofnięto: ") : T("Przywrócono: ")) + done);
    }

    /// <summary>Pola spoza przedmiotów, np. wyszukiwarka i ustawienia, mają zwykłe cofanie tekstu.</summary>
    bool OwnUndo(TextBox box, bool back) =>
        InSettings || (!(box.DataContext is Purchase p && purchases.Contains(p)) && !(box.DataContext is Listing l && all.Contains(l)) && (back ? box.CanUndo : box.CanRedo));

    void UndoKey(bool back)
    {
        if (Keyboard.FocusedElement is TextBox box && OwnUndo(box, back)) { if (back) box.Undo(); else box.Redo(); }
        else if (!InSettings) Undo(back);
    }

    // ---------- Koszt i zysk ----------

    void ShowDeal()
    {
        DealLinked.DataContext = CardInfo.DataContext = CardName.DataContext = StockStatus.DataContext = current?.Owner;
        CardGroup.Fill();
        CardChip.Update();
        NoPhotosCover.ShowIcon();
        ShowDealSum();
    }

    /// <summary>Zysk, a przed sprzedażą zysk, jaki da cena z ogłoszenia.</summary>
    void ShowDealSum()
    {
        if (current is not { Owner: { } p } l) return;
        CardInfoText.Text = p.Meta + (p.IsSold ? p.Days == 0 ? T(", sprzedane od razu") : F($", sprzedane po {p.Days} dn.") : $", {p.ResultNote}");
        var planned = l.Currency == p.Currency ? Amount.Parse(l.Price) - p.Paid : null;
        var sum = p.IsSold ? p.Profit : planned;
        DealSum.Text = sum is { } v ? Amount.Signed(v, p.Currency) : "";
        DealSum.SetResourceReference(TextBlock.ForegroundProperty, sum < 0 ? "Danger" : p.IsSold ? "Good" : "Text");
        DealNote.Text = p.IsSold ? p.Paid is null ? T("Popraw koszt") : p.Revenue is null ? T("Wpisz, za ile sprzedane") : ""
            : sum is not null ? T("przy tej cenie") : p.Paid is null ? T("Popraw koszt") : T("Wpisz cenę");
    }

    bool HasKey => settings.Provider == "custom" || settings.For(settings.Provider).EncryptedKey.Length > 0;

    void Settings_Click(object s, RoutedEventArgs e)
    {
        Editor.Visibility = StockPage.Visibility = Visibility.Collapsed;
        SettingsPage.Visibility = Visibility.Visible;
        if (s is Button) SettingsPage.ShowAi(); // przycisk na karcie prowadzi do klucza AI
        EnterPage(SettingsPage, null);
    }

    void Delete_Click(object s, RoutedEventArgs e) { if (card is { } p) DeletePurchases([p]); }

    void DeletePurchases(List<Purchase> gone)
    {
        var one = gone.Count == 1;
        if (!Dialog.Show(this, one ? T("Usunąć ten przedmiot?") : F($"Usunąć zaznaczone przedmioty ({gone.Count})?"),
            (one ? F($"„{gone[0].DisplayName}” zniknie z towaru i podliczeń razem z ogłoszeniem i kopiami zdjęć.") : T("Znikną z towaru i podliczeń razem z ogłoszeniami i kopiami zdjęć."))
            + T(" Cofniesz to przez Ctrl+Z, dopóki nie zamkniesz programu."), T("Usuń"), T("Anuluj"))) return;
        if (generating is not null && gone.Exists(p => p.Card == generating)) cts?.Cancel();
        history.Removing(gone);
        string? error = null;
        var done = 0;
        foreach (var p in gone)
        {
            var l = p.Card;
            try
            {
                // Najpierw karta: sam zakup dostałby nową, ale karta bez zakupu wróciłaby jako przedmiot.
                if (l is not null) storage.Trash(l);
                storage.Trash(p);
            }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException)
            {
                error = x.Message;
                history.NotRemoved(p);
                try { if (l is not null) storage.Untrash(l); } catch (Exception y) when (y is IOException or UnauthorizedAccessException) { }
                continue;
            }
            purchases.Remove(p);
            dirty.Remove(p);
            if (l is not null) { all.Remove(l); dirty.Remove(l); }
            done++;
        }
        if (done == 0) { Say(T("Nie udało się usunąć: ") + error); return; }
        card = null;
        Select(null);
        StockPage.Refresh(true);
        SayUndoable((one ? T("Usunięto przedmiot") : F($"Usunięto przedmioty: {done}")) + (error is null ? "" : F($". Nie udało się: {gone.Count - done}")));
    }

    // ---------- Zapis do pliku i wczytywanie ----------

    /// <summary>Data i grupa zapisują się dopiero po wyjściu z pola, więc przed zapisem trzeba to wymusić.</summary>
    void CommitField()
    {
        // Menu przejmuje klawiaturę, ale okno pamięta, które pole było edytowane.
        if ((Keyboard.FocusedElement as TextBox ?? FocusManager.GetFocusedElement(this)) is not TextBox box) return;
        box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        (box.TemplatedParent as ComboBox)?.GetBindingExpression(ComboBox.TextProperty)?.UpdateSource();
    }

    /// <summary>Praca na plikach w tle. Okno jest wtedy zablokowane, żeby dane się nie zmieniały.</summary>
    async Task<bool> FileWork(Action work, string failed)
    {
        fileBusy = true;
        ((UIElement)Content).IsEnabled = false;
        Mouse.OverrideCursor = Cursors.Wait;
        string? error = null;
        try { await Task.Run(work); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException) { error = x.Message; }
        finally
        {
            Mouse.OverrideCursor = null;
            ((UIElement)Content).IsEnabled = true;
            fileBusy = false;
        }
        if (error is not null) Dialog.Show(this, failed, error, "OK", null);
        return error is null;
    }

    /// <summary>Zapisuje na dysk wszystko, co czeka. Zwraca false, gdy się nie udało.</summary>
    bool SaveAll()
    {
        CommitField();
        Flush();
        if (dirty.Count == 0) return true;
        Dialog.Show(this, T("Nie udało się zapisać zmian"), T("Dysk może być pełny lub zablokowany. Spróbuj ponownie za chwilę."), "OK", null);
        return false;
    }

    async void SaveFile_Click(object s, RoutedEventArgs e)
    {
        if (purchases.Count == 0) { Dialog.Show(this, T("Nie ma czego zapisać"), T("Nie masz jeszcze żadnych przedmiotów."), "OK", null); return; }
        var d = new Microsoft.Win32.SaveFileDialog { Title = T("Zapisz do pliku"), Filter = T("Plik Vntd Wardrobe (ZIP)|*.zip"), FileName = $"vntd-wardrobe-{DateTime.Today:yyyy-MM-dd}.zip" };
        if (d.ShowDialog(this) != true) return;
        if (await SaveTo(d.FileName))
            Dialog.Show(this, T("Zapisano"), F($"Przedmioty: {purchases.Count}. Plik zawiera też ogłoszenia, zdjęcia i wygląd grup, ale bez ustawień i klucza API.\n\n{d.FileName}"), "OK", null);
    }

    async Task<bool> SaveTo(string file)
    {
        await Photos.Idle();
        if (!SaveAll()) return false;
        var look = settings.Look();
        return await FileWork(() => storage.Backup(file, look), T("Nie udało się zapisać pliku"));
    }

    async void LoadFile_Click(object s, RoutedEventArgs e)
    {
        if (generating is not null) { Dialog.Show(this, T("Trwa generowanie"), T("Poczekaj na koniec albo je przerwij, a potem wczytaj plik."), "OK", null); return; }
        var d = new Microsoft.Win32.OpenFileDialog { Title = T("Wczytaj z pliku"), Filter = T("Plik Vntd Wardrobe (ZIP)|*.zip") };
        if (d.ShowDialog(this) != true) return;
        if (AskHow() is not { } add || !await LoadFrom(d.FileName, !add)) return;
        Dialog.Show(this, T("Wczytano"), F($"Przedmioty w programie: {purchases.Count}."), "OK", null);
    }

    /// <summary>true dołącza, false zastępuje wszystko, null to rezygnacja.</summary>
    bool? AskHow() => purchases.Count == 0 ? true : Dialog.Choose(this, T("Jak wczytać te dane?"),
        T("Dołącz: obecne przedmioty zostaną, a te same będą w wersji z kopii.\n\nZastąp wszystko: zostanie tylko to, co jest w kopii.\n\nProgram najpierw zachowa obecne dane w folderze „kopie”."), T("Dołącz"), T("Zastąp wszystko"));

    async Task<bool> LoadFrom(string file, bool replace)
    {
        await Photos.Idle();
        await cloudRun; // kopia czyta te same foldery
        if (!SaveAll()) return false;
        StockPage.ResetDraft();
        var (now, look) = (settings.Look(), (GroupLook?)null);
        if (!await FileWork(() => { storage.Restore(file, replace, now); look = Storage.LookIn(file); }, T("Nie udało się wczytać pliku"))) return false;
        if (look is not null) settings.Take(look, replace);
        else if (replace) settings.Groups.Clear(); // starszy plik: zostają tylko grupy jego przedmiotów
        Reload();
        SettingsPage.Save();
        return true;
    }

    void Reload()
    {
        noticeFor = null;
        card = null;
        Select(null);
        all.Clear();
        purchases.Clear();
        dirty.Clear();
        history.Clear();
        storage.EmptyBin();
        StockPage.ResetDraft();
        var (listings, bought) = (storage.LoadListings(), storage.LoadPurchases());
        var unsaved = Cards.Prepare(bought, listings, storage);
        foreach (var l in listings) { Track(l); all.Add(l); }
        foreach (var p in bought) { Track(p); purchases.Add(p); }
        foreach (var x in unsaved) MarkDirty(x);
        StockPage.Refresh();
        history.Settle();
    }

    // ---------- Zdjęcia ----------

    string[]? PickFiles() => PickFiles(this);

    public static string[]? PickFiles(Window owner, bool many = true)
    {
        var d = new Microsoft.Win32.OpenFileDialog
        {
            Multiselect = many, Title = T("Wybierz zdjęcia"),
            Filter = T("Zdjęcia|") + string.Join(";", Photos.Extensions.Select(x => "*" + x)),
        };
        return d.ShowDialog(owner) == true ? d.FileNames : null;
    }

    void AddPhotos_Click(object s, RoutedEventArgs e) { if (PickFiles() is { } f) Import(f); }

    void Import(IEnumerable<string> files) { if (current is { } l) Import(files, l); }

    void Import(IEnumerable<string> files, Listing l) => Photos.Follow(Load([.. files], l));

    async Task Load(string[] files, Listing l)
    {
        if (files.Length > 1) Say(F($"Wczytuję zdjęcia: {files.Length}"));
        var (added, errors) = await Photos.ImportAll(files, storage.PhotosOf(l));
        // Przedmiot usunięty w trakcie jest już w koszu, więc zostały po nim tylko te nowe pliki.
        if (!all.Contains(l)) { storage.Drop(l); return; }
        foreach (var f in added) if (File.Exists(storage.PhotoPath(l, f))) l.Photos.Add(f);
        if (added.Count > 0 && files.Length > 1) Say(F($"Dodano zdjęcia: {added.Count}"));
        if (errors.Count > 0) ShowNotice(l, string.Join("\n", errors), true, false);
    }

    static string[] ImageFiles(IDataObject d) =>
        (d.GetData(DataFormats.FileDrop) as string[] ?? [])
        .SelectMany<string, string>(p => Directory.Exists(p) ? Directory.EnumerateFiles(p).Order() : [p])
        .Where(p => Photos.Extensions.Contains(Path.GetExtension(p).ToLowerInvariant())).ToArray();

    bool InSettings => SettingsPage.Visibility == Visibility.Visible;

    void Files_DragOver(object s, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = InSettings ? DragDropEffects.None : DragDropEffects.Copy;
        DropText.Text = card is null ? T("Upuść zdjęcia nowego przedmiotu") : T("Upuść, aby dodać do tego przedmiotu");
        DropHint.Visibility = InSettings ? Visibility.Collapsed : Visibility.Visible;
        e.Handled = true;
    }

    void Files_Drop(object s, DragEventArgs e)
    {
        DropHint.Visibility = Visibility.Collapsed;
        if (InSettings || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        var files = ImageFiles(e.Data);
        if (files.Length == 0) { Say(T("To nie są zdjęcia")); return; }
        if (card is null) StockPage.AddFiles(files); else Import(files);
    }

    void Keys(object s, KeyEventArgs e)
    {
        if (fileBusy) return;
        if (e.Key == Key.Escape && Lift.Cancel()) { e.Handled = true; return; }
        if (e.Key == Key.Escape && InlineEdit.Finish(false)) { e.Handled = true; return; }
        if (e.Key == Key.F1) { MenuKeys_Click(s, e); e.Handled = true; }
        if (e.Key == Key.Escape && (TipsPopup.IsOpen || WhyPopup.IsOpen)) { TipsPopup.IsOpen = WhyPopup.IsOpen = false; e.Handled = true; return; }
        if (e.Key == Key.Escape && !InOpenList() && (InSettings || card is not null)) { if (InSettings) ShowMain(); else CloseCard(); e.Handled = true; return; }
        if (e.Key == Key.Escape && !InSettings && card is null && Keyboard.FocusedElement is not TextBox && !InOpenList() && StockPage.Unpick()) { e.Handled = true; return; }
        if (e.Key == Key.Z && Keyboard.Modifiers is ModifierKeys.Control or (ModifierKeys.Control | ModifierKeys.Shift)) { e.Handled = true; UndoKey(Keyboard.Modifiers == ModifierKeys.Control); return; }
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.Y) { e.Handled = true; UndoKey(false); return; }
        if (e.Key == Key.A && !InSettings && card is null && Keyboard.FocusedElement is not TextBox) { e.Handled = true; StockPage.PickAll(); return; }
        RoutedEventHandler? menu = e.Key switch
        {
            Key.S => SaveFile_Click, Key.O => LoadFile_Click,
            Key.N when !InSettings => MenuNewItem_Click, Key.F when !InSettings => (_, _) => { CloseCard(); StockPage.FocusFind(); }, _ => null,
        };
        if (menu is not null) { e.Handled = true; menu(s, e); return; }
        if (e.Key != Key.V || InSettings) return;
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                var files = ImageFiles(Clipboard.GetDataObject()!);
                if (files.Length == 0) return;
                if (card is null) StockPage.AddFiles(files); else Import(files);
                e.Handled = true;
            }
            else if (!Clipboard.ContainsText() && Clipboard.GetImage() is { } img)
            {
                // Obraz ze schowka bywa z pustym kanałem alfa, więc jest on pomijany.
                var rgb = new System.Windows.Media.Imaging.FormatConvertedBitmap(img, PixelFormats.Bgr32, null, 0);
                if (current is { } l) l.Photos.Add(Photos.Import(rgb, storage.PhotosOf(l))); else StockPage.AddImage(rgb);
                e.Handled = true;
            }
        }
        catch (Exception x) when (x is COMException or IOException) { Say(T("Nie udało się wkleić zdjęcia")); }
    }

    static bool InOpenList()
    {
        for (var o = Keyboard.FocusedElement as DependencyObject; o is not null; o = o is Visual ? VisualTreeHelper.GetParent(o) ?? LogicalTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o))
            if (o is ComboBox { IsDropDownOpen: true }) return true;
        return false;
    }

    string? heroFile, heroPath;

    /// <summary>Duże zdjęcie: wskazane albo główne. Najpierw miniatura z pamięci, a ostre wczytuje się w tle.</summary>
    async void ShowHero(string? file = null)
    {
        var l = current;
        heroFile = file ?? l?.Photos.FirstOrDefault();
        Hero.Visibility = heroFile is null ? Visibility.Collapsed : Visibility.Visible;
        if (l is null || heroFile is null) { heroPath = null; HeroBrush.ImageSource = null; return; }
        HeroText.Text = F($"{l.Photos.IndexOf(heroFile) + 1} z {l.Photos.Count}");
        var path = storage.PhotoPath(l, heroFile);
        if (path == heroPath) return;
        heroPath = path;
        HeroBrush.ImageSource = Photos.Known(path);
        var sharp = await Photos.Show(path, 760);
        if (path == heroPath) HeroBrush.ImageSource = sharp;
    }

    void Hero_MouseDown(object s, MouseButtonEventArgs e) { if (e.ClickCount == 2 && heroFile is not null) Open(storage.PhotoPath(current!, heroFile)); }

    static string PhotoOf(object s) => (string)((FrameworkElement)s).DataContext;

    void PhotoMain_Click(object s, RoutedEventArgs e) => MovePhoto(PhotoOf(s), 0);

    void PhotoRemove_Click(object s, RoutedEventArgs e)
    {
        var f = PhotoOf(s);
        current!.Photos.Remove(f);
        try { storage.TrashPhoto(current, f); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        SayUndoable(T("Usunięto zdjęcie"));
    }

    void MovePhoto(string file, int to)
    {
        var from = current!.Photos.IndexOf(file);
        if (from >= 0 && from != to) current.Photos.Move(from, to);
    }

    void Tile_MouseDown(object s, MouseButtonEventArgs e)
    {
        dragStart = e.GetPosition(this);
        if (e.ClickCount == 2) Open(storage.PhotoPath(current!, PhotoOf(s)));
        else ShowHero(PhotoOf(s));
    }

    void Tile_MouseMove(object s, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || e.OriginalSource is not Border) return;
        var d = e.GetPosition(this) - dragStart;
        if (Math.Abs(d.X) + Math.Abs(d.Y) < 6) return;
        var f = PhotoOf(s);
        SlotDrag.Start(PhotoList, 0, current!.Photos.Count, current.Photos.IndexOf(f), TranslatePoint(dragStart, DragLayer), PhotoScroll, to => MovePhoto(f, to));
    }

    // ---------- Generowanie ----------

    bool ReadyToGenerate(Listing l)
    {
        if (l.Photos.Count == 0) { ShowNotice(l, T("Dodaj przynajmniej jedno zdjęcie. Najlepiej przód, tył, metkę i ewentualne wady."), true, false); return false; }
        return (l.Description.Length == 0 && (l.Title.Length == 0 || l.Title == ledger.Of(l)?.Name))
            || Dialog.Show(this, T("Wygenerować od nowa?"), T("Obecny tytuł, opis, cena i szczegóły zostaną zastąpione nową wersją."), T("Wygeneruj"), T("Anuluj"));
    }

    async void Generate_Click(object s, RoutedEventArgs e)
    {
        if (generating is not null) { cts!.Cancel(); return; }
        if (current is not { } l) return;
        if (!HasKey)
        {
            ShowNotice(l, F($"Aby generować jednym kliknięciem, połącz {T(ProviderInfo.Get(settings.Provider).Name)} w Ustawieniach. Bez klucza możesz użyć czatu w przeglądarce."), false, true);
            return;
        }
        if (!ReadyToGenerate(l)) return;

        generating = l;
        progressStatus = F($"{settings.For(settings.Provider).Model} ogląda zdjęcia i ustala cenę.");
        elapsed.Restart();
        progressTimer.Start();
        cts = new CancellationTokenSource();
        HideNotice();
        UpdateGenerating();
        try
        {
            var paths = l.Photos.Select(p => storage.PhotoPath(l, p)).Where(File.Exists).Take(settings.MaxPhotos).ToList();
            if (paths.Count == 0) throw new AiException(T("Plików tych zdjęć nie ma już na dysku. Dodaj zdjęcia jeszcze raz."));
            // Zdjęcia przygotowuje osobny wątek STA, żeby okno się nie zacinało.
            var images = await Photos.RunSta(() => paths.Select(Photos.ForAi).ToList());
            using var ai = AiClient.From(settings);
            ai.Status = text => Dispatcher.BeginInvoke(() => { progressStatus = text; UpdateProgressText(); });
            var model = settings.For(settings.Provider).Model;
            var reply = await ai.AskAsync(web => Prompt.System(settings, web), Prompt.User(l), images, settings.WebSearch, cts.Token);
            if (cts.IsCancellationRequested) return;
            Prompt.Apply(l, reply, settings, reply.Model ?? model);
            ledger.FillName(l);
            if (l.Status == "Szkic") l.Status = "Gotowe";
            if (reply.Notice is not null) ShowNotice(l, reply.Notice, false, false);
            Say(T("Ogłoszenie gotowe. Sprawdź je przed wystawieniem."));
        }
        catch (OperationCanceledException) { Say(T("Przerwano")); }
        catch (AiException x) { ShowNotice(l, x.Message, true, x.Status is not null || x.Message.Contains(T("Ustawieniach"))); }
        catch (Exception x) when (x is IOException or InvalidOperationException or NotSupportedException)
        {
            ShowNotice(l, T("Nie udało się przygotować ogłoszenia: ") + x.Message, true, false);
        }
        finally
        {
            generating = null;
            progressTimer.Stop();
            cts.Dispose();
            cts = null;
            UpdateGenerating();
        }
    }

    void Manual_Click(object s, RoutedEventArgs e)
    {
        if (current is not { } l || !ReadyToGenerate(l)) return;
        if (!Copy(Prompt.System(settings, settings.WebSearch) + "\n\n" + Prompt.User(l), null)) return;
        Open("https://gemini.google.com/app");
        OpenFolder(l);
        var answer = Dialog.Ask(this, T("Generowanie przez czat w przeglądarce"),
            T("1. Instrukcja jest już w schowku. Wklej ją w Gemini, ChatGPT lub innym czacie.\n2. Dodaj zdjęcia z otwartego folderu i wyślij.\n3. Skopiuj całą odpowiedź i wklej ją poniżej."), T("Uzupełnij ogłoszenie"));
        if (string.IsNullOrWhiteSpace(answer)) return;
        try
        {
            Prompt.Apply(l, new AiReply(answer, false, []), settings, "czat w przeglądarce");
            ledger.FillName(l);
            if (l.Status == "Szkic") l.Status = "Gotowe";
            HideNotice();
            Say(T("Ogłoszenie gotowe. Sprawdź je przed wystawieniem."));
        }
        catch (AiException x) { ShowNotice(l, x.Message, true, false); }
    }

    void UpdateGenerating()
    {
        var busy = generating is not null;
        GenerateButton.Content = busy ? T("Przerwij") : T("Wygeneruj ogłoszenie i cenę");
        GenerateButton.Style = (Style)FindResource(busy ? typeof(Button) : "Primary");
        ManualButton.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        Progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        UpdateProgressText();
    }

    void UpdateProgressText() =>
        ProgressText.Text = (generating == current ? progressStatus : T("AI przygotowuje teraz ogłoszenie innego przedmiotu.")) + $" {elapsed.Elapsed.TotalSeconds:0} s";

    void ShowNotice(Listing l, string text, bool error, bool settingsButton)
    {
        noticeFor = l;
        NoticeText.Text = text;
        Notice.SetResourceReference(Border.BackgroundProperty, error ? "DangerSoft" : "WarnSoft");
        NoticeSettings.Visibility = settingsButton ? Visibility.Visible : Visibility.Collapsed;
        Notice.Visibility = l == current ? Visibility.Visible : Visibility.Collapsed;
        if (l != current) Say(text.Split('\n')[0]);
    }

    void NoticeClose_Click(object s, RoutedEventArgs e) => HideNotice();
    void HideNotice() { noticeFor = null; Notice.Visibility = Visibility.Collapsed; }

    // ---------- Wycena ----------

    void ShowValuation()
    {
        SourceLinks.Children.Clear();
        if (current?.Valuation is not { } v) return;
        QuickText.Text = Amount.With(Prompt.Money(v.Quick), v.Currency);
        BestText.Text = Amount.With(Prompt.Money(v.Recommended), v.Currency);
        MaxText.Text = Amount.With(Prompt.Money(v.Max), v.Currency);
        ValuationNote.Text = (v.Confidence.Length > 0 ? F($"Pewność: {T(v.Confidence)}. ") : "")
            + (v.UsedWeb ? T("AI szukało cen w internecie.") : v.Model == "czat w przeglądarce" ? T("Wycena z czatu, program nie zna jej źródeł.") : T("Szacunek z wiedzy AI, bez sprawdzania aktualnych ofert."))
            + F($" Model: {T(v.Model)}.");
        foreach (var src in v.Sources)
        {
            var b = new Button { Content = src.Title.Length > 40 ? src.Title[..40] + "…" : src.Title, Style = (Style)FindResource("Ghost"), FontSize = 12.5, ToolTip = src.Url };
            b.SetResourceReference(ForegroundProperty, "Accent");
            b.Click += (_, _) => Open(src.Url);
            SourceLinks.Children.Add(b);
        }
    }

    /// <summary>Kliknięty punkt jest załatwiony i znika z listy.</summary>
    void Tip_Click(object s, RoutedEventArgs e)
    {
        var tip = (string)((FrameworkElement)s).DataContext;
        var l = current!;
        if (l.Missing.Contains(tip)) l.Missing = [.. l.Missing.Where(t => t != tip)];
        else l.PhotoTips = [.. l.PhotoTips.Where(t => t != tip)];
        if (l.Missing.Count + l.PhotoTips.Count == 0) TipsPopup.IsOpen = false;
    }

    void ShowTips()
    {
        var left = (current?.Missing.Count ?? 0) + (current?.PhotoTips.Count ?? 0);
        TipsButton.Visibility = left > 0 ? Visibility.Visible : Visibility.Collapsed;
        TipsButton.Content = F($"Do uzupełnienia: {left}");
    }

    (object? Popup, long At) closed;
    void Popup_Closed(object? s, EventArgs e) => closed = (s, Environment.TickCount64);
    void Tips_Click(object s, RoutedEventArgs e) => Toggle(TipsPopup, TipsButton);
    void Why_Click(object s, RoutedEventArgs e) => Toggle(WhyPopup, (UIElement)s);

    /// <summary>Kliknięcie w przycisk otwartego okienka najpierw je zamyka, więc nie może go od razu otworzyć znowu.</summary>
    void Toggle(System.Windows.Controls.Primitives.Popup popup, UIElement under)
    {
        if (closed.Popup == popup && Environment.TickCount64 - closed.At < 250) return;
        popup.PlacementTarget = under;
        popup.IsOpen = true;
    }

    void SetPrice(Func<Valuation, decimal> pick) { if (current?.Valuation is { } v) { current.Price = Prompt.Money(pick(v)); Say(T("Cena ustawiona: ") + current.DisplayPrice); } }
    void UseQuick_Click(object s, RoutedEventArgs e) => SetPrice(v => v.Quick);
    void UseRecommended_Click(object s, RoutedEventArgs e) => SetPrice(v => v.Recommended);
    void UseMax_Click(object s, RoutedEventArgs e) => SetPrice(v => v.Max);

    void Compare_Click(object s, RoutedEventArgs e)
    {
        var q = current!.Valuation?.SearchPhrase is { Length: > 0 } p ? p : current.Title;
        Open($"https://{settings.MarketInfo.Domain}/catalog?search_text={Uri.EscapeDataString(q)}");
    }

    // ---------- Kopiowanie i wystawianie ----------

    void CopyTitle_Click(object s, RoutedEventArgs e) => Copy(current!.Title, T("Skopiowano tytuł"));
    void CopyDescription_Click(object s, RoutedEventArgs e) => Copy(current!.FullDescription, T("Skopiowano opis"));
    void CopyPrice_Click(object s, RoutedEventArgs e) => Copy(current!.Price, T("Skopiowano cenę"));

    void CopyAll_Click(object s, RoutedEventArgs e) => CopyAll(current!);

    void CopyAll(Listing l)
    {
        var rows = new (string, string)[] { (T("Kategoria"), l.Category), (T("Marka"), l.Brand), (T("Rozmiar"), l.Size), (T("Stan"), T(l.Condition)), (T("Kolory"), l.Colors), (T("Materiał"), l.Material), (T("Paczka"), T(l.Package)), (T("Cena"), l.Price.Length > 0 ? l.DisplayPrice : "") };
        Copy($"{l.Title}\r\n\r\n{l.FullDescription}\r\n\r\n" + string.Join("\r\n", rows.Where(r => r.Item2.Length > 0).Select(r => $"{r.Item1}: {r.Item2}")), T("Skopiowano całe ogłoszenie"));
    }

    bool Copy(string text, string? done)
    {
        if (text.Trim().Length == 0) { Say(T("Nie ma jeszcze czego kopiować")); return false; }
        try { Clipboard.SetDataObject(text, true); if (done is not null) Say(text.Contains("-- cm") ? done + T(". Uzupełnij jeszcze wymiary (-- cm).") : done); return true; }
        catch (COMException) { Say(T("Schowek jest zajęty przez inny program. Spróbuj ponownie.")); return false; }
    }

    void Folder_Click(object s, RoutedEventArgs e) => OpenFolder(current!);

    void OpenFolder(Listing l)
    {
        if (l.Photos.Count == 0) { Say(T("Ten przedmiot nie ma jeszcze zdjęć")); return; }
        if (!l.Photos.Any(f => File.Exists(storage.PhotoPath(l, f)))) { Say(T("Plików tych zdjęć nie ma już na dysku")); return; }
        try { Open(storage.ExportPhotos(l)); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Say(T("Nie udało się przygotować zdjęć: ") + x.Message); }
    }

    void Publish_Click(object s, RoutedEventArgs e) => Publish(current!);

    void Publish(Listing l)
    {
        if (l.Photos.Count > 0) OpenFolder(l);
        Open($"https://{settings.MarketInfo.Domain}/items/new");
        if (Copy(l.Title, null)) Say(T("Tytuł jest w schowku. Wklej go, potem wróć po opis i cenę."));
    }

    object? toastStep;

    /// <summary>Komunikat z przyciskiem, który cofa właśnie zrobioną zmianę.</summary>
    void SayUndoable(string text)
    {
        history.Commit();
        Say(text);
        toastStep = history.Last;
        UndoLink.Visibility = Visibility.Visible;
        toastTimer.Interval = TimeSpan.FromSeconds(7);
    }

    void UndoLink_Click(object s, RoutedEventArgs e) { Snack.Visibility = Visibility.Collapsed; if (history.Last == toastStep) Undo(true); }

    void Say(string text)
    {
        UndoLink.Visibility = Visibility.Collapsed;
        toastTimer.Interval = TimeSpan.FromSeconds(4);
        Toast.Text = text;
        Snack.Visibility = Visibility.Visible;
        Motion.Enter(Snack, 16);
        toastTimer.Stop();
        toastTimer.Start();
    }

    public static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Win32Exception) { }
    }
}

using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace VntdWardrobe;

/// <summary>Pozycja na liście grup. Key: null to wszystko, pusty tekst to rzeczy bez grupy.</summary>
public record GroupRow(string? Key, string Name, string Note, string Color, string Icon)
{
    public Geometry? Shape => Key is null ? null : GroupIcons.Shape(Icon);
    public string Letter => Key is null ? "\uE7B8" : Shape is not null ? "" : Name[..1].ToUpper();
    public string? Hint => string.IsNullOrEmpty(Key) ? null : T("Prawy przycisk: edycja, kolor i ikonka");
}

public partial class StockView : UserControl
{
    AppSettings settings = null!;
    Storage storage = null!;
    ObservableCollection<Purchase> items = null!;
    ListBox groupList = null!;
    readonly ObservableCollection<string> groupNames = [];
    Purchase draft = new();
    Listing draftCard = new();
    readonly Chip[] filters = Chip.Make(["Wszystkie", .. Purchase.Statuses, "Zalegające", "Bez kosztu"]);
    string? group;
    /// <summary>Grupa dodawanego przedmiotu, gdy z nazwy nic nie wynika.</summary>
    string fallback = "";
    bool pickedByHand;
    bool filling, paused, totalsWaiting;
    readonly DispatcherTimer findTimer = new() { Interval = TimeSpan.FromMilliseconds(130) };

    /// <summary>Kliknięta rzecz: okno główne pokazuje całą jej kartę.</summary>
    public event Action<Purchase>? Opened;
    /// <summary>Nowy zakup z kartą: okno główne zaczyna je zapisywać.</summary>
    public event Action<Purchase, Listing>? Added;
    public event Action<List<Purchase>>? DeleteAsked;
    public event Action<Purchase>? PhotosAsked;
    /// <summary>Dokłada do menu przedmiotu działania na ogłoszeniu.</summary>
    public event Action<RowMenu, Purchase>? MenuOpened;
    public event Action<string>? Said;
    /// <summary>Komunikat o zmianie, którą warto dać od razu cofnąć.</summary>
    public event Action<string>? Done;
    /// <summary>Zmieniły się grupy, ich wygląd albo kolejność.</summary>
    public event Action? LookChanged;
    /// <summary>Nowy pusty przedmiot do dodania zastąpił poprzedni.</summary>
    public event Action<Listing, Listing>? DraftReplaced;

    public StockView() => InitializeComponent();

    public void Init(AppSettings s, Storage st, ObservableCollection<Purchase> purchases, ListBox groups)
    {
        (settings, storage, items, groupList) = (s, st, purchases, groups);
        filling = true;
        Period.ItemsSource = Choice.Of(Ledger.Periods);
        Period.SelectedIndex = 0;
        Show.ItemsSource = filters;
        Show.SelectedIndex = 0;
        FillSort();
        foreach (var used in items.Select(p => p.Group)) Remember(used);
        GroupPicker.Names = () => GroupOrder.Sort(settings.Groups);
        GroupPicker.Create = CreateGroup;
        filling = false;
        groupList.SelectionChanged += (_, _) =>
        {
            if (filling || groupList.SelectedItem is not GroupRow g) return;
            group = g.Key;
            (fallback, pickedByHand) = (group ?? "", false);
            SuggestGroup();
            Refresh();
        };
        QuickGroup.Picked += () => pickedByHand = true;
        GroupChip.Pick = (chip, p) => RowMenu.Open(chip, m => GroupChoices(m, [p]));
        InitDrag();
        SmoothWheel.Attach(List, () => settings.WheelItems);
        findTimer.Tick += (_, _) => Refresh();
        List.SelectionChanged += (_, _) => ShowPicked();
        RowMenu.Attach<Purchase>(List, (m, p) =>
        {
            if (Together(p) is { Count: > 1 } many) { FillManyMenu(m, many); return; }
            m.Add(T("Otwórz kartę"), "\uE8A7", (_, _) => Opened?.Invoke(p));
            m.Line();
            m.Statuses(Purchase.Statuses, p.Status, x => p.Status = x);
            m.Line();
            m.Branch(T("Przenieś do grupy"), "\uE8DE", b => GroupChoices(b, [p]));
            m.Add(T("Dodaj zdjęcia"), "\uE722", (_, _) => PhotosAsked?.Invoke(p));
            m.Line();
            MenuOpened?.Invoke(m, p);
            m.Line();
            m.Add(T("Usuń przedmiot"), "\uE74D", (_, _) => DeleteAsked?.Invoke([p]), true);
        });
        RowMenu.Attach<GroupRow>(groupList, (m, g) => { if (!string.IsNullOrEmpty(g.Key)) FillGroupMenu(m); });
        NewDraft("");
    }

    void GroupChoices(RowMenu b, List<Purchase> own)
    {
        bool All(string g) => own.All(p => g.Equals(p.Group, StringComparison.CurrentCultureIgnoreCase));
        foreach (var g in Shown()) b.Group(g, All(g), () => MoveToGroup(own, g));
        b.Group("", All(""), () => MoveToGroup(own, ""));
        b.Line();
        b.Add(T("Nowa grupa…"), "\uE710", (_, _) => { if (CreateGroup() is { } name) MoveToGroup(own, name); });
    }

    // ---------- Zaznaczanie wielu rzeczy ----------

    /// <summary>Zaznaczone rzeczy w kolejności z listy.</summary>
    List<Purchase> Picked => List.SelectedItems.Count < 2 ? [.. List.SelectedItems.Cast<Purchase>()] : [.. List.SelectedItems.Cast<Purchase>().OrderBy(rowsNow.IndexOf)];
    /// <summary>Cała zaznaczona grupa rzeczy, gdy ta do niej należy, a inaczej tylko ona.</summary>
    List<Purchase> Together(Purchase p) => Picked is { Count: > 1 } many && many.Contains(p) ? many : [p];

    void FillManyMenu(RowMenu m, List<Purchase> many)
    {
        m.Statuses(Purchase.Statuses, many.All(p => p.Status == many[0].Status) ? many[0].Status : "", x =>
        {
            foreach (var p in many) p.Status = x;
            Done?.Invoke(F($"{T(x)}: {many.Count} szt."));
        });
        m.Line();
        m.Branch(T("Przenieś do grupy"), "\uE8DE", b => GroupChoices(b, many));
        m.Add(T("Odznacz"), "\uE711", (_, _) => Unpick());
        m.Line();
        m.Add(F($"Usuń przedmioty: {many.Count}"), "\uE74D", (_, _) => DeleteAsked?.Invoke(many), true);
    }

    void ShowPicked()
    {
        var n = List.SelectedItems.Count;
        PickedButton.Visibility = n > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (n > 1) PickedText.Text = F($"Zaznaczone: {n}");
    }

    void Picked_Click(object s, RoutedEventArgs e) => Unpick();

    /// <summary>Zwraca false, gdy nic nie było zaznaczone.</summary>
    public bool Unpick() { var any = List.SelectedItems.Count > 0; List.UnselectAll(); return any; }
    public void PickAll() => List.SelectAll();

    // ---------- Lista i podsumowanie ----------

    (DateTime from, DateTime to) Range => Ledger.Range(PeriodKey, DateTime.Today);
    string PeriodKey => ((Choice)Period.SelectedItem).Key;

    /// <summary>Układa listę od nowa. Zmiany w polach jej nie przeładowują, żeby rzecz nie znikała w trakcie edycji.</summary>
    /// <param name="stay">Zostawia listę przewiniętą w tym samym miejscu, np. po powrocie z karty.</param>
    public void Refresh(bool stay = false)
    {
        findTimer.Stop();
        if (items is null || filling) return;
        var show = (Show.SelectedItem as Chip ?? filters[0]).Name;
        var found = Searched().Where(p => Fits(p, show));
        var rows = StockSort.Apply(found, settings.StockSort, settings.StockSortReversed);
        var chosen = List.SelectedItems.Cast<Purchase>().ToHashSet();
        var offset = Inside<ScrollViewer>(List)?.VerticalOffset ?? 0;
        var same = Arrange(rows);
        if (!same)
        {
            List.UnselectAll();
            if (chosen.Count > 0) foreach (var p in rows.Where(chosen.Contains)) List.SelectedItems.Add(p);
        }
        Empty.Text = rows.Count > 0 ? "" : items.Count == 0
            ? T("Nie masz jeszcze przedmiotów. Przeciągnij tu zdjęcia, wpisz nazwę i koszt, a potem naciśnij Enter.")
            : T("Brak przedmiotów w tym widoku.");
        UpdateTotals();
        if (!same) Dispatcher.BeginInvoke(() => Inside<ScrollViewer>(List)?.ScrollToVerticalOffset(stay ? offset : 0), DispatcherPriority.Loaded);
    }

    ObservableCollection<Purchase> rowsNow = [];
    string drawnLook = "";

    /// <summary>Podmienia rzeczy w gotowych wierszach, bo budowanie wierszy od nowa jest wolne. Zwraca true, gdy nic się nie zmieniło.</summary>
    bool Arrange(List<Purchase> want)
    {
        // Kolory i ikonki grup wiersz rysuje tylko raz, więc po ich zmianie potrzebne są nowe wiersze.
        var look = string.Join("|", settings.GroupColors.Cast<object>().Concat(settings.GroupIcons.Cast<object>()));
        if (List.ItemsSource is null || look != drawnLook)
        {
            drawnLook = look;
            List.ItemsSource = rowsNow = new(want);
            return false;
        }
        if (rowsNow.SequenceEqual(want)) return true;
        List.UnselectAll();
        for (var i = 0; i < Math.Min(want.Count, rowsNow.Count); i++) if (rowsNow[i] != want[i]) rowsNow[i] = want[i];
        while (rowsNow.Count > want.Count) rowsNow.RemoveAt(rowsNow.Count - 1);
        foreach (var p in want.Skip(rowsNow.Count).ToList()) rowsNow.Add(p);
        return false;
    }

    void FillSort()
    {
        var was = filling;
        filling = true;
        Sort.ItemsSource = StockSort.Names(settings.StockSortReversed);
        Sort.SelectedIndex = settings.StockSort = Math.Clamp(settings.StockSort, 0, Sort.Items.Count - 1);
        filling = was;
    }

    void Sort_Changed(object s, SelectionChangedEventArgs e)
    {
        if (items is null || filling || Sort.SelectedIndex < 0) return;
        settings.StockSort = Sort.SelectedIndex;
        SortChanged();
    }

    void Reverse_Click(object s, RoutedEventArgs e)
    {
        settings.StockSortReversed = !settings.StockSortReversed;
        FillSort();
        SortChanged();
    }

    void SortChanged() { SaveSettings(); Refresh(); Inside<ScrollViewer>(List)?.ScrollToTop(); }

    /// <summary>Trwa zmiana nazwy albo usuwanie grupy.</summary>
    public bool Regrouping => paused;

    /// <summary>Rzeczy w kolejności z listy, do przechodzenia między kartami.</summary>
    public List<Purchase> Order => [.. List.Items.Cast<Purchase>()];
    public void Mark(Purchase p) { List.SelectedItem = p; List.ScrollIntoView(p); }

    static bool Fits(Purchase p, string show) => show switch { "Wszystkie" => true, "Zalegające" => p.IsStale, "Bez kosztu" => p.TotalCost is null, _ => p.Status == show };

    /// <summary>Rzeczy z wybranej grupy, okresu i wyszukiwania, jeszcze bez filtra statusu.</summary>
    IEnumerable<Purchase> Searched()
    {
        var q = Find.Text.Trim();
        return InGroup()
            .Where(p => Ledger.InRange(p.Bought, Range) || (p.IsSold && Ledger.InRange(p.Sold, Range)))
            .Where(p => q.Length == 0 || $"{p.DisplayName} {p.Group} {p.Source} {p.Note} {p.Card?.Title} {p.Card?.Brand} {p.Card?.Size}".Contains(q, StringComparison.CurrentCultureIgnoreCase));
    }

    IEnumerable<Purchase> InGroup() => group is null ? items : items.Where(p => p.Group.Equals(group, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Przelicza podsumowanie po bieżącej akcji i tylko raz, żeby nie spowalniać pisania.</summary>
    public void TotalsLater()
    {
        if (totalsWaiting) return;
        totalsWaiting = true;
        Dispatcher.BeginInvoke(() =>
        {
            totalsWaiting = false;
            // Przy otwartej karcie widać tylko grupy, a reszta przeliczy się po powrocie.
            if (IsVisible) UpdateTotals(); else if (!paused) UpdateGroups();
        }, DispatcherPriority.Background);
    }

    public void UpdateTotals()
    {
        if (paused) return;
        UpdateGroups();
        var searched = Searched().ToList();
        foreach (var f in filters) f.Count = searched.Count(p => Fits(p, f.Name)).ToString();
        var look = (groupList.ItemsSource as List<GroupRow>)?.Find(r => string.Equals(r.Key, group, StringComparison.CurrentCultureIgnoreCase));
        Paint.SetSolid(HeadingTile, look?.Color ?? "Accent");
        HeadingShape.Data = look?.Shape;
        HeadingLetter.Text = look?.Letter ?? "";
        HeadingLetter.FontWeight = group is null ? FontWeights.Normal : FontWeights.Bold;
        HeadingLetter.SetResourceReference(TextBlock.FontFamilyProperty, group is null ? "Icons" : "Display");
        var c = settings.MarketInfo.Currency;
        var t = Ledger.Sum(InGroup(), Range, c);
        Heading.Text = group switch { null => T("Cały towar"), "" => T("Bez grupy"), _ => group };
        RenameButton.Visibility = string.IsNullOrEmpty(group) ? Visibility.Collapsed : Visibility.Visible;
        QuickCost.Tag = F($"Koszt, {c}");
        Chart.Show(Ledger.Monthly(InGroup(), c, DateTime.Today, 8), c);

        Spent.Text = Amount.Text(t.Spent, c);
        SpentNote.Text = F($"{t.BoughtCount} szt.");
        Revenue.Text = Amount.Text(t.Revenue, c);
        RevenueNote.Text = F($"{t.SoldCount} szt.") + (t.AverageDays is { } d ? F($", średnio po {d:0} dn.") : "");
        ProfitText.Text = Amount.Signed(t.Profit, c);
        ProfitText.SetResourceReference(TextBlock.ForegroundProperty, t.Profit < 0 ? "Danger" : t.Profit > 0 ? "Good" : "Text");
        var goal = Amount.Parse(settings.MonthlyGoal) ?? 0;
        ProfitNote.Text = group is null && goal > 0 && PeriodKey == "Ten miesiąc"
            ? F($"Cel: {Amount.Text(goal, c)}, masz {Math.Max(0, t.Profit) / goal:0%}")
            : t.ProfitCost > 0 ? F($"zwrot {t.Profit / t.ProfitCost:0%}") : T("sprzedaż minus koszt");
        Frozen.Text = Amount.Text(t.Frozen, c);
        FrozenNote.Text = F($"{t.StockCount} szt. na dziś");
        if (t.Incomplete > 0) SpentNote.Text += F($", bez kwoty: {t.Incomplete}");
        if (t.OtherCurrency > 0) SpentNote.Text += F($", inna waluta: {t.OtherCurrency}");
    }

    void UpdateGroups()
    {
        // Nazwy są dopasowywane po jednej: podmiana całej listy wyczyściłaby otwarte pole grupy.
        foreach (var used in items.Select(p => p.Group).Distinct()) Remember(used);
        var names = GroupOrder.Sort(settings.Groups);
        foreach (var old in groupNames.Except(names).ToList()) groupNames.Remove(old);
        for (var i = 0; i < names.Count; i++)
        {
            var at = groupNames.IndexOf(names[i]);
            if (at < 0) groupNames.Insert(i, names[i]);
            else if (at != i) groupNames.Move(at, i);
        }
        if (!string.IsNullOrEmpty(group) && !names.Contains(group, StringComparer.CurrentCultureIgnoreCase)) group = null;

        GroupRow Row(string? key, string name, IEnumerable<Purchase> inside)
        {
            var t = Ledger.Sum(inside, Ledger.Range("", DateTime.Today), settings.MarketInfo.Currency);
            return new GroupRow(key, name, F($"{t.StockCount} na stanie, zysk {Amount.Signed(t.Profit, settings.MarketInfo.Currency)}"), key is null ? "Accent" : GroupColors.Key(key), GroupIcons.Of(key));
        }
        var own = items.ToLookup(p => p.Group, StringComparer.CurrentCultureIgnoreCase);
        var rows = new List<GroupRow> { Row(null, T("Cały towar"), items) };
        rows.AddRange(names.Select(n => Row(n, n, own[n])));
        if (names.Count > 0) rows.Add(Row("", T("Bez grupy"), own[""]));
        else if (group == "") group = null;
        if (groupList.ItemsSource is List<GroupRow> now && now.SequenceEqual(rows) && (groupList.SelectedItem as GroupRow)?.Key == group) return;
        filling = true;
        groupList.ItemsSource = rows;
        groupList.SelectedItem = rows.First(r => string.Equals(r.Key, group, StringComparison.CurrentCultureIgnoreCase));
        filling = false;
    }

    void Filter_Changed(object s, EventArgs e) => Refresh();

    /// <summary>Lista układa się po krótkiej przerwie w pisaniu, a nie po każdej literze.</summary>
    void Find_Changed(object s, TextChangedEventArgs e) { findTimer.Stop(); if (!filling) findTimer.Start(); }
    void Find_KeyDown(object s, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Find.Text.Length > 0) { Find.Text = ""; e.Handled = true; }
        if (e.Key is Key.Escape or Key.Enter) Refresh();
    }
    public void FocusFind() { Find.Focus(); Find.SelectAll(); }

    /// <summary>Wiersz, w którym ktoś pisze, nie może zniknąć podczas przewijania.</summary>
    void List_CleanUp(object s, CleanUpVirtualizedItemEventArgs e) => e.Cancel = e.UIElement.IsKeyboardFocusWithin;

    void EditGroup_Click(object s, RoutedEventArgs e) => Rename_Click(s, e);

    /// <summary>Grupa zostaje na liście, nawet gdy przeniesiesz z niej wszystkie rzeczy.</summary>
    void Remember(string name) { if (name.Length > 0 && !settings.Groups.Contains(name, StringComparer.CurrentCultureIgnoreCase)) settings.Groups.Add(name); }
    void Forget(string name) => settings.Groups.RemoveAll(g => g.Equals(name, StringComparison.CurrentCultureIgnoreCase));

    public void NewGroup()
    {
        if (CreateGroup() is not { } name) return;
        group = draft.Group = fallback = name;
        SaveLook();
    }

    /// <summary>Okno nowej grupy: nazwa, ikonka i kolor. Zwraca nazwę albo null.</summary>
    public string? CreateGroup()
    {
        if (GroupDialog.Ask(Window.GetWindow(this)!, null, Exists) is not { } g) return null;
        Remember(g.Name);
        GroupColors.Set(g.Name, g.Color);
        GroupIcons.Set(g.Name, g.Icon);
        SaveLook();
        return g.Name;
    }

    bool Exists(string name) => settings.Groups.Contains(name, StringComparer.CurrentCultureIgnoreCase);

    void DeleteGroup_Click(object s, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(group)) return;
        var own = InGroup().ToList();
        if (own.Count > 0 && !Dialog.Show(Window.GetWindow(this), T("Usunąć grupę?"), F($"Rzeczy z grupy „{group}” ({own.Count}) zostaną w towarze, tylko bez grupy."), T("Usuń grupę"), T("Anuluj"))) return;
        Dissolve(own);
    }

    /// <summary>Zmienia grupę wielu rzeczom naraz. Podsumowanie liczy się dopiero na końcu, bo w połowie istniałyby obie nazwy.</summary>
    void SetGroup(List<Purchase> own, string name)
    {
        paused = true;
        try { foreach (var p in own) p.Group = name; }
        finally { paused = false; }
    }

    void Dissolve(List<Purchase> own)
    {
        var name = group!;
        if (draft.Group.Equals(name, StringComparison.CurrentCultureIgnoreCase)) draft.Group = "";
        SetGroup(own, "");
        Forget(name);
        GroupOrder.Rename(name, "");
        group = null;
        SaveLook();
        Done?.Invoke(F($"Usunięto grupę „{name}”"));
    }

    /// <summary>Nazwane grupy w kolejności z listy.</summary>
    List<string> Shown() => [.. groupNames];

    void MoveToGroup(List<Purchase> own, string name)
    {
        var moving = own.FindAll(p => !name.Equals(p.Group, StringComparison.CurrentCultureIgnoreCase));
        if (moving.Count == 0) return;
        name = Shown().Find(g => g.Equals(name, StringComparison.CurrentCultureIgnoreCase)) ?? name;
        foreach (var p in moving) p.Group = name;
        if (IsVisible) Refresh(true); // przy otwartej karcie lista ułoży się po powrocie
        Done?.Invoke(moving.Count == 1
            ? name.Length > 0 ? F($"Przeniesiono do grupy „{name}”") : T("Przedmiot jest teraz bez grupy")
            : (name.Length > 0 ? F($"Przeniesiono do grupy „{name}”") : T("Bez grupy")) + F($": {moving.Count} szt."));
    }

    void Reorder(string name, int gap) { if (GroupOrder.Move(Shown(), name, gap)) SaveLook(); }

    void FillGroupMenu(RowMenu m)
    {
        m.Add(T("Edytuj grupę…"), "\uE70F", Rename_Click);
        var at = Shown().FindIndex(g => g.Equals(group, StringComparison.CurrentCultureIgnoreCase));
        if (at > 0) m.Add(T("Przesuń wyżej"), "\uE74A", (_, _) => Reorder(group!, at - 1));
        if (at >= 0 && at < groupNames.Count - 1) m.Add(T("Przesuń niżej"), "\uE74B", (_, _) => Reorder(group!, at + 2));
        m.Line();
        m.Colors(GroupColors.Key(group ?? ""), color => { GroupColors.Set(group!, color); SaveLook(); });
        m.Line();
        m.Icons(GroupIcons.Of(group), group!, icon => { GroupIcons.Set(group!, icon); SaveLook(); });
        m.Line();
        m.Add(T("Usuń grupę"), "\uE74D", DeleteGroup_Click, true);
    }

    void SaveLook() { ShowLook(); LookChanged?.Invoke(); }

    void ShowLook()
    {
        Refresh(true);
        QuickGroup.Fill();
        SaveSettings();
    }

    /// <summary>Wiele zmian naraz bez przeliczania w połowie, a potem lista ułożona od nowa.</summary>
    public void Quietly(Action work)
    {
        paused = true;
        try { work(); }
        finally { paused = false; }
        ShowLook();
    }

    void SaveSettings()
    {
        try { storage.SaveSettings(settings); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Say(T("Nie udało się zapisać ustawień: ") + x.Message); }
    }

    void Rename_Click(object s, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(group)) return;
        if (GroupDialog.Ask(Window.GetWindow(this)!, group, Exists) is not { } look) return;
        var name = look.Name;
        if (name != group)
        {
            var own = InGroup().ToList();
            if (draft.Group.Equals(group, StringComparison.CurrentCultureIgnoreCase)) draft.Group = name;
            GroupColors.Rename(group, name);
            GroupIcons.Rename(group, name);
            GroupOrder.Rename(group, name);
            GroupColors.Set(name, look.Color);
            GroupIcons.Set(name, look.Icon);
            Forget(group);
            Remember(name);
            group = name;
            SetGroup(own, name);
        }
        GroupColors.Set(name, look.Color);
        GroupIcons.Set(name, look.Icon);
        SaveLook();
    }

    public void Export()
    {
        if (findTimer.IsEnabled) Refresh();
        if (List.Items.Count == 0) { Say(T("Lista jest pusta, nie ma czego eksportować")); return; }
        var d = new Microsoft.Win32.SaveFileDialog { Title = T("Eksport do Excela"), Filter = T("Tabela CSV (Excel)|*.csv"), FileName = F($"towar-{DateTime.Today:yyyy-MM-dd}.csv") };
        if (d.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            File.WriteAllText(d.FileName, Ledger.Csv(List.Items.Cast<Purchase>()), new UTF8Encoding(true));
            Say(F($"Zapisano przedmioty: {List.Items.Count}. Plik: {Path.GetFileName(d.FileName)}"));
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Say(T("Nie udało się zapisać: ") + x.Message); }
    }

    void Say(string text) => Said?.Invoke(text);

    // ---------- Szybkie dodawanie ----------

    void NewDraft(string groupName)
    {
        var p = new Purchase { Group = groupName, Currency = settings.MarketInfo.Currency, Extra = settings.DefaultExtraCost };
        UseDraft(p, new Listing { Currency = p.Currency });
    }

    /// <summary>Przedmiot, który jest właśnie wpisywany.</summary>
    public (Purchase Item, Listing Card) Draft => (draft, draftCard);

    public void UseDraft(Purchase item, Listing card)
    {
        var old = draftCard;
        (fallback, pickedByHand) = (item.Group, false);
        (draft, draftCard) = (item, card);
        draftCard.Photos.CollectionChanged += (_, _) => ShowSplit();
        Quick.DataContext = draft;
        QuickStrip.DataContext = draftCard;
        DraftReplaced?.Invoke(old, draftCard);
        // Pola są znowu puste, więc ich własne cofanie nie może przywracać tekstu poprzedniego przedmiotu.
        Dispatcher.BeginInvoke(() => { foreach (var box in (TextBox[])[QuickName, QuickCost]) { box.IsUndoEnabled = false; box.IsUndoEnabled = true; } }, DispatcherPriority.Loaded);
        ShowSplit();
    }

    void QuickName_Changed(object s, TextChangedEventArgs e) => SuggestGroup();

    /// <summary>Grupa dobiera się sama po nazwie, dopóki użytkownik nie wybierze własnej.</summary>
    void SuggestGroup() { if (!pickedByHand && settings is not null) draft.Group = GroupIcons.GroupFor(QuickName.Text, Shown()) ?? fallback; }

    void ShowSplit() => SplitButton.Visibility = draftCard.Photos.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

    public void FocusQuick() => QuickName.Focus();

    void Quick_KeyDown(object s, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.OriginalSource is not TextBox) return;
        AddDraft();
        e.Handled = true;
    }

    void QuickAdd_Click(object s, RoutedEventArgs e) => AddDraft();

    void AddDraft()
    {
        if (draftCard.Photos.Count == 0 && draft.Name.Trim().Length == 0 && draft.Cost.Trim().Length == 0) { Say(Photos.Busy ? T("Zdjęcia jeszcze się wczytują") : T("Dodaj zdjęcie, nazwę albo koszt")); return; }
        if (!CostFits()) return;
        var p = draft;
        p.Created = DateTime.Now;
        p.Bought = DateTime.Today;
        p.Currency = settings.MarketInfo.Currency;
        draftCard.Created = p.Created;
        Add(p, draftCard);
        NewDraft(pickedByHand ? p.Group : group ?? "");
        Say(F($"Dodano: {p.LinkLabel}") + (p.TotalCost is null ? T(". Uzupełnij koszt na liście.") : ""));
        QuickName.Focus();
    }

    bool CostFits()
    {
        if (draft.Cost.Trim().Length == 0 || Amount.Parse(draft.Cost) is not null) return true;
        Say(T("Koszt musi być liczbą, np. 25 albo 12,50"));
        QuickCost.Focus();
        return false;
    }

    /// <summary>Paczka różnych rzeczy: z każdego zdjęcia powstaje osobny zakup.</summary>
    void Split_Click(object s, RoutedEventArgs e)
    {
        if (Photos.Busy) { Say(T("Zdjęcia jeszcze się wczytują")); return; }
        if (!CostFits()) return;
        var (from, card, count) = (draft, draftCard, draftCard.Photos.Count);
        try
        {
            foreach (var f in card.Photos.ToList())
            {
                var p = new Purchase { Name = from.Name, Group = from.Group, Cost = from.Cost, Currency = settings.MarketInfo.Currency, Extra = from.Extra };
                var l = Cards.New(p);
                Directory.CreateDirectory(storage.PhotosOf(l));
                File.Move(storage.PhotoPath(card, f), storage.PhotoPath(l, f));
                card.Photos.Remove(f);
                l.Photos.Add(f);
                Add(p, l);
            }
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Say(T("Nie udało się przenieść zdjęcia: ") + x.Message); return; }
        DropDraft();
        NewDraft(pickedByHand ? from.Group : group ?? "");
        Say(F($"Dodano przedmioty: {count}.") + (from.TotalCost is null ? T(" Wpisz koszty na liście.") : ""));
    }

    /// <summary>Dodaje zakup i pilnuje, żeby był od razu widoczny na liście.</summary>
    public void Add(Purchase p, Listing card)
    {
        Cards.Bind(p, card);
        items.Add(p);
        Added?.Invoke(p, card);
        filling = true;
        Find.Text = "";
        Show.SelectedIndex = 0;
        if (!Ledger.InRange(p.Bought, Range)) Period.SelectedIndex = 0;
        if (group is not null && !group.Equals(p.Group, StringComparison.CurrentCultureIgnoreCase)) group = null;
        filling = false;
        Refresh();
    }

    /// <summary>Wszystkie zdjęcia należą do dodawanej właśnie rzeczy.</summary>
    public void AddFiles(string[] files)
    {
        QuickCost.Focus();
        Photos.Follow(Load(files, draftCard));
    }

    async Task Load(string[] files, Listing card)
    {
        if (files.Length > 1) Say(F($"Wczytuję zdjęcia: {files.Length}"));
        var (added, errors) = await Photos.ImportAll(files, storage.PhotosOf(card));
        // Przedmiot można dodać, zanim zdjęcia się wczytają. Trafią wtedy na jego kartę.
        if (card != draftCard && !items.Any(p => p.Card == card)) { storage.Drop(card); return; }
        foreach (var f in added) if (File.Exists(storage.PhotoPath(card, f))) card.Photos.Add(f);
        if (errors.Count > 0) Say(errors[0]);
        else if (files.Length > 1) Say(F($"Dodano zdjęcia: {added.Count}"));
    }

    public void AddImage(BitmapSource image)
    {
        draftCard.Photos.Add(Photos.Import(image, storage.PhotosOf(draftCard)));
        QuickCost.Focus();
    }

    void QuickRemove_Click(object s, RoutedEventArgs e)
    {
        var f = (string)((FrameworkElement)s).DataContext;
        draftCard.Photos.Remove(f);
        try { storage.TrashPhoto(draftCard, f); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        Done?.Invoke(T("Usunięto zdjęcie"));
    }

    public void ResetDraft() { DropDraft(); NewDraft(draft.Group); }

    /// <summary>Usuwa zdjęcia zakupu, którego nie dodano.</summary>
    public void DropDraft() { try { storage.Delete(draftCard); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { } }

    void QuickPhoto_Click(object s, RoutedEventArgs e) { if (MainWindow.PickFiles(Window.GetWindow(this)!) is { } f) AddFiles(f); }

    void List_KeyDown(object s, KeyEventArgs e)
    {
        if (e.OriginalSource is not ListBoxItem { DataContext: Purchase p }) return;
        if (e.Key == Key.Enter) { e.Handled = true; Opened?.Invoke(p); }
        if (e.Key == Key.Delete) { e.Handled = true; DeleteAsked?.Invoke(Together(p)); }
    }
}

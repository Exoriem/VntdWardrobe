using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VntdWardrobe;

public partial class SettingsView : UserControl
{
    AppSettings settings = null!;
    Storage storage = null!;
    string? shown; // dostawca, którego dane są teraz w polach

    public event Action? Closed;
    /// <summary>Wybrano inny język programu: „pl” albo „en”.</summary>
    public event Action<string>? LanguagePicked;

    public SettingsView() => InitializeComponent();

    public void Init(AppSettings s, Storage st)
    {
        settings = s;
        storage = st;
        MaxPhotos.ItemsSource = new[] { 1, 2, 3, 4, 6, 8, 10, 12, 16, 20 };
        TagCount.ItemsSource = new[] { 3, 5, 8, 10, 15 };
        Market.ItemsSource = MarketInfo.All;
        Length.ItemsSource = Choice.Of("Krótki", "Standardowy", "Rozbudowany");
        Strategy.ItemsSource = Choice.Of("Szybka sprzedaż", "Zbalansowana", "Maksymalny zysk");
        ListingLanguage.ItemsSource = Choice.Of("polski", "angielski", "niemiecki", "francuski", "czeski");
        UiLanguage.ItemsSource = Lang.All.Select(l => l.Name).ToList();
        ShowLanguage();
        UiLanguage.SelectionChanged += (_, _) => { if (UiLanguage.SelectedIndex >= 0 && Lang.All[UiLanguage.SelectedIndex].Code is var code && code != settings.UiLanguage) LanguagePicked?.Invoke(code); };

        Web.IsChecked = s.WebSearch;
        MaxPhotos.SelectedItem = s.MaxPhotos;
        Market.SelectedItem = s.MarketInfo;
        Length.SelectedItem = new Choice(s.Length);
        Strategy.SelectedItem = new Choice(s.Strategy);
        ListingLanguage.SelectedItem = new Choice(s.Language);
        Emoji.IsChecked = s.Emoji;
        Tags.IsChecked = s.Hashtags;
        TagCount.SelectedItem = s.HashtagCount;
        FooterText.Text = s.Footer;
        Extra.Text = s.ExtraInstructions;
        DataPath.Text = st.Root;
        ThemeList.ItemsSource = Theme.All;
        ThemeList.SelectedItem = Theme.Get(s.Theme);
        ThemeList.SelectionChanged += (_, _) =>
        {
            if (ThemeList.SelectedItem is not Theme t) return;
            settings.Theme = t.Name;
            Theme.Apply(t.Name);
            Save();
        };
        Offer(Stale, StaleOptions, s.StaleDays, 30);
        Offer(Wheel, WheelOptions, s.WheelItems, 1);
        Goal.Text = s.MonthlyGoal;
        ExtraCost.Text = s.DefaultExtraCost;
        CopyPrice.IsChecked = s.SoldPriceFromListing;

        Provider.ItemsSource = ProviderInfo.All;
        Provider.SelectedItem = ProviderInfo.Get(s.Provider);

        // Każda zmiana zapisuje się po opuszczeniu pola.
        LostKeyboardFocus += (_, _) => Save();
    }

    public static readonly Dictionary<int, string> StaleOptions = new() { [0] = "nigdy", [14] = "14 dniach", [30] = "30 dniach", [60] = "60 dniach", [90] = "90 dniach" };

    public static readonly Dictionary<int, string> WheelOptions = new() { [1] = "1 przedmiot", [2] = "2 przedmioty", [3] = "3 przedmioty", [4] = "4 przedmioty", [5] = "5 przedmiotów", [8] = "8 przedmiotów", [0] = "tyle, co w Windows" };

    static void Offer(ComboBox box, Dictionary<int, string> options, int now, int usual)
    {
        box.ItemsSource = Choice.Of([.. options.Values]);
        box.SelectedItem = new Choice(options.GetValueOrDefault(now, options[usual]));
    }

    static int Chosen(ComboBox box, Dictionary<int, string> options, int now) => options.FirstOrDefault(o => o.Value == (box.SelectedItem as Choice)?.Key, new(now, "")).Key;

    void Provider_Changed(object s, SelectionChangedEventArgs e)
    {
        if (Provider.SelectedItem is not ProviderInfo p) return;
        Collect(); // zachowuje klucz poprzedniego dostawcy
        shown = null;
        settings.Provider = p.Id;
        var v = settings.For(p.Id);
        Help.Text = T(p.Help);
        Url.Text = v.BaseUrl;
        UrlPanel.Visibility = p.Id == "custom" ? Visibility.Visible : Visibility.Collapsed;
        GetKey.Visibility = p.KeyUrl.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Key.Password = Storage.Decrypt(v.EncryptedKey);
        Model.ItemsSource = p.Models;
        Model.Text = v.Model;
        Web.IsEnabled = p.CanSearch;
        TestResult.Visibility = Visibility.Collapsed;
        shown = p.Id;
        Save();
    }

    void Collect()
    {
        if (shown is null) return;
        var p = settings.For(shown);
        p.Model = Model.Text.Trim();
        p.BaseUrl = shown == "custom" ? Url.Text.Trim() : ProviderInfo.Get(shown).BaseUrl;
        var key = Key.Password.Trim();
        if (key != Storage.Decrypt(p.EncryptedKey)) p.EncryptedKey = Storage.Encrypt(key);
        settings.WebSearch = Web.IsChecked == true;
        settings.MaxPhotos = MaxPhotos.SelectedItem as int? ?? settings.MaxPhotos;
        settings.Market = (Market.SelectedItem as MarketInfo)?.Name ?? settings.Market;
        settings.Length = (Length.SelectedItem as Choice)?.Key ?? settings.Length;
        settings.Strategy = (Strategy.SelectedItem as Choice)?.Key ?? settings.Strategy;
        settings.Language = (ListingLanguage.SelectedItem as Choice)?.Key ?? settings.Language;
        settings.Emoji = Emoji.IsChecked == true;
        settings.Hashtags = Tags.IsChecked == true;
        settings.HashtagCount = TagCount.SelectedItem as int? ?? settings.HashtagCount;
        settings.Footer = FooterText.Text;
        settings.ExtraInstructions = Extra.Text;
        settings.StaleDays = Chosen(Stale, StaleOptions, settings.StaleDays);
        settings.WheelItems = Chosen(Wheel, WheelOptions, settings.WheelItems);
        settings.MonthlyGoal = Goal.Text.Trim();
        settings.DefaultExtraCost = ExtraCost.Text.Trim();
        settings.SoldPriceFromListing = CopyPrice.IsChecked == true;
    }

    /// <summary>Pokazuje język, w którym program jest teraz.</summary>
    public void ShowLanguage() => UiLanguage.SelectedIndex = Array.FindIndex(Lang.All, l => l.Code == settings.UiLanguage);

    /// <summary>Od teraz ustawienia zapisuje inne okno.</summary>
    public void Release() => shown = null;

    public void Save()
    {
        if (shown is null) return;
        Collect();
        try { storage.SaveSettings(settings); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Result(T("Nie udało się zapisać ustawień: ") + e.Message, false); }
    }

    async void Test_Click(object s, RoutedEventArgs e)
    {
        Save();
        var id = shown;
        TestButton.IsEnabled = false;
        Result(T("Sprawdzam…"), true);
        try
        {
            using var ai = AiClient.From(settings);
            var models = await ai.ModelsAsync(CancellationToken.None);
            if (id != shown) return;
            var chosen = Model.Text.Trim();
            Model.ItemsSource = models;
            Model.Text = chosen;
            var known = models.Contains(chosen) || models.Contains(chosen + ":latest");
            Result(known ? F($"Połączono. Model {chosen} jest dostępny.") : F($"Połączono, ale na liście nie ma modelu „{chosen}”. Wybierz inny z listy ({models.Count})."), known);
        }
        catch (AiException x) { if (id == shown) Result(x.Message, false); }
        finally { TestButton.IsEnabled = true; }
    }

    void Result(string text, bool ok)
    {
        TestResult.Text = text;
        TestResult.SetResourceReference(TextBlock.ForegroundProperty, ok ? "Accent" : "Danger");
        TestResult.Visibility = Visibility.Visible;
    }

    public event Action<CloudPlace?>? CloudOn;
    public event Action? CloudOff, CloudNow;
    public event Action<FrameworkElement>? CloudLoad;
    void CloudNow_Click(object s, RoutedEventArgs e) => CloudNow?.Invoke();
    void CloudOff_Click(object s, RoutedEventArgs e) => CloudOff?.Invoke();
    void CloudLoad_Click(object s, RoutedEventArgs e) => CloudLoad?.Invoke((FrameworkElement)s);

    public void ShowData() => Tabs.SelectedIndex = Tabs.Items.Count - 1;

    public void ShowCloud(string text, string color)
    {
        CloudState.Text = text;
        CloudState.SetResourceReference(TextBlock.ForegroundProperty, color);
        var on = settings.CloudName.Length > 0;
        CloudOnRow.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        CloudOffRow.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Przyciski włączania: po jednym na znaleziony dysk i jeden na dowolny folder.</summary>
    public void ShowPlaces(List<CloudPlace> places)
    {
        CloudOffRow.Children.Clear();
        void Put(string text, bool primary, Action click)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
            if (primary) b.Style = (Style)FindResource("Primary");
            b.Click += (_, _) => click();
            CloudOffRow.Children.Add(b);
        }
        foreach (var p in places) Put(F($"Włącz: {T(p.Name)}"), p == places[0], () => CloudOn?.Invoke(p));
        if (places.Count == 0) Put(T("Pobierz Dysk Google"), true, () => MainWindow.Open("https://www.google.com/drive/download/"));
        Put(T("Wybierz inny folder…"), false, () => CloudOn?.Invoke(null));
    }

    public event Action? SaveFile;
    public event Action? LoadFile;
    void Save_Click(object s, RoutedEventArgs e) => SaveFile?.Invoke();
    void Load_Click(object s, RoutedEventArgs e) => LoadFile?.Invoke();

    public void ShowAi() => Tabs.SelectedIndex = 1;

    void GetKey_Click(object s, RoutedEventArgs e) => MainWindow.Open(ProviderInfo.Get(settings.Provider).KeyUrl);
    void Data_Click(object s, RoutedEventArgs e) => MainWindow.Open(storage.Root);

    void Close_Click(object s, RoutedEventArgs e) { Save(); Closed?.Invoke(); }

    void Preview_Click(object s, RoutedEventArgs e)
    {
        Save();
        Preview.Text = Prompt.System(settings, settings.WebSearch && ProviderInfo.Get(settings.Provider).CanSearch);
        Preview.Visibility = Preview.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    }
}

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

    public SettingsView() => InitializeComponent();

    public void Init(AppSettings s, Storage st)
    {
        settings = s;
        storage = st;
        MaxPhotos.ItemsSource = new[] { 1, 2, 3, 4, 6, 8, 10, 12, 16, 20 };
        TagCount.ItemsSource = new[] { 3, 5, 8, 10, 15 };
        Market.ItemsSource = MarketInfo.All;
        Length.ItemsSource = new[] { "Krótki", "Standardowy", "Rozbudowany" };
        Strategy.ItemsSource = new[] { "Szybka sprzedaż", "Zbalansowana", "Maksymalny zysk" };
        Lang.ItemsSource = new[] { "polski", "angielski", "niemiecki", "francuski", "czeski" };

        Web.IsChecked = s.WebSearch;
        MaxPhotos.SelectedItem = s.MaxPhotos;
        Market.SelectedItem = s.MarketInfo;
        Length.SelectedItem = s.Length;
        Strategy.SelectedItem = s.Strategy;
        Lang.SelectedItem = s.Language;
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
        Stale.ItemsSource = StaleOptions.Values;
        Stale.SelectedItem = StaleOptions.GetValueOrDefault(s.StaleDays, StaleOptions[30]);
        Goal.Text = s.MonthlyGoal;
        ExtraCost.Text = s.DefaultExtraCost;
        CopyPrice.IsChecked = s.SoldPriceFromListing;

        Provider.ItemsSource = ProviderInfo.All;
        Provider.SelectedItem = ProviderInfo.Get(s.Provider);

        // Każda zmiana zapisuje się po opuszczeniu pola.
        LostKeyboardFocus += (_, _) => Save();
    }

    static readonly Dictionary<int, string> StaleOptions = new() { [0] = "nigdy", [14] = "14 dniach", [30] = "30 dniach", [60] = "60 dniach", [90] = "90 dniach" };

    void Provider_Changed(object s, SelectionChangedEventArgs e)
    {
        if (Provider.SelectedItem is not ProviderInfo p) return;
        Collect(); // zachowuje klucz poprzedniego dostawcy
        shown = null;
        settings.Provider = p.Id;
        var v = settings.For(p.Id);
        Help.Text = p.Help;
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
        settings.Length = Length.SelectedItem as string ?? settings.Length;
        settings.Strategy = Strategy.SelectedItem as string ?? settings.Strategy;
        settings.Language = Lang.SelectedItem as string ?? settings.Language;
        settings.Emoji = Emoji.IsChecked == true;
        settings.Hashtags = Tags.IsChecked == true;
        settings.HashtagCount = TagCount.SelectedItem as int? ?? settings.HashtagCount;
        settings.Footer = FooterText.Text;
        settings.ExtraInstructions = Extra.Text;
        settings.StaleDays = StaleOptions.FirstOrDefault(o => o.Value == (string?)Stale.SelectedItem, new(settings.StaleDays, "")).Key;
        settings.MonthlyGoal = Goal.Text.Trim();
        settings.DefaultExtraCost = ExtraCost.Text.Trim();
        settings.SoldPriceFromListing = CopyPrice.IsChecked == true;
    }

    public void Save()
    {
        if (shown is null) return;
        Collect();
        try { storage.SaveSettings(settings); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Result("Nie udało się zapisać ustawień: " + e.Message, false); }
    }

    async void Test_Click(object s, RoutedEventArgs e)
    {
        Save();
        var id = shown;
        TestButton.IsEnabled = false;
        Result("Sprawdzam…", true);
        try
        {
            using var ai = AiClient.From(settings);
            var models = await ai.ModelsAsync(CancellationToken.None);
            if (id != shown) return;
            var chosen = Model.Text.Trim();
            Model.ItemsSource = models;
            Model.Text = chosen;
            var known = models.Contains(chosen) || models.Contains(chosen + ":latest");
            Result(known ? $"Połączono. Model {chosen} jest dostępny." : $"Połączono, ale na liście nie ma modelu „{chosen}”. Wybierz inny z listy ({models.Count}).", known);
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

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace VntdWardrobe;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Raise(name);
    }

    protected void Raise(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>Jedna rzecz z szafy razem z całym ogłoszeniem.</summary>
public class Listing : Observable
{
    public static readonly string[] Conditions =
        ["Nowy z metką", "Nowy bez metki", "Bardzo dobry", "Dobry", "Zadowalający"];
    public static readonly string[] Packages = ["Mała", "Średnia", "Duża"];
    public static readonly string[] Statuses = ["Szkic", "Gotowe", "Wystawione", "Sprzedane"];

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime Created { get; set; } = DateTime.Now;
    public ObservableCollection<string> Photos { get; set; } = [];

    public string Status { get; set { if (value is not null) Set(ref field, value); } } = "Szkic"; // lista wyboru bywa chwilowo pusta
    public string Hints { get; set => Set(ref field, value); } = "";

    public string Title { get; set { Set(ref field, value); Raise(nameof(DisplayTitle)); } } = "";
    public string Description { get; set => Set(ref field, value); } = "";
    public string Hashtags { get; set => Set(ref field, value); } = "";
    public string Category { get; set => Set(ref field, value); } = "";
    public string Brand { get; set => Set(ref field, value); } = "";
    public string Size { get; set => Set(ref field, value); } = "";
    public string Condition { get; set => Set(ref field, value ?? ""); } = "";
    public string Colors { get; set => Set(ref field, value); } = "";
    public string Material { get; set => Set(ref field, value); } = "";
    public string Package { get; set => Set(ref field, value ?? ""); } = "";
    public string Price { get; set { Set(ref field, value); Raise(nameof(DisplayPrice)); } } = "";
    public string Currency { get; set { Set(ref field, value); Raise(nameof(DisplayPrice)); } } = "zł";

    public Valuation? Valuation { get; set => Set(ref field, value); }
    public List<string> Missing { get; set => Set(ref field, value); } = [];
    public List<string> PhotoTips { get; set => Set(ref field, value); } = [];

    /// <summary>Zakup, do którego należy ta karta.</summary>
    [JsonIgnore] public Purchase? Owner { get; set { Set(ref field, value); Raise(nameof(DisplayTitle)); } }

    [JsonIgnore] public string DisplayTitle => !string.IsNullOrWhiteSpace(Title) ? Title : Owner?.DisplayName ?? T("Przedmiot bez nazwy");
    public void RaiseTitle() => Raise(nameof(DisplayTitle));
    [JsonIgnore] public string DisplayPrice => string.IsNullOrWhiteSpace(Price) ? T("bez ceny") : Amount.With(Price, Currency);

    /// <summary>Opis dokładnie w takiej postaci, w jakiej trafia do Vinted.</summary>
    [JsonIgnore]
    public string FullDescription =>
        string.Join("\n\n", new[] { Description.Trim(), Hashtags.Trim() }.Where(s => s.Length > 0));
}

public class Valuation
{
    public decimal Min { get; set; }
    public decimal Recommended { get; set; }
    public decimal Max { get; set; }
    public decimal Quick { get; set; }
    public string Confidence { get; set; } = "";
    public string Reasoning { get; set; } = "";
    public string SearchPhrase { get; set; } = "";
    /// <summary>true tylko wtedy, gdy AI faktycznie szukało w internecie.</summary>
    public bool UsedWeb { get; set; }
    public List<WebSource> Sources { get; set; } = [];
    public string Model { get; set; } = "";
    public string Currency { get; set; } = "zł";
}

public record WebSource(string Title, string Url);

public class ProviderSettings
{
    public string Model { get; set; } = "";
    public string BaseUrl { get; set; } = "";
    /// <summary>Klucz zaszyfrowany przez Windows (DPAPI), nigdy jawny tekst.</summary>
    public string EncryptedKey { get; set; } = "";
}

/// <summary>Grupy z kolejnością, kolorami i ikonkami. Trafiają do pliku z kopią danych.</summary>
public record GroupLook(List<string> Groups, List<string> Order, Dictionary<string, int> Colors, Dictionary<string, string> Icons);

public class AppSettings
{
    public string Provider { get; set; } = "gemini";
    public Dictionary<string, ProviderSettings> Providers { get; set; } = [];

    public bool WebSearch { get; set; } = true;
    public string Market { get; set; } = "Polska (vinted.pl, zł)";
    public string Language { get; set; } = "polski";
    public string Length { get; set; } = "Standardowy";
    public string Strategy { get; set; } = "Zbalansowana";
    public bool Emoji { get; set; } = true;
    public bool Hashtags { get; set; } = true;
    public int HashtagCount { get; set; } = 8;
    public int MaxPhotos { get; set; } = 8;
    public string Footer { get; set; } = "";
    public string ExtraInstructions { get; set; } = "";

    /// <summary>Język programu: „pl” albo „en”. Pusty tylko w ustawieniach ze starszej wersji.</summary>
    public string UiLanguage { get; set; } = "";
    public string Theme { get; set; } = "Morski";
    public int StaleDays { get; set; } = 30;
    public string DefaultExtraCost { get; set; } = "";
    public string MonthlyGoal { get; set; } = "";
    public bool SoldPriceFromListing { get; set; } = true;
    /// <summary>Kolory grup towaru: nazwa grupy małymi literami i numer koloru.</summary>
    public Dictionary<string, int> GroupColors { get; set; } = [];
    public Dictionary<string, string> GroupIcons { get; set; } = [];
    public List<string> GroupOrder { get; set; } = [];
    /// <summary>Wszystkie grupy, także puste.</summary>
    public List<string> Groups { get; set; } = [];
    public int StockSort { get; set; }
    public bool StockSortReversed { get; set; }
    public bool OnTop { get; set; }
    /// <summary>O ile przedmiotów przesuwa listę jeden ruch kółka. Zero to ustawienie z Windows.</summary>
    public int WheelItems { get; set; } = 1;
    /// <summary>Nazwa dysku w chmurze, na który idzie automatyczna kopia. Pusta, gdy wyłączona.</summary>
    public string CloudName { get; set; } = "";
    public string CloudRoot { get; set; } = "";

    /// <summary>Ustawienia pierwszego uruchomienia. Po angielsku rynek i język ogłoszeń idą za krajem z Windows.</summary>
    public static AppSettings First(string language, string region)
    {
        var s = new AppSettings { UiLanguage = language };
        if (language == "pl") return s;
        var market = MarketInfo.All.FirstOrDefault(m => m.Region == region) ?? MarketInfo.All[^1];
        (s.Market, s.Language) = (market.Name, market.Language);
        return s;
    }

    public GroupLook Look() => new([.. Groups], [.. GroupOrder], new(GroupColors), new(GroupIcons));

    /// <summary>Przejmuje wygląd grup z pliku. Przy dołączaniu grupy, które już tu są, zostają przy swoim.</summary>
    public void Take(GroupLook look, bool replace)
    {
        // Te kolekcje są współdzielone z resztą programu, więc zmienia się ich zawartość, a nie obiekty.
        if (replace) { Groups.Clear(); GroupOrder.Clear(); GroupColors.Clear(); GroupIcons.Clear(); }
        foreach (var g in look.Groups ?? []) if (!Groups.Contains(g, StringComparer.CurrentCultureIgnoreCase)) Groups.Add(g);
        foreach (var g in look.Order ?? []) if (!GroupOrder.Contains(g)) GroupOrder.Add(g);
        foreach (var (g, color) in look.Colors ?? []) GroupColors.TryAdd(g, color);
        foreach (var (g, icon) in look.Icons ?? []) GroupIcons.TryAdd(g, icon);
    }

    public ProviderSettings For(string id)
    {
        if (!Providers.TryGetValue(id, out var p)) Providers[id] = p = new ProviderSettings();
        var info = ProviderInfo.Get(id);
        if (string.IsNullOrWhiteSpace(p.Model)) p.Model = info.DefaultModel;
        if (string.IsNullOrWhiteSpace(p.BaseUrl)) p.BaseUrl = info.BaseUrl;
        return p;
    }

    [JsonIgnore] public MarketInfo MarketInfo => MarketInfo.All.FirstOrDefault(m => m.Name == Market) ?? MarketInfo.All[0];
}

/// <param name="Region">Kod kraju w Windows.</param>
/// <param name="Language">Język, w którym się tam wystawia.</param>
public record MarketInfo(string Name, string Domain, string Currency, string Region, string Language)
{
    public override string ToString() => T(Name);
    public static readonly MarketInfo[] All =
    [
        new("Polska (vinted.pl, zł)", "www.vinted.pl", "zł", "PL", "polski"),
        new("Niemcy (vinted.de, €)", "www.vinted.de", "€", "DE", "niemiecki"),
        new("Francja (vinted.fr, €)", "www.vinted.fr", "€", "FR", "francuski"),
        new("Czechy (vinted.cz, Kč)", "www.vinted.cz", "Kč", "CZ", "czeski"),
        new("Wielka Brytania (vinted.co.uk, £)", "www.vinted.co.uk", "£", "GB", "angielski"),
    ];
}

public record ProviderInfo(string Id, string Name, string DefaultModel, string[] Models, string BaseUrl,
    string KeyUrl, string Help, bool CanSearch)
{
    public static readonly ProviderInfo[] All =
    [
        new("gemini", "Google Gemini", "gemini-3.8-flash",
            ["gemini-3.8-flash", "gemini-3.6-flash", "gemini-3.1-flash-lite", "gemini-3.1-pro-preview"],
            "https://generativelanguage.googleapis.com/v1beta", "https://aistudio.google.com/apikey",
            "Najlepszy na start: modele Flash mają darmowy limit. Kliknij „Zdobądź klucz”, zaloguj się kontem Google, wybierz „Create API key” i wklej klucz tutaj. Wyszukiwanie cen w internecie wymaga w Gemini 3 włączonych płatności. Bez nich program wyceni rzecz z samej wiedzy AI.", true),
        new("openai", "OpenAI (ChatGPT)", "gpt-6.2-sol",
            ["gpt-6.2-sol", "gpt-6.3-astra", "gpt-6.1-terra", "gpt-6-luna"],
            "https://api.openai.com/v1", "https://platform.openai.com/api-keys",
            "Płatne za użycie. Abonament ChatGPT Plus nie obejmuje API, potrzebne są osobne środki na koncie platform.openai.com.", true),
        new("claude", "Anthropic Claude", "claude-sonnet-5-6",
            ["claude-sonnet-5-6", "claude-opus-5-6", "claude-haiku-5-5"],
            "https://api.anthropic.com/v1", "https://platform.claude.com/settings/keys",
            "Płatne za użycie. Abonament Claude nie obejmuje API, potrzebne są osobne środki w Claude Console.", true),
        new("custom", "Inny / lokalny (Ollama, OpenRouter…)", "",
            [], "http://127.0.0.1:11434/v1", "",
            "Dowolny serwer zgodny z OpenAI Chat Completions. Podaj adres i nazwę modelu, który widzi obrazy. Lokalna Ollama nie wymaga klucza. Bez wyszukiwania w internecie.", false),
    ];

    public override string ToString() => T(Name);
    public static ProviderInfo Get(string id) => All.FirstOrDefault(p => p.Id == id) ?? All[0];
}

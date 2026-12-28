using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace VntdWardrobe;

/// <summary>Jedna kupiona rzecz: ile kosztowała, za ile poszła i do którego ogłoszenia należy.</summary>
public class Purchase : Observable
{
    public const string InStock = "Na stanie", Listed = "Wystawione", SoldStatus = "Sprzedane";
    public static readonly string[] Statuses = [InStock, Listed, SoldStatus];

    /// <summary>Po ilu dniach towar zalega. 0 wyłącza przypominanie. Ustawiane z ustawień programu.</summary>
    public static int StaleDays = 30;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime Created { get; set; } = DateTime.Now;
    /// <summary>Ostatnia zmiana przedmiotu, ogłoszenia albo zdjęć.</summary>
    public DateTime? Edited { get; set; }
    public string Currency { get; set; } = "zł";

    /// <summary>Tylko do wczytania danych ze starszych wersji. Zdjęcia są teraz na karcie.</summary>
    public string Photo { get; set => Set(ref field, value); } = "";
    public string Name { get; set { Set(ref field, value); Raise(nameof(DisplayName)); } } = "";
    public string Group { get; set { Set(ref field, (value ?? "").Trim()); Raise(nameof(Meta)); } } = "";
    public string Source { get; set => Set(ref field, value); } = "";
    public string Note { get; set => Set(ref field, value); } = "";
    public string ListingId { get; set => Set(ref field, value); } = "";

    // Kwoty są tekstem, żeby pole nie poprawiało użytkownika w trakcie pisania.
    public string Cost { get; set { Set(ref field, value); Recalc(); } } = "";
    public string Extra { get; set { Set(ref field, value); Recalc(); } } = "";
    public string SoldPrice { get; set { Set(ref field, value); Recalc(); } } = "";
    public string Status { get; set { if (value is null) return; Set(ref field, value); Recalc(); } } = InStock; // lista wyboru bywa chwilowo pusta
    public DateTime Bought { get; set { Set(ref field, value); Recalc(); } } = DateTime.Today;
    public DateTime? Sold { get; set { Set(ref field, value); Recalc(); } }

    /// <summary>Karta ze zdjęciami i ogłoszeniem.</summary>
    [JsonIgnore] public Listing? Card { get; set { Set(ref field, value); Raise(nameof(DisplayName)); } }

    [JsonIgnore] public bool IsSold => Status == SoldStatus;
    [JsonIgnore] public decimal? TotalCost => Amount.Parse(Cost) is { } c ? c + (Amount.Parse(Extra) ?? 0) : null;
    [JsonIgnore] public decimal? Revenue => IsSold ? Amount.Parse(SoldPrice) : null;
    /// <summary>Koszt do liczenia zysku: puste pole to zero. Null tylko wtedy, gdy wpisano coś, co nie jest kwotą.</summary>
    [JsonIgnore] public decimal? Paid => string.IsNullOrWhiteSpace(Cost) ? Amount.Parse(Extra) ?? 0 : TotalCost;
    [JsonIgnore] public decimal? Profit => Revenue - Paid;
    [JsonIgnore] public int Days => Math.Max(0, ((IsSold ? Sold ?? DateTime.Today : DateTime.Today) - Bought.Date).Days);
    [JsonIgnore] public bool IsStale => !IsSold && StaleDays > 0 && Days >= StaleDays;
    [JsonIgnore] public bool IsIncomplete => TotalCost is null || (IsSold && Revenue is null);

    [JsonIgnore] public string DisplayName => !string.IsNullOrWhiteSpace(Name) ? Name : !string.IsNullOrWhiteSpace(Card?.Title) ? Card.Title : F($"Przedmiot z {Created:dd.MM, HH:mm}");
    public void RaiseName() => Raise(nameof(DisplayName));
    [JsonIgnore] public string Meta => F($"kupione {Bought:dd.MM.yyyy}");
    [JsonIgnore] public string Result => !IsSold ? (IsStale ? T("Zalega") : "") : Profit is { } p ? Amount.Signed(p, Currency)
        : Revenue is not null ? T("Błędny koszt") : string.IsNullOrWhiteSpace(SoldPrice) ? T("Wpisz cenę") : T("Błędna cena");
    [JsonIgnore] public string ResultNote => IsSold ? (Revenue is { } r ? F($"za {Amount.Text(r, Currency)}") : T("za ile sprzedane")) : Days == 0 ? T("od dziś") : Days == 1 ? T("leży 1 dzień") : F($"leży {Days} dni");
    /// <summary>Kolor wyniku: good, bad, warn albo nic.</summary>
    [JsonIgnore] public string Tone => Profit is { } p ? (p < 0 ? "bad" : "good") : IsSold ? "warn" : IsStale ? "bad" : ""; // zalegające jak ich filtr
    [JsonIgnore] public string LinkLabel => DisplayName + (TotalCost is { } c ? $" ({Amount.Text(c, Currency)})" : "");

    public void Recalc()
    {
        foreach (var n in (string[])[nameof(IsSold), nameof(Profit), nameof(Result), nameof(ResultNote), nameof(Tone), nameof(Meta)]) Raise(n);
    }
}

/// <summary>Kolejność listy towaru. Każda ma nazwę zwykłą i odwróconą.</summary>
public static class StockSort
{
    static readonly (string Name, string Reversed)[] All =
    [
        ("Najnowsze", "Najstarsze"), ("Ostatnio edytowane", "Najdawniej edytowane"), ("Najdłużej leżące", "Najkrócej leżące"),
        ("Największy zysk", "Najmniejszy zysk"), ("Najwyższy koszt", "Najniższy koszt"), ("Nazwa A-Z", "Nazwa Z-A"),
    ];

    public static string[] Names(bool reversed) => [.. All.Select(s => T(reversed ? s.Reversed : s.Name))];

    /// <summary>Przedmioty bez kwoty, a przy leżących także sprzedane, zostają na końcu w obu kierunkach.</summary>
    public static List<Purchase> Apply(IEnumerable<Purchase> items, int sort, bool reversed)
    {
        var byName = StringComparer.CurrentCultureIgnoreCase;
        return sort switch
        {
            1 => By(items, _ => false, p => p.Edited ?? p.Created, p => p.Created, !reversed),
            2 => By(items, p => p.IsSold, p => p.Bought, p => p.Created, reversed),
            3 => By(items, p => p.Profit is null, p => p.Profit ?? 0, p => p.Created, !reversed),
            4 => By(items, p => p.TotalCost is null, p => p.TotalCost ?? 0, p => p.Created, !reversed),
            5 => [.. reversed ? items.OrderByDescending(p => p.DisplayName, byName) : items.OrderBy(p => p.DisplayName, byName)],
            _ => By(items, _ => false, p => p.Bought, p => p.Created, !reversed),
        };
    }

    static List<Purchase> By<T>(IEnumerable<Purchase> items, Func<Purchase, bool> last, Func<Purchase, T> key, Func<Purchase, DateTime> then, bool down)
    {
        var rows = items.OrderBy(last);
        return [.. down ? rows.ThenByDescending(key).ThenByDescending(then) : rows.ThenBy(key).ThenBy(then)];
    }
}

public static class Amount
{
    /// <summary>Czyta „12,50”, „12.5 zł”, „1 200” i „1.200,50”. Zwraca null, gdy to nie jest kwota.</summary>
    public static decimal? Parse(string? text)
    {
        var t = new string((text ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray());
        foreach (var unit in (string[])["zł", "pln", "eur", "€", "kč", "£"])
            if (t.EndsWith(unit, StringComparison.OrdinalIgnoreCase)) { t = t[..^unit.Length]; break; }
        if (t.Length == 0 || t.Any(c => !char.IsAsciiDigit(c) && c is not (',' or '.'))) return null;
        var cut = t.LastIndexOfAny([',', '.']);
        // Trzy cyfry po ostatnim znaku to tysiące, bo ceny nie mają trzech miejsc po przecinku.
        if (cut >= 0 && t.Length - cut - 1 == 3) cut = -1;
        static string Digits(string s) => s.Replace(",", "").Replace(".", "");
        var number = cut < 0 ? Digits(t) : Digits(t[..cut]) + "." + t[(cut + 1)..];
        return decimal.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    public static string Text(decimal d, string currency) => With(d.ToString(d == Math.Truncate(d) ? "#,0" : "#,0.00", Lang.Culture), currency);
    /// <summary>Kwota z walutą. Po angielsku funt i euro stoją przed kwotą.</summary>
    public static string With(string number, string currency) => !Lang.English || currency is not ("£" or "€") ? number + " " + currency
        : number.StartsWith('-') ? "-" + currency + number[1..] : currency + number;
    public static string Signed(decimal d, string currency) => (d > 0 ? "+" : "") + Text(d, currency);
}

public record Totals(decimal Spent, int BoughtCount, decimal Revenue, int SoldCount, decimal Profit, decimal ProfitCost,
    decimal Frozen, int StockCount, int Incomplete, int OtherCurrency, double? AverageDays);

/// <summary>Łączy zakupy z ogłoszeniami, pilnuje wspólnego statusu i liczy pieniądze.</summary>
public class Ledger(ICollection<Purchase> purchases, ICollection<Listing> listings, AppSettings settings)
{
    public static readonly string[] Periods = ["Cały czas", "Ten miesiąc", "Poprzedni miesiąc", "Ostatnie 30 dni", "Ten rok"];

    /// <summary>Cofanie przywraca wszystkie pola samo, więc nic nie może się wtedy przeliczać.</summary>
    public bool Paused { get; set; }

    public Purchase? Of(Listing l) => purchases.FirstOrDefault(p => p.ListingId == l.Id);
    public Listing? Of(Purchase p) => p.ListingId.Length == 0 ? null : listings.FirstOrDefault(l => l.Id == p.ListingId);

    public void Watch(Listing l) => l.PropertyChanged += (_, e) =>
    {
        if (!Paused && e.PropertyName == nameof(Listing.Status) && Of(l) is { } p) p.Status = StatusFor(l);
        if (e.PropertyName == nameof(Listing.Title)) l.Owner?.RaiseName();
    };

    public void Watch(Purchase p) => p.PropertyChanged += (_, e) =>
    {
        if (e.PropertyName == nameof(Purchase.DisplayName)) p.Card?.RaiseTitle();
        if (Paused || e.PropertyName != nameof(Purchase.Status)) return;
        var l = Of(p);
        if (p.IsSold)
        {
            p.Sold = DateTime.Today;
            if (settings.SoldPriceFromListing && p.SoldPrice.Length == 0 && l is not null && l.Currency == p.Currency && Amount.Parse(l.Price) is not null)
                p.SoldPrice = l.Price;
        }
        if (l is not null && StatusFor(l) != p.Status)
            l.Status = p.Status == Purchase.InStock ? (l.Description.Length > 0 ? T("Gotowe") : "Szkic") : p.Status;
    };

    static string StatusFor(Listing l) => l.Status is Purchase.SoldStatus or Purchase.Listed ? l.Status : Purchase.InStock;

    /// <summary>Jedno ogłoszenie ma najwyżej jeden zakup. Przy różnych statusach wygrywa dalszy etap.</summary>
    public void Link(Purchase p, Listing l)
    {
        if (Of(l) is { } old && old != p) old.ListingId = "";
        Cards.Bind(p, l);
        FillName(l);
        var stage = Math.Max(Array.IndexOf(Purchase.Statuses, p.Status), Array.IndexOf(Purchase.Statuses, StatusFor(l)));
        p.Status = Purchase.Statuses[stage];
        if (StatusFor(l) != p.Status) l.Status = p.Status;
    }

    /// <summary>Zakup bez nazwy przejmuje tytuł ogłoszenia.</summary>
    public void FillName(Listing l)
    {
        if (Of(l) is { } p && string.IsNullOrWhiteSpace(p.Name)) p.Name = l.Title;
    }

    public static (DateTime from, DateTime to) Range(string period, DateTime today)
    {
        var month = new DateTime(today.Year, today.Month, 1);
        return period switch
        {
            "Ten miesiąc" => (month, month.AddMonths(1)),
            "Poprzedni miesiąc" => (month.AddMonths(-1), month),
            "Ostatnie 30 dni" => (today.AddDays(-29), today.AddDays(1)),
            "Ten rok" => (new DateTime(today.Year, 1, 1), new DateTime(today.Year + 1, 1, 1)),
            _ => (DateTime.MinValue, DateTime.MaxValue),
        };
    }

    public static bool InRange(DateTime? d, (DateTime from, DateTime to) r) => d >= r.from && d < r.to;

    /// <summary>Wydatki liczą się po dacie zakupu, przychód i zysk po dacie sprzedaży, a towar na stanie zawsze na dziś.</summary>
    public static Totals Sum(IEnumerable<Purchase> items, (DateTime from, DateTime to) range, string currency)
    {
        var all = items.ToList();
        var own = all.Where(p => p.Currency == currency).ToList();
        var bought = own.Where(p => InRange(p.Bought, range)).ToList();
        var sold = own.Where(p => p.IsSold && InRange(p.Sold ?? p.Bought, range)).ToList();
        var full = sold.Where(p => p.Profit is not null).ToList();
        var stock = own.Where(p => !p.IsSold).ToList();
        return new Totals(
            bought.Sum(p => p.TotalCost ?? 0), bought.Count,
            sold.Sum(p => p.Revenue ?? 0), sold.Count,
            full.Sum(p => p.Profit!.Value), full.Sum(p => p.Paid!.Value),
            stock.Sum(p => p.TotalCost ?? 0), stock.Count,
            bought.Concat(sold).Concat(stock).Distinct().Count(p => p.IsIncomplete), all.Count - own.Count,
            sold.Count > 0 ? sold.Average(p => p.Days) : null);
    }

    /// <summary>Zysk według miesiąca sprzedaży, od najstarszego do bieżącego.</summary>
    public static List<(DateTime Month, decimal Profit)> Monthly(IEnumerable<Purchase> items, string currency, DateTime today, int months)
    {
        var sums = items.Where(p => p.Currency == currency && p.Profit is not null)
            .GroupBy(p => (p.Sold ?? p.Bought) is var d ? new DateTime(d.Year, d.Month, 1) : default).ToDictionary(g => g.Key, g => g.Sum(p => p.Profit!.Value));
        var now = new DateTime(today.Year, today.Month, 1);
        return Enumerable.Range(1 - months, months).Select(i => now.AddMonths(i)).Select(m => (m, sums.GetValueOrDefault(m))).ToList();
    }

    /// <summary>Tabela dla Excela: po polsku średniki i przecinki dziesiętne, a po angielsku tak, jak ma ustawione Windows, bo tego oczekuje Excel.</summary>
    public static string Csv(IEnumerable<Purchase> items, CultureInfo? system = null)
    {
        var culture = Lang.English ? system ?? CultureInfo.CurrentCulture : Lang.Culture;
        var gap = Lang.English ? culture.TextInfo.ListSeparator : ";";
        static string Cell(string s)
        {
            s = s.ReplaceLineEndings(" ");
            if (s.Length > 0 && "=+-@".Contains(s[0])) s = "'" + s; // tekst nie może stać się formułą
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
        string Num(decimal? d) => d?.ToString("0.00", culture) is { } n ? n.Contains(gap) ? Cell(n) : n : "";
        var sb = new StringBuilder(T("Nazwa;Grupa;Status;Data zakupu;Koszt;Inne koszty;Data sprzedaży;Cena sprzedaży;Zysk;Waluta;Gdzie kupione;Notatka").Replace(";", gap)).Append("\r\n");
        foreach (var p in items)
            sb.AppendJoin(gap, Cell(p.DisplayName), Cell(p.Group), Cell(T(p.Status)), p.Bought.ToString("yyyy-MM-dd"), Num(Amount.Parse(p.Cost)), Num(Amount.Parse(p.Extra)),
                p.IsSold ? p.Sold?.ToString("yyyy-MM-dd") : "", Num(p.Revenue), Num(p.Profit), Cell(p.Currency), Cell(p.Source), Cell(p.Note)).Append("\r\n");
        return sb.ToString();
    }
}

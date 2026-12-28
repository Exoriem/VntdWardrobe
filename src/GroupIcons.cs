using System.Globalization;
using System.Text;
using System.Windows.Media;

namespace VntdWardrobe;

/// <summary>Ikonki grup. Bez wyboru ikonka jest dobierana po nazwie, np. „Buty zimowe” dostają but.</summary>
public static class GroupIcons
{
    /// <summary>Wybór „zamiast ikonki pierwsza litera nazwy”.</summary>
    public const string Letter = "Litera";

    // Rysunki na siatce 24 x 24, sama linia.
    static readonly (string Name, string Data, string Words)[] All =
    [
        ("Koszulka", "M8 3 L3 6 L5 11 L7.5 10 V21 H16.5 V10 L19 11 L21 6 L16 3 C15.5 5.4 8.5 5.4 8 3 Z", "koszulk t-shirt tshirt tee tiszert podkoszulk polo top blouse"),
        ("Bluza", "M8.5 4.5 L5.5 6 L3 17 L6 18 L7.5 12.5 V21 H16.5 V12.5 L18 18 L21 17 L18.5 6 L15.5 4.5 M8.5 4.5 C8.5 1.8 15.5 1.8 15.5 4.5 C15.5 7.5 13.5 9 12 9 C10.5 9 8.5 7.5 8.5 4.5 Z M9.5 17.5 L10.5 14.5 H13.5 L14.5 17.5", "bluz hoodie sweatshirt polar swet kardigan longsleeve cardigan sweater jumper pullover fleece"),
        ("Kurtka", "M9 3 L5.5 5 L3 17 L6 18 L7.5 12 V21 H16.5 V12 L18 18 L21 17 L18.5 5 L15 3 L12 7 Z M12 7 V21 M9.7 15 V17 M14.3 15 V17", "kurt jacket puchow wiatrowk bomber plaszcz kamizel parka marynark zakiet coat blazer vest gilet"),
        ("Koszula", "M8 3 L3 6 L5 11 L7.5 10 V21 H16.5 V10 L19 11 L21 6 L16 3 L12 6.5 Z M8 3 L9.3 8.3 L12 6.5 L14.7 8.3 L16 3 M12 6.5 V21", "koszul shirt button-up"),
        ("Spodnie", "M7 3 H17 L18.5 21 H14 L12 9.5 L10 21 H5.5 Z M6.8 6 H17.2", "spodni pants chinos cargo jeans dzins dres legins trouser jogger legging sweatpants"),
        ("Szorty", "M6 5 H18 L20 18 H13.5 L12 12.5 L10.5 18 H4 Z M5.6 8 H18.4", "szort spodenk shorts"),
        ("Sukienka", "M9 3 V6 L7.5 9.5 L9 12 L5 21 H19 L15 12 L16.5 9.5 L15 6 V3 C14.5 6 9.5 6 9 3 Z M9 12 H15", "sukien dress kombinezon jumpsuit"),
        ("Spódnica", "M8 5 H16 L20 19 H4 Z M7.2 8 H16.8 M10 8 L8.7 19 M14 8 L15.3 19", "spodnic skirt"),
        ("But", "M3 7.5 V18 H21 V15.5 C21 13.3 18 13 15.5 11.7 L11.5 7.5 C9.5 10 6 9.8 3 7.5 Z M3 15 H21 M10.7 11.4 L12.7 9.4 M12.9 13 L14.7 11.2", "but shoe trampk sneaker adidasy obuw mokasyn polbut kalosz kozak sandal klapk footwear boot trainer loafer slipper"),
        ("Szpilka", "M3.5 5 C7.5 7 10 14 15 14 C18.5 14 21 15 21 18 H14.5 C10.5 18 8 13.5 5.5 12 V20 H4 Z", "szpilk obcas czolenk heel stiletto"),
        ("Czapka", "M4 15 V13 C4 8.7 7 6 11 6 C15 6 18 8.7 18 13 V15 M4 15 H18 C20 15 21.5 16 22 18 C17 16.7 10 16.7 4 18 Z M11 6 V4.5 M11 6 C8.7 8 8 11 8 15", "czap cap bucket kapelusz szalik nakryc hat beanie scarf"),
        ("Torebka", "M5 9 H19 L20.5 20 H3.5 Z M8.5 12 V7.5 C8.5 3 15.5 3 15.5 7.5 V12", "toreb torb bag nerk saszetk portfel purse handbag wallet clutch"),
        ("Plecak", "M6 10 C6 6 8.5 5 12 5 C15.5 5 18 6 18 10 V21 H6 Z M9.5 5 V2.8 H14.5 V5 M9 21 V15 H15 V21 M9 10.5 H15", "plecak walizk backpack rucksack suitcase luggage"),
        ("Skarpetki", "M8.5 3 H16 V12.5 L11 19.5 C9 22.3 4.2 20 5.8 16.2 L8.5 12.5 Z M8.5 6.5 H16", "skarp bieliz rajstop sock underwear tights lingerie"),
        ("Zegarek", "M12 7 A5 5 0 1 1 11.99 7 Z M9 7.8 L9.5 3 H14.5 L15 7.8 M9 16.2 L9.5 21 H14.5 L15 16.2 M12 9.7 V12 L13.6 13", "zegar watch"),
        ("Okulary", "M2.5 14 A4 4 0 1 0 10.5 14 A4 4 0 1 0 2.5 14 Z M13.5 14 A4 4 0 1 0 21.5 14 A4 4 0 1 0 13.5 14 Z M10.5 13.5 C11 12.3 13 12.3 13.5 13.5 M2.5 13 L4.5 6.5 M21.5 13 L19.5 6.5", "okular glasses sunglasses eyewear"),
        ("Biżuteria", "M12 9 A6 6 0 1 1 11.99 9 Z M9 3 H15 L16.7 5.3 L12 9 L7.3 5.3 Z", "bizut pierscion naszyjn bransolet kolczyk akcesor jewel necklace bracelet earring accessor"),
        ("Dziecięce", "M12 8 A6 6 0 1 1 11.99 8 Z M7.3 10.2 A2.8 2.8 0 1 1 10.2 8.2 M16.7 10.2 A2.8 2.8 0 1 0 13.8 8.2 M10 13 V13.1 M14 13 V13.1 M10.6 16.6 C11.4 17.5 12.6 17.5 13.4 16.6", "dziec niemowl zabawk maskot kid kids baby babies child toy toys"),
        ("Sport", "M12 3 A9 9 0 1 1 11.99 3 Z M3 12 H21 M12 3 V21 M5.6 5.6 C9 9 9 15 5.6 18.4 M18.4 5.6 C15 9 15 15 18.4 18.4", "sport pilk trening silown rower football gym fitness training bike"),
        ("Gry", "M7.5 7 H16.5 C20 7 21.5 11 21.5 15 C21.5 18.5 18.5 18.5 16.5 15.5 H7.5 C5.5 18.5 2.5 18.5 2.5 15 C2.5 11 4 7 7.5 7 Z M8 9.5 V12.5 M6.5 11 H9.5 M15 12.3 V12.4 M17 10 V10.1", "gry gier konsol pad game console"),
        ("Elektronika", "M7 2.5 H17 V21.5 H7 Z M11 18.5 H13", "elektron telefon sluchawk komputer phone headphone laptop computer camera tablet"),
        ("Książki", "M12 6 C9.5 4 6 4 3 5 V19 C6 18 9.5 18 12 20 C14.5 18 18 18 21 19 V5 C18 4 14.5 4 12 6 Z M12 6 V20", "ksiaz komiks film plyt book comic movie vinyl"),
        ("Dom", "M3.5 11 L12 4 L20.5 11 M5.5 9.5 V20 H18.5 V9.5 M10 20 V14 H14 V20", "dom kuchn dekorac mebl home kitchen decor furniture"),
        ("Inne", "M3.5 3.5 H11.5 L20.5 12.5 L12.5 20.5 L3.5 11.5 Z M8 8 V8.1", "inne rozne reszt mix other misc"),
    ];

    static readonly Dictionary<string, Geometry> shapes = All.ToDictionary(i => i.Name, i => { var g = Geometry.Parse(i.Data); g.Freeze(); return g; });

    /// <summary>Do wyboru w menu: wszystkie ikonki i na końcu litera.</summary>
    public static readonly string[] Names = [.. All.Select(i => i.Name), Letter];

    /// <summary>Nazwa grupy małymi literami i nazwa ikonki.</summary>
    public static Dictionary<string, string> Chosen = [];

    public static string Of(string? group)
    {
        var name = (group ?? "").Trim().ToLowerInvariant();
        if (name.Length == 0) return "Inne";
        return Chosen.TryGetValue(name, out var icon) && Names.Contains(icon) ? icon : Guess(name);
    }

    // Mówią, do czego rzecz służy, a nie czym jest: „Bluza sportowa” to nadal bluza.
    static readonly string[] Purposes = ["Sport", "Dziecięce", "Dom", "Gry", "Elektronika", "Inne"];

    /// <summary>Słowa małymi literami i bez polskich znaków.</summary>
    static string[] Words(string? name) =>
        new string((name ?? "").ToLowerInvariant().Replace('ł', 'l').Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray())
            .Split([' ', ',', '/', '.', '_', '(', ')', '"'], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Grupa pasująca do nazwy przedmiotu albo null. „Polar Champion” trafia do bluz, bo to ten sam rodzaj rzeczy,
    /// a „Lampka Ikea” do grupy „Ikea”, bo ma to samo słowo.
    /// </summary>
    public static string? GroupFor(string? item, IEnumerable<string> groups)
    {
        var words = Words(item);
        if (words.Length == 0) return null;
        // Odmiana zmienia końcówkę, więc wystarczy wspólny początek: „bluza” i „bluzy”.
        static bool Alike(string a, string b)
        {
            if (a == b) return true;
            var same = a.Zip(b).TakeWhile(x => x.First == x.Second).Count();
            return same >= 4 && Math.Max(a.Length, b.Length) - same <= 2;
        }
        var kind = Guess(item);
        return groups.Select((name, at) =>
            {
                var shared = Words(name).Count(g => words.Any(w => Alike(w, g)));
                var type = kind == Letter ? 0 : Guess(name) == kind ? 2 : Guess(name) == Letter && Of(name) == kind ? 1 : 0;
                return (name, at, shared, type);
            })
            .Where(g => g.shared + g.type > 0)
            .OrderByDescending(g => g.type).ThenByDescending(g => g.shared).ThenBy(g => Words(g.name).Length).ThenBy(g => g.at)
            .Select(g => g.name).FirstOrDefault();
    }

    /// <summary>Ikonka po słowie kluczowym w nazwie albo litera, gdy żadne nie pasuje.</summary>
    public static string Guess(string? name)
    {
        var words = Words(name)
            .SelectMany((w, at) => w.Split('-', StringSplitOptions.RemoveEmptyEntries).Append(w).Select(part => (Text: part, At: at))).ToArray();
        static bool Fits(string word, string key) => key.Length > 3 ? word.StartsWith(key) : word == key || (key is "but" or "dom" && word.StartsWith(key) && word.Length <= 5);
        // Najpierw to, czym rzecz jest, potem słowo bliżej początku, a przy tym samym słowie dłuższe dopasowanie: „koszulki” to koszulka, nie koszula.
        return All.SelectMany(i => i.Words.Split(' ').SelectMany(k => words.Where(w => Fits(w.Text, k)).Select(w => (i.Name, Key: k, w.At))))
            .OrderBy(x => Purposes.Contains(x.Name)).ThenBy(x => x.At).ThenByDescending(x => x.Key.Length).Select(x => x.Name).FirstOrDefault() ?? Letter;
    }

    /// <summary>Ikonka rzeczy bez zdjęcia: po jej nazwie, potem po grupie, a na końcu metka.</summary>
    public static string ForItem(string? name, string? group)
    {
        if (Guess(name) is var own && own != Letter) return own;
        return Of(group) is var shared && shared != Letter ? shared : "Inne";
    }

    /// <summary>Rysunek albo null, gdy ma być litera.</summary>
    public static Geometry? Shape(string icon) => shapes.GetValueOrDefault(icon);

    public static void Set(string group, string icon) => Chosen[group.Trim().ToLowerInvariant()] = icon;

    public static void Rename(string from, string to)
    {
        if (Chosen.Remove(from.Trim().ToLowerInvariant(), out var i) && to.Trim().Length > 0) Chosen.TryAdd(to.Trim().ToLowerInvariant(), i);
    }
}

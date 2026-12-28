global using static VntdWardrobe.Tr;

using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;

namespace VntdWardrobe;

/// <summary>
/// Język programu. Kluczem jest polski tekst z kodu, a tłumaczenia są w English.cs. Dane na dysku (statusy, nazwy ikonek,
/// ustawienia) zawsze zostają po polsku i tłumaczą się dopiero przy pokazywaniu, więc język można zmienić w każdej chwili.
/// </summary>
public static class Lang
{
    /// <summary>Do wyboru w ustawieniach. Każdy język nazywa się po swojemu, żeby dało się go odnaleźć.</summary>
    public static readonly (string Code, string Name)[] All = [("pl", "Polski"), ("en", "English")];

    static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");

    public static bool English { get; private set; } = Detect(CultureInfo.CurrentUICulture) == "en";
    /// <summary>Zapis kwot, dat i miesięcy.</summary>
    public static CultureInfo Culture => English ? CultureInfo.InvariantCulture : Pl;

    /// <summary>Polski system dostaje polski, a każdy inny angielski.</summary>
    public static string Detect(CultureInfo system) => system.TwoLetterISOLanguageName == "pl" ? "pl" : "en";

    public static void Use(string code) => English = code == "en";
}

/// <summary>Tłumaczenie tekstów programu.</summary>
public static class Tr
{
    /// <summary>Tekst w języku programu. Nieznany, np. nazwa wpisana przez użytkownika, zostaje bez zmian.</summary>
    public static string T(string text) => Lang.English && EnglishTexts.All.TryGetValue(text, out var en) ? en : text;

    /// <summary>To samo dla tekstu z wartościami w środku. Tłumaczenie „jeden|wiele” wybiera wersję po pierwszej liczbie.</summary>
    public static string F(FormattableString text)
    {
        var (format, values) = (T(text.Format), text.GetArguments());
        if (Lang.English && format.Split('|') is [var one, var many]) format = values.OfType<int>().FirstOrDefault() == 1 ? one : many;
        return string.Format(Lang.Culture, format, values);
    }
}

/// <summary>Tekst w układzie okna: {l:T 'Zapisz'}.</summary>
[MarkupExtensionReturnType(typeof(string))]
public class TExtension(string key) : MarkupExtension
{
    [ConstructorArgument("key")] public string Key { get; set; } = key;
    public override object ProvideValue(IServiceProvider services) => T(Key);
}

/// <summary>Pokazuje w języku programu wartość, która w danych jest po polsku.</summary>
public class Translated : IValueConverter
{
    public object Convert(object? v, Type t, object p, CultureInfo c) => v is string s ? T(s) : "";
    public object ConvertBack(object v, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Pozycja listy wyboru. Zapisuje się polska nazwa, a widać ją w języku programu.</summary>
public record Choice(string Key)
{
    public override string ToString() => T(Key);
    public static Choice[] Of(params string[] keys) => [.. keys.Select(k => new Choice(k))];
}

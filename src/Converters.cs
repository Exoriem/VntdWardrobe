using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace VntdWardrobe;

public class VisibleWhen : IValueConverter
{
    public bool Invert { get; set; }
    public object Convert(object? v, Type t, object p, CultureInfo c) =>
        (v is not (null or 0 or "")) != Invert ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object v, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Puste pole musi wyczyścić listę wyboru, inaczej zostaje w niej wartość poprzedniej rzeczy.</summary>
public class EmptyToNull : IValueConverter
{
    public object? Convert(object? v, Type t, object p, CultureInfo c) => v is "" ? null : v;
    public object ConvertBack(object? v, Type t, object p, CultureInfo c) => v ?? "";
}

/// <summary>Data jako tekst. Błędny wpis nie zmienia danych, pole dostaje czerwoną ramkę.</summary>
public class DateText : IValueConverter
{
    // Angielska data ma nazwę miesiąca, bo 3/4 w jednych krajach to kwiecień, a w innych marzec.
    static string[] Formats => Lang.English ? ["d MMM yyyy", "d MMM yy", "d MMM", "d MMMM yyyy", "d MMMM", "d/M/yyyy", "d/M/yy", "d/M", "d.M.yyyy", "d.M.yy", "d.M", "yyyy-M-d"] : ["d.M.yyyy", "d.M.yy", "d.M", "yyyy-M-d"];
    public object Convert(object? v, Type t, object p, CultureInfo c) => v is DateTime d ? d.ToString(Lang.English ? "d MMM yyyy" : "dd.MM.yyyy", Lang.Culture) : "";
    public object ConvertBack(object? v, Type t, object p, CultureInfo c) =>
        DateTime.TryParseExact((v as string ?? "").Trim(), Formats, Lang.Culture, DateTimeStyles.None, out var d) ? d : DependencyProperty.UnsetValue;
}

/// <summary>Czy to pierwsze, czyli główne zdjęcie ogłoszenia.</summary>
public class MainPhoto : IMultiValueConverter
{
    public bool Invert { get; set; }
    public object Convert(object[] v, Type t, object p, CultureInfo c) =>
        Equals(v[0], v[1]) != Invert ? Visibility.Visible : Visibility.Collapsed;
    public object[] ConvertBack(object v, Type[] t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Skraca radę od AI do jednej krótkiej linii: bez nawiasów i tylko pierwsze zdanie.</summary>
public class ShortTip : IValueConverter
{
    public static string Of(string text)
    {
        var t = System.Text.RegularExpressions.Regex.Replace(text, @"\s*\([^)]*\)?", "");
        t = System.Text.RegularExpressions.Regex.Split(t, @"[.;:?!](\s|$)")[0].Trim();
        // Nagłówek mówi już, że chodzi o zdjęcia.
        var photo = System.Text.RegularExpressions.Regex.Match(t, @"^(Zrobić|Zrób|Dodać|Dodaj|Dorobić|Dorób|Wykonać|Wykonaj)\s+(osobne\s+|wyraźne\s+|dokładne\s+)?zdjęci[ea]\s+(?=\S)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (photo.Length > 0) t = "Zdjęcie " + t[photo.Length..];
        photo = System.Text.RegularExpressions.Regex.Match(t, @"^(Take|Add|Make|Include|Upload)\s+((an?|one|another|separate|clear|close-up|extra|more)\s+)*(photos?|pictures?)\s+(of\s+)?(?=\S)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (photo.Length > 0) t = "Photo of " + t[photo.Length..];
        if (t.Length == 0) t = text.Trim();
        if (t.Length <= 44) return t;
        var cut = t.LastIndexOf(' ', 43);
        return t[..(cut > 20 ? cut : 43)].TrimEnd(',', ' ') + "…";
    }

    public object Convert(object value, Type t, object p, System.Globalization.CultureInfo c) => Of(value as string ?? "");
    public object ConvertBack(object value, Type t, object p, System.Globalization.CultureInfo c) => throw new NotSupportedException();
}

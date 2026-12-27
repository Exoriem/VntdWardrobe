using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;

namespace VntdWardrobe;

public class PhotoConverter : IMultiValueConverter
{
    public static Storage? Storage;
    public object? Convert(object[] v, Type t, object p, CultureInfo c)
    {
        if (Storage is null || v[0] is not string id || v[1] is not string file || file.Length == 0) return null;
        var path = Storage.PhotoPath(new Listing { Id = id }, file);
        try { return File.Exists(path) ? Photos.Load(path, int.Parse((string)p)) : null; }
        catch (Exception e) when (e is IOException or NotSupportedException) { return null; }
    }

    public object[] ConvertBack(object v, Type[] t, object p, CultureInfo c) => throw new NotSupportedException();
}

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
    static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");
    public object Convert(object? v, Type t, object p, CultureInfo c) => v is DateTime d ? d.ToString("dd.MM.yyyy", Pl) : "";
    public object ConvertBack(object? v, Type t, object p, CultureInfo c) =>
        DateTime.TryParseExact((v as string ?? "").Trim(), ["d.M.yyyy", "d.M.yy", "d.M", "yyyy-M-d"], Pl, DateTimeStyles.None, out var d) ? d : DependencyProperty.UnsetValue;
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
        if (t.Length == 0) t = text.Trim();
        if (t.Length <= 44) return t;
        var cut = t.LastIndexOf(' ', 43);
        return t[..(cut > 20 ? cut : 43)].TrimEnd(',', ' ') + "…";
    }

    public object Convert(object value, Type t, object p, System.Globalization.CultureInfo c) => Of(value as string ?? "");
    public object ConvertBack(object value, Type t, object p, System.Globalization.CultureInfo c) => throw new NotSupportedException();
}

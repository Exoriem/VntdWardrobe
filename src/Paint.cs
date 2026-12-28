using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace VntdWardrobe;

/// <summary>
/// Koloruje element według statusu albo grupy. „Soft” to przygaszone tło, bez „Soft” pełny kolor.
/// Kolory są zasobami motywu, więc zmieniają się razem z nim.
/// </summary>
public static class Paint
{
    static DependencyProperty Make(string name, Func<string, string> key) => DependencyProperty.RegisterAttached(name, typeof(string), typeof(Paint),
        new PropertyMetadata(null, (o, e) => Apply(o, e.NewValue is string v ? key(v) : null)));

    public static readonly DependencyProperty SolidProperty = Make("Solid", k => k);
    public static readonly DependencyProperty SoftProperty = Make("Soft", k => k + "Soft");
    public static readonly DependencyProperty StatusProperty = Make("Status", StatusKey);
    public static readonly DependencyProperty StatusSoftProperty = Make("StatusSoft", s => StatusKey(s) + "Soft");
    public static readonly DependencyProperty GroupProperty = Make("Group", GroupColors.Key);

    public static string? GetSolid(DependencyObject o) => (string?)o.GetValue(SolidProperty);
    public static void SetSolid(DependencyObject o, string? v) => o.SetValue(SolidProperty, v);
    public static string? GetSoft(DependencyObject o) => (string?)o.GetValue(SoftProperty);
    public static void SetSoft(DependencyObject o, string? v) => o.SetValue(SoftProperty, v);
    public static string? GetStatus(DependencyObject o) => (string?)o.GetValue(StatusProperty);
    public static void SetStatus(DependencyObject o, string? v) => o.SetValue(StatusProperty, v);
    public static string? GetStatusSoft(DependencyObject o) => (string?)o.GetValue(StatusSoftProperty);
    public static void SetStatusSoft(DependencyObject o, string? v) => o.SetValue(StatusSoftProperty, v);
    public static string? GetGroup(DependencyObject o) => (string?)o.GetValue(GroupProperty);
    public static void SetGroup(DependencyObject o, string? v) => o.SetValue(GroupProperty, v);

    /// <summary>Nazwa koloru dla statusu lub filtra.</summary>
    public static string StatusKey(string status) => status switch
    {
        "Szkic" or Purchase.InStock => "Idle",
        "Gotowe" => "Info",
        Purchase.Listed => "Warn",
        Purchase.SoldStatus => "Good",
        "Zalegające" => "Danger",
        "Wszystkie" => "Accent",
        _ => "Muted",
    };

    static void Apply(DependencyObject o, string? key)
    {
        var p = o switch { TextBlock => TextBlock.ForegroundProperty, Shape => Shape.FillProperty, Border => Border.BackgroundProperty, _ => Control.BackgroundProperty };
        if (o is not FrameworkElement e) return;
        if (key is null) e.ClearValue(p); else e.SetResourceReference(p, key);
    }
}

/// <summary>Kolory grup. Nowa grupa dostaje kolor, którego jest najmniej. Wybór jest w ustawieniach programu.</summary>
public static class GroupColors
{
    public static readonly string[] Names = ["Błękitny", "Różowy", "Żółty", "Limonkowy", "Fioletowy", "Pomarańczowy", "Miętowy", "Niebieski", "Koralowy", "Piaskowy"];

    /// <summary>Nazwa grupy małymi literami i numer koloru.</summary>
    public static Dictionary<string, int> Chosen = [];

    /// <summary>Numer koloru grupy, a dla nieznanej ten, który by dostała.</summary>
    public static int Index(string group) => Chosen.TryGetValue(group.Trim().ToLowerInvariant(), out var i) && i >= 0 && i < Names.Length
        ? i : Enumerable.Range(0, Names.Length).MinBy(n => Chosen.Values.Count(v => v == n));

    /// <summary>Kolor bez zapamiętywania go dla tej nazwy.</summary>
    public static string Peek(string group) => string.IsNullOrWhiteSpace(group) ? "Muted" : "G" + Index(group);

    public static string Key(string group)
    {
        if (string.IsNullOrWhiteSpace(group)) return "Muted";
        return "G" + (Chosen[group.Trim().ToLowerInvariant()] = Index(group));
    }

    public static void Set(string group, int color) => Chosen[group.Trim().ToLowerInvariant()] = color;

    /// <summary>Po zmianie nazwy grupa zachowuje kolor. Przy połączeniu wygrywa kolor grupy, która już była.</summary>
    public static void Rename(string from, string to)
    {
        if (Chosen.Remove(from.Trim().ToLowerInvariant(), out var c) && to.Trim().Length > 0) Chosen.TryAdd(to.Trim().ToLowerInvariant(), c);
    }
}

/// <summary>Kolorowy filtr albo przełącznik statusu, z liczbą rzeczy.</summary>
public class Chip(string name, bool counted = true) : Observable
{
    public string Name { get; } = name;
    public string Text => T(Name);
    public string Color { get; } = Paint.StatusKey(name);
    public string Count { get; set => Set(ref field, value); } = counted ? "0" : "";
    public override string ToString() => Text;

    public static readonly Chip[] PurchaseStatuses = Make(Purchase.Statuses, false);
    public static Chip[] Make(IEnumerable<string> names, bool counted = true) => names.Select(n => new Chip(n, counted)).ToArray();
}

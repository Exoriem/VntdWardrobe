namespace VntdWardrobe;

/// <summary>Kolejność grup ułożona przez użytkownika. Nowe grupy trafiają na koniec, alfabetycznie.</summary>
public static class GroupOrder
{
    /// <summary>Nazwy grup małymi literami, od góry.</summary>
    public static List<string> Chosen = [];

    static string Id(string name) => name.Trim().ToLowerInvariant();

    public static List<string> Sort(IEnumerable<string> names) =>
        [.. names.OrderBy(n => Chosen.IndexOf(Id(n)) is var i && i < 0 ? int.MaxValue : i).ThenBy(n => n, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>Wstawia grupę w szczelinę: 0 to przed pierwszą, tyle ile grup to za ostatnią. Zwraca false, gdy nic się nie zmienia.</summary>
    public static bool Move(IReadOnlyList<string> shown, string name, int gap)
    {
        var order = shown.Select(Id).ToList();
        var from = order.IndexOf(Id(name));
        if (from < 0 || gap == from || gap == from + 1) return false;
        order.RemoveAt(from);
        order.Insert(Math.Clamp(gap > from ? gap - 1 : gap, 0, order.Count), Id(name));
        // Grupy, których teraz nie widać, pamiętają swoje miejsce na końcu.
        var hidden = Chosen.Except(order).ToList();
        Chosen.Clear();
        Chosen.AddRange(order.Concat(hidden));
        return true;
    }

    public static void Rename(string from, string to)
    {
        var i = Chosen.IndexOf(Id(from));
        if (i < 0) return;
        if (Id(to).Length == 0 || (Id(to) != Id(from) && Chosen.Contains(Id(to)))) Chosen.RemoveAt(i);
        else Chosen[i] = Id(to);
    }
}

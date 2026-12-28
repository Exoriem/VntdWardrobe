using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Text.Json.Serialization;

namespace VntdWardrobe;

/// <summary>
/// Cofanie i przywracanie zmian: pól, zdjęć, grup oraz dodanych i usuniętych przedmiotów. Zmiany zrobione jednym
/// kliknięciem są jednym krokiem, a pisanie w jednym polu łączy się w krok, dopóki nie ma przerwy.
/// </summary>
public class History(IList<Purchase> purchases, IList<Listing> listings, AppSettings settings, Storage storage, Ledger ledger)
{
    const int Limit = 200, TypingPause = 1000;

    record Change(object On, PropertyInfo Field, object? Before, object? After);
    record Place(Purchase Item, Listing? Card, int Index, bool Added);
    record Look(string[] Groups, string[] Order, Dictionary<string, int> Colors, Dictionary<string, string> Icons)
    {
        public bool Same(Look o) => Groups.SequenceEqual(o.Groups) && Order.SequenceEqual(o.Order) && Colors.OrderBy(c => c.Key).SequenceEqual(o.Colors.OrderBy(c => c.Key)) && Icons.OrderBy(c => c.Key).SequenceEqual(o.Icons.OrderBy(c => c.Key));
    }

    sealed class Step
    {
        public List<Change> Changes = [];
        public List<Place> Places = [];
        public Look? Before, After;
        public long At;
    }

    // Edited i Created zmieniają się same, a Photo to pole ze starych wersji.
    static readonly Dictionary<Type, PropertyInfo[]> Fields = new[] { typeof(Purchase), typeof(Listing) }.ToDictionary(t => t, t => t.GetProperties()
        .Where(p => p.CanWrite && p.GetCustomAttribute<JsonIgnoreAttribute>() is null && p.Name is not ("Id" or "Created" or "Edited" or "Photo")).ToArray());

    readonly Dictionary<object, object?[]> known = [];
    readonly HashSet<object> touched = [];
    readonly List<Place> places = [];
    readonly List<Step> undo = [], redo = [];
    Look look = Now(settings);
    bool lookTouched, scheduled, busy;

    /// <summary>Odkłada zamknięcie kroku na chwilę po bieżącej akcji. W testach zostaje puste.</summary>
    public Action<Action>? Later;
    /// <summary>Przedmiot wrócił albo się zmienił i trzeba go zapisać.</summary>
    public Action<Observable>? Save;
    public Action? Stepped;
    public Func<long> Clock = () => Environment.TickCount64;

    /// <summary>Ostatni krok, do sprawdzenia, czy od jego zrobienia nic się nie zmieniło.</summary>
    public object? Last => undo.LastOrDefault();
    public string? UndoText => undo.Count > 0 ? Describe(undo[^1]) : null;
    public string? RedoText => redo.Count > 0 ? Describe(redo[^1]) : null;

    // ---------- Zapisywanie kroków ----------

    public void Watch(object o) => known[o] = Values(o);

    public void Touch(object o) { if (!busy && known.ContainsKey(o)) { touched.Add(o); Schedule(); } }
    public void TouchLook() { if (!busy) { lookTouched = true; Schedule(); } }

    public void Added(Purchase p, Listing l)
    {
        Forget(l); // zdjęcia dodawane przed zapisaniem przedmiotu nie są już osobnymi krokami
        Watch(p);
        Watch(l);
        places.Add(new(p, l, purchases.IndexOf(p), true));
        Schedule();
    }

    /// <summary>Wywoływane przed usunięciem.</summary>
    public void Removing(params IReadOnlyList<Purchase> gone)
    {
        Commit();
        // Od najniższego miejsca, bo w tej kolejności wracają przy cofaniu.
        places.AddRange(gone.Select(p => new Place(p, p.Card, purchases.IndexOf(p), false)).OrderBy(p => p.Index));
        Schedule();
    }

    /// <summary>Usuwanie się nie powiodło, więc nie ma czego cofać.</summary>
    public void NotRemoved(Purchase p) => places.RemoveAll(x => x.Item == p);

    /// <summary>Usuwa z historii kroki dotyczące tylko tej karty.</summary>
    public void Forget(Listing l)
    {
        touched.Remove(l);
        known.Remove(l);
        foreach (var list in (List<Step>[])[undo, redo])
        {
            foreach (var s in list) s.Changes.RemoveAll(c => c.On == l);
            list.RemoveAll(s => s.Changes.Count == 0 && s.Places.Count == 0 && s.After is null);
        }
    }

    public void Clear()
    {
        known.Clear(); touched.Clear(); places.Clear(); undo.Clear(); redo.Clear();
        lookTouched = false;
        look = Now(settings);
    }

    /// <summary>Program sam dopisuje grupy i kolory przy układaniu listy. To nie są zmiany użytkownika.</summary>
    public void Settle() { if (!lookTouched) look = Now(settings); }

    void Schedule()
    {
        if (scheduled || Later is null) return;
        scheduled = true;
        Later(() => { scheduled = false; Commit(); });
    }

    /// <summary>Zamyka krok ze wszystkich zmian, które zaszły od poprzedniego.</summary>
    public void Commit()
    {
        var s = new Step { At = Clock(), Places = [.. places] };
        foreach (var o in touched)
        {
            var (was, now, fields) = (known[o], Values(o), Fields[o.GetType()]);
            for (var i = 0; i < fields.Length; i++) if (!Same(was[i], now[i])) s.Changes.Add(new(o, fields[i], was[i], now[i]));
            known[o] = now;
        }
        var current = Now(settings);
        if (lookTouched && !current.Same(look)) (s.Before, s.After) = (look, current);
        look = current;
        touched.Clear();
        places.Clear();
        lookTouched = false;
        if (s.Changes.Count == 0 && s.Places.Count == 0 && s.After is null) return;

        if (redo.Count == 0 && undo.LastOrDefault() is { } last && Typing(last, s))
        {
            for (var i = 0; i < s.Changes.Count; i++) last.Changes[i] = last.Changes[i] with { After = s.Changes[i].After };
            last.At = s.At;
            return;
        }
        redo.Clear();
        undo.Add(s);
        if (undo.Count > Limit) undo.RemoveAt(0);
        Stepped?.Invoke();
    }

    static bool Typing(Step a, Step b) =>
        b.At - a.At < TypingPause && a.Places.Count + b.Places.Count == 0 && a.After is null && b.After is null
        && a.Changes.Select(c => (c.On, c.Field)).SequenceEqual(b.Changes.Select(c => (c.On, c.Field)))
        && b.Changes.All(c => c.Field.PropertyType == typeof(string) && c.Field.Name is not ("Status" or "Group" or "Condition" or "Package" or "ListingId"));

    // ---------- Cofanie ----------

    /// <summary>Cofa ostatni krok i zwraca jego opis albo null, gdy nie ma czego cofać.</summary>
    public string? Undo() => Go(undo, redo, true);
    public string? Redo() => Go(redo, undo, false);

    string? Go(List<Step> from, List<Step> to, bool back)
    {
        Commit();
        if (from.Count == 0) return null;
        var s = from[^1];
        busy = ledger.Paused = true;
        try { Apply(s, back); }
        finally
        {
            foreach (var o in s.Changes.Select(c => c.On).Concat(s.Places.Select(p => (object)p.Item)).Distinct()) Watch(o);
            foreach (var p in s.Places) if (p.Card is { } l) Watch(l);
            look = Now(settings);
            busy = ledger.Paused = false;
        }
        from.RemoveAt(from.Count - 1);
        s.At = 0; // dalsze pisanie to już nowy krok
        to.Add(s);
        return Describe(s);
    }

    void Apply(Step s, bool back)
    {
        foreach (var p in s.Places.Where(p => p.Added != back))
        {
            if (p.Card is { } l) { storage.Untrash(l); if (!listings.Contains(l)) listings.Add(l); }
            storage.Untrash(p.Item);
            if (!purchases.Contains(p.Item)) purchases.Insert(Math.Clamp(p.Index, 0, purchases.Count), p.Item);
        }
        foreach (var c in s.Changes)
        {
            var value = back ? c.Before : c.After;
            if (value is string[] photos) SetPhotos((Listing)c.On, photos);
            else c.Field.SetValue(c.On, value);
        }
        foreach (var p in s.Places.Where(p => p.Added == back))
        {
            // Najpierw karta: karta bez zakupu wróciłaby po ponownym uruchomieniu jako przedmiot.
            if (p.Card is { } l) { storage.Trash(l); listings.Remove(l); }
            storage.Trash(p.Item);
            purchases.Remove(p.Item);
        }
        if ((back ? s.Before : s.After) is { } want) Restore(want);
        foreach (var o in s.Changes.Select(c => c.On).Concat(s.Places.SelectMany(p => (object?[])[p.Card, p.Item])).OfType<Observable>().Distinct()) Save?.Invoke(o);
    }

    void SetPhotos(Listing l, string[] want)
    {
        foreach (var f in want.Except(l.Photos)) storage.UntrashPhoto(l, f);
        foreach (var f in l.Photos.Except(want).ToList()) { l.Photos.Remove(f); storage.TrashPhoto(l, f); }
        for (var i = 0; i < want.Length; i++)
        {
            var at = l.Photos.IndexOf(want[i]);
            if (at < 0) l.Photos.Insert(i, want[i]);
            else if (at != i) l.Photos.Move(at, i);
        }
    }

    void Restore(Look want)
    {
        // Kolory, ikonki i kolejność są współdzielone z resztą programu, więc zmienia się ich zawartość, a nie obiekty.
        settings.Groups.Clear(); settings.Groups.AddRange(want.Groups);
        settings.GroupOrder.Clear(); settings.GroupOrder.AddRange(want.Order);
        settings.GroupColors.Clear(); foreach (var (k, v) in want.Colors) settings.GroupColors[k] = v;
        settings.GroupIcons.Clear(); foreach (var (k, v) in want.Icons) settings.GroupIcons[k] = v;
    }

    static Look Now(AppSettings s) => new([.. s.Groups], [.. s.GroupOrder], new(s.GroupColors), new(s.GroupIcons));

    static object?[] Values(object o) => [.. Fields[o.GetType()].Select(f => f.GetValue(o) is var v && v is ObservableCollection<string> list ? list.ToArray() : v)];
    static bool Same(object? a, object? b) => a is string[] x && b is string[] y ? x.SequenceEqual(y) : Equals(a, b);

    // ---------- Opis ----------

    static string Describe(Step s)
    {
        if (s.Places.Count > 0)
            return s.Places.Count > 1 ? s.Places[0].Added ? F($"dodanie przedmiotów: {s.Places.Count}") : F($"usunięcie przedmiotów: {s.Places.Count}")
                : (s.Places[0].Added ? T("dodanie przedmiotu") : T("usunięcie przedmiotu")) + Named(s.Places[0].Item.DisplayName);
        if (s is { Before: { } a, After: { } b })
            return b.Groups.Length > a.Groups.Length ? T("nowa grupa") : b.Groups.Length < a.Groups.Length ? T("usunięcie grupy")
                : a.Groups.Except(b.Groups).Any() ? T("edycja grupy") : !a.Order.SequenceEqual(b.Order) ? T("kolejność grup") : T("wygląd grupy");
        var owners = s.Changes.Select(c => c.On is Listing l ? l.Owner?.DisplayName : ((Purchase)c.On).DisplayName).Distinct().ToList();
        var things = s.Changes.Select(c => c.On is Listing l ? l.Owner ?? c.On : c.On).Distinct().Count();
        var names = s.Changes.Select(c => c.Field.Name).ToHashSet();
        string text;
        if (names.Contains("Valuation") || names.IsSupersetOf(["Title", "Description"])) text = T("wygenerowane ogłoszenie");
        else if (s.Changes.Find(c => c.Field.Name == "Photos") is { } p && p.Before is string[] x && p.After is string[] y) text = y.Length > x.Length ? T("dodanie zdjęć") : y.Length < x.Length ? T("usunięcie zdjęcia") : T("kolejność zdjęć");
        else if (names.Contains("Status")) text = T("zmiana statusu");
        else text = F($"zmiana pola {Field(s.Changes[0].Field.Name)}");        return text + (things > 1 ? F($", przedmiotów: {things}") : owners.Count == 1 && owners[0] is { } name ? Named(name) : "");
    }

    static string Field(string name) => name switch
    {
        "Group" => T("Grupa"), "Name" => T("Nazwa"), "Cost" => T("Koszt"), "Extra" => T("Inne koszty"), "SoldPrice" => T("Sprzedane za"), "Bought" => T("Data zakupu"), "Sold" => T("Data sprzedaży"),
        "Source" => T("Gdzie kupione"), "Note" => T("Notatka"), "Title" => T("Tytuł"), "Description" => T("Opis"), "Hashtags" => T("Hashtagi"), "Price" => T("Cena"), "Category" => T("Kategoria"), "Brand" => T("Marka"),
        "Size" => T("Rozmiar"), "Condition" => T("Stan"), "Colors" => T("Kolory"), "Material" => T("Materiał"), "Package" => T("Paczka"), "Missing" or "PhotoTips" => T("Do uzupełnienia"), _ => T("Co wiesz o przedmiocie"),
    };

    static string Named(string name) => $" ({(name.Length > 32 ? name[..31].TrimEnd() + "…" : name)})";
}

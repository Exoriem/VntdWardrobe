using System.IO;

namespace VntdWardrobe;

/// <summary>
/// Karta przedmiotu: zakup i ogłoszenie to jedna rzecz ze wspólnymi zdjęciami. Na liście są tylko przedmioty,
/// a ogłoszenie jest częścią karty.
/// </summary>
public static class Cards
{
    public static void Bind(Purchase p, Listing l)
    {
        if (p.Card is { } old && old != l) old.Owner = null;
        if (l.Owner is { } other && other != p) other.Card = null;
        p.ListingId = l.Id;
        p.Card = l;
        l.Owner = p;
    }

    /// <summary>
    /// Łączy wczytane zakupy z kartami i dorabia brakujące. Ogłoszenia ze starszych wersji, których nie było w towarze,
    /// stają się przedmiotami. Zwraca rzeczy, których nie udało się od razu zapisać.
    /// </summary>
    public static List<Observable> Prepare(ICollection<Purchase> purchases, ICollection<Listing> listings, Storage storage)
    {
        var unsaved = new List<Observable>();
        var byId = listings.ToDictionary(l => l.Id);
        foreach (var p in purchases)
        {
            var fresh = !byId.TryGetValue(p.ListingId, out var l) || l.Owner is not null;
            if (fresh)
            {
                l = New(p);
                listings.Add(l);
                byId[l.Id] = l;
            }
            Bind(p, l!);
            if (!fresh && p.Photo.Length == 0) continue;
            try
            {
                TakePhoto(p, l!, storage);
                storage.Save(l!); // najpierw karta, żeby zakup nigdy nie wskazywał na coś, czego nie ma
                storage.Save(p);
            }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { unsaved.Add(l!); unsaved.Add(p); }
        }
        foreach (var l in listings.Where(l => l.Owner is null && HasContent(l)).OrderBy(l => l.Created).ToList())
        {
            var p = Adopt(l);
            purchases.Add(p);
            Bind(p, l);
            try { storage.Save(p); }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { unsaved.Add(p); }
        }
        return unsaved;
    }

    /// <summary>Puste szkice nie zaśmiecają towaru. Zostają nietknięte na dysku.</summary>
    static bool HasContent(Listing l) => l.Photos.Count > 0 || (l.Title + l.Description + l.Hints + l.Price + l.Brand + l.Category + l.Size).Trim().Length > 0;

    static Purchase Adopt(Listing l)
    {
        var p = new Purchase { Name = l.Title, Currency = l.Currency, Created = l.Created, Bought = l.Created.Date, Status = l.Status is Purchase.Listed or Purchase.SoldStatus ? l.Status : Purchase.InStock };
        if (p.IsSold) { p.Sold = DateTime.Today; if (Amount.Parse(l.Price) is not null) p.SoldPrice = l.Price; }
        return p;
    }

    public static Listing New(Purchase p) => new() { Currency = p.Currency, Created = p.Created, Status = p.Status == Purchase.InStock ? "Szkic" : p.Status };

    /// <summary>Stare wersje trzymały przy zakupie jedno osobne zdjęcie. Trafia do zdjęć karty, a oryginał zostaje na dysku.</summary>
    static void TakePhoto(Purchase p, Listing l, Storage storage)
    {
        if (p.Photo.Length == 0) return;
        // „Dodaj do towaru” kopiowało zdjęcie z ogłoszenia, więc takie samo może już tam być.
        var from = Path.Combine(storage.FolderOf(p), p.Photo);
        if (File.Exists(from)) AddNew(from, l, storage);
        p.Photo = "";
    }

    /// <summary>Kopiuje zdjęcie na kartę, chyba że identyczne już na niej jest.</summary>
    static void AddNew(string from, Listing to, Storage storage)
    {
        var bytes = File.ReadAllBytes(from);
        if (to.Photos.Select(f => storage.PhotoPath(to, f)).Any(f => File.Exists(f) && new FileInfo(f).Length == bytes.Length && File.ReadAllBytes(f).AsSpan().SequenceEqual(bytes))) return;
        var name = Guid.NewGuid().ToString("N")[..12] + ".jpg";
        Directory.CreateDirectory(storage.PhotosOf(to));
        File.Copy(from, storage.PhotoPath(to, name));
        to.Photos.Add(name);
    }
}

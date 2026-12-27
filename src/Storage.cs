using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VntdWardrobe;

public class Storage
{
    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string Root { get; }
    string ItemsDir => Path.Combine(Root, "items");
    string StockDir => Path.Combine(Root, "towar");
    string SettingsFile => Path.Combine(Root, "settings.json");

    public Storage(string? root = null)
    {
        Root = root ?? Environment.GetEnvironmentVariable("VNTD_WARDROBE_DATA")
            ?? DefaultFolder(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        Directory.CreateDirectory(ItemsDir);
        Directory.CreateDirectory(StockDir);
    }

    /// <summary>Folder danych. Przy pierwszym uruchomieniu pod nową nazwą przejmuje dane z folderu o starej nazwie.</summary>
    public static string DefaultFolder(string parent)
    {
        var (now, old) = (Path.Combine(parent, "VntdWardrobe"), Path.Combine(parent, "VintedWardrobe"));
        if (Directory.Exists(now) || !Directory.Exists(old)) return now;
        try { Directory.Move(old, now); return now; }
        // Np. stary program jest jeszcze otwarty: zostajemy przy starym folderze, żeby dane nie zniknęły z oczu.
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return old; }
    }

    public string FolderOf(Purchase p) => Path.Combine(StockDir, p.Id);

    public List<Purchase> LoadPurchases() =>
        Directory.EnumerateDirectories(StockDir)
            .Select(d => Read<Purchase>(Path.Combine(d, "towar.json")))
            .OfType<Purchase>()
            .OrderBy(p => p.Created)
            .ToList();

    public void Save(Purchase p)
    {
        Directory.CreateDirectory(FolderOf(p));
        Write(Path.Combine(FolderOf(p), "towar.json"), p);
    }

    public void Delete(Purchase p)
    {
        if (Directory.Exists(FolderOf(p))) Directory.Delete(FolderOf(p), true);
    }

    // ---------- Kosz na czas pracy programu, żeby dało się cofnąć usunięcie ----------

    string BinDir => Path.Combine(Root, "kosz");
    string BinOf(string folder) => Path.Combine(BinDir, Path.GetRelativePath(Root, folder));

    public void Trash(Purchase p) => Relocate(FolderOf(p), BinOf(FolderOf(p)));
    public void Trash(Listing l) => Relocate(FolderOf(l), BinOf(FolderOf(l)));
    public void Untrash(Purchase p) => Relocate(BinOf(FolderOf(p)), FolderOf(p));
    public void Untrash(Listing l) => Relocate(BinOf(FolderOf(l)), FolderOf(l));
    public void TrashPhoto(Listing l, string file) => RelocateFile(PhotoPath(l, file), Path.Combine(BinDir, "zdjecia", l.Id, file));
    public void UntrashPhoto(Listing l, string file) => RelocateFile(Path.Combine(BinDir, "zdjecia", l.Id, file), PhotoPath(l, file));

    static void Relocate(string from, string to)
    {
        if (!Directory.Exists(from)) return;
        if (Directory.Exists(to)) Directory.Delete(to, true);
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        Directory.Move(from, to);
    }

    static void RelocateFile(string from, string to)
    {
        if (!File.Exists(from)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Move(from, to, true);
    }

    /// <summary>Kosz jest potrzebny tylko do cofania, więc znika przy zamknięciu i starcie programu.</summary>
    public void EmptyBin()
    {
        try { if (Directory.Exists(BinDir)) Directory.Delete(BinDir, true); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Szafa i towar ze zdjęciami w jednym pliku. Bez ustawień, bo jest w nich klucz API.</summary>
    public void Backup(string zipFile)
    {
        var tmp = zipFile + ".tmp";
        File.Delete(tmp);
        using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            foreach (var dir in (string[])[ItemsDir, StockDir])
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                    zip.CreateEntryFromFile(f, Path.GetRelativePath(Root, f).Replace('\\', '/'), CompressionLevel.Fastest);
        File.Move(tmp, zipFile, true);
    }

    public string FolderOf(Listing l) => Path.Combine(ItemsDir, l.Id);
    public string PhotosOf(Listing l) => Path.Combine(FolderOf(l), "zdjecia");
    public string PhotoPath(Listing l, string file) => Path.Combine(PhotosOf(l), file);

    /// <summary>Kopia zdjęć ponumerowana w kolejności z ogłoszenia, gotowa do wrzucenia na Vinted.</summary>
    public string ExportPhotos(Listing l)
    {
        var dir = Path.Combine(FolderOf(l), "do-vinted");
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.EnumerateFiles(dir, "*.jpg")) File.Delete(old);
        for (var i = 0; i < l.Photos.Count; i++)
            File.Copy(PhotoPath(l, l.Photos[i]), Path.Combine(dir, $"{i + 1:00}.jpg"), true);
        return dir;
    }

    public AppSettings LoadSettings() => Read<AppSettings>(SettingsFile) ?? new AppSettings();
    public void SaveSettings(AppSettings s) => Write(SettingsFile, s);

    public List<Listing> LoadListings() =>
        Directory.EnumerateDirectories(ItemsDir)
            .Select(d => Read<Listing>(Path.Combine(d, "listing.json")))
            .OfType<Listing>()
            .OrderByDescending(l => l.Created)
            .ToList();

    public void Save(Listing l)
    {
        Directory.CreateDirectory(FolderOf(l));
        Write(Path.Combine(FolderOf(l), "listing.json"), l);
    }

    public void Delete(Listing l)
    {
        if (Directory.Exists(FolderOf(l))) Directory.Delete(FolderOf(l), true);
    }

    /// <summary>Wczytuje plik z Backup. Najpierw sprawdza całość w folderze tymczasowym, a obecne dane kopiuje do „kopie”.</summary>
    /// <param name="replace">true zastępuje wszystko, false dołącza, a rzeczy o tym samym numerze bierze z pliku.</param>
    public (int Listings, int Purchases) Restore(string zipFile, bool replace)
    {
        var tmp = Path.Combine(Root, "wczytywanie-" + Guid.NewGuid().ToString("N"));
        try
        {
            ZipArchive archive;
            try { archive = ZipFile.OpenRead(zipFile); }
            catch (InvalidDataException) { throw new InvalidDataException("To nie jest plik zapisany w tym programie albo jest uszkodzony. Nic nie zostało zmienione."); }
            using (var zip = archive)
                foreach (var f in zip.Entries.Where(f => Allowed.IsMatch(f.FullName)))
                {
                    var target = Path.Combine(tmp, f.FullName);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    f.ExtractToFile(target);
                }
            var file = new Storage(tmp);
            var (listings, purchases) = (file.LoadListings(), file.LoadPurchases());
            if (listings.Count + purchases.Count == 0) throw new InvalidDataException("W tym pliku nie ma ogłoszeń ani towaru z tego programu.");
            static bool Plain(string name) => Path.GetFileName(name) == name;
            if (listings.Count != Directory.GetFiles(file.ItemsDir, "listing.json", SearchOption.AllDirectories).Length
                || purchases.Count != Directory.GetFiles(file.StockDir, "towar.json", SearchOption.AllDirectories).Length
                || !listings.All(l => File.Exists(Path.Combine(file.FolderOf(l), "listing.json")) && l.Photos.All(Plain))
                || !purchases.All(p => File.Exists(Path.Combine(file.FolderOf(p), "towar.json")) && Plain(p.Photo)))
                throw new InvalidDataException("Plik jest uszkodzony. Nic nie zostało zmienione.");

            if (Directory.EnumerateDirectories(ItemsDir).Concat(Directory.EnumerateDirectories(StockDir)).Any())
            {
                var copies = Directory.CreateDirectory(Path.Combine(Root, "kopie")).FullName;
                Backup(Path.Combine(copies, $"przed-wczytaniem-{DateTime.Now:yyyy-MM-dd-HHmmss}.zip"));
                foreach (var old in Directory.GetFiles(copies, "przed-wczytaniem-*.zip").OrderDescending().Skip(5)) File.Delete(old);
            }
            Swap(file, tmp, replace, listings.Select(file.FolderOf), purchases.Select(file.FolderOf));
            return (listings.Count, purchases.Count);
        }
        finally
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        }
    }

    static readonly Regex Allowed = new(@"^(items/[0-9a-f]{32}/(listing\.json|zdjecia/[\w-]+\.jpg)|towar/[0-9a-f]{32}/(towar\.json|[\w-]+\.jpg))\z", RegexOptions.IgnoreCase);

    void Swap(Storage file, string tmp, bool replace, IEnumerable<string> listings, IEnumerable<string> purchases)
    {
        // Każde przeniesienie jest zapamiętane, żeby błąd w połowie dało się cofnąć.
        var done = new List<(string From, string To)>();
        void Move(string from, string to) { Directory.CreateDirectory(Path.GetDirectoryName(to)!); Directory.Move(from, to); done.Add((from, to)); }
        try
        {
            foreach (var (now, fresh, old) in new[] { (ItemsDir, listings.ToList(), "stare-items"), (StockDir, purchases.ToList(), "stare-towar") })
            {
                var names = fresh.Select(f => Path.GetFileName(f)!).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var d in Directory.GetDirectories(now))
                    if (replace || names.Contains(Path.GetFileName(d))) Move(d, Path.Combine(tmp, old, Path.GetFileName(d)));
                foreach (var f in fresh) Move(f, Path.Combine(now, Path.GetFileName(f)));
            }
        }
        catch
        {
            foreach (var (from, to) in Enumerable.Reverse(done)) Directory.Move(to, from);
            throw;
        }
    }

    static T? Read<T>(string file) where T : class
    {
        if (!File.Exists(file)) return null;
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(file), Json); }
        catch (JsonException)
        {
            // Uszkodzony plik zostaje pod inną nazwą, żeby nic nie przepadło.
            File.Copy(file, file + ".uszkodzony", true);
            return null;
        }
    }

    static void Write<T>(string file, T value)
    {
        // Zapis przez plik tymczasowy: przerwanie nie zostawi połowy danych.
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json));
        File.Move(tmp, file, true);
    }

    public static string Encrypt(string text) => text.Length == 0 ? "" :
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(text), null, DataProtectionScope.CurrentUser));

    public static string Decrypt(string text)
    {
        if (text.Length == 0) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(text), null, DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is CryptographicException or FormatException) { return ""; }
    }
}

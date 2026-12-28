using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VntdWardrobe;

/// <summary>Dysk w chmurze podłączony na tym komputerze.</summary>
public record CloudPlace(string Name, string Folder);
/// <summary>Kopia z jednego dnia i jednego komputera.</summary>
public record CloudCopy(string File, DateTime At, string Computer);

/// <summary>
/// Kopia w folderze, który program dysku (np. Dysk Google) sam wysyła do chmury. Zdjęcia się nie zmieniają, więc każde
/// jest kopiowane raz. Reszta to mały plik ZIP na każdy dzień, dzięki czemu da się wrócić do stanu sprzed kilku dni.
/// </summary>
public static class Cloud
{
    public const string FolderName = "Vntd Wardrobe";
    const int KeepDays = 14;
    const string PhotoList = "zdjecia.txt";
    static readonly Regex DataName = new(@"^towar \d{4}-\d{2}-\d{2} (.+)\.zip\z", RegexOptions.IgnoreCase);
    static readonly Regex PhotoName = new(@"^(items/[0-9a-f]{32}/zdjecia|towar/[0-9a-f]{32})/[\w-]+\.jpg\z", RegexOptions.IgnoreCase);

    /// <summary>Szuka podłączonych dysków. W testach zastępowane.</summary>
    public static Func<List<CloudPlace>> Places = Detect;

    /// <summary>Zdjęcia, które na pewno są już w chmurze, żeby nie sprawdzać każdego przy każdym zapisie.</summary>
    static readonly HashSet<string> sent = [];

    // ---------- Gdzie ----------

    static List<CloudPlace> Detect()
    {
        var found = new List<CloudPlace>();
        void Add(string name, string? folder) { if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder) && !found.Exists(f => f.Name == name)) found.Add(new(name, folder)); }
        void Try(Action look) { try { look(); } catch (Exception x) when (x is IOException or UnauthorizedAccessException or JsonException or System.Security.SecurityException or InvalidOperationException) { } }

        string[] mine = ["Mój dysk", "My Drive", "Meine Ablage", "Mon Drive", "Můj disk"];
        foreach (var d in DriveInfo.GetDrives())
            Try(() => { if (d.IsReady && d.VolumeLabel == "Google Drive") foreach (var m in mine) Add("Dysk Google", Path.Combine(d.Name, m)); });
        // Dysk Google w trybie „kopia lustrzana” trzyma pliki w folderze użytkownika.
        foreach (var m in mine) Add("Dysk Google", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), m));
        Try(() =>
        {
            // Folder OneDrive istnieje też bez zalogowania, więc liczy się tylko podłączone konto.
            using var accounts = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive\Accounts");
            foreach (var a in accounts?.GetSubKeyNames() ?? [])
                using (var k = accounts!.OpenSubKey(a)) Add("OneDrive", k?.GetValue("UserFolder") as string);
        });
        Try(() =>
        {
            var info = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dropbox", "info.json");
            if (!File.Exists(info)) return;
            using var json = JsonDocument.Parse(File.ReadAllText(info));
            foreach (var account in json.RootElement.EnumerateObject()) Add("Dropbox", account.Value.GetProperty("path").GetString());
        });
        return found;
    }

    /// <summary>Folder kopii. Litera dysku mogła się zmienić, więc najpierw szuka go po nazwie.</summary>
    public static string Folder(string name, string saved)
    {
        var root = Places().Find(p => p.Name == name)?.Folder ?? saved;
        if (!Directory.Exists(root)) throw new IOException(F($"Nie widać folderu „{T(name)}”. Sprawdź, czy program dysku jest uruchomiony i zalogowany."));
        return Path.Combine(root, FolderName);
    }

    // ---------- Zapis ----------

    public static void Save(Storage storage, string folder, GroupLook look, string computer, DateTime now)
    {
        var (data, photos) = storage.Snapshot();
        // Pusty program, np. świeżo zainstalowany, nie może zastąpić dobrej kopii.
        if (!data.Exists(d => d.Name.StartsWith("towar/"))) return;
        Directory.CreateDirectory(folder);

        // Najpierw zdjęcia, żeby plik z danymi nigdy nie wskazywał na coś, czego jeszcze nie ma.
        foreach (var (name, size) in photos)
        {
            var target = Path.Combine(folder, name);
            var key = $"{size} {target}";
            if (sent.Contains(key)) continue;
            if (new FileInfo(target) is not { Exists: true } there || there.Length != size)
            {
                byte[] bytes;
                try { bytes = File.ReadAllBytes(Path.Combine(storage.Root, name)); }
                catch (IOException) { continue; } // usunięte w międzyczasie
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, bytes);
            }
            sent.Add(key);
        }

        using var ready = new MemoryStream();
        using (var zip = new ZipArchive(ready, ZipArchiveMode.Create, true))
        {
            foreach (var (name, bytes) in data)
                using (var s = zip.CreateEntry(name).Open()) s.Write(bytes);
            Storage.WriteLook(zip, look);
            using var w = new StreamWriter(zip.CreateEntry(PhotoList).Open());
            foreach (var (name, size) in photos) w.WriteLine($"{size} {name}");
        }
        var file = Path.Combine(folder, $"towar {now:yyyy-MM-dd} {computer}.zip");
        var newDay = !File.Exists(file);
        File.WriteAllBytes(file, ready.ToArray());
        if (newDay) Prune(folder, computer);
    }

    /// <summary>Zostawia kopie z ostatnich dni, a zdjęcia kasuje dopiero, gdy nie ma ich w żadnej z nich.</summary>
    static void Prune(string folder, string computer)
    {
        foreach (var old in Copies(folder).Where(c => c.Computer == computer).OrderByDescending(c => Path.GetFileName(c.File)).Skip(KeepDays)) File.Delete(old.File);
        var needed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var c in Copies(folder))
            {
                using var zip = ZipFile.OpenRead(c.File);
                foreach (var (name, _) in Listed(zip) ?? throw new InvalidDataException()) needed.Add(name);
            }
        }
        catch (InvalidDataException) { return; } // nie wiadomo, czego potrzebuje, więc nic nie znika
        foreach (var part in (string[])["items", "towar"])
        {
            if (!Directory.Exists(Path.Combine(folder, part))) continue;
            foreach (var f in Directory.GetFiles(Path.Combine(folder, part), "*.jpg", SearchOption.AllDirectories))
                if (Path.GetRelativePath(folder, f).Replace('\\', '/') is var name && PhotoName.IsMatch(name) && !needed.Contains(name)) File.Delete(f);
        }
        sent.Clear();
    }

    static List<(string Name, long Size)>? Listed(ZipArchive zip)
    {
        if (zip.GetEntry(PhotoList) is not { } entry) return null;
        using var r = new StreamReader(entry.Open());
        return [.. r.ReadToEnd().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(' ', 2)).Where(p => p.Length == 2 && long.TryParse(p[0], out _) && PhotoName.IsMatch(p[1])).Select(p => (p[1], long.Parse(p[0])))];
    }

    // ---------- Odczyt ----------

    /// <summary>Kopie od najnowszej.</summary>
    public static List<CloudCopy> Copies(string folder) => !Directory.Exists(folder) ? [] :
        [.. Directory.GetFiles(folder, "towar *.zip").Select(f => (File: f, Name: DataName.Match(Path.GetFileName(f)))).Where(f => f.Name.Success)
            .Select(f => new CloudCopy(f.File, File.GetLastWriteTime(f.File), f.Name.Groups[1].Value)).OrderByDescending(c => c.At)];

    /// <summary>Składa dane i zdjęcia w zwykły plik do wczytania. Zwraca, ilu zdjęć jeszcze nie ma w chmurze.</summary>
    public static int Fetch(string dataFile, string target)
    {
        var missing = 0;
        using var from = ZipFile.OpenRead(dataFile);
        using var to = ZipFile.Open(target, ZipArchiveMode.Create);
        foreach (var e in from.Entries.Where(e => e.FullName != PhotoList))
        {
            using var r = e.Open();
            using var w = to.CreateEntry(e.FullName).Open();
            r.CopyTo(w);
        }
        foreach (var (name, size) in Listed(from) ?? [])
        {
            var f = new FileInfo(Path.Combine(Path.GetDirectoryName(dataFile)!, name));
            if (f.Exists && f.Length == size) to.CreateEntryFromFile(f.FullName, name, CompressionLevel.NoCompression);
            else missing++;
        }
        return missing;
    }
}

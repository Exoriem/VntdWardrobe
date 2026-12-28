using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace VntdWardrobe;

public static class Photos
{
    public static readonly string[] Extensions = [".jpg", ".jpeg", ".png", ".webp", ".bmp", ".heic", ".heif", ".avif"];
    const int StoredSide = 2048, AiSide = 1280;

    /// <summary>Kopiuje zdjęcie do szafy: obrócone jak trzeba, bez EXIF (w tym bez lokalizacji GPS).</summary>
    public static string Import(string source, string folder)
    {
        BitmapFrame frame;
        try
        {
            using var s = File.OpenRead(source);
            frame = BitmapDecoder.Create(s, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
        }
        catch (Exception e) when (Unreadable(e))
        {
            var ext = Path.GetExtension(source).ToLowerInvariant();
            throw new InvalidOperationException(ext is ".heic" or ".heif" or ".avif" or ".webp"
                ? F($"Windows nie potrafi otworzyć {Path.GetFileName(source)}. Zainstaluj ze sklepu Microsoft „Rozszerzenia obrazu HEIF” (i HEVC) albo zapisz zdjęcie jako JPG.")
                : F($"Nie udało się odczytać zdjęcia {Path.GetFileName(source)}."));
        }
        return Import(Upright(frame), folder);
    }

    /// <summary>Błędy, którymi Windows zgłasza uszkodzone albo nieznane zdjęcie.</summary>
    static bool Unreadable(Exception e) => e is NotSupportedException or FormatException or COMException or ArgumentException or OverflowException;

    /// <summary>Wczytuje wiele zdjęć w tle, po kilka naraz, żeby okno cały czas działało. Zwraca nazwy plików w tej samej kolejności.</summary>
    public static async Task<(List<string> Added, List<string> Errors)> ImportAll(IReadOnlyList<string> files, string folder)
    {
        using var slots = new SemaphoreSlim(Math.Clamp(Environment.ProcessorCount / 2, 1, 3));
        async Task<(string? File, string? Error)> One(string source)
        {
            await slots.WaitAsync();
            try { return (await RunSta(() => Import(source, folder)), null); }
            catch (Exception x) when (x is InvalidOperationException or IOException or UnauthorizedAccessException) { return (null, x.Message); }
            finally { slots.Release(); }
        }
        var done = await Task.WhenAll(files.Select(One));
        return ([.. done.Select(d => d.File).OfType<string>()], [.. done.Select(d => d.Error).OfType<string>().Distinct()]);
    }

    /// <summary>Praca na zdjęciach w osobnym wątku STA, którego wymaga rysowanie w WPF.</summary>
    public static Task<T> RunSta<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var t = new Thread(() =>
        {
            try { done.SetResult(work()); }
            catch (Exception x) { done.SetException(x); }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return done.Task;
    }

    static readonly HashSet<Task> running = [];

    /// <summary>Czy jakieś zdjęcia właśnie się wczytują.</summary>
    public static bool Busy => running.Count > 0;

    /// <summary>Zapamiętuje wczytywanie, żeby zapis do pliku i zamknięcie programu mogły na nie poczekać.</summary>
    public static async void Follow(Task work)
    {
        running.Add(work);
        try { await work; }
        finally { running.Remove(work); }
    }

    public static async Task Idle()
    {
        while (Busy) { await Task.WhenAll(running).ContinueWith(_ => { }); await Dispatcher.Yield(); }
    }

    public static string Import(BitmapSource image, string folder)
    {
        Directory.CreateDirectory(folder);
        var name = Guid.NewGuid().ToString("N")[..12] + ".jpg";
        File.WriteAllBytes(Path.Combine(folder, name), Encode(image, StoredSide, 92));
        return name;
    }

    public static byte[] ForAi(string path) => Encode(Load(path, 0), AiSide, 85);

    public static BitmapImage Load(string path, int width)
    {
        // Najpierw cały plik do pamięci: w czasie dekodowania cofanie i usuwanie mogą go już przenosić.
        using var bytes = new MemoryStream(File.ReadAllBytes(path));
        var b = new BitmapImage();
        b.BeginInit();
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.StreamSource = bytes;
        if (width > 0) b.DecodePixelWidth = width;
        b.EndInit();
        b.Freeze();
        return b;
    }

    /// <summary>Zdjęcie do pokazania, wczytane poza wątkiem okna. Null, gdy pliku nie ma albo jest uszkodzony.</summary>
    public static Task<BitmapImage?> Show(string path, int width) => Task.Run(() =>
    {
        try { return File.Exists(path) ? Load(path, width) : null; }
        catch (Exception e) when (Unreadable(e) || e is IOException or UnauthorizedAccessException or InvalidOperationException) { return null; }
    });

    const int Kept = 600;
    static readonly Dictionary<string, BitmapImage> thumbs = [];
    static readonly Queue<string> oldest = [];
    static readonly SemaphoreSlim reading = new(4);

    /// <summary>Miniatura, która jest już w pamięci. Pliki mają niepowtarzalne nazwy i się nie zmieniają.</summary>
    public static BitmapImage? Known(string path) => thumbs.GetValueOrDefault(path);

    /// <summary>Wczytuje miniaturę w tle i zostawia ją w pamięci. Wołane tylko z wątku okna.</summary>
    /// <param name="wanted">Przy szybkim przewijaniu wiersz może już pokazywać coś innego i wtedy nie ma czego wczytywać.</param>
    public static async Task<BitmapImage?> Thumb(string path, Func<bool> wanted)
    {
        await reading.WaitAsync();
        try
        {
            if (Known(path) is { } known) return known;
            if (!wanted() || await Show(path, 160) is not { } image) return null;
            if (thumbs.TryAdd(path, image)) oldest.Enqueue(path);
            if (oldest.Count > Kept) thumbs.Remove(oldest.Dequeue());
            return image;
        }
        finally { reading.Release(); }
    }

    static BitmapSource Upright(BitmapFrame f)
    {
        ushort o = 1;
        try { if ((f.Metadata as BitmapMetadata)?.GetQuery("System.Photo.Orientation") is ushort v) o = v; }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException) { }
        var t = new TransformGroup();
        if (o is 2 or 4 or 5 or 7) t.Children.Add(new ScaleTransform(-1, 1));
        var angle = o switch { 3 or 4 => 180, 6 or 7 => 90, 5 or 8 => 270, _ => 0 };
        if (angle != 0) t.Children.Add(new RotateTransform(angle));
        return t.Children.Count == 0 ? f : new TransformedBitmap(f, new MatrixTransform(t.Value));
    }

    static byte[] Encode(BitmapSource src, int maxSide, int quality)
    {
        var scale = Math.Min(1.0, (double)maxSide / Math.Max(src.PixelWidth, src.PixelHeight));
        int w = Math.Max(1, (int)(src.PixelWidth * scale)), h = Math.Max(1, (int)(src.PixelHeight * scale));
        // Białe tło pod przezroczyste PNG, inaczej JPG zrobi je czarne.
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
            dc.DrawImage(src, new Rect(0, 0, w, h));
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var enc = new JpegBitmapEncoder { QualityLevel = quality };
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }
}

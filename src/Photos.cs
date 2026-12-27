using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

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
        catch (Exception e) when (e is NotSupportedException or FileFormatException or System.Runtime.InteropServices.COMException or ArgumentException or OverflowException)
        {
            var ext = Path.GetExtension(source).ToLowerInvariant();
            throw new InvalidOperationException(ext is ".heic" or ".heif" or ".avif" or ".webp"
                ? $"Windows nie potrafi otworzyć {Path.GetFileName(source)}. Zainstaluj ze sklepu Microsoft „Rozszerzenia obrazu HEIF” (i HEVC) albo zapisz zdjęcie jako JPG."
                : $"Nie udało się odczytać zdjęcia {Path.GetFileName(source)}.");
        }
        return Import(Upright(frame), folder);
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
        var b = new BitmapImage();
        b.BeginInit();
        b.CacheOption = BitmapCacheOption.OnLoad; // nie blokuje pliku na dysku
        b.UriSource = new Uri(path);
        if (width > 0) b.DecodePixelWidth = width;
        b.EndInit();
        b.Freeze();
        return b;
    }

    static readonly Dictionary<string, BitmapImage> thumbs = [];

    /// <summary>Miniatura na listę. Pliki mają niepowtarzalne nazwy i się nie zmieniają, więc raz wczytana zostaje w pamięci.</summary>
    public static BitmapImage? Thumb(string path)
    {
        if (thumbs.TryGetValue(path, out var known)) return known;
        try
        {
            if (!File.Exists(path)) return null;
            if (thumbs.Count > 600) thumbs.Clear();
            return thumbs[path] = Load(path, 160);
        }
        catch (Exception e) when (e is IOException or NotSupportedException) { return null; }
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

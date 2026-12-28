using System.Windows;
using System.Windows.Media;

namespace VntdWardrobe;

/// <summary>Motyw kolorystyczny. Kolory podmieniają zasoby o tych samych nazwach z Theme.xaml.</summary>
public record Theme(string Name, bool IsLight, string Bg, string Side, string Panel, string Field, string Hover, string Line,
    string Text, string Muted, string Accent, string AccentHover, string AccentInk)
{
    public static readonly Theme[] All =
    [
        new("Morski", false, "#15191B", "#101415", "#1D2325", "#252C2F", "#2F383B", "#364043", "#EDF2F1", "#9CABAB", "#2BC4B6", "#4AD6C9", "#0A2321"),
        new("Czerwony", false, "#1B1B1C", "#141415", "#232324", "#2C2C2E", "#39393B", "#444447", "#F1F0F0", "#AAA8A8", "#F57070", "#FF8585", "#2B0707"),
        new("Fioletowy", false, "#18171E", "#121117", "#211F2A", "#2A2835", "#363344", "#423E52", "#F0EEF6", "#A9A5B8", "#AB93FA", "#C1AEFF", "#1B1038"),
        new("Niebieski", false, "#141922", "#0F131A", "#1C2330", "#252D3C", "#303A4C", "#3A465A", "#EDF1F7", "#9DA9BB", "#62A8F7", "#87BFFF", "#071D38"),
        new("Bursztynowy", false, "#1A1815", "#13120F", "#24211C", "#2E2A24", "#3B362E", "#474137", "#F4F0E9", "#B0A799", "#EBA93D", "#F8C066", "#2B1B02"),
        new("Czarny", false, "#000000", "#000000", "#121212", "#1C1C1C", "#2A2A2A", "#363636", "#F2F2F2", "#A3A3A3", "#2BC4B6", "#4AD6C9", "#0A2321"),
        new("Jasny", true, "#F6F8F8", "#E9EEEE", "#FFFFFF", "#EFF4F3", "#DEE8E7", "#BECAC9", "#172021", "#526062", "#0A7067", "#085C55", "#FFFFFF"),
    ];

    public static Theme Current { get; private set; } = All[0];
    public static Theme Get(string name) => All.FirstOrDefault(t => t.Name == name) ?? All[0];

    // Próbki na liście wyboru.
    public Brush BgBrush => Brush(Bg);
    public Brush SideBrush => Brush(Side);
    public Brush CardBrush => Brush(Panel);
    public Brush MutedBrush => Brush(Muted);
    public Brush PanelBrush => Brush(Line);
    public Brush AccentBrush => Brush(Accent);
    public Brush TextBrush => Brush(Text);
    public string Label => T(Name);
    public override string ToString() => Label;

    /// <summary>Kolory grup w kolejności nazw z GroupColors.</summary>
    static readonly (string Dark, string Light)[] Groups =
    [
        ("#4CC9F0", "#0B6584"), ("#FF8FAB", "#A8275A"), ("#FFD166", "#755300"), ("#9BE564", "#3F6B0B"), ("#C792FF", "#6F35B5"),
        ("#FF9F5A", "#944000"), ("#5EEAD4", "#0B665A"), ("#8FA8FF", "#3A4FBF"), ("#FF8080", "#A82A2A"), ("#E0B080", "#70502A"),
    ];

    public Dictionary<string, Color> Colors()
    {
        var soft = IsLight ? 0.14 : 0.18;
        string warn = IsLight ? "#7D5200" : "#F0B95B", danger = IsLight ? "#B3261E" : "#FF8A7D";
        var c = new Dictionary<string, Color>
        {
            ["Bg"] = C(Bg), ["Side"] = C(Side), ["Panel"] = C(Panel), ["Field"] = C(Field), ["Hover"] = C(Hover), ["Line"] = C(Line),
            ["Text"] = C(Text), ["Muted"] = C(Muted), ["Accent"] = C(Accent), ["AccentHover"] = C(AccentHover), ["AccentInk"] = C(AccentInk),
            ["AccentSoft"] = Mix(C(Bg), C(Accent), soft), ["Warn"] = C(warn), ["WarnSoft"] = Mix(C(Bg), C(warn), soft),
            ["Danger"] = C(danger), ["DangerSoft"] = Mix(C(Bg), C(danger), soft),
            ["Edge"] = Mix(C(Panel), C(Line), IsLight ? 0.55 : 0.45), ["Good"] = C(IsLight ? "#176B3A" : "#5FD38D"), ["Info"] = C(IsLight ? "#1B5FAF" : "#7DB4FF"),
            ["Veil"] = Alpha(C(Bg), 0xE0), ["TileBg"] = Alpha(C(Side), 0xD9),
            ["Idle"] = C(IsLight ? "#5E4BB0" : "#B9A8F5"), ["MutedSoft"] = C(Field),
        };
        for (var i = 0; i < Groups.Length; i++) c["G" + i] = C(IsLight ? Groups[i].Light : Groups[i].Dark);
        foreach (var key in (string[])["Good", "Info", "Idle", .. Groups.Select((_, i) => "G" + i)]) c[key + "Soft"] = Mix(C(Bg), c[key], soft);
        return c;
    }

    public static void Apply(string name)
    {
        Current = Get(name);
        foreach (var (key, color) in Current.Colors())
        {
            var b = new SolidColorBrush(color);
            b.Freeze();
            Application.Current.Resources[key] = b;
        }
    }

    static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    static SolidColorBrush Brush(string hex) { var b = new SolidColorBrush(C(hex)); b.Freeze(); return b; }
    static Color Alpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);
    static Color Mix(Color a, Color b, double t) =>
        Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}

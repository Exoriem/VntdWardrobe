using System.Windows.Media;
using VntdWardrobe;
using Xunit;

public class ThemeTests
{
    static double Light(Color c)
    {
        static double L(byte b) { var v = b / 255.0; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
        return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B);
    }

    public static TheoryData<string> Names => [.. Theme.All.Select(t => t.Name)];

    [Theory, MemberData(nameof(Names))]
    public void Text_is_readable_in_every_theme(string name)
    {
        var c = Theme.Get(name).Colors();
        var bad = new List<string>();
        string statuses = "Good Info Warn Idle", groups = string.Join(' ', GroupColors.Names.Select((_, i) => "G" + i)), all = $"{statuses} {groups}";
        foreach (var (ink, papers) in new[]
        {
            ("Bg", $"{all} Accent Danger Muted"), ("Text", string.Join(' ', all.Split(' ').Select(k => k + "Soft"))), ("Muted", string.Join(' ', all.Split(' ').Select(k => k + "Soft"))),
            ("Idle", "Bg Panel IdleSoft"), ("Good", "GoodSoft"), ("Info", "InfoSoft"),
            ("Text", "Bg Side Panel Field Hover AccentSoft WarnSoft DangerSoft"), ("Muted", "Bg Side Panel Field AccentSoft"),
            ("Accent", "Bg Side Panel AccentSoft"), ("AccentInk", "Accent AccentHover"), ("Warn", "Bg Panel WarnSoft"), ("Danger", "Bg Side Panel Hover DangerSoft"), ("Good", "Bg Panel"), ("Info", "Bg Panel"),
        })
            foreach (var paper in papers.Split(' '))
            {
                double a = Light(c[ink]), b = Light(c[paper]), ratio = (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
                if (ratio < 4.5) bad.Add($"{ink} na {paper}: {ratio:0.00}");
            }
        Assert.Empty(bad);
    }

    [Fact]
    public void Unknown_theme_falls_back() => Assert.Equal("Morski", Theme.Get("nie ma").Name);
}

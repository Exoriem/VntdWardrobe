using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using VntdWardrobe;
using Xunit;

/// <summary>Język jest wspólny dla całego programu, więc te testy nie mogą działać równocześnie z innymi.</summary>
[CollectionDefinition("Język", DisableParallelization = true)]
public class LangCollection;

[Collection("Język")]
public class LangTests : IDisposable
{
    [ModuleInitializer]
    internal static void Polish() => Lang.Use("pl");
    public LangTests() => Lang.Use("en");
    public void Dispose() => Lang.Use("pl");

    static string Source([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "..", "src");
    static IEnumerable<string> Files(string pattern) => Directory.GetFiles(Source(), pattern).Where(f => Path.GetFileName(f) != "English.cs").Select(File.ReadAllText);

    /// <summary>Formaty tekstów F($"…"): każda wartość w klamrach zamienia się na kolejny numer.</summary>
    static IEnumerable<string> Formats(string code)
    {
        foreach (Match m in Regex.Matches(code, @"\bF\(\$"""))
        {
            var (sb, i, n) = (new StringBuilder(), m.Index + m.Length, 0);
            while (code[i] != '"')
            {
                if (code[i] == '\\') { sb.Append(code, i, 2); i += 2; continue; }
                if (code[i] != '{') { sb.Append(code[i++]); continue; }
                var (depth, text, format) = (0, false, -1);
                for (i++; text || depth > 0 || code[i] != '}'; i++)
                {
                    if (code[i] == '"') text = !text;
                    if (text) continue;
                    if (code[i] is '(' or '[' or '{') depth++;
                    if (code[i] is ')' or ']' or '}') depth--;
                    if (code[i] == ':' && depth == 0 && format < 0) format = i;
                }
                sb.Append('{').Append(n++).Append(format < 0 ? "" : code[format..i]).Append('}');
                i++;
            }
            yield return Regex.Unescape(sb.ToString());
        }
    }

    static IEnumerable<string> Used() =>
    [
        .. Files("*.cs").SelectMany(c => Regex.Matches(c, @"\bT\(""((?:[^""\\]|\\.)*)""\)").Select(m => Regex.Unescape(m.Groups[1].Value))),
        .. Files("*.cs").SelectMany(Formats),
        .. Files("*.cs").SelectMany(c => Regex.Matches(c, @"Choice\.Of\((""[^)]*)\)")).SelectMany(m => Regex.Matches(m.Groups[1].Value, @"""([^""]*)""").Select(x => x.Groups[1].Value)),
        .. Files("*.xaml").SelectMany(c => Regex.Matches(c, @"\{l:T '([^']*)'\}").Select(m => m.Groups[1].Value)),
        .. Purchase.Statuses, .. Listing.Conditions, .. Listing.Packages, .. Ledger.Periods, .. GroupIcons.Names, .. GroupColors.Names, .. Theme.All.Select(t => t.Name),
        .. MarketInfo.All.SelectMany(m => new[] { m.Name, m.Language }), .. ProviderInfo.All.Select(p => p.Help), .. SettingsView.StaleOptions.Values, .. SettingsView.WheelOptions.Values,
        "Wszystkie", "Zalegające", "Bez kosztu", "czat w przeglądarce", "niska", "średnia", "wysoka", "Dysk Google", "Inny / lokalny (Ollama, OpenRouter…)",
    ];

    [Fact]
    public void Every_text_has_a_translation()
    {
        var used = Used().ToList();
        Assert.True(used.Count > 400, $"Znaleziono tylko {used.Count} tekstów");
        Assert.Empty(used.Where(t => !EnglishTexts.All.ContainsKey(t)).Distinct());
    }

    [Fact]
    public void Translations_match_their_originals()
    {
        static string Holes(string s) => string.Join(' ', Regex.Matches(s, @"\{(\d)").Select(m => m.Value).Distinct().Order());
        var bad = EnglishTexts.All.Where(t => t.Value.Split('|').Length == 2 && !t.Key.Contains('|') ? t.Value.Split('|').Any(v => Holes(v) != Holes(t.Key)) : Holes(t.Value) != Holes(t.Key));
        Assert.Empty(bad.Select(t => t.Key));
        // Spacje na brzegach sklejają zdania, a „_” to skrót klawiszowy menu.
        Assert.Empty(EnglishTexts.All.Where(t => t.Key.StartsWith(' ') != t.Value.StartsWith(' ') || t.Key.EndsWith(' ') != t.Value.EndsWith(' ') || t.Key.Contains('_') != t.Value.Contains('_')).Select(t => t.Key));
        Assert.Empty(EnglishTexts.All.Where(t => Regex.IsMatch(t.Value.Replace("zł", ""), "[ąćęłńóśźżĄĆĘŁŃÓŚŹŻ„]")).Select(t => t.Value));
    }

    [Theory, InlineData("pl-PL", "pl"), InlineData("pl", "pl"), InlineData("en-US", "en"), InlineData("de-DE", "en"), InlineData("cs-CZ", "en")]
    public void First_run_takes_the_language_of_windows(string system, string expected) => Assert.Equal(expected, Lang.Detect(CultureInfo.GetCultureInfo(system)));

    [Theory, InlineData("pl", "DE", "www.vinted.pl", "polski"), InlineData("en", "GB", "www.vinted.co.uk", "angielski"), InlineData("en", "DE", "www.vinted.de", "niemiecki"),
        InlineData("en", "PL", "www.vinted.pl", "polski"), InlineData("en", "US", "www.vinted.co.uk", "angielski")]
    public void First_run_picks_a_fitting_market(string language, string region, string domain, string listing)
    {
        var s = AppSettings.First(language, region);
        Assert.Equal((language, domain, listing), (s.UiLanguage, s.MarketInfo.Domain, s.Language));
    }

    [Fact]
    public void Language_is_saved_and_older_settings_stay_untouched()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var st = new Storage(dir);
            Assert.Equal(Lang.Detect(CultureInfo.CurrentUICulture), st.LoadSettings().UiLanguage);
            st.SaveSettings(new AppSettings { UiLanguage = "en", Length = "Krótki" });
            Assert.Equal(("en", "Krótki"), (st.LoadSettings().UiLanguage, st.LoadSettings().Length));
            File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"Market\":\"Niemcy (vinted.de, €)\"}");
            Assert.Equal(("", "www.vinted.de", "polski"), (st.LoadSettings().UiLanguage, st.LoadSettings().MarketInfo.Domain, st.LoadSettings().Language));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Amounts_and_dates_follow_the_language()
    {
        Assert.Equal(["£1,234.50", "-£12", "+£55", "1,234.50 zł", "+€7"],
            [Amount.Text(1234.5m, "£"), Amount.Signed(-12, "£"), Amount.Signed(55, "£"), Amount.Text(1234.5m, "zł"), Amount.Signed(7, "€")]);
        Assert.Equal(12.5m, Amount.Parse(Prompt.Money(12.5m)));
        var date = new DateText();
        object Read(string s) => date.ConvertBack(s, typeof(DateTime), "", CultureInfo.InvariantCulture);
        var day = new DateTime(2026, 4, 3);
        Assert.Equal("3 Apr 2026", date.Convert(day, typeof(string), "", CultureInfo.InvariantCulture));
        foreach (var s in (string[])["3 Apr 2026", "3 apr 2026", "3 April 2026", "3/4/2026", "03/04/26", "3.4.2026", "2026-04-03"]) Assert.Equal(day, Read(s));
        Lang.Use("pl");
        Assert.Equal(("03.04.2026", "+55 £"), (date.Convert(day, typeof(string), "", CultureInfo.InvariantCulture), Amount.Signed(55, "£")));
        Assert.Equal(day, Read("3.4.2026"));
    }

    [Fact]
    public void Item_texts_are_in_english_but_data_stays_polish()
    {
        var p = new Purchase { Cost = "10", Currency = "£", Bought = DateTime.Today.AddDays(-1), Created = new DateTime(2026, 12, 24, 9, 5, 0) };
        Assert.Equal(("Item from 24 Dec, 09:05", "held 1 day"), (p.DisplayName, p.ResultNote));
        p.Bought = DateTime.Today.AddDays(-3);
        Assert.Equal("held 3 days", p.ResultNote);
        p.SoldPrice = "25.50";
        p.Status = Purchase.SoldStatus;
        Assert.Equal(("+£15.50", "for £25.50", "Sprzedane"), (p.Result, p.ResultNote, p.Status));
        Assert.Equal(["Newest", "Recently edited"], StockSort.Names(false).Take(2));
        Assert.Equal(("1 item", "2 items"), (Tr.F($"{1} szt."), Tr.F($"{2} szt.")));
        Assert.Equal(("Sold", "Moja grupa"), (Tr.T("Sprzedane"), Tr.T("Moja grupa")));
    }

    [Fact]
    public void Csv_uses_the_separator_excel_expects()
    {
        var p = new Purchase { Name = "Hoodie, black", Cost = "12.50", Bought = new DateTime(2026, 4, 3), Status = Purchase.Listed };
        var us = Ledger.Csv([p], CultureInfo.GetCultureInfo("en-US")).Split("\r\n");
        Assert.StartsWith("Name,Group,Status,Purchase date,Cost,", us[0]);
        Assert.StartsWith("\"Hoodie, black\",\"\",\"Listed\",2026-04-03,12.50,", us[1]);
        var de = Ledger.Csv([p], CultureInfo.GetCultureInfo("de-DE")).Split("\r\n")[1];
        Assert.Contains(";12,50;", de);
        Lang.Use("pl");
        Assert.StartsWith("Nazwa;Grupa;Status;", Ledger.Csv([p]));
    }

    [Fact]
    public void Ai_prompt_and_reply_work_in_english()
    {
        var s = AppSettings.First("en", "GB");
        foreach (var length in (string[])["Krótki", "Standardowy", "Rozbudowany"])
        {
            s.Length = length;
            var text = Prompt.System(s, true) + Prompt.System(s, false) + Prompt.User(new Listing { Condition = "Dobry" });
            Assert.DoesNotMatch("[ąćęłńóśźż„]", text);
            Assert.Contains("United Kingdom", text);
            Assert.Contains("New with tags | New without tags", text);
            Assert.Contains("Condition given by the seller: Good", text);
        }
        var l = new Listing();
        const string reply = """{"title":"Adidas hoodie","description":"Warm.","condition":"very good","package_size":"Medium","price":{"recommended":12.5,"confidence":"high"}}""";
        Prompt.Apply(l, new AiReply(reply, false, []), s, "x");
        Assert.Equal(("Bardzo dobry", "Średnia", "wysoka", "12.5", "£12.5"), (l.Condition, l.Package, l.Valuation!.Confidence, l.Price, l.DisplayPrice));
        // Odpowiedź po polsku, np. wklejona ze starszego czatu, też działa.
        Prompt.Apply(l, new AiReply(reply.Replace("very good", "Dobry"), false, []), s, "x");
        Assert.Equal("Dobry", l.Condition);
    }

    [Theory, InlineData("Black hoodie", "Bluza"), InlineData("Winter boots", "But"), InlineData("Running shoes", "But"), InlineData("White shirt", "Koszula"), InlineData("White t-shirt", "Koszulka"),
        InlineData("Denim skirt", "Spódnica"), InlineData("Leather handbag", "Torebka"), InlineData("Kids", "Dziecięce"), InlineData("Sunglasses", "Okulary"), InlineData("Board games", "Gry"), InlineData("Blue trousers", "Spodnie")]
    public void Icons_follow_english_names(string name, string icon) => Assert.Equal(icon, GroupIcons.Guess(name));

    [Theory, InlineData("Take a photo of the composition label.", "Photo of the composition label"), InlineData("Add photos of the soles", "Photo of the soles"), InlineData("Composition label", "Composition label")]
    public void Ai_tips_are_short_in_english(string tip, string expected) => Assert.Equal(expected, ShortTip.Of(tip));
}

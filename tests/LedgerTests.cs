using System.IO;
using System.IO.Compression;
using VntdWardrobe;
using Xunit;

public class LedgerTests
{
    readonly List<Purchase> bought = [];
    readonly List<Listing> wardrobe = [];
    readonly AppSettings settings = new();
    readonly Ledger ledger;

    public LedgerTests() => ledger = new Ledger(bought, wardrobe, settings);

    Purchase Buy(string cost, string name = "x") { var p = new Purchase { Cost = cost, Name = name }; bought.Add(p); ledger.Watch(p); return p; }
    Listing Item(string price = "", string status = "Gotowe") { var l = new Listing { Price = price, Status = status, Description = "opis" }; wardrobe.Add(l); ledger.Watch(l); return l; }
    static readonly (DateTime, DateTime) Always = Ledger.Range("Cały czas", DateTime.Today);

    [Theory]
    [InlineData("12,50", 12.5)]
    [InlineData("12.5 zł", 12.5)]
    [InlineData("1 200", 1200.0)]
    [InlineData("1.200,50", 1200.5)]
    [InlineData("1.200", 1200.0)]
    [InlineData("0", 0.0)]
    [InlineData("", null)]
    [InlineData("abc", null)]
    [InlineData("-5", null)]
    [InlineData(",", null)]
    public void Reads_amounts(string text, double? expected) => Assert.Equal((decimal?)expected, Amount.Parse(text));

    [Fact]
    public void Selling_the_listing_sells_the_purchase()
    {
        var (p, l) = (Buy("40"), Item("110"));
        ledger.Link(p, l);
        l.Status = "Sprzedane";
        Assert.True(p.IsSold);
        Assert.Equal(DateTime.Today, p.Sold);
        Assert.Equal(70, p.Profit);
    }

    [Fact]
    public void Selling_the_purchase_sells_the_listing_and_back()
    {
        var (p, l) = (Buy("40"), Item("110"));
        ledger.Link(p, l);
        p.SoldPrice = "90";
        p.Status = "Sprzedane";
        Assert.Equal("Sprzedane", l.Status);
        Assert.Equal(50, p.Profit); // wpisana kwota wygrywa z ceną z ogłoszenia
        p.Status = "Na stanie";
        Assert.Equal("Gotowe", l.Status);
        Assert.Null(p.Profit);
        l.Status = "Wystawione";
        Assert.Equal("Wystawione", p.Status);
    }

    [Fact]
    public void Draft_and_ready_listing_keep_their_status()
    {
        var (p, l) = (Buy("40"), Item(status: "Szkic"));
        ledger.Link(p, l);
        l.Status = "Gotowe";
        Assert.Equal(("Gotowe", "Na stanie"), (l.Status, p.Status));
    }

    [Fact]
    public void Linking_uses_later_stage_and_replaces_old_link()
    {
        var (a, b, l) = (Buy("1"), Buy("2", ""), Item("50", "Sprzedane"));
        l.Title = "Kurtka";
        ledger.Link(a, l);
        Assert.True(a.IsSold);
        Assert.Equal("50", a.SoldPrice);
        ledger.Link(b, l);
        Assert.Equal("", a.ListingId);
        Assert.Same(b, ledger.Of(l));
        Assert.Equal("Kurtka", b.Name);
    }

    [Fact]
    public void Price_is_not_copied_when_turned_off()
    {
        settings.SoldPriceFromListing = false;
        var (p, l) = (Buy("40"), Item("110"));
        ledger.Link(p, l);
        l.Status = "Sprzedane";
        Assert.Equal("", p.SoldPrice);
        Assert.True(p.IsIncomplete);
    }

    [Fact]
    public void Totals_split_by_dates_and_count_missing_cost_as_zero()
    {
        var a = Buy("40"); a.Extra = "5"; a.Bought = DateTime.Today.AddYears(-2); a.Status = "Sprzedane"; a.SoldPrice = "100";
        Buy("30");
        var c = Buy(""); c.Status = "Sprzedane"; c.SoldPrice = "20";
        bought.Add(new Purchase { Cost = "999", Currency = "€" });

        var t = Ledger.Sum(bought, Always, "zł");
        Assert.Equal((75, 120, 75, 30), (t.Spent, t.Revenue, t.Profit, t.Frozen));
        Assert.Equal((3, 2, 1, 1, 1), (t.BoughtCount, t.SoldCount, t.StockCount, t.Incomplete, t.OtherCurrency));

        var month = Ledger.Sum(bought, Ledger.Range("Ten miesiąc", DateTime.Today), "zł");
        Assert.Equal((30, 75), (month.Spent, month.Profit)); // stary zakup, dzisiejsza sprzedaż
    }

    [Fact]
    public void Wheel_over_closed_list_scrolls_page_and_keeps_value()
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try
            {
                App.KeepWheelOffLists();
                var box = new System.Windows.Controls.ComboBox { ItemsSource = Purchase.Statuses, SelectedIndex = 2 };
                var page = new System.Windows.Controls.StackPanel { Children = { box } };
                var scrolled = 0;
                page.MouseWheel += (_, _) => scrolled++;
                var e = new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, 120) { RoutedEvent = System.Windows.UIElement.PreviewMouseWheelEvent };
                box.RaiseEvent(e);
                Assert.True(e.Handled);
                Assert.Equal((2, 1), (box.SelectedIndex, scrolled));
            }
            catch (Exception x) { error = x; }
        });
        t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
        Assert.Null(error);
    }

    [Fact]
    public void Previous_month_crosses_year()
    {
        var r = Ledger.Range("Poprzedni miesiąc", new DateTime(2027, 1, 15));
        Assert.Equal((new DateTime(2026, 12, 1), new DateTime(2027, 1, 1)), r);
        Assert.True(Ledger.InRange(new DateTime(2026, 12, 31, 23, 0, 0), r));
        Assert.False(Ledger.InRange(null, r));
    }

    [Fact]
    public void Groups_get_different_colors_and_keep_them_after_rename()
    {
        GroupColors.Chosen = [];
        var keys = GroupColors.Names.Select((_, i) => GroupColors.Key("Grupa " + i)).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
        Assert.Equal(keys[3], GroupColors.Key(" grupa 3 "));
        GroupColors.Set("Grupa 3", 7);
        GroupColors.Rename("Grupa 3", "Kurtki");
        Assert.Equal("G7", GroupColors.Key("KURTKI"));
        GroupColors.Rename("Kurtki", "Grupa 1");
        Assert.Equal(keys[1], GroupColors.Key("Grupa 1"));
        Assert.Equal("Muted", GroupColors.Key(""));
    }

    [Theory]
    [InlineData("bluzy", "Bluza")]
    [InlineData("Buty zimowe", "But")]
    [InlineData("Koszulki", "Koszulka")]
    [InlineData("koszule męskie", "Koszula")]
    [InlineData("Płaszcze", "Kurtka")]
    [InlineData("Spódnice", "Spódnica")]
    [InlineData("Spodenki", "Szorty")]
    [InlineData("męskie buty", "But")]
    [InlineData("", "Inne")]
    [InlineData("Paczka od Ani", "Litera")]
    [InlineData("Butelki", "Litera")]
    public void Group_icon_is_guessed_from_name(string group, string icon) { GroupIcons.Chosen = []; Assert.Equal(icon, GroupIcons.Of(group)); }

    [Fact]
    public void Chosen_group_icon_wins_and_survives_rename()
    {
        GroupIcons.Chosen = [];
        GroupIcons.Set("Bluzy", "Dom");
        GroupIcons.Rename("bluzy", "Swetry");
        Assert.Equal("Dom", GroupIcons.Of("SWETRY"));
        Assert.All(GroupIcons.Names.SkipLast(1), n => Assert.NotNull(GroupIcons.Shape(n)));
    }

    [Theory]
    [InlineData("Adidas czarna bluza męska z kapturem", "Bluza")]
    [InlineData("Bluza sportowa Nike", "Bluza")]
    [InlineData("Buty dziecięce zimowe", "But")]
    [InlineData("Kurtka jeansowa Levi's", "Kurtka")]
    [InlineData("Czarny T-shirt basic", "Koszulka")]
    [InlineData("Koszulki polo (3 szt.)", "Koszulka")]
    [InlineData("Sukienka letnia", "Sukienka")]
    [InlineData("Paczka z lumpeksu", GroupIcons.Letter)]
    public void Item_icon_comes_from_what_the_item_is(string name, string icon)
    {
        GroupIcons.Chosen = [];
        Assert.Equal(icon, GroupIcons.Guess(name));
        Assert.Equal(icon == GroupIcons.Letter ? "But" : icon, GroupIcons.ForItem(name, "Buty"));
        Assert.Equal(icon == GroupIcons.Letter ? "Inne" : icon, GroupIcons.ForItem(name, ""));
    }

    [Fact]
    public void Old_purchases_get_a_card_with_their_photo_and_nothing_is_lost()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var st = new Storage(dir);
            var l = new Listing { Title = "Bluza", Photos = ["a.jpg"], Price = "70" };
            var same = new Purchase { Name = "To samo zdjęcie", ListingId = l.Id, Photo = "x.jpg", Created = new(2026, 1, 1) };
            var alone = new Purchase { Name = "Bez ogłoszenia", Photo = "y.jpg", Status = Purchase.Listed, Created = new(2026, 1, 2) };
            var lost = new Purchase { Name = "Ogłoszenia już nie ma", ListingId = "brak", Created = new(2026, 1, 3) };
            var second = new Purchase { Name = "Ten sam numer ogłoszenia", ListingId = l.Id, Photo = "z.jpg", Created = new(2026, 1, 4) };
            Directory.CreateDirectory(st.PhotosOf(l));
            File.WriteAllText(st.PhotoPath(l, "a.jpg"), "A");
            st.Save(l);
            foreach (var (p, text) in new[] { (same, "A"), (alone, "Y"), (lost, ""), (second, "Z") })
            {
                st.Save(p);
                if (text.Length > 0) File.WriteAllText(Path.Combine(st.FolderOf(p), p.Photo), text);
            }

            for (var run = 0; run < 2; run++) // drugie uruchomienie niczego nie zmienia
            {
                var (listings, purchases) = (st.LoadListings(), st.LoadPurchases());
                Assert.Empty(Cards.Prepare(purchases, listings, st));
                Assert.Equal(4, listings.Count);
                Assert.Equal(4, st.LoadListings().Count);
                string Photos(int i) => string.Concat(purchases[i].Card!.Photos.Select(f => File.ReadAllText(st.PhotoPath(purchases[i].Card!, f))));
                Assert.Equal(["A", "Y", "", "Z"], Enumerable.Range(0, 4).Select(Photos));
                Assert.Equal(Purchase.Listed, purchases[1].Card!.Status);
                Assert.All(purchases, p => { Assert.Equal("", p.Photo); Assert.Same(p, p.Card!.Owner); Assert.Equal(p.ListingId, p.Card.Id); });
            }
            Assert.Equal("Y", File.ReadAllText(Path.Combine(st.FolderOf(alone), "y.jpg"))); // oryginał zostaje
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Undo_and_redo_restore_fields_photos_items_and_groups()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var (st, set) = (new Storage(dir), new AppSettings { Groups = ["Buty", "Bluzy"] });
            var p = new Purchase { Name = "Dres" };
            var l = Cards.New(p);
            Cards.Bind(p, l);
            Directory.CreateDirectory(st.PhotosOf(l));
            foreach (var f in new[] { "a.jpg", "b.jpg" }) { File.WriteAllText(st.PhotoPath(l, f), f); l.Photos.Add(f); }
            st.Save(l); st.Save(p);
            List<Purchase> items = [p]; List<Listing> cards = [l];
            var ledger = new Ledger(items, cards, set);
            ledger.Watch(p); ledger.Watch(l);
            long time = 0;
            var h = new History(items, cards, set, st, ledger) { Clock = () => time };
            h.Watch(p); h.Watch(l);
            p.PropertyChanged += (_, _) => h.Touch(p); l.PropertyChanged += (_, _) => h.Touch(l); l.Photos.CollectionChanged += (_, _) => h.Touch(l);

            // Pisanie bez przerwy to jeden krok, po przerwie zaczyna się następny.
            foreach (var t in new[] { "D", "Dr", "Dre" }) { time += 200; p.Note = t; h.Commit(); }
            time += 5000; p.Note = "Dres!"; h.Commit();
            h.Undo(); Assert.Equal("Dre", p.Note);
            h.Undo(); Assert.Equal("", p.Note);
            Assert.Null(h.Undo());
            h.Redo(); h.Redo(); Assert.Equal("Dres!", p.Note);

            // Status ciągnie za sobą kwotę i datę. Cofnięcie przywraca wszystko naraz.
            l.Price = "80"; h.Commit(); p.Status = Purchase.SoldStatus; h.Commit();
            Assert.Equal(("80", "Sprzedane"), (p.SoldPrice, l.Status));
            h.Undo(); Assert.Equal(("", "Szkic", Purchase.InStock), (p.SoldPrice, l.Status, p.Status)); Assert.Null(p.Sold);
            h.Redo(); Assert.Equal(("80", DateTime.Today), (p.SoldPrice, p.Sold));
            h.Undo();

            l.Photos.Remove("a.jpg"); st.TrashPhoto(l, "a.jpg"); h.Commit();
            Assert.False(File.Exists(st.PhotoPath(l, "a.jpg")));
            h.Undo(); Assert.Equal(["a.jpg", "b.jpg"], l.Photos); Assert.True(File.Exists(st.PhotoPath(l, "a.jpg")));
            Assert.Null(p.Sold);

            h.Removing(p); st.Trash(l); st.Trash(p); items.Clear(); cards.Clear(); h.Commit();
            Assert.Empty(st.LoadPurchases());
            h.Undo(); Assert.Same(p, items[0]); Assert.Same(l, cards[0]);
            Assert.Equal(p.Id, st.LoadPurchases()[0].Id); Assert.True(File.Exists(st.PhotoPath(l, "b.jpg")));
            h.Redo(); Assert.Empty(items); Assert.Empty(st.LoadListings());
            h.Undo();

            // Nowa zmiana kasuje możliwość przywracania.
            set.Groups.Remove("Buty"); h.TouchLook(); h.Commit();
            Assert.Null(h.Redo());
            Assert.Equal("usunięcie grupy", h.Undo()); Assert.Equal(["Buty", "Bluzy"], set.Groups);
            st.EmptyBin(); Assert.False(Directory.Exists(Path.Combine(dir, "kosz")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Sold_item_without_cost_counts_the_whole_price_as_profit()
    {
        var p = new Purchase { Status = Purchase.SoldStatus, SoldPrice = "55", Sold = DateTime.Today };
        Assert.Equal((55m, "+55 zł", "good"), (p.Profit, p.Result, p.Tone));
        Assert.Equal(55, Ledger.Sum([p], Ledger.Range("", DateTime.Today), "zł").Profit);
        p.Extra = "5"; Assert.Equal(50, p.Profit);
        p.Cost = "abc"; Assert.Equal((null, "Błędny koszt"), (p.Profit, p.Result));
        Assert.Null(new Purchase().Profit); // niesprzedany nie ma zysku
    }

    [Fact]
    public void Group_is_picked_from_the_item_name()
    {
        string[] groups = ["bluzy", "Buty", "Kurtki zimowe", "Kurtki", "Ikea"];
        string? For(string name) => GroupIcons.GroupFor(name, groups);
        Assert.Equal(["bluzy", "bluzy", "Buty", "Kurtki", "Kurtki zimowe", "Ikea"], new[] { "Polar Champion S", "Adidas bluza Hoodie", "nike BUTY 42", "Kurtka TNF", "Kurtka zimowa", "Lampka Ikea" }.Select(For));
        Assert.Null(For("")); Assert.Null(For("Coś")); Assert.Null(For("Spodnie"));
    }

    [Fact]
    public void Data_moves_from_the_old_folder_once()
    {
        var parent = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string old = Path.Combine(parent, "VintedWardrobe"), now = Path.Combine(parent, "VntdWardrobe");
            Assert.Equal(now, Storage.DefaultFolder(parent)); // nowy użytkownik
            Directory.CreateDirectory(Path.Combine(old, "towar"));
            File.WriteAllText(Path.Combine(old, "towar", "a.json"), "x");
            using (File.Open(Path.Combine(old, "towar", "a.json"), FileMode.Open, FileAccess.Read, FileShare.None)) Assert.Equal(old, Storage.DefaultFolder(parent));
            Assert.Equal(now, Storage.DefaultFolder(parent));
            Assert.Equal("x", File.ReadAllText(Path.Combine(now, "towar", "a.json")));
            Assert.False(Directory.Exists(old));
            Directory.CreateDirectory(old);
            Assert.Equal(now, Storage.DefaultFolder(parent)); // nowych danych nic nie nadpisuje
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void Sold_item_without_price_asks_for_it()
    {
        var p = new Purchase { Status = Purchase.SoldStatus, Cost = "15" };
        Assert.Equal(("Wpisz cenę", "za ile sprzedane", "warn"), (p.Result, p.ResultNote, p.Tone));
        p.SoldPrice = "abc"; Assert.Equal("Błędna cena", p.Result);
        p.SoldPrice = "40"; Assert.Equal(("+25 zł", "za 40 zł", "good"), (p.Result, p.ResultNote, p.Tone));
    }

    [Fact]
    public void Tips_are_one_short_line()
    {
        Assert.Equal("Dokładne wymiary", ShortTip.Of("Dokładne wymiary (długość całkowita, długość rękawa od ramienia, szerokość pod pachami)"));
        Assert.Equal("Zdjęcie metki", ShortTip.Of("Zrób zdjęcie metki. Kupujący pytają o skład."));
        Assert.True(ShortTip.Of(string.Join(" ", Enumerable.Repeat("bardzo", 30))).Length <= 45);
    }

    [Fact]
    public void Stock_sorts_both_ways_and_keeps_unknown_amounts_last()
    {
        Purchase P(string n, string cost, string sold, int day) => new() { Name = n, Cost = cost, SoldPrice = sold, Status = sold == "" ? Purchase.InStock : Purchase.SoldStatus, Bought = new(2026, 1, day), Created = new(2026, 1, day) };
        var all = new[] { P("Czapka", "10", "", 3), P("Buty", "50", "60", 1), P("Dres", "", "", 4), P("Alpha", "20", "90", 2) };
        all[1].Edited = new(2026, 2, 1);
        string Sorted(int by, bool back) => string.Concat(StockSort.Apply(all, by, back).Select(p => p.Name[0]));
        Assert.Equal(["DCAB", "BDCA", "CDBA", "ABDC", "BACD", "ABCD"], Enumerable.Range(0, 6).Select(i => Sorted(i, false)));
        Assert.Equal(["BACD", "ACDB", "DCAB", "BACD", "CABD", "DCBA"], Enumerable.Range(0, 6).Select(i => Sorted(i, true)));
        Assert.Equal(StockSort.Names(false).Length, StockSort.Names(true).Distinct().Count());
    }

    [Fact]
    public void Listings_from_the_removed_tab_become_items()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var st = new Storage(dir);
            var sold = new Listing { Title = "Kurtka", Price = "340", Status = "Sprzedane", Created = new(2026, 1, 1) };
            var photo = new Listing { Photos = ["a.jpg"], Status = "Gotowe", Created = new(2026, 1, 2) };
            var empty = new Listing { Created = new(2026, 1, 3) };
            foreach (var l in new[] { sold, photo, empty }) st.Save(l);
            for (var run = 0; run < 2; run++)
            {
                var purchases = st.LoadPurchases();
                Assert.Empty(Cards.Prepare(purchases, st.LoadListings(), st));
                Assert.Equal([sold.Id, photo.Id], purchases.Select(p => p.ListingId));
                Assert.Equal(("Kurtka", Purchase.SoldStatus, 340m), (purchases[0].Name, purchases[0].Status, purchases[0].Revenue));
                Assert.Equal((Purchase.InStock, "a.jpg"), (purchases[1].Status, purchases[1].Card!.Photos[0]));
            }
            Assert.Equal(3, st.LoadListings().Count); // pusty szkic zostaje na dysku
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Groups_keep_the_order_set_by_dragging()
    {
        GroupOrder.Chosen = [];
        string[] names = ["Kurtki", "buty", "Bluzy", "Spodnie"];
        List<string> Now() => GroupOrder.Sort(names);
        Assert.Equal(["Bluzy", "buty", "Kurtki", "Spodnie"], Now());
        Assert.True(GroupOrder.Move(Now(), "Spodnie", 0));
        Assert.Equal(["Spodnie", "Bluzy", "buty", "Kurtki"], Now());
        Assert.True(GroupOrder.Move(Now(), "Bluzy", 4));
        Assert.Equal(["Spodnie", "buty", "Kurtki", "Bluzy"], Now());
        Assert.False(GroupOrder.Move(Now(), "Kurtki", 2)); // upuszczona na swoje miejsce
        Assert.False(GroupOrder.Move(Now(), "Kurtki", 3));
        GroupOrder.Rename("buty", "Obuwie");
        names[1] = "Obuwie";
        Assert.Equal(["Spodnie", "Obuwie", "Kurtki", "Bluzy"], Now());
        names = [.. names, "Akcesoria"];
        Assert.Equal("Akcesoria", Now()[^1]);
        GroupOrder.Rename("Kurtki", "bluzy"); // połączenie grup
        Assert.Equal(["spodnie", "obuwie", "bluzy"], GroupOrder.Chosen);
    }

    [Fact]
    public void Monthly_profit_fills_gaps_and_ignores_older()
    {
        void Sale(string cost, string price, DateTime day) { var p = Buy(cost); p.Status = "Sprzedane"; p.SoldPrice = price; p.Sold = day; }
        Sale("10", "50", new DateTime(2026, 12, 31));
        Sale("10", "5", new DateTime(2026, 12, 1));
        Sale("10", "30", new DateTime(2026, 10, 5));
        Sale("10", "999", new DateTime(2025, 1, 5));
        var m = Ledger.Monthly(bought, "zł", new DateTime(2027, 1, 15), 4);
        Assert.Equal([20m, 0m, 35m, 0m], m.Select(x => x.Profit));
        Assert.Equal(new DateTime(2026, 10, 1), m[0].Month);
    }

    [Fact]
    public void Csv_is_safe_for_excel()
    {
        var p = Buy("12,5", "=1+1;\"x\"");
        p.Status = "Sprzedane"; p.SoldPrice = "10";
        var row = Ledger.Csv(bought).Split("\r\n")[1];
        Assert.StartsWith("\"'=1+1;\"\"x\"\"\";", row);
        Assert.Contains(";12,50;", row);
        Assert.Contains(";10,00;-2,50;", row);
    }

    static (Storage st, string zip, Listing l, Purchase p) Saved()
    {
        var st = new Storage(Directory.CreateTempSubdirectory().FullName);
        var l = new Listing { Title = "Z pliku", Photos = ["a.jpg"] };
        var p = new Purchase { Name = "Zakup", Cost = "10", ListingId = l.Id, Photo = "b.jpg" };
        st.Save(l); st.Save(p);
        Directory.CreateDirectory(st.PhotosOf(l));
        File.WriteAllText(st.PhotoPath(l, "a.jpg"), "A");
        File.WriteAllText(Path.Combine(st.FolderOf(p), "b.jpg"), "B");
        var zip = Path.Combine(Directory.CreateTempSubdirectory().FullName, "k.zip");
        st.Backup(zip);
        return (st, zip, l, p);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void File_loads_back_with_photos_and_links(bool replace)
    {
        var (st, zip, l, p) = Saved();
        l.Title = "Zmienione"; st.Save(l);
        st.Delete(p);
        st.Save(new Listing { Title = "Nowsza" });

        Assert.Equal((1, 1), st.Restore(zip, replace));
        Assert.Equal(replace ? ["Z pliku"] : ["Nowsza", "Z pliku"], st.LoadListings().Select(x => x.Title).Order());
        Assert.Equal(l.Id, Assert.Single(st.LoadPurchases()).ListingId);
        Assert.Equal("A", File.ReadAllText(st.PhotoPath(l, "a.jpg")));
        Assert.Equal("B", File.ReadAllText(Path.Combine(st.FolderOf(p), "b.jpg")));
        Assert.Empty(Directory.GetDirectories(st.Root, "wczytywanie-*"));

        // Kopia sprzed wczytania przywraca poprzedni stan.
        st.Restore(Directory.GetFiles(Path.Combine(st.Root, "kopie")).Single(), true);
        Assert.Equal(["Nowsza", "Zmienione"], st.LoadListings().Select(x => x.Title).Order());
        Assert.Empty(st.LoadPurchases());
    }

    [Fact]
    public void File_carries_group_look_and_skips_copies_made_for_vinted()
    {
        var (st, _, l, _) = Saved();
        st.ExportPhotos(l);
        var mine = new AppSettings { Groups = ["Buty", "Pusta"], GroupOrder = ["pusta", "buty"], GroupColors = new() { ["buty"] = 3 }, GroupIcons = new() { ["buty"] = "Gry" } };
        var zip = Path.Combine(Directory.CreateTempSubdirectory().FullName, "k.zip");
        st.Backup(zip, mine.Look());
        using (var z = ZipFile.OpenRead(zip)) Assert.DoesNotContain(z.Entries, e => e.FullName.Contains("do-vinted"));

        var look = Storage.LookIn(zip)!;
        var other = new AppSettings { Groups = ["buty", "Kurtki"], GroupColors = new() { ["buty"] = 7, ["kurtki"] = 1 } };
        other.Take(look, false);
        Assert.Equal(["buty", "Kurtki", "Pusta"], other.Groups);
        Assert.Equal((7, 1, "Gry"), (other.GroupColors["buty"], other.GroupColors["kurtki"], other.GroupIcons["buty"]));
        other.Take(look, true);
        Assert.Equal(["Buty", "Pusta"], other.Groups);
        Assert.Equal((3, 1), (other.GroupColors["buty"], other.GroupColors.Count));
        Assert.Equal(["pusta", "buty"], other.GroupOrder);

        // Starszy plik bez wyglądu grup dalej się wczytuje, a kopia sprzed wczytania pamięta wygląd.
        st.Backup(zip);
        Assert.Null(Storage.LookIn(zip));
        st.Restore(zip, true, mine.Look());
        Assert.Equal(3, Storage.LookIn(Directory.GetFiles(Path.Combine(st.Root, "kopie")).Single())!.Colors["buty"]);
    }

    [Fact]
    public void Deleting_many_items_is_one_step_and_keeps_their_order()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var st = new Storage(dir);
            var (items, cards, set) = (new List<Purchase>(), new List<Listing>(), new AppSettings());
            foreach (var n in new[] { "a", "b", "c", "d", "e" })
            {
                var p = new Purchase { Name = n };
                var l = Cards.New(p);
                Cards.Bind(p, l);
                items.Add(p); cards.Add(l); st.Save(p); st.Save(l);
            }
            var h = new History(items, cards, set, st, new Ledger(items, cards, set));
            foreach (var p in items) { h.Watch(p); h.Watch(p.Card!); }
            Purchase[] gone = [items[3], items[0], items[1]];
            h.Removing(gone);
            foreach (var p in gone) { st.Trash(p.Card!); st.Trash(p); items.Remove(p); cards.Remove(p.Card!); }
            h.Commit();
            Assert.Equal("ce", string.Concat(items.Select(p => p.Name)));
            Assert.Equal("usunięcie przedmiotów: 3", h.Undo());
            Assert.Equal("abcde", string.Concat(items.Select(p => p.Name)));
            Assert.Equal(5, st.LoadPurchases().Count);
            Assert.Null(h.Undo());

            foreach (var p in items) { p.Group = "Buty"; h.Touch(p); }
            h.Commit();
            Assert.Equal("zmiana pola Grupa, przedmiotów: 5", h.Undo());
            Assert.All(items, p => Assert.Equal("", p.Group));
        }
        finally { Directory.Delete(dir, true); }
    }

    static (Purchase, Listing) Thing(Storage st, string name, params string[] photos)
    {
        var p = new Purchase { Name = name };
        var l = Cards.New(p);
        Directory.CreateDirectory(st.PhotosOf(l));
        foreach (var f in photos) { File.WriteAllText(st.PhotoPath(l, f), "zdjecie " + name + f); l.Photos.Add(f); }
        st.Save(p); st.Save(l);
        return (p, l);
    }

    [Fact]
    public void Cloud_copy_sends_each_photo_once_and_can_be_restored()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var st = new Storage(Path.Combine(dir, "dane"));
            var cloud = Path.Combine(dir, "chmura", Cloud.FolderName);
            var look = new GroupLook(["Buty"], ["Buty"], new() { ["buty"] = 3 }, new() { ["buty"] = "Buty" });
            var day = new DateTime(2026, 12, 1, 12, 0, 0);
            void Save(string pc = "PC") => Cloud.Save(st, cloud, look, pc, day);

            Save();
            Assert.False(Directory.Exists(cloud)); // pusty program nic nie nadpisuje
            var (a, la) = Thing(st, "a", "1.jpg", "2.jpg");
            var (b, lb) = Thing(st, "b", "3.jpg");
            Directory.CreateDirectory(st.PhotosOf(new Listing { Id = new string('f', 32) }));
            File.WriteAllText(st.PhotoPath(new string('f', 32), "szkic.jpg"), "x"); // zdjęcie rzeczy, której jeszcze nie dodano
            Save();
            string[] Photos() => [.. Directory.GetFiles(cloud, "*.jpg", SearchOption.AllDirectories).Select(f => Path.GetFileName(f)!).Order()];
            Assert.Equal(["1.jpg", "2.jpg", "3.jpg"], Photos());
            var sent = Path.Combine(cloud, "items", la.Id, "zdjecia", "1.jpg");
            var when = new DateTime(2020, 1, 1);
            File.SetLastWriteTime(sent, when);
            a.Note = "nowa"; st.Save(a); Save();
            Assert.Equal(when, File.GetLastWriteTime(sent));
            Assert.Single(Cloud.Copies(cloud));

            // Kopia wraca na zupełnie nowy komputer.
            var file = Path.Combine(dir, "z.zip");
            Assert.Equal(0, Cloud.Fetch(Cloud.Copies(cloud)[0].File, file));
            var other = new Storage(Path.Combine(dir, "nowy"));
            Assert.Equal((2, 2), other.Restore(file, false));
            Assert.Equal("nowa", other.LoadPurchases().Single(p => p.Id == a.Id).Note);
            Assert.Equal("zdjecie a1.jpg", File.ReadAllText(other.PhotoPath(la, "1.jpg")));
            Assert.Equal(3, Storage.LookIn(file)!.Colors["buty"]);

            // Usunięte zdjęcie czeka, aż zniknie ostatnia kopia, w której było. Kopie innego komputera zostają.
            Save("LAPTOP");
            File.Delete(Path.Combine(cloud, "towar 2026-12-01 LAPTOP.zip"));
            st.Delete(b); st.Delete(lb);
            for (var i = 1; i <= 13; i++) { day = day.AddDays(1); Save(); }
            Assert.Equal(14, Cloud.Copies(cloud).Count);
            Assert.Contains("3.jpg", Photos());
            day = day.AddDays(1); Save();
            Assert.Equal(14, Cloud.Copies(cloud).Count);
            Assert.Equal(["1.jpg", "2.jpg"], Photos());

            // Zdjęcie, którego dysk jeszcze nie pobrał, nie psuje reszty.
            File.Delete(sent); File.Delete(file);
            Assert.Equal(1, Cloud.Fetch(Cloud.Copies(cloud)[0].File, file));
            Assert.Equal((1, 1), new Storage(Path.Combine(dir, "trzeci")).Restore(file, false));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Unreadable_copy_stops_cleaning_and_missing_drive_is_reported()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var places = Cloud.Places;
        try
        {
            var st = new Storage(Path.Combine(dir, "dane"));
            var cloud = Path.Combine(dir, Cloud.FolderName);
            var (_, l) = Thing(st, "a", "1.jpg");
            Cloud.Save(st, cloud, new AppSettings().Look(), "PC", new DateTime(2026, 1, 1));
            File.WriteAllText(Path.Combine(cloud, "towar 2025-12-01 LAPTOP.zip"), "popsute");
            l.Photos.Clear(); File.Delete(st.PhotoPath(l, "1.jpg")); st.Save(l);
            for (var d = 2; d < 20; d++) Cloud.Save(st, cloud, new AppSettings().Look(), "PC", new DateTime(2026, 1, d));
            Assert.Single(Directory.GetFiles(cloud, "1.jpg", SearchOption.AllDirectories));

            Cloud.Places = () => [new("Dysk Google", dir)];
            Assert.Equal(cloud, Cloud.Folder("Dysk Google", @"Q:\Stara litera"));
            Cloud.Places = () => [];
            Assert.Contains("Dysk Google", Assert.Throws<IOException>(() => Cloud.Folder("Dysk Google", Path.Combine(dir, "nie ma"))).Message);
        }
        finally { Cloud.Places = places; Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Cloud_copy_does_not_disturb_saving()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var st = new Storage(Path.Combine(dir, "dane"));
            var things = Enumerable.Range(0, 30).Select(i => Thing(st, "r" + i, "1.jpg")).ToList();
            var stop = false;
            var copying = Task.Run(() => { while (!Volatile.Read(ref stop)) Cloud.Save(st, Path.Combine(dir, "c"), new AppSettings().Look(), "PC", DateTime.Now); });
            for (var n = 0; n < 40; n++) foreach (var (p, _) in things) { p.Note = "n" + n; st.Save(p); }
            Volatile.Write(ref stop, true);
            await copying;
            Assert.All(st.LoadPurchases(), p => Assert.Equal("n39", p.Note));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Overdue_item_has_the_colour_of_its_filter()
    {
        var p = new Purchase { Bought = DateTime.Today.AddDays(-Purchase.StaleDays) };
        Assert.Equal(("Zalega", "bad"), (p.Result, p.Tone));
        p.Bought = DateTime.Today;
        Assert.Equal(("", ""), (p.Result, p.Tone));
    }

    [Fact]
    public void Missing_photo_does_not_stop_the_export()
    {
        var st = new Storage(Directory.CreateTempSubdirectory().FullName);
        var l = new Listing { Photos = ["a.jpg", "brak.jpg", "c.jpg"] };
        Directory.CreateDirectory(st.PhotosOf(l));
        File.WriteAllText(st.PhotoPath(l, "a.jpg"), "A");
        File.WriteAllText(st.PhotoPath(l, "c.jpg"), "C");
        Assert.Equal(["A", "C"], Directory.GetFiles(st.ExportPhotos(l)).Order().Select(File.ReadAllText));
    }

    [Fact]
    public void Second_copy_only_calls_the_first_window()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        using var called = new ManualResetEventSlim();
        bool? second = null, other = null;
        Assert.True(OneCopy.Take(root, called.Set));
        // Blokada należy do wątku, więc drugi program udaje osobny wątek.
        var t = new Thread(() => { second = OneCopy.Take(root, () => { }, 100); other = OneCopy.Take(root + "2", () => { }, 100); });
        t.Start(); t.Join();
        Assert.Equal((false, true), (second, other));
        Assert.True(called.Wait(3000));
    }

    [Fact]
    public void File_moves_to_empty_computer()
    {
        var (_, zip, _, _) = Saved();
        var other = new Storage(Directory.CreateTempSubdirectory().FullName);
        Assert.Equal((1, 1), other.Restore(zip, false));
        Assert.False(Directory.Exists(Path.Combine(other.Root, "kopie")));
    }

    [Theory]
    [InlineData("../../zly.jpg", "x")]
    [InlineData("items/11111111111111111111111111111111/listing.json", "{zepsute")]
    [InlineData("items/11111111111111111111111111111111/listing.json", "{\"Id\":\"..\"}")]
    [InlineData("towar/11111111111111111111111111111111/towar.json", "{\"Id\":\"11111111111111111111111111111111\",\"Photo\":\"..\\\\x.jpg\"}")]
    public void Bad_file_changes_nothing(string entry, string text)
    {
        var (st, _, _, _) = Saved();
        var bad = Path.Combine(Directory.CreateTempSubdirectory().FullName, "zly.zip");
        using (var z = ZipFile.Open(bad, ZipArchiveMode.Create))
        using (var w = new StreamWriter(z.CreateEntry(entry).Open())) w.Write(text);
        Assert.Throws<InvalidDataException>(() => st.Restore(bad, true));
        File.WriteAllText(bad, "to nie zip");
        Assert.Throws<InvalidDataException>(() => st.Restore(bad, true));
        Assert.Equal("Z pliku", Assert.Single(st.LoadListings()).Title);
        Assert.Single(st.LoadPurchases());
    }

    [Fact]
    public void Failure_midway_rolls_back()
    {
        var (st, zip, l, p) = Saved();
        l.Title = "Zmienione"; st.Save(l);
        using (File.Open(Path.Combine(st.FolderOf(p), "b.jpg"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<Exception>(() => st.Restore(zip, true));
        Assert.Equal("Zmienione", Assert.Single(st.LoadListings()).Title);
        Assert.Single(st.LoadPurchases());
    }

    [Fact]
    public void Storage_keeps_purchases_and_backup_has_no_key()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var st = new Storage(dir);
        var p = new Purchase { Name = "Żółta", Cost = "12,50", Group = " Buty ", Status = "Sprzedane", Sold = new DateTime(2026, 12, 1), SoldPrice = "30", ListingId = "abc" };
        st.Save(p);
        st.Save(new Listing());
        st.SaveSettings(settings);
        var back = Assert.Single(st.LoadPurchases());
        Assert.Equal(("Żółta", "Buty", 17.5m, new DateTime(2026, 12, 1), "abc"), (back.Name, back.Group, back.Profit, back.Sold, back.ListingId));

        var zip = Path.Combine(dir, "kopia.zip");
        st.Backup(zip);
        using (var z = ZipFile.OpenRead(zip))
        {
            Assert.Equal(2, z.Entries.Count);
            Assert.Contains(z.Entries, e => e.FullName == $"towar/{p.Id}/towar.json");
        }
        st.Delete(p);
        Assert.Empty(st.LoadPurchases());
    }
}

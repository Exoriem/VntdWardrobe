using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VntdWardrobe;
using Xunit;

public class Fake(params (int code, string body)[] replies) : HttpMessageHandler
{
    public List<(HttpRequestMessage req, JsonNode? body)> Sent = [];
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
    {
        Sent.Add((r, r.Content is null ? null : JsonNode.Parse(await r.Content.ReadAsStringAsync(ct))));
        var (c, b) = replies[Sent.Count - 1];
        return new HttpResponseMessage((HttpStatusCode)c) { Content = new StringContent(b) };
    }
}

public class Tests
{
    const string Ad = """{"title":"Levi's 501 jeansy niebieskie W32 L32","description":"Linia 1\nLinia 2","hashtags":["#levis","vintage jeans"],"condition":"bardzo dobry","colors":["niebieski","biały","czarny"],"package_size":"Średnia","price":{"quick":70,"min":80,"recommended":"110 zł","max":140,"confidence":"średnia","reasoning":"x"},"missing":["wymiary"]}""";
    static readonly List<byte[]> Img = [[1, 2, 3]];

    static string Gem(string text, string extra = "") => $$"""{"candidates":[{"content":{"parts":[{"text":{{JsonSerializer.Serialize(text)}}}]},"finishReason":"STOP"{{extra}}}]}""";
    static AiClient Client(string p, Fake f) { var i = ProviderInfo.Get(p); return new AiClient(p, "m1", i.BaseUrl, "KEY123", f); }
    static Task<AiReply> Ask(AiClient c, bool web = true) => c.AskAsync(w => w ? "WEB" : "NOWEB", "user", Img, web, default);

    [Fact]
    public void Fills_listing_from_messy_answer()
    {
        var l = new Listing();
        Prompt.Apply(l, new AiReply("Oto {wynik}:\n```json\n" + Ad + "\n```", true, []), new AppSettings { Footer = "Stopka" }, "m");
        Assert.Equal("Levi's 501 jeansy niebieskie W32 L32", l.Title);
        Assert.Equal("Linia 1\r\nLinia 2\r\n\r\nStopka", l.Description);
        Assert.Equal("#levis #vintagejeans", l.Hashtags);
        Assert.Equal("Bardzo dobry", l.Condition);
        Assert.Equal("niebieski, biały", l.Colors);
        Assert.Equal("110", l.Price);
        Assert.Equal(140, l.Valuation!.Max);
    }

    [Theory]
    [InlineData("nie wiem")]
    [InlineData("{\"title\":\"a\"}")]
    public void Bad_answer_leaves_listing_untouched(string text)
    {
        var l = new Listing { Title = "moje" };
        Assert.Throws<AiException>(() => Prompt.Apply(l, new AiReply(text, false, []), new AppSettings(), "m"));
        Assert.Equal("moje", l.Title);
    }

    [Fact]
    public void Ai_knows_what_the_seller_typed_and_does_not_erase_it()
    {
        var p = new Purchase { Name = "Polar Champion" };
        var l = new Listing { Hints = "mała plama", Size = "XL", Brand = "Champion", Price = "80" };
        Cards.Bind(p, l);
        var text = Prompt.User(l);
        Assert.Contains("Nazwa u sprzedającego: Polar Champion", text);
        Assert.Contains("Rozmiar podany przez sprzedającego: XL", text);
        Assert.Contains("mała plama", text);

        Prompt.Apply(l, new AiReply("{\"title\":\"T\",\"description\":\"O\",\"size\":\"\",\"brand\":\"Nike\"}", false, []), new AppSettings(), "m");
        Assert.Equal(("XL", "Nike", "80"), (l.Size, l.Brand, l.Price));
        // Teraz w polach są odpowiedzi AI, więc nie wracają do niego jako wiedza sprzedającego.
        Assert.DoesNotContain("podany przez sprzedającego", Prompt.User(l));
        Assert.Contains("Polar Champion", Prompt.User(l));
    }

    [Theory]
    [InlineData("\"1.200,50 zł\"", "1200,5")]
    [InlineData("\"50-60 zł\"", "50")]
    [InlineData("\"ok. 45,99\"", "45,99")]
    [InlineData("85.5", "85,5")]
    public void Price_from_ai_is_read_in_many_forms(string value, string price)
    {
        var l = new Listing();
        Prompt.Apply(l, new AiReply("{\"title\":\"T\",\"description\":\"O\",\"price\":{\"recommended\":" + value + "}}", false, []), new AppSettings(), "m");
        Assert.Equal(price, l.Price);
    }

    [Fact]
    public async Task Many_photos_load_in_order_and_bad_ones_are_reported()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var files = new List<string>();
        for (var i = 0; i < 5; i++)
        {
            var file = Path.Combine(dir, i + ".png");
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(100 + 100 * i, 50, 96, 96, PixelFormats.Bgr24, null, new byte[(100 + 100 * i) * 3 * 50], (100 + 100 * i) * 3)));
            using (var s = File.Create(file)) enc.Save(s);
            files.Add(file);
        }
        File.WriteAllText(Path.Combine(dir, "zle.jpg"), "to nie zdjęcie");
        files.Insert(2, Path.Combine(dir, "zle.jpg"));
        var (added, errors) = await Photos.ImportAll(files, Path.Combine(dir, "cel"));
        Assert.Equal([100, 200, 300, 400, 500], added.Select(f => Photos.Load(Path.Combine(dir, "cel", f), 0).PixelWidth));
        Assert.Contains("zle.jpg", Assert.Single(errors));
    }

    [Fact]
    public void Short_description_uses_template_and_others_do_not()
    {
        var s = Prompt.System(new AppSettings { Length = "Krótki" }, false);
        Assert.Contains("\nDługość rękawa od ramienia: -- cm", s.ReplaceLineEndings("\n"));
        Assert.DoesNotContain("7-11", s);
        Assert.DoesNotContain("-- cm", Prompt.System(new AppSettings { Length = "Rozbudowany" }, false));
        Assert.Contains("12-18 linii", Prompt.System(new AppSettings { Length = "Rozbudowany" }, false));
    }

    [Fact]
    public async Task Gemini_search_and_sources()
    {
        var f = new Fake((200, Gem(Ad, ""","groundingMetadata":{"webSearchQueries":["q"],"groundingChunks":[{"web":{"uri":"https://a.pl/1","title":"A"}},{"web":{"uri":"javascript:x","title":"B"}}]}""")));
        var r = await Ask(Client("gemini", f));
        Assert.True(r.UsedWeb);
        Assert.Equal("https://a.pl/1", Assert.Single(r.Sources).Url);
        var (req, body) = f.Sent[0];
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/m1:generateContent", req.RequestUri!.ToString());
        Assert.Equal("KEY123", req.Headers.GetValues("x-goog-api-key").Single());
        Assert.Equal("AQID", body!["contents"]![0]!["parts"]![0]!["inlineData"]!["data"]!.ToString());
        Assert.NotNull(body["tools"]![0]!["google_search"]);
    }

    [Fact]
    public async Task Gemini_free_plan_falls_back_without_search()
    {
        var f = new Fake((429, """{"error":{"message":"quota"}}"""), (200, Gem(Ad)));
        var r = await Ask(Client("gemini", f));
        Assert.False(r.UsedWeb);
        Assert.NotNull(r.Notice);
        Assert.Null(f.Sent[1].body!["tools"]);
        Assert.Equal("NOWEB", f.Sent[1].body!["systemInstruction"]!["parts"]![0]!["text"]!.ToString());
    }

    class Hang(int hangs, string body) : HttpMessageHandler
    {
        public List<string> Urls = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Urls.Add(r.RequestUri!.ToString());
            if (Urls.Count <= hangs) await Task.Delay(-1, ct);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        }
    }

    static AiClient Slow(HttpMessageHandler h) => new("gemini", "gemini-3.8-flash", "https://x.test/v1beta", "KEY123", h, TimeSpan.FromMilliseconds(200));

    [Fact]
    public async Task Gemini_that_hangs_switches_to_backup_model()
    {
        var h = new Hang(1, Gem(Ad));
        var said = new List<string>();
        var c = Slow(h);
        c.Status = said.Add;
        var r = await Ask(c);
        Assert.Equal("gemini-3.1-flash-lite", r.Model);
        Assert.Contains("gemini-3.1-flash-lite", h.Urls[1]);
        Assert.Contains("nie odpowiadał", r.Notice);
        Assert.Single(said);
    }

    [Fact]
    public async Task Gemini_all_hanging_ends_with_clear_error()
    {
        var h = new Hang(99, "");
        var x = await Assert.ThrowsAsync<AiException>(() => Ask(Slow(h)));
        Assert.Contains("nie odpowiada", x.Message);
        Assert.Equal(3, h.Urls.Count);
    }

    [Fact]
    public async Task User_cancel_stops_without_backup()
    {
        var h = new Hang(99, "");
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Slow(h).AskAsync(_ => "", "u", Img, true, cts.Token));
        Assert.Single(h.Urls);
    }

    [Fact]
    public async Task Gemini_flash_uses_low_thinking()
    {
        var f = new Fake((200, Gem(Ad)));
        await Ask(new AiClient("gemini", "gemini-3.8-flash", "https://x.test", "K", f));
        Assert.Equal("LOW", f.Sent[0].body!["generationConfig"]!["thinkingConfig"]!["thinkingLevel"]!.ToString());
    }

    [Fact]
    public async Task OpenAi_request_and_answer()
    {
        var f = new Fake((200, $$"""{"status":"completed","output":[{"type":"web_search_call"},{"type":"message","content":[{"type":"output_text","text":{{JsonSerializer.Serialize(Ad)}},"annotations":[{"type":"url_citation","url":"https://b.pl","title":"B"}]}]}]}"""));
        var r = await Ask(Client("openai", f));
        Assert.Equal(Ad, r.Text);
        Assert.True(r.UsedWeb);
        Assert.Single(r.Sources);
        Assert.Equal("Bearer KEY123", f.Sent[0].req.Headers.GetValues("Authorization").Single());
    }

    [Fact]
    public async Task Claude_continues_after_pause()
    {
        var f = new Fake(
            (200, """{"stop_reason":"pause_turn","content":[{"type":"server_tool_use","id":"s","name":"web_search","input":{}},{"type":"web_search_tool_result","tool_use_id":"s","content":[{"type":"web_search_result","url":"https://c.pl","title":"C"}]}]}"""),
            (200, $$"""{"stop_reason":"end_turn","content":[{"type":"text","text":{{JsonSerializer.Serialize(Ad)}}}]}"""));
        var r = await Ask(Client("claude", f));
        Assert.Equal(Ad, r.Text);
        Assert.True(r.UsedWeb);
        Assert.Equal(2, f.Sent[1].body!["messages"]!.AsArray().Count);
    }

    [Fact]
    public async Task Custom_never_searches()
    {
        var f = new Fake((200, $$"""{"choices":[{"message":{"content":{{JsonSerializer.Serialize(Ad)}}},"finish_reason":"stop"}]}"""));
        var r = await Ask(Client("custom", f));
        Assert.Equal(Ad, r.Text);
        Assert.Single(f.Sent);
    }

    [Fact]
    public async Task Errors_are_readable_and_hide_key()
    {
        var x = await Assert.ThrowsAsync<AiException>(() => Ask(Client("openai", new Fake((401, """{"error":{"message":"Bad key KEY123"}}""")))));
        Assert.Contains("nieprawidłowy", x.Message);
        Assert.DoesNotContain("KEY123", x.Message);
    }

    [Fact]
    public void Storage_roundtrip_and_encrypted_key()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var st = new Storage(dir);
        var l = new Listing { Title = "Żółta kurtka", Photos = ["a.jpg"], Valuation = new Valuation { Max = 5 } };
        st.Save(l);
        var s = new AppSettings();
        s.For("gemini").EncryptedKey = Storage.Encrypt("tajne");
        st.SaveSettings(s);
        var back = Assert.Single(st.LoadListings());
        Assert.Equal(("Żółta kurtka", "a.jpg", 5m), (back.Title, back.Photos[0], back.Valuation!.Max));
        Assert.DoesNotContain("tajne", File.ReadAllText(Path.Combine(dir, "settings.json")));
        Assert.Equal("tajne", Storage.Decrypt(st.LoadSettings().For("gemini").EncryptedKey));
        st.Delete(l);
        Assert.Empty(st.LoadListings());
    }

    [Fact]
    public void Import_rotates_shrinks_and_strips_metadata()
    {
        Exception? error = null;
        var t = new Thread(() => { try { Rotation(); } catch (Exception e) { error = e; } });
        t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
        if (error is not null) throw new Exception("STA", error);
    }

    static void Rotation()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        // 3000x1000, lewa połowa czerwona, prawa niebieska, orientacja 6 (obrót o 90° w prawo): czerwone ma być u góry.
        int w = 3000, h = 1000;
        var px = new byte[w * h * 4];
        for (var i = 0; i < w * h; i++) px[i * 4 + (i % w < w / 2 ? 2 : 0)] = 255;
        var meta = new BitmapMetadata("jpg");
        meta.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
        var enc = new JpegBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 72, 72, PixelFormats.Bgr32, null, px, w * 4), null, meta, null));
        var src = Path.Combine(dir, "in.jpg");
        using (var s = File.Create(src)) enc.Save(s);

        var img = Photos.Load(Path.Combine(dir, Photos.Import(src, dir)), 0);
        Assert.Equal((682, 2048), (img.PixelWidth, img.PixelHeight));
        var one = new byte[4];
        var conv = new FormatConvertedBitmap(img, PixelFormats.Bgr32, null, 0);
        conv.CopyPixels(new System.Windows.Int32Rect(300, 100, 1, 1), one, 4, 0);
        Assert.True(one[2] > 200 && one[0] < 60, "góra powinna być czerwona");
        conv.CopyPixels(new System.Windows.Int32Rect(300, 1900, 1, 1), one, 4, 0);
        Assert.True(one[0] > 200 && one[2] < 60, "dół powinien być niebieski");
    }
}

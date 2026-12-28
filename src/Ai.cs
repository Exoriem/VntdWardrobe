using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VntdWardrobe;

public class AiException(string message, HttpStatusCode? status = null) : Exception(message)
{
    public HttpStatusCode? Status { get; } = status;
}

public record AiReply(string Text, bool UsedWeb, List<WebSource> Sources, string? Notice = null, string? Model = null);

/// <summary>Połączenie z wybranym dostawcą AI przez jego oficjalne API.</summary>
public class AiClient(string provider, string model, string baseUrl, string key, HttpMessageHandler? handler = null, TimeSpan? limit = null) : IDisposable
{
    /// <summary>Zapasowe modele Gemini, gdy wybrany nie odpowiada albo jest przeciążony.</summary>
    static readonly string[] GeminiBackups = ["gemini-3.1-flash-lite", "gemini-3.6-flash"];

    readonly HttpClient http = new(handler ?? new HttpClientHandler()) { Timeout = Timeout.InfiniteTimeSpan };
    string model = model;
    readonly string root = baseUrl.Trim().TrimEnd('/');
    readonly ProviderInfo info = ProviderInfo.Get(provider);

    public static AiClient From(AppSettings s)
    {
        var p = s.For(s.Provider);
        return new AiClient(s.Provider, p.Model.Trim(), p.BaseUrl, Storage.Decrypt(p.EncryptedKey));
    }

    /// <summary>Informuje, co się właśnie dzieje (np. przejście na zapasowy model).</summary>
    public Action<string>? Status { get; set; }

    // Darmowy Gemini Flash potrafi wisieć minutami, więc szybciej jest spróbować innego modelu.
    TimeSpan Limit => limit ?? (provider == "gemini" && model.Contains("flash") ? TimeSpan.FromSeconds(60) : TimeSpan.FromMinutes(4));

    /// <param name="system">Buduje instrukcję zależnie od tego, czy AI ma dostęp do internetu.</param>
    public async Task<AiReply> AskAsync(Func<bool, string> system, string user, IReadOnlyList<byte[]> images, bool web, CancellationToken ct)
    {
        var chosen = model;
        try { return await TryModel(system, user, images, web, ct) with { Model = chosen }; }
        catch (AiException e) when (provider == "gemini" && Temporary(e.Status))
        {
            var first = e;
            foreach (var backup in GeminiBackups.Where(b => b != chosen))
            {
                Status?.Invoke(F($"{chosen} nie odpowiada. Próbuję {backup}."));
                model = backup;
                try
                {
                    var r = await SendAsync(system(false), user, images, false, ct);
                    return r with { Model = backup, Notice = F($"Model {chosen} nie odpowiadał, więc ogłoszenie przygotował {backup}. Cena to szacunek bez sprawdzania ofert w internecie.") };
                }
                // Zapasowy model może też nie istnieć dla tego klucza (404).
                catch (AiException x) when (Temporary(x.Status) || x.Status == HttpStatusCode.NotFound) { }
                finally { model = chosen; }
            }
            throw new AiException(T("Gemini teraz nie odpowiada, także na modelach zapasowych. Spróbuj za kilka minut albo użyj czatu w przeglądarce.\n\nPierwszy błąd: ") + first.Message, first.Status);
        }
    }

    static bool Temporary(HttpStatusCode? s) => s is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int?)s >= 500;

    async Task<AiReply> TryModel(Func<bool, string> system, string user, IReadOnlyList<byte[]> images, bool web, CancellationToken ct)
    {
        if (model.Length == 0) throw new AiException(T("Nie wybrano modelu AI. Uzupełnij go w Ustawieniach."));
        if (!web || !info.CanSearch) return await SendAsync(system(false), user, images, false, ct);
        try
        {
            return await SendAsync(system(true), user, images, true, ct);
        }
        catch (AiException e) when (e.Status is HttpStatusCode.TooManyRequests or HttpStatusCode.BadRequest or HttpStatusCode.Forbidden)
        {
            // Np. darmowy plan Gemini nie obejmuje wyszukiwania. Ogłoszenie powstaje wtedy bez niego.
            Status?.Invoke(T("Wyszukiwanie cen niedostępne. Generuję bez niego."));
            var r = await SendAsync(system(false), user, images, false, ct);
            return r with { Notice = T("Wyszukiwanie w internecie jest niedostępne dla tego klucza lub modelu. Wycena to szacunek z wiedzy AI.") };
        }
    }

    Task<AiReply> SendAsync(string system, string user, IReadOnlyList<byte[]> images, bool web, CancellationToken ct) => provider switch
    {
        "gemini" => Gemini(system, user, images, web, ct),
        "openai" => OpenAi(system, user, images, web, ct),
        "claude" => Claude(system, user, images, web, ct),
        _ => Compatible(system, user, images, ct),
    };

    async Task<AiReply> Gemini(string system, string user, IReadOnlyList<byte[]> images, bool web, CancellationToken ct)
    {
        var parts = new JsonArray(images.Select(i => (JsonNode)new JsonObject
        {
            ["inlineData"] = new JsonObject { ["mimeType"] = "image/jpeg", ["data"] = Convert.ToBase64String(i) }
        }).ToArray());
        parts.Add(new JsonObject { ["text"] = user });
        var body = new JsonObject
        {
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = system }) },
            ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = parts }),
        };
        // Wymuszony JSON i wyszukiwarka nie zawsze działają razem, więc tylko jedno z nich.
        if (web) body["tools"] = new JsonArray(new JsonObject { ["google_search"] = new JsonObject() });
        var name = model.StartsWith("models/") ? model[7..] : model;
        var config = new JsonObject();
        if (!web) config["responseMimeType"] = "application/json";
        // Domyślne „medium” znacznie wydłuża odpowiedź, a do ogłoszenia wystarcza „low”.
        if (name.StartsWith("gemini-3") && name.EndsWith("-flash")) config["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = "LOW" };
        if (config.Count > 0) body["generationConfig"] = config;

        var r = await Call(HttpMethod.Post, $"/models/{Uri.EscapeDataString(name)}:generateContent", body, ct);
        var c = r["candidates"]?.AsArray().FirstOrDefault();
        if (c is null) throw Blocked(r["promptFeedback"]?["blockReason"]?.ToString());
        var text = string.Concat((c["content"]?["parts"]?.AsArray() ?? []).Where(p => p?["thought"]?.GetValue<bool>() != true).Select(p => p?["text"]?.ToString()));
        var reason = c["finishReason"]?.ToString();
        if (reason == "MAX_TOKENS") throw TooLong();
        if (text.Length == 0) throw Blocked(reason);
        var g = c["groundingMetadata"];
        var sources = (g?["groundingChunks"]?.AsArray() ?? []).Select(x => Source(x?["web"]?["title"], x?["web"]?["uri"]));
        return Reply(text, g?["webSearchQueries"]?.AsArray().Count > 0, sources);
    }

    async Task<AiReply> OpenAi(string system, string user, IReadOnlyList<byte[]> images, bool web, CancellationToken ct)
    {
        var content = new JsonArray(new JsonObject { ["type"] = "input_text", ["text"] = user });
        foreach (var i in images) content.Add(new JsonObject { ["type"] = "input_image", ["image_url"] = DataUrl(i) });
        var body = new JsonObject
        {
            ["model"] = model, ["instructions"] = system, ["store"] = false,
            ["input"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = content }),
        };
        if (web) body["tools"] = new JsonArray(new JsonObject { ["type"] = "web_search" });
        var r = await Call(HttpMethod.Post, "/responses", body, ct);
        if (r["status"]?.ToString() == "incomplete") throw TooLong();
        var output = r["output"]?.AsArray() ?? [];
        var blocks = output.Where(o => o?["type"]?.ToString() == "message").SelectMany(o => o!["content"]?.AsArray() ?? []).ToList();
        var text = string.Concat(blocks.Where(b => b?["type"]?.ToString() == "output_text").Select(b => b!["text"]?.ToString()));
        if (text.Length == 0) throw Blocked(blocks.Select(b => b?["refusal"]?.ToString()).FirstOrDefault(x => x is not null));
        var sources = blocks.SelectMany(b => b?["annotations"]?.AsArray() ?? []).Select(a => Source(a?["title"], a?["url"]));
        return Reply(text, output.Any(o => o?["type"]?.ToString() == "web_search_call"), sources);
    }

    async Task<AiReply> Claude(string system, string user, IReadOnlyList<byte[]> images, bool web, CancellationToken ct)
    {
        var content = new JsonArray(images.Select(i => (JsonNode)new JsonObject
        {
            ["type"] = "image",
            ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = "image/jpeg", ["data"] = Convert.ToBase64String(i) }
        }).ToArray());
        content.Add(new JsonObject { ["type"] = "text", ["text"] = user });
        var messages = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = content });
        var text = new StringBuilder();
        var sources = new List<WebSource>();
        var used = false;
        for (var turn = 0; turn < 5; turn++)
        {
            var body = new JsonObject
            {
                ["model"] = model, ["max_tokens"] = 16000, ["system"] = system, ["messages"] = messages.DeepClone(),
            };
            if (web) body["tools"] = new JsonArray(new JsonObject { ["type"] = "web_search_20250305", ["name"] = "web_search", ["max_uses"] = 4 });
            var r = await Call(HttpMethod.Post, "/messages", body, ct);
            var blocks = r["content"]?.AsArray() ?? [];
            foreach (var b in blocks)
            {
                if (b?["type"]?.ToString() == "text") text.Append(b["text"]);
                if (b?["type"]?.ToString() == "web_search_tool_result" && b["content"] is JsonArray found)
                {
                    used = true;
                    sources.AddRange(found.Select(x => Source(x?["title"], x?["url"])).OfType<WebSource>());
                }
            }
            var stop = r["stop_reason"]?.ToString();
            if (stop == "pause_turn")
            {
                messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = blocks.DeepClone() });
                continue;
            }
            if (stop == "max_tokens") throw TooLong();
            if (stop == "refusal" || text.Length == 0) throw Blocked(stop);
            return Reply(text.ToString(), used, sources);
        }
        throw new AiException(T("Wyszukiwanie trwało zbyt długo. Spróbuj ponownie albo wyłącz wyszukiwanie w Ustawieniach."));
    }

    async Task<AiReply> Compatible(string system, string user, IReadOnlyList<byte[]> images, CancellationToken ct)
    {
        var content = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = user });
        foreach (var i in images)
            content.Add(new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = DataUrl(i) } });
        var r = await Call(HttpMethod.Post, "/chat/completions", new JsonObject
        {
            ["model"] = model, ["stream"] = false,
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = system },
                new JsonObject { ["role"] = "user", ["content"] = content }),
        }, ct);
        var choice = r["choices"]?.AsArray().FirstOrDefault();
        if (choice?["finish_reason"]?.ToString() == "length") throw TooLong();
        var text = choice?["message"]?["content"]?.ToString() ?? "";
        if (text.Length == 0) throw Blocked(null);
        return Reply(text, false, []);
    }

    /// <summary>Pobiera aktualną listę modeli. Służy też jako darmowy test klucza.</summary>
    public async Task<List<string>> ModelsAsync(CancellationToken ct)
    {
        var r = await Call(HttpMethod.Get, provider switch { "gemini" => "/models?pageSize=1000", "claude" => "/models?limit=1000", _ => "/models" }, null, ct);
        if (provider == "gemini")
            return (r["models"]?.AsArray() ?? [])
                .Where(m => m?["supportedGenerationMethods"]?.AsArray().Any(x => x?.ToString() == "generateContent") == true)
                .Select(m => m!["name"]!.ToString().Replace("models/", "")).Where(n => n.StartsWith("gemini")).Order().ToList();
        return (r["data"]?.AsArray() ?? []).Select(m => m?["id"]?.ToString()).OfType<string>().Order().ToList();
    }

    async Task<JsonNode> Call(HttpMethod method, string path, JsonObject? body, CancellationToken ct)
    {
        if (key.Length == 0 && provider != "custom")
            throw new AiException(F($"Brak klucza API dla {info.Name}. Dodaj go w Ustawieniach."));
        if (!Uri.TryCreate(root + path, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new AiException(T("Adres serwera AI jest nieprawidłowy. Popraw go w Ustawieniach."));
        if (uri.Scheme == "http" && !uri.IsLoopback && key.Length > 0)
            throw new AiException(T("Klucz API można wysyłać tylko przez https. Popraw adres serwera w Ustawieniach."));

        using var req = new HttpRequestMessage(method, uri);
        if (body is not null) req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        if (key.Length > 0)
        {
            var header = provider switch { "gemini" => "x-goog-api-key", "claude" => "x-api-key", _ => "Authorization" };
            if (!req.Headers.TryAddWithoutValidation(header, header == "Authorization" ? "Bearer " + key : key) || key.Any(c => c is < '!' or > '~'))
                throw new AiException(T("Klucz API zawiera niedozwolone znaki. Wklej go jeszcze raz."));
        }
        if (provider == "claude") req.Headers.Add("anthropic-version", "2026-10-21");

        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(Limit);
        try
        {
            using var res = await http.SendAsync(req, timer.Token);
            var text = await res.Content.ReadAsStringAsync(timer.Token);
            if (!res.IsSuccessStatusCode) throw Failed(res.StatusCode, text);
            return JsonNode.Parse(text) ?? throw new AiException(T("Serwer AI zwrócił pustą odpowiedź."));
        }
        catch (HttpRequestException)
        {
            throw new AiException(provider == "custom"
                ? F($"Nie można połączyć się z {root}. Sprawdź, czy serwer działa.")
                : T("Brak połączenia z serwerem AI. Sprawdź internet i spróbuj ponownie."));
        }
        catch (JsonException) { throw new AiException(T("Serwer AI zwrócił niezrozumiałą odpowiedź.")); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new AiException(F($"Model {model} nie odpowiedział w ciągu {Limit.TotalSeconds:0} s."), HttpStatusCode.RequestTimeout);
        }
    }

    AiException Failed(HttpStatusCode code, string body)
    {
        string detail = "";
        try
        {
            var n = JsonNode.Parse(body);
            if (n is JsonArray a) n = a.FirstOrDefault();
            if (n is JsonObject o) detail = (o["error"] is JsonObject e ? e["message"] : o["error"])?.ToString() ?? "";
        }
        catch (JsonException) { }
        if (key.Length > 0) detail = detail.Replace(key, "***");
        if (detail.Length > 300) detail = detail[..300] + "…";
        var msg = (int)code switch
        {
            _ when detail.Contains("API key not valid", StringComparison.OrdinalIgnoreCase) => T("Klucz API jest nieprawidłowy. Sprawdź go w Ustawieniach."),
            401 => T("Klucz API jest nieprawidłowy lub jeszcze nieaktywny. Nowy klucz Gemini może potrzebować minuty."),
            402 => T("Brak środków na koncie u dostawcy AI."),
            403 => T("Ten klucz nie ma dostępu do wybranego modelu."),
            404 => F($"Nie znaleziono modelu „{model}”. W Ustawieniach pobierz listę modeli i wybierz inny."),
            413 => T("Zdjęcia są za duże. Zmniejsz liczbę zdjęć dla AI w Ustawieniach."),
            429 => T("Limit zapytań lub środki się skończyły. Odczekaj chwilę albo wybierz inny model."),
            >= 500 => T("Serwer AI jest chwilowo przeciążony. Spróbuj ponownie za moment."),
            _ => F($"AI odrzuciło zapytanie (błąd {(int)code})."),
        };
        return new AiException(detail.Length > 0 ? F($"{msg}\n\nSzczegóły: {detail}") : msg, code);
    }

    static AiReply Reply(string text, bool web, IEnumerable<WebSource?> sources) =>
        new(text, web, sources.OfType<WebSource>().DistinctBy(s => s.Url).Take(8).ToList());

    static WebSource? Source(JsonNode? title, JsonNode? url) =>
        Uri.TryCreate(url?.ToString(), UriKind.Absolute, out var u) && u.Scheme is ("http" or "https")
            ? new WebSource(string.IsNullOrWhiteSpace(title?.ToString()) ? u!.Host : title!.ToString(), u!.ToString()) : null;

    static string DataUrl(byte[] i) => "data:image/jpeg;base64," + Convert.ToBase64String(i);
    static AiException TooLong() => new(T("Odpowiedź AI została ucięta. Spróbuj ponownie albo wybierz inny model."));
    static AiException Blocked(string? why) => new(T("AI nie przygotowało odpowiedzi dla tych zdjęć") + (string.IsNullOrWhiteSpace(why) ? "." : $" ({why})."));

    public void Dispose() => http.Dispose();
}

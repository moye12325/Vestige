using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace VestigeAiLab;

internal sealed class LabError(string code) : Exception(code);
internal static class Wire
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false, RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true, MaxDepth = 12
    };
    public static string Json<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T Read<T>(string json) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(json, Options) ?? throw new LabError("json"); }
        catch (JsonException) { throw new LabError("json"); }
    }
}

// Only Features and controlled intent leave the process. Never give a provider a path or content hash.
internal record Feature(int Index, int Group, Metrics Stats);
internal record Request(string Style, int Count, Feature[] Photos);
internal record Choice(int Index, int Exposure, int Protect, int Saturation, int Smooth, string Frame, int Confidence, string Reason);
internal record Response(Choice[] Choices);
internal interface IProvider
{
    Task<Response> Decide(Request request, CancellationToken ct);
}

internal sealed class Rules : IProvider
{
    public Task<Response> Decide(Request request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        static double Score(Metrics m) => Math.Min(12, m.Edge) - .7*m.Noise - Math.Abs(m.Mean-120)/20 - 20*(m.Clipped+m.Dark);
        var photos = request.Photos.OrderByDescending(f => Score(f.Stats)).DistinctBy(f => f.Group).Take(request.Count);
        var choices = photos.Select(f => new Choice(f.Index, (int)Math.Clamp((120-f.Stats.Mean)*.45,-30,40),
            request.Style == "sunset" ? 50 : 25, 5, 15, "white", 55, "balance")).ToArray();
        return Task.FromResult(new Response(choices));
    }
}

internal sealed class Service(string vendor, string model, string variable, Func<string,string?> readKey,
    HttpMessageHandler? transport) : IProvider
{
    public const int MaxTokens = 4096;
    public static string Endpoint(string vendor) => vendor switch
    {
        "openai" => "https://api.openai.com/v1/responses",
        "anthropic" => "https://api.anthropic.com/v1/messages",
        _ => throw new LabError("provider")
    };

    public static void Check(string vendor, string model, string variable, string? endpoint)
    {
        var expected = Endpoint(vendor);
        if (endpoint != null && endpoint != expected) throw new LabError("endpoint");
        CheckNames(model, variable);
    }

    public static void CheckNames(string model, string variable)
    {
        if (!Regex.IsMatch(model, @"\A[a-zA-Z0-9._-]{1,96}\z") ||
            !Regex.IsMatch(variable, @"\A(?:VESTIGE_)?LAB_[A-Z0-9_]{1,64}\z")) throw new LabError("config");
    }

    public static string Prompt(Request batch) => """
        Curate photographs using only these measurements. Pick count distinct groups, one photo per group.
        Prefer detail, balanced exposure, low noise and scene diversity. Mean/edge/noise/redBlue are 8-bit units;
        dark/clipped/center are fractions (center=edge energy share). No face or semantic inference.
        Natural tones; sunset prioritizes highlight roll-off. Return ONLY JSON matching this shape:
        {"choices":[{"index":1,"exposure":0,"protect":30,"saturation":5,"smooth":10,"frame":"white","confidence":60,"reason":"balance"}]}
        All numbers integers. Use actual index. Exposure in 1/100 stops -60..60, protect 0..60,
        saturation -20..20, optional local smoothing strength 0..20 (only applied with user's manual region),
        frame white|dark|none, confidence 0..100, reason detail|exposure|balance|diversity. No prose.
        """ + "\n" + Wire.Json(batch);

    public async Task<Response> Decide(Request request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var key = readKey(variable);
        if (string.IsNullOrWhiteSpace(key) || key.Any(c => c < 33 || c > 126)) throw new LabError("key-unavailable");
        bool open = vendor == "openai";
        var prompt = Prompt(request);
        var body = open ? Wire.Json(new { model, input = prompt, store = false, max_output_tokens = MaxTokens })
            : Wire.Json(new { model, messages = new[] { new { role = "user", content = prompt } }, max_tokens = MaxTokens });
        using var message = new HttpRequestMessage(HttpMethod.Post, Endpoint(vendor));
        message.Content = new StringContent(body, Encoding.UTF8, "application/json");
        if (open) message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        else
        {
            message.Headers.Add("x-api-key", key);
            message.Headers.Add("anthropic-version", "2023-06-01");
        }
        using var http = new HttpClient(transport ?? new SocketsHttpHandler
        {
            UseProxy = false, AllowAutoRedirect = false, UseCookies = false, ActivityHeadersPropagator = null
        }) { Timeout = TimeSpan.FromSeconds(45), MaxResponseContentBufferSize = 128 * 1024 };
        try
        {
            using var reply = await http.SendAsync(message, ct);
            if (!reply.IsSuccessStatusCode) throw new LabError($"http-{(int)reply.StatusCode}");
            var bytes = await reply.Content.ReadAsByteArrayAsync(ct);
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16, AllowDuplicateProperties = false });
            var root = doc.RootElement;
            var content = open ? OpenText(root) : AnthropicText(root);
            return Wire.Read<Response>(content);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new LabError("timeout"); }
        catch (OperationCanceledException) { throw; }
        catch (LabError) { throw; }
        catch (HttpRequestException) { throw new LabError("network"); }
        catch (Exception) { throw new LabError("response"); }
    }

    private static string OpenText(JsonElement root)
    {
        if (root.GetProperty("status").GetString() != "completed") throw new LabError("incomplete");
        var message = root.GetProperty("output").EnumerateArray().Where(x => x.GetProperty("type").GetString() != "reasoning").Single();
        if (message.GetProperty("type").GetString() != "message") throw new LabError("response");
        return Text(message, "output_text");
    }

    private static string AnthropicText(JsonElement root)
    {
        if (root.GetProperty("stop_reason").GetString() != "end_turn") throw new LabError("incomplete");
        return Text(root, "text");
    }

    private static string Text(JsonElement message, string type)
    {
        var part = message.GetProperty("content").EnumerateArray().Single();
        if (part.GetProperty("type").GetString() != type) throw new LabError("response");
        return part.GetProperty("text").GetString() ?? throw new LabError("response");
    }
}

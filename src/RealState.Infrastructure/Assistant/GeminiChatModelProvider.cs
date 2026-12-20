using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using RealState.Application.Assistant;

namespace RealState.Infrastructure.Assistant;

/// <summary>
/// Google Gemini (Gemini Developer API, <c>generateContent</c> REST). Supports function calling and Google Search
/// grounding. Model parts come back to Gemini exactly as it sent them (<see cref="ChatPart.ProviderState"/>), which keeps
/// Gemini 3's thought signatures intact across the tool round-trips of one answer.
/// Docs: https://ai.google.dev/gemini-api/docs/function-calling · https://ai.google.dev/gemini-api/docs/google-search
/// Profile settings: "ThinkingLevel" (minimal / low / medium / high, Gemini 3) or "ThinkingBudget" (tokens, Gemini 2.5).
/// </summary>
public sealed class GeminiChatModelProvider : IChatModelProvider
{
    public const string ProviderName = "Gemini";
    public const string HttpClientName = "Gemini";
    private const string DefaultEndpoint = "https://generativelanguage.googleapis.com/v1beta";

    private readonly IHttpClientFactory _http;
    private readonly ILogger<GeminiChatModelProvider> _log;

    public GeminiChatModelProvider(IHttpClientFactory http, ILogger<GeminiChatModelProvider> log)
    {
        _http = http;
        _log = log;
    }

    public string Name => ProviderName;

    public async Task<ChatModelResponse> GenerateAsync(ChatModelProfile profile, ChatModelRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(profile.ApiKey))
            throw new ChatModelException(ChatModelErrorKind.NotConfigured,
                $"Gemini API key is missing (Assistant:Providers:Gemini:ApiKey, profile '{profile.Name}').");
        if (string.IsNullOrWhiteSpace(profile.Model))
            throw new ChatModelException(ChatModelErrorKind.NotConfigured, $"Profile '{profile.Name}' has no Model.");

        var body = BuildBody(profile, request);
        // A busy model (503 «high demand») usually answers on a second try.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await SendAsync(profile, body, ct);
            }
            catch (ChatModelException ex) when (ex.StatusCode is 500 or 503 && attempt < 3)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt * 1.5), ct);
            }
        }
    }

    private async Task<ChatModelResponse> SendAsync(ChatModelProfile profile, JsonObject body, CancellationToken ct)
    {
        var endpoint = (string.IsNullOrWhiteSpace(profile.Endpoint) ? DefaultEndpoint : profile.Endpoint).TrimEnd('/');
        var model = profile.Model.StartsWith("models/", StringComparison.Ordinal) ? profile.Model : "models/" + profile.Model;

        using var msg = new HttpRequestMessage(HttpMethod.Post, $"{endpoint}/{model}:generateContent")
        {
            Content = JsonContent.Create(body)
        };
        msg.Headers.Add("x-goog-api-key", profile.ApiKey!);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, profile.TimeoutSeconds)));

        HttpResponseMessage res;
        try
        {
            res = await _http.CreateClient(HttpClientName).SendAsync(msg, timeout.Token);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new ChatModelException(ChatModelErrorKind.Unavailable, "Gemini did not answer in time.", null, ex);
        }
        catch (HttpRequestException ex)
        {
            throw new ChatModelException(ChatModelErrorKind.Unavailable, "Gemini could not be reached.", null, ex);
        }

        using (res)
        {
            var text = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) throw Failure(res.StatusCode, text, profile);
            return Parse(text, profile);
        }
    }

    // ---- request ----

    private static JsonObject BuildBody(ChatModelProfile profile, ChatModelRequest request)
    {
        var body = new JsonObject();
        if (!string.IsNullOrWhiteSpace(request.SystemInstruction))
            body["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = request.SystemInstruction }) };

        var contents = new JsonArray();
        foreach (var m in request.Messages)
        {
            var parts = new JsonArray();
            foreach (var p in m.Parts)
            {
                var part = ToGeminiPart(p);
                if (part is not null) parts.Add(part);
            }
            if (parts.Count == 0) continue;
            contents.Add(new JsonObject { ["role"] = m.Role == ChatRole.Assistant ? "model" : "user", ["parts"] = parts });
        }
        body["contents"] = contents;

        var tools = new JsonArray();
        if (request.Tools.Count > 0)
        {
            var decls = new JsonArray();
            foreach (var t in request.Tools)
                decls.Add(new JsonObject
                {
                    ["name"] = t.Name,
                    ["description"] = t.Description,
                    ["parameters"] = JsonNode.Parse(t.Parameters.GetRawText())
                });
            tools.Add(new JsonObject { ["functionDeclarations"] = decls });
        }
        var webSearch = request.WebSearch && profile.WebSearch;
        if (webSearch) tools.Add(new JsonObject { ["google_search"] = new JsonObject() });
        if (tools.Count > 0) body["tools"] = tools;
        // Gemini 3 can mix Google Search with function calling when server-side tool calls are returned in the response.
        if (webSearch && request.Tools.Count > 0)
            body["toolConfig"] = new JsonObject { ["includeServerSideToolInvocations"] = true };

        var gen = new JsonObject();
        if (profile.Temperature is double temp) gen["temperature"] = temp;
        if (profile.MaxOutputTokens is int max) gen["maxOutputTokens"] = max;
        var thinking = new JsonObject();
        if (profile.Settings.TryGetValue("ThinkingLevel", out var level) && !string.IsNullOrWhiteSpace(level)) thinking["thinkingLevel"] = level;
        if (profile.Settings.TryGetValue("ThinkingBudget", out var budget) && int.TryParse(budget, out var b)) thinking["thinkingBudget"] = b;
        if (thinking.Count > 0) gen["thinkingConfig"] = thinking;
        if (gen.Count > 0) body["generationConfig"] = gen;
        return body;
    }

    private static JsonNode? ToGeminiPart(ChatPart p)
    {
        // A part Gemini produced goes back verbatim (signatures, server-side tool calls, anything we don't model).
        if (p.ProviderState is JsonElement raw) return JsonNode.Parse(raw.GetRawText());
        if (p.ToolResult is { } r)
        {
            // functionResponse.response must be an object.
            JsonNode? result = JsonNode.Parse(r.Result.GetRawText());
            var response = result as JsonObject ?? new JsonObject { ["result"] = result };
            var fr = new JsonObject { ["name"] = r.Name, ["response"] = response };
            if (!string.IsNullOrEmpty(r.CallId)) fr["id"] = r.CallId;
            return new JsonObject { ["functionResponse"] = fr };
        }
        if (p.ToolCall is { } c)
        {
            var fc = new JsonObject { ["name"] = c.Name, ["args"] = JsonNode.Parse(c.Arguments.GetRawText()) };
            if (!string.IsNullOrEmpty(c.Id)) fc["id"] = c.Id;
            return new JsonObject { ["functionCall"] = fc };
        }
        return p.Text is null ? null : new JsonObject { ["text"] = p.Text };
    }

    // ---- response ----

    private static ChatModelResponse Parse(string json, ChatModelProfile profile)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (!root.TryGetProperty("candidates", out var cands) || cands.GetArrayLength() == 0)
        {
            var reason = root.TryGetProperty("promptFeedback", out var fb) && fb.TryGetProperty("blockReason", out var br)
                ? br.GetString() : "no candidates";
            throw new ChatModelException(ChatModelErrorKind.Blocked, $"Gemini returned no answer ({reason}).");
        }

        var cand = cands[0];
        var parts = new List<ChatPart>();
        if (cand.TryGetProperty("content", out var content) && content.TryGetProperty("parts", out var ps))
        {
            foreach (var part in ps.EnumerateArray())
            {
                var state = part.Clone();
                var isThought = part.TryGetProperty("thought", out var th) && th.ValueKind == JsonValueKind.True;
                if (part.TryGetProperty("functionCall", out var fc))
                {
                    var id = fc.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                    var args = fc.TryGetProperty("args", out var a) ? a.Clone() : JsonDocument.Parse("{}").RootElement.Clone();
                    parts.Add(new ChatPart { ToolCall = new ChatToolCall(id, fc.GetProperty("name").GetString() ?? "", args), ProviderState = state });
                }
                else if (part.TryGetProperty("text", out var t) && !isThought)
                    parts.Add(new ChatPart { Text = t.GetString(), ProviderState = state });
                else
                    parts.Add(new ChatPart { ProviderState = state });   // thoughts, server-side tool calls …: echoed back only
            }
        }

        var finish = cand.TryGetProperty("finishReason", out var f) ? f.GetString() : null;
        if (parts.Count == 0 && finish is "SAFETY" or "PROHIBITED_CONTENT" or "BLOCKLIST" or "RECITATION")
            throw new ChatModelException(ChatModelErrorKind.Blocked, $"Gemini declined to answer ({finish}).");

        var sources = new List<ChatSource>();
        if (cand.TryGetProperty("groundingMetadata", out var gm) && gm.TryGetProperty("groundingChunks", out var chunks))
            foreach (var ch in chunks.EnumerateArray())
                if (ch.TryGetProperty("web", out var web) && web.TryGetProperty("uri", out var uri))
                {
                    var url = uri.GetString();
                    if (string.IsNullOrEmpty(url) || sources.Any(s => s.Url == url)) continue;
                    sources.Add(new ChatSource(web.TryGetProperty("title", out var ti) ? ti.GetString() ?? url : url, url));
                }

        ChatUsage? usage = null;
        if (root.TryGetProperty("usageMetadata", out var um))
            usage = new ChatUsage(
                um.TryGetProperty("promptTokenCount", out var pi) ? pi.GetInt32() : 0,
                (um.TryGetProperty("candidatesTokenCount", out var co) ? co.GetInt32() : 0)
                + (um.TryGetProperty("thoughtsTokenCount", out var tt) ? tt.GetInt32() : 0));

        return new ChatModelResponse
        {
            Message = new ChatMessage(ChatRole.Assistant, parts),
            Sources = sources,
            Usage = usage,
            FinishReason = finish,
            Model = root.TryGetProperty("modelVersion", out var mv) ? mv.GetString() ?? profile.Model : profile.Model
        };
    }

    private ChatModelException Failure(HttpStatusCode status, string body, ChatModelProfile profile)
    {
        string detail = body;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var m)) detail = m.GetString() ?? body;
        }
        catch (JsonException) { }
        if (detail.Length > 500) detail = detail[..500];

        _log.LogWarning("Gemini {Status} for profile {Profile} ({Model}): {Detail}", (int)status, profile.Name, profile.Model, detail);
        var kind = status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => ChatModelErrorKind.Unauthorized,
            HttpStatusCode.TooManyRequests => ChatModelErrorKind.RateLimited,
            HttpStatusCode.BadRequest or HttpStatusCode.NotFound => ChatModelErrorKind.BadRequest,
            _ => ChatModelErrorKind.Unavailable
        };
        return new ChatModelException(kind, $"Gemini {(int)status}: {detail}", (int)status);
    }
}

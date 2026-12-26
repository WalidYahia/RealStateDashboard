using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using RealState.Application.Assistant;

namespace RealState.Infrastructure.Assistant;

/// <summary>
/// Gemini speech generation (<c>generateContent</c> with <c>responseModalities: AUDIO</c> and a prebuilt voice).
/// Returns a WAV file; the API sends either WAV or raw 16-bit PCM (<c>audio/L16;rate=24000</c>), which is wrapped here.
/// Docs: https://ai.google.dev/gemini-api/docs/speech-generation
/// </summary>
public sealed class GeminiSpeechSynthesizer : ISpeechSynthesizer
{
    private const string Endpoint = "https://generativelanguage.googleapis.com/v1beta";
    private readonly IHttpClientFactory _http;
    private readonly ILogger<GeminiSpeechSynthesizer> _log;

    public GeminiSpeechSynthesizer(IHttpClientFactory http, ILogger<GeminiSpeechSynthesizer> log)
    {
        _http = http;
        _log = log;
    }

    public string Name => GeminiChatModelProvider.ProviderName;

    public async Task<SynthesizedSpeech> SynthesizeAsync(VoiceOptions voice, string model, string? apiKey, string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new ChatModelException(ChatModelErrorKind.NotConfigured, "Gemini API key is missing (Assistant:Providers:Gemini:ApiKey).");
        if (string.IsNullOrWhiteSpace(model))
            throw new ChatModelException(ChatModelErrorKind.NotConfigured, "Assistant:Voice:Model is not set.");

        var prompt = string.IsNullOrWhiteSpace(voice.Style) ? text : voice.Style.Trim() + "\n" + text;
        var body = new JsonObject
        {
            ["contents"] = new JsonArray(new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = prompt }) }),
            ["generationConfig"] = new JsonObject
            {
                ["responseModalities"] = new JsonArray("AUDIO"),
                ["speechConfig"] = new JsonObject
                {
                    ["voiceConfig"] = new JsonObject { ["prebuiltVoiceConfig"] = new JsonObject { ["voiceName"] = voice.VoiceName } }
                }
            }
        };

        // A busy model (503) usually answers on a second try.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await SendAsync(voice, model, apiKey, body, ct);
            }
            catch (ChatModelException ex) when (ex.StatusCode is 500 or 503 && attempt < 2)
            {
                await Task.Delay(TimeSpan.FromSeconds(1.5), ct);
            }
        }
    }

    private async Task<SynthesizedSpeech> SendAsync(VoiceOptions voice, string model, string apiKey, JsonObject body, CancellationToken ct)
    {
        var name = model.StartsWith("models/", StringComparison.Ordinal) ? model : "models/" + model;
        using var msg = new HttpRequestMessage(HttpMethod.Post, $"{Endpoint}/{name}:generateContent") { Content = JsonContent.Create(body) };
        msg.Headers.Add("x-goog-api-key", apiKey);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, voice.TimeoutSeconds)));

        HttpResponseMessage res;
        try
        {
            res = await _http.CreateClient(GeminiChatModelProvider.HttpClientName).SendAsync(msg, timeout.Token);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new ChatModelException(ChatModelErrorKind.Unavailable, "Gemini speech did not answer in time.", null, ex);
        }
        catch (HttpRequestException ex)
        {
            throw new ChatModelException(ChatModelErrorKind.Unavailable, "Gemini could not be reached.", null, ex);
        }

        using (res)
        {
            var json = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode)
            {
                var status = (int)res.StatusCode;
                _log.LogWarning("Gemini speech ({Model}) failed {Status}: {Body}", model, status, json.Length > 300 ? json[..300] : json);
                var kind = res.StatusCode switch
                {
                    HttpStatusCode.TooManyRequests => ChatModelErrorKind.RateLimited,
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => ChatModelErrorKind.Unauthorized,
                    HttpStatusCode.BadRequest => ChatModelErrorKind.BadRequest,
                    _ => ChatModelErrorKind.Unavailable,
                };
                // Out of quota: Gemini says how long until it resets (RetryInfo.retryDelay, e.g. "55770s" for the daily limit).
                TimeSpan? retry = Regex.Match(json, "\"retryDelay\"\\s*:\\s*\"(\\d+(?:\\.\\d+)?)s\"") is { Success: true } d
                    ? TimeSpan.FromSeconds(double.Parse(d.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)) : null;
                throw new ChatModelException(kind, $"Gemini speech failed ({status}).", status) { RetryAfter = retry };
            }

            using var doc = JsonDocument.Parse(json);
            foreach (var cand in Array(doc.RootElement, "candidates"))
            foreach (var part in cand.TryGetProperty("content", out var content) ? Array(content, "parts") : [])
            {
                if (!part.TryGetProperty("inlineData", out var data)) continue;
                var mime = data.TryGetProperty("mimeType", out var m) ? m.GetString() ?? "" : "";
                var bytes = Convert.FromBase64String(data.GetProperty("data").GetString() ?? "");
                if (bytes.Length == 0) continue;
                if (mime.Contains("wav", StringComparison.OrdinalIgnoreCase) || IsRiff(bytes)) return new(bytes, "audio/wav");
                var rate = Regex.Match(mime, @"rate=(\d+)") is { Success: true } r ? int.Parse(r.Groups[1].Value) : 24000;
                return new(Wav(bytes, rate), "audio/wav");
            }
            throw new ChatModelException(ChatModelErrorKind.Unavailable, "Gemini speech returned no audio.");
        }
    }

    private static IEnumerable<JsonElement> Array(JsonElement e, string name) =>
        e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];

    private static bool IsRiff(byte[] b) => b.Length > 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F';

    /// <summary>16-bit mono PCM → WAV.</summary>
    private static byte[] Wav(byte[] pcm, int rate)
    {
        using var ms = new MemoryStream(44 + pcm.Length);
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + pcm.Length); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(pcm.Length); w.Write(pcm);
        w.Flush();
        return ms.ToArray();
    }
}

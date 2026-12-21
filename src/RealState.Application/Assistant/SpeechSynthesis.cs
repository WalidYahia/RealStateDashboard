namespace RealState.Application.Assistant;

/// <summary>
/// The assistant's spoken voice, made on the server so every device hears the same male Arabic voice (phones and browsers
/// have different voices, many of them female or none at all). Section «Assistant:Voice».
/// </summary>
public sealed class VoiceOptions
{
    /// <summary>Off → clients fall back to the device's own text-to-speech.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Provider whose API key is used (Assistant:Providers:{Provider}:ApiKey).</summary>
    public string Provider { get; set; } = "Gemini";

    /// <summary>Speech model, e.g. gemini-3.8-flash-lite-tts.</summary>
    public string Model { get; set; } = "";

    /// <summary>Tried when <see cref="Model"/> is busy or out of quota.</summary>
    public string? FallbackModel { get; set; }

    /// <summary>Prebuilt voice name (Gemini: Charon, Orus, Fenrir … are male).</summary>
    public string VoiceName { get; set; } = "Charon";

    /// <summary>Reading instructions sent before the text. Best left empty: the speech model may read them aloud.</summary>
    public string? Style { get; set; }

    /// <summary>Longest text one request may carry (clients send an answer in parts).</summary>
    public int MaxChars { get; set; } = 900;

    public int TimeoutSeconds { get; set; } = 60;
}

/// <summary>Audio for one piece of text.</summary>
public sealed record SynthesizedSpeech(byte[] Audio, string ContentType);

/// <summary>Turns text into speech (one implementation per provider, picked by <see cref="VoiceOptions.Provider"/>).</summary>
public interface ISpeechSynthesizer
{
    string Name { get; }

    /// <exception cref="ChatModelException">Not configured, rate-limited or unavailable.</exception>
    Task<SynthesizedSpeech> SynthesizeAsync(VoiceOptions voice, string model, string? apiKey, string text, CancellationToken ct = default);
}

namespace RealState.Application.Assistant;

/// <summary>
/// The «Assistant» configuration section. Pick the model by naming a profile in <see cref="ActiveProfile"/>; add a
/// profile for any provider / model and switch to it without touching code:
/// <code>
/// "Assistant": {
///   "Enabled": true,
///   "ActiveProfile": "gemini-flash",
///   "Providers": { "Gemini": { "ApiKey": "" } },          // the key goes in appsettings.Secrets.json / an env var
///   "Profiles": {
///     "gemini-flash": { "Provider": "Gemini", "Model": "gemini-3.5-flash", "WebSearch": true },
///     "gemini-pro":   { "Provider": "Gemini", "Model": "gemini-3.1-pro-preview", "WebSearch": true }
///   }
/// }
/// </code>
/// </summary>
public sealed class AssistantOptions
{
    public const string Section = "Assistant";

    public bool Enabled { get; set; } = true;

    /// <summary>The profile that answers (a key of <see cref="Profiles"/>).</summary>
    public string ActiveProfile { get; set; } = "";

    /// <summary>Settings shared by every profile of a provider (API key, endpoint), by provider name.</summary>
    public Dictionary<string, ChatProviderSettings> Providers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A profile to answer with when the active one is busy or out of quota (optional).</summary>
    public string? FallbackProfile { get; set; }

    /// <summary>The profile that prepares a reply for reading aloud (adds full tashkeel, spells out numbers). Empty = the active
    /// profile. A fast, cheap model is enough.</summary>
    public string? SpeechProfile { get; set; }

    /// <summary>The server voice for spoken replies (male Arabic, the same on every device).</summary>
    public VoiceOptions Voice { get; set; } = new();

    public Dictionary<string, ChatModelProfile> Profiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Most tool round-trips in one answer (guards against a model looping on tools).</summary>
    public int MaxToolRounds { get; set; } = 6;

    /// <summary>Most earlier messages of the conversation sent to the model (oldest are dropped).</summary>
    public int MaxHistoryMessages { get; set; } = 20;

    /// <summary>Longest user message accepted, in characters.</summary>
    public int MaxMessageLength { get; set; } = 4000;
}

public sealed class ChatProviderSettings
{
    public string? ApiKey { get; set; }
    /// <summary>Base URL override (proxy / regional endpoint). Empty = the provider's default.</summary>
    public string? Endpoint { get; set; }
}

/// <summary>A named model setup: which provider, which model, and how it is called.</summary>
public sealed class ChatModelProfile
{
    /// <summary>Filled from the profile's key when loaded.</summary>
    public string Name { get; set; } = "";
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
    /// <summary>Overrides the provider's key for this profile only (e.g. a separate billing project).</summary>
    public string? ApiKey { get; set; }
    public string? Endpoint { get; set; }
    public double? Temperature { get; set; }
    public int? MaxOutputTokens { get; set; }
    /// <summary>Allow the model to search the web (Google Search grounding for Gemini).</summary>
    public bool WebSearch { get; set; }
    /// <summary>Provider-specific extras (e.g. Gemini "ThinkingLevel": "low"). Unknown keys are ignored.</summary>
    public Dictionary<string, string> Settings { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int TimeoutSeconds { get; set; } = 60;
}

/// <summary>Resolves the active profile and the provider that serves it.</summary>
public interface IChatModelRouter
{
    /// <summary>The configured profile (the active one when <paramref name="profileName"/> is null), with the provider's
    /// shared settings (key / endpoint) filled in where the profile leaves them empty.</summary>
    ChatModelProfile Profile(string? profileName = null);

    IChatModelProvider ProviderFor(ChatModelProfile profile);
}

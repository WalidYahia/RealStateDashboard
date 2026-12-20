using Microsoft.Extensions.Options;

namespace RealState.Application.Assistant;

/// <summary>
/// Maps a profile name to its settings and its <see cref="IChatModelProvider"/>. Reads the options on every call
/// (<see cref="IOptionsMonitor{T}"/>), so editing the active profile in appsettings switches the model without a restart.
/// </summary>
public sealed class ChatModelRouter : IChatModelRouter
{
    private readonly IOptionsMonitor<AssistantOptions> _options;
    private readonly IEnumerable<IChatModelProvider> _providers;

    public ChatModelRouter(IOptionsMonitor<AssistantOptions> options, IEnumerable<IChatModelProvider> providers)
    {
        _options = options;
        _providers = providers;
    }

    public ChatModelProfile Profile(string? profileName = null)
    {
        var o = _options.CurrentValue;
        var name = string.IsNullOrWhiteSpace(profileName) ? o.ActiveProfile : profileName;
        if (string.IsNullOrWhiteSpace(name) || !o.Profiles.TryGetValue(name, out var p))
            throw new ChatModelException(ChatModelErrorKind.NotConfigured, $"Assistant profile '{name}' is not configured (Assistant:Profiles).");

        o.Providers.TryGetValue(p.Provider, out var shared);
        return new ChatModelProfile
        {
            Name = name,
            Provider = p.Provider,
            Model = p.Model,
            ApiKey = string.IsNullOrWhiteSpace(p.ApiKey) ? shared?.ApiKey : p.ApiKey,
            Endpoint = string.IsNullOrWhiteSpace(p.Endpoint) ? shared?.Endpoint : p.Endpoint,
            Temperature = p.Temperature,
            MaxOutputTokens = p.MaxOutputTokens,
            WebSearch = p.WebSearch,
            Settings = new Dictionary<string, string>(p.Settings, StringComparer.OrdinalIgnoreCase),
            TimeoutSeconds = p.TimeoutSeconds
        };
    }

    public IChatModelProvider ProviderFor(ChatModelProfile profile) =>
        _providers.FirstOrDefault(x => string.Equals(x.Name, profile.Provider, StringComparison.OrdinalIgnoreCase))
        ?? throw new ChatModelException(ChatModelErrorKind.NotConfigured,
            $"No chat provider named '{profile.Provider}' is registered (profile '{profile.Name}').");
}

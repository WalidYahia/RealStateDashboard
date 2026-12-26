using System.Text.Json;

namespace RealState.Application.Assistant;

// Provider-agnostic chat model contract. The assistant talks to these types only; each provider (Gemini today; Claude,
// OpenAI … later) maps them to its own wire format. Which provider and model answer is chosen by a configured profile
// (AssistantOptions.Profiles), so switching models is a configuration change, never a code change.

public enum ChatRole { User, Assistant }

/// <summary>
/// One piece of a message: text, a tool call the model asked for, or the result of one. <see cref="ProviderState"/> is
/// opaque data a provider must get back unchanged on the next round of the same turn (e.g. Gemini's thought signature);
/// other providers ignore it.
/// </summary>
public sealed record ChatPart
{
    public string? Text { get; init; }
    public ChatToolCall? ToolCall { get; init; }
    public ChatToolResult? ToolResult { get; init; }
    public JsonElement? ProviderState { get; init; }

    public static ChatPart FromText(string text) => new() { Text = text };
}

/// <summary>A function the model wants run. <see cref="Id"/> is the provider's call id (may be null).</summary>
public sealed record ChatToolCall(string? Id, string Name, JsonElement Arguments);

/// <summary>The outcome of a tool call, sent back to the model as JSON.</summary>
public sealed record ChatToolResult(string? CallId, string Name, JsonElement Result);

public sealed record ChatMessage(ChatRole Role, IReadOnlyList<ChatPart> Parts)
{
    public static ChatMessage User(string text) => new(ChatRole.User, new[] { ChatPart.FromText(text) });
    public static ChatMessage Assistant(string text) => new(ChatRole.Assistant, new[] { ChatPart.FromText(text) });
    public string Text => string.Concat(Parts.Where(p => p.Text is not null).Select(p => p.Text));
}

/// <summary>A tool the model may call. <see cref="Parameters"/> is a JSON Schema object (OpenAPI subset).</summary>
public sealed record ChatToolDefinition(string Name, string Description, JsonElement Parameters);

public sealed record ChatModelRequest
{
    public string? SystemInstruction { get; init; }
    public required IReadOnlyList<ChatMessage> Messages { get; init; }
    public IReadOnlyList<ChatToolDefinition> Tools { get; init; } = Array.Empty<ChatToolDefinition>();
    /// <summary>Let the model search the web itself (Google Search grounding, or the provider's equivalent), when the
    /// profile allows it and the provider supports it.</summary>
    public bool WebSearch { get; init; }
}

/// <summary>A web page the answer drew on (web search grounding).</summary>
public sealed record ChatSource(string Title, string Url);

public sealed record ChatUsage(int InputTokens, int OutputTokens);

public sealed record ChatModelResponse
{
    /// <summary>The model's turn: text and / or tool calls (to be answered with tool results in a follow-up request).</summary>
    public required ChatMessage Message { get; init; }
    public IReadOnlyList<ChatSource> Sources { get; init; } = Array.Empty<ChatSource>();
    public ChatUsage? Usage { get; init; }
    public string? FinishReason { get; init; }
    public string Model { get; init; } = "";

    public IReadOnlyList<ChatToolCall> ToolCalls =>
        Message.Parts.Where(p => p.ToolCall is not null).Select(p => p.ToolCall!).ToList();
}

/// <summary>A provider error worth showing as a friendly message (quota, bad key, model gone, blocked content…).</summary>
public sealed class ChatModelException : Exception
{
    public ChatModelErrorKind Kind { get; }
    public int? StatusCode { get; }
    /// <summary>Rate limited: how long the provider says to wait (its RetryInfo), when it says.</summary>
    public TimeSpan? RetryAfter { get; init; }
    public ChatModelException(ChatModelErrorKind kind, string message, int? statusCode = null, Exception? inner = null)
        : base(message, inner) { Kind = kind; StatusCode = statusCode; }
}

public enum ChatModelErrorKind { NotConfigured, Unauthorized, RateLimited, BadRequest, Blocked, Unavailable }

/// <summary>
/// A chat model provider (Gemini, Claude, OpenAI …). Implementations are stateless; every call carries the profile, so one
/// provider serves any number of profiles / models.
/// </summary>
public interface IChatModelProvider
{
    /// <summary>The name profiles refer to in <see cref="ChatModelProfile.Provider"/> (case-insensitive), e.g. "Gemini".</summary>
    string Name { get; }

    Task<ChatModelResponse> GenerateAsync(ChatModelProfile profile, ChatModelRequest request, CancellationToken ct = default);
}

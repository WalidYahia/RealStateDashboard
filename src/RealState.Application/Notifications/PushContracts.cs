namespace RealState.Application.Notifications;

/// <summary>One push to one device (<see cref="SessionId"/> = the MobileSession that owns the token).</summary>
/// <param name="AppDrawsAndroid">The Android app (1.6.0+) shows the notification itself, with the coloured logo as its large
/// icon: send it data-only (title / body in Data). Older apps get a normal notification message, which the system draws.</param>
public sealed record PushEnvelope(Guid SessionId, string Token, string Title, string Body, IReadOnlyDictionary<string, string> Data,
    bool AppDrawsAndroid = false);

/// <summary>Hands pushes to the background sender (in-memory; a push lost on an app restart is acceptable —
/// the in-app notification row is already saved).</summary>
public interface IPushQueue
{
    void Enqueue(PushEnvelope push);
}

public enum PushResult
{
    Sent,
    /// <summary>The token is dead (app uninstalled / token rotated) — the sender clears it from the session.</summary>
    InvalidToken,
    Failed,
    /// <summary>Push isn't configured on this server (no Firebase credentials).</summary>
    Disabled
}

/// <summary>Delivers a push through the provider (Firebase Cloud Messaging).</summary>
public interface IPushSender
{
    Task<PushResult> SendAsync(PushEnvelope push, CancellationToken ct);
}

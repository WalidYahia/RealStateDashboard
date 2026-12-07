using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RealState.Application.Notifications;
using RealState.Infrastructure.Persistence;

namespace RealState.Infrastructure.Services.Push;

/// <summary>In-memory push queue (singleton) drained by <see cref="PushDispatcher"/>.</summary>
public sealed class PushQueue : IPushQueue
{
    private readonly Channel<PushEnvelope> _channel = Channel.CreateUnbounded<PushEnvelope>(
        new UnboundedChannelOptions { SingleReader = true });

    public ChannelReader<PushEnvelope> Reader => _channel.Reader;

    public void Enqueue(PushEnvelope push) => _channel.Writer.TryWrite(push);
}

/// <summary>
/// Sends queued pushes one by one. A token FCM reports as dead is removed from its mobile session so it isn't
/// tried again; any other failure is logged and dropped (the in-app notification is already saved).
/// </summary>
public sealed class PushDispatcher : BackgroundService
{
    private readonly PushQueue _queue;
    private readonly IPushSender _sender;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PushDispatcher> _logger;

    public PushDispatcher(PushQueue queue, IPushSender sender, IServiceScopeFactory scopes, ILogger<PushDispatcher> logger)
    {
        _queue = queue;
        _sender = sender;
        _scopes = scopes;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Wait for the next push without a cancellable read: when the app stops, the token completes the wait quietly
        // instead of throwing OperationCanceledException (which the debugger reports as "user-unhandled").
        var stopped = Task.Delay(Timeout.Infinite, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
        while (!stoppingToken.IsCancellationRequested)
        {
            var ready = _queue.Reader.WaitToReadAsync().AsTask();
            if (await Task.WhenAny(ready, stopped) == stopped || !await ready) return;
            while (!stoppingToken.IsCancellationRequested && _queue.Reader.TryRead(out var push))
            {
                try
                {
                    var result = await _sender.SendAsync(push, stoppingToken);
                    if (result == PushResult.InvalidToken) await ClearTokenAsync(push, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Push to session {SessionId} failed.", push.SessionId);
                }
            }
        }
    }

    private async Task ClearTokenAsync(PushEnvelope push, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        // No user / tenant in a background scope: address the row directly.
        await db.MobileSessions.IgnoreQueryFilters()
            .Where(s => s.Id == push.SessionId && s.PushToken == push.Token)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.PushToken, (string?)null), ct);
        _logger.LogInformation("Removed a dead push token from mobile session {SessionId}.", push.SessionId);
    }
}

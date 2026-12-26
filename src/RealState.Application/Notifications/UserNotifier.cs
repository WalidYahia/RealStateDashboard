using Microsoft.EntityFrameworkCore;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;

namespace RealState.Application.Notifications;

/// <summary>What to tell the recipients: saved as an in-app <see cref="Notification"/> and sent as a push.</summary>
/// <param name="Kind">One of <see cref="NotificationKinds"/> — the push payload's <c>type</c>.</param>
/// <param name="RefId">The record it is about (task Id, …) — the push payload's <c>refId</c>.</param>
/// <param name="Data">Extra string pairs for the push payload (e.g. <c>taskNumber</c>).</param>
public sealed record NotificationDraft(
    string Kind, string Title, string Body, Guid? RefId = null,
    NotificationLevel Level = NotificationLevel.Info,
    IReadOnlyDictionary<string, string>? Data = null);

public interface IUserNotifier
{
    /// <summary>
    /// Saves one in-app notification per recipient (duplicates / nulls dropped) and queues a push to each of their
    /// signed-in mobile devices. Pushes go out in the background — this never waits on (or fails because of) FCM.
    /// Call it after the business change itself was saved.
    /// </summary>
    Task NotifyAsync(IEnumerable<Guid?> userIds, NotificationDraft draft, CancellationToken ct = default);
}

public sealed class UserNotifier : IUserNotifier
{
    private readonly IApplicationDbContext _db;
    private readonly IDateTimeProvider _clock;
    private readonly IPushQueue _queue;

    public UserNotifier(IApplicationDbContext db, IDateTimeProvider clock, IPushQueue queue)
    {
        _db = db;
        _clock = clock;
        _queue = queue;
    }

    public async Task NotifyAsync(IEnumerable<Guid?> userIds, NotificationDraft draft, CancellationToken ct = default)
    {
        var ids = userIds.Where(u => u.HasValue).Select(u => u!.Value).Distinct().ToList();
        if (ids.Count == 0) return;

        var now = _clock.Now;
        var rows = ids.Select(uid => new Notification
        {
            UserId = uid, Kind = draft.Kind, RefId = draft.RefId, Title = draft.Title, Message = draft.Body,
            Level = draft.Level, Timestamp = now
        }).ToList();
        _db.Notifications.AddRange(rows);
        await _db.SaveChangesAsync(ct);

        var sessions = await _db.MobileSessions.AsNoTracking()
            .Where(s => ids.Contains(s.UserId) && s.RevokedAt == null && s.PushToken != null && s.RefreshExpiresAt > now)
            .Select(s => new { s.Id, s.UserId, s.PushToken, s.Platform, s.AppVersion })
            .ToListAsync(ct);
        var byUser = rows.ToDictionary(r => r.UserId!.Value, r => r.Id);
        foreach (var s in sessions)
        {
            var data = new Dictionary<string, string>(draft.Data ?? new Dictionary<string, string>())
            {
                ["type"] = draft.Kind,
                ["notificationId"] = byUser[s.UserId].ToString()
            };
            if (draft.RefId is Guid refId) data["refId"] = refId.ToString();
            _queue.Enqueue(new PushEnvelope(s.Id, s.PushToken!, draft.Title, draft.Body, data,
                AppDrawsAndroid: s.Platform == MobilePlatform.Android && AppDrawsNotifications(s.AppVersion)));
        }
    }

    /// <summary>Android app versions that draw pushes themselves (coloured logo as the large icon): 1.6.0 and later.</summary>
    private static readonly Version AppDrawsSince = new(1, 6, 0);

    private static bool AppDrawsNotifications(string? appVersion)
        => Version.TryParse((appVersion ?? "").Split('+', ' ')[0], out var v) && v >= AppDrawsSince;
}

using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Interfaces;
using RealState.Web.Filters;

namespace RealState.Web.Api.Mobile;

public sealed record NotificationDto(
    Guid Id, string? Kind, Guid? RefId, string Title, string? Message, string Level, bool IsRead, DateTimeOffset CreatedAt);
public sealed record NotificationPage(IReadOnlyList<NotificationDto> Items, int Page, int PageSize, int Total, int Unread);

/// <summary>The user's in-app notifications (every push is also saved here, so nothing is lost when a push isn't delivered).</summary>
[Route("api/mobile/notifications")]
[SkipActivityLog]
public sealed class MobileNotificationsController : MobileApiController
{
    private readonly IApplicationDbContext _db;
    public MobileNotificationsController(IApplicationDbContext db) => _db = db;

    private Guid Me => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    /// <summary>GET /api/mobile/notifications?page=1&amp;pageSize=20&amp;unreadOnly=false — newest first.</summary>
    [HttpGet]
    public async Task<ActionResult<NotificationPage>> List(int page = 1, int pageSize = 20, bool unreadOnly = false, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var me = Me;
        var mine = _db.Notifications.AsNoTracking().Where(n => n.UserId == me);
        var unread = await mine.CountAsync(n => !n.IsRead, ct);
        var q = unreadOnly ? mine.Where(n => !n.IsRead) : mine;
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(n => n.Timestamp).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var items = rows.Select(n => new NotificationDto(n.Id, n.Kind, n.RefId, n.Title, n.Message,
            n.Level.ToString().ToLowerInvariant(), n.IsRead, At(n.Timestamp))).ToList();
        return new NotificationPage(items, page, pageSize, total, unread);
    }

    /// <summary>GET /api/mobile/notifications/unread-count — for the app badge.</summary>
    [HttpGet("unread-count")]
    public async Task<IActionResult> UnreadCount(CancellationToken ct)
    {
        var me = Me;
        return Ok(new { unread = await _db.Notifications.CountAsync(n => n.UserId == me && !n.IsRead, ct) });
    }

    /// <summary>POST /api/mobile/notifications/{id}/read</summary>
    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken ct)
    {
        var me = Me;
        var n = await _db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == me, ct);
        if (n is null) return Error(404, "not_found", "الإشعار غير موجود.");
        if (!n.IsRead) { n.IsRead = true; await _db.SaveChangesAsync(ct); }
        return NoContent();
    }

    /// <summary>POST /api/mobile/notifications/read-all</summary>
    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
    {
        var me = Me;
        foreach (var n in await _db.Notifications.Where(x => x.UserId == me && !x.IsRead).ToListAsync(ct)) n.IsRead = true;
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }
}

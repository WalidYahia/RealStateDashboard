using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Infrastructure.Persistence;
using RealState.Web.Areas.Admin.Models;

namespace RealState.Web.Areas.Admin.Controllers;

/// <summary>
/// سجل الإشعارات: the in-app notifications (every push is saved here too) with summary cards, filters and sorting.
/// Everyone sees his own; <see cref="PermissionNames.NotificationsViewAll"/> sees every user's of the company.
/// </summary>
[Area("Admin")]
[Authorize]
public class NotificationsController : Controller
{
    private const int MaxRows = 1000;

    private readonly ApplicationDbContext _db;   // concrete: needs the Identity users
    private readonly ICurrentUserService _currentUser;

    public NotificationsController(ApplicationDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    private bool SeesAll => User.Can(PermissionNames.NotificationsViewAll);

    public async Task<IActionResult> Index(DateTime? from, DateTime? to, Guid? userId, string? category, string? kind,
        NotificationLevel? level, string? read, string? q, CancellationToken ct)
    {
        (from, to) = DateFilterDefaults.TodayIfFresh(Request, from, to);
        return View(await BuildAsync(from, to, userId, category, kind, level, read, q, ct));
    }

    [HttpGet]
    public async Task<IActionResult> PrintList(DateTime? from, DateTime? to, Guid? userId, string? category, string? kind,
        NotificationLevel? level, string? read, string? q, CancellationToken ct)
        => View("PrintList", await BuildAsync(from, to, userId, category, kind, level, read, q, ct));

    [HttpGet]
    public async Task<IActionResult> Excel(DateTime? from, DateTime? to, Guid? userId, string? category, string? kind,
        NotificationLevel? level, string? read, string? q, CancellationToken ct)
    {
        var vm = await BuildAsync(from, to, userId, category, kind, level, read, q, ct);
        var headers = new List<string> { "التاريخ/الوقت" };
        if (vm.SeesAll) headers.Add("المستلم");
        headers.AddRange(new[] { "من", "التصنيف", "النوع", "العنوان", "الرسالة", "الأهمية", "الحالة" });
        var data = vm.Rows.Select(r =>
        {
            var cells = new List<object?> { r.At.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) };
            if (vm.SeesAll) cells.Add(r.Recipient);
            cells.AddRange(new object?[]
            {
                r.Sender, NotificationLabels.CategoryAr(r.Category), r.KindText + (r.RequestType is null ? "" : $" ({r.RequestType})"),
                r.Title, r.Message, NotificationLabels.LevelAr(r.Level), r.IsRead ? "مقروء" : "غير مقروء"
            });
            return (IReadOnlyList<object?>)cells;
        });
        return RealState.Web.Common.Xlsx.File($"سجل الإشعارات {ClientTime.Now:yyyy-MM-dd}.xlsx", "الإشعارات", headers, data);
    }

    /// <summary>Opens what the notification is about (marks it read when it is mine).</summary>
    [HttpGet]
    public async Task<IActionResult> Open(Guid id, CancellationToken ct)
    {
        var n = await Visible().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (n is null) return NotFound();
        if (n.UserId == _currentUser.UserId && !n.IsRead)
        {
            n.IsRead = true;
            await _db.SaveChangesAsync(ct);
        }

        var target = await TargetAsync(n.Kind, n.RefId, ct);
        if (target is not null) return Redirect(target);
        TempData["StatusMessage"] = "العنصر المرتبط بهذا الإشعار لم يعد موجودًا (ربما حُذف).";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkRead(Guid id, string? returnUrl, CancellationToken ct)
    {
        var me = _currentUser.UserId;
        var n = await _db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == me, ct);
        if (n is not null && !n.IsRead)
        {
            n.IsRead = true;
            await _db.SaveChangesAsync(ct);
        }
        return Back(returnUrl);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkAllRead(string? returnUrl, CancellationToken ct)
    {
        var me = _currentUser.UserId;
        var rows = await _db.Notifications.Where(x => x.UserId == me && !x.IsRead).ToListAsync(ct);
        foreach (var n in rows) n.IsRead = true;
        if (rows.Count > 0) await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = rows.Count > 0 ? $"تم تعليم {rows.Count} إشعار كمقروء." : "لا توجد إشعارات غير مقروءة.";
        return Back(returnUrl);
    }

    // ---------------------------------------------------------------------------------------------------------

    private IActionResult Back(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl) : RedirectToAction(nameof(Index));

    private IQueryable<Notification> Visible()
    {
        var me = _currentUser.UserId;
        return SeesAll ? _db.Notifications : _db.Notifications.Where(n => n.UserId == me);
    }

    private async Task<NotificationLogVm> BuildAsync(DateTime? from, DateTime? to, Guid? userId, string? category, string? kind,
        NotificationLevel? level, string? read, string? q, CancellationToken ct)
    {
        var me = _currentUser.UserId;
        var seesAll = SeesAll;
        if (!seesAll) userId = null;

        // The period + recipient: what the summary cards count.
        var scope = Visible().AsNoTracking();
        var (fromAt, toAt) = ClientTime.DayRange(from, to);
        if (fromAt.HasValue) scope = scope.Where(n => n.Timestamp >= fromAt.Value);
        if (toAt.HasValue) scope = scope.Where(n => n.Timestamp < toAt.Value);
        if (userId is Guid uid && uid != Guid.Empty) scope = scope.Where(n => n.UserId == uid);

        var todayStart = ClientTime.Today;
        var stats = await scope.GroupBy(_ => 1).Select(g => new
        {
            Total = g.Count(),
            Unread = g.Count(n => !n.IsRead),
            Tasks = g.Count(n => n.Kind != null && n.Kind.StartsWith("task.")),
            Requests = g.Count(n => n.Kind != null && n.Kind.StartsWith("hr_request.")),
            Urgent = g.Count(n => n.Level == NotificationLevel.Urgent),
            Today = g.Count(n => n.Timestamp >= todayStart),
        }).FirstOrDefaultAsync(ct);

        var byKind = await scope.GroupBy(n => n.Kind)
            .Select(g => new { Kind = g.Key, Total = g.Count(), Unread = g.Count(n => !n.IsRead) }).ToListAsync(ct);
        var byUserRaw = seesAll
            ? await scope.GroupBy(n => n.UserId)
                .Select(g => new { UserId = g.Key, Total = g.Count(), Unread = g.Count(n => !n.IsRead) }).ToListAsync(ct)
            : new();

        // The list: narrowed further by the other filters.
        var list = scope;
        if (category == NotificationLabels.CatTasks) list = list.Where(n => n.Kind != null && n.Kind.StartsWith("task."));
        else if (category == NotificationLabels.CatRequests) list = list.Where(n => n.Kind != null && n.Kind.StartsWith("hr_request."));
        else if (category == NotificationLabels.CatOther)
            list = list.Where(n => n.Kind == null || (!n.Kind.StartsWith("task.") && !n.Kind.StartsWith("hr_request.")));
        if (!string.IsNullOrWhiteSpace(kind)) list = list.Where(n => n.Kind == kind);
        if (level is NotificationLevel lv) list = list.Where(n => n.Level == lv);
        if (read == "unread") list = list.Where(n => !n.IsRead);
        else if (read == "read") list = list.Where(n => n.IsRead);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            list = list.Where(n => n.Title.Contains(term) || (n.Message != null && n.Message.Contains(term)));
        }

        var raw = await list.OrderByDescending(n => n.Timestamp).Take(MaxRows + 1).ToListAsync(ct);
        var truncated = raw.Count > MaxRows;
        if (truncated) raw.RemoveAt(raw.Count - 1);

        // Names: recipients (by id) and senders (CreatedBy holds the user name).
        var userIds = raw.Where(n => n.UserId != null).Select(n => n.UserId!.Value)
            .Concat(byUserRaw.Where(u => u.UserId != null).Select(u => u.UserId!.Value)).Distinct().ToList();
        var senderNames = raw.Select(n => n.CreatedBy).Where(s => !string.IsNullOrEmpty(s)).Distinct().ToList();
        var users = await _db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id) || senderNames.Contains(u.UserName!))
            .Select(u => new { u.Id, u.UserName, u.FullName }).ToListAsync(ct);
        string NameOf(Guid? id) => id is Guid g ? users.FirstOrDefault(u => u.Id == g)?.FullName ?? "—" : "—";
        string SenderOf(string? userName) =>
            string.IsNullOrEmpty(userName) || userName == "system" ? "النظام"
            : users.FirstOrDefault(u => string.Equals(u.UserName, userName, StringComparison.OrdinalIgnoreCase)) is { } u
                ? (string.IsNullOrWhiteSpace(u.FullName) ? userName : u.FullName) : userName;

        // Which request each employee-request notification is about (إجازة / إذن / مأمورية).
        var reqIds = raw.Where(n => NotificationLabels.Category(n.Kind) == NotificationLabels.CatRequests && n.RefId != null)
            .Select(n => n.RefId!.Value).Distinct().ToList();
        var reqType = new Dictionary<Guid, string>();
        if (reqIds.Count > 0)
        {
            foreach (var id in await _db.Vacations.Where(x => reqIds.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct)) reqType[id] = "إجازة";
            foreach (var id in await _db.LeaveRequests.Where(x => reqIds.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct)) reqType[id] = "إذن";
            foreach (var id in await _db.Missions.Where(x => reqIds.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct)) reqType[id] = "مأمورية";
        }
        var taskIds = raw.Where(n => NotificationLabels.Category(n.Kind) == NotificationLabels.CatTasks && n.RefId != null)
            .Select(n => n.RefId!.Value).Distinct().ToList();
        var liveTasks = taskIds.Count == 0 ? new HashSet<Guid>()
            : (await _db.WorkTasks.Where(t => taskIds.Contains(t.Id)).Select(t => t.Id).ToListAsync(ct)).ToHashSet();

        var rows = raw.Select(n =>
        {
            var cat = NotificationLabels.Category(n.Kind);
            string? rt = n.RefId is Guid r && reqType.TryGetValue(r, out var t) ? t : null;
            return new NotificationLogRow
            {
                Id = n.Id, At = n.Timestamp, UserId = n.UserId, Recipient = NameOf(n.UserId), Sender = SenderOf(n.CreatedBy),
                Kind = n.Kind, Category = cat, KindText = NotificationLabels.KindAr(n.Kind), RequestType = rt,
                Title = n.Title, Message = n.Message, Level = n.Level, IsRead = n.IsRead, IsMine = n.UserId == me,
                CanOpen = n.RefId is Guid rid && (cat == NotificationLabels.CatTasks ? liveTasks.Contains(rid) : rt is not null),
            };
        }).ToList();

        var vm = new NotificationLogVm
        {
            Rows = rows, Truncated = truncated, SeesAll = seesAll,
            From = from, To = to, UserId = userId, Category = category, Kind = kind, Level = level, Read = read, Q = q,
            Total = stats?.Total ?? 0, Unread = stats?.Unread ?? 0, Tasks = stats?.Tasks ?? 0, Requests = stats?.Requests ?? 0,
            Urgent = stats?.Urgent ?? 0, Today = stats?.Today ?? 0,
            Recipients = byUserRaw.Count(u => u.UserId != null),
            MyUnread = await _db.Notifications.CountAsync(n => n.UserId == me && !n.IsRead, ct),
            ByKind = byKind.Select(k => new NotificationCount(NotificationLabels.KindAr(k.Kind), k.Total, k.Unread))
                .OrderByDescending(k => k.Total).ToList(),
            ByUser = byUserRaw.Select(u => new NotificationCount(NameOf(u.UserId), u.Total, u.Unread))
                .OrderByDescending(u => u.Total).Take(10).ToList(),
        };

        if (seesAll)
        {
            vm.Users = (await _db.Users.AsNoTracking().Where(u => u.TenantId == _currentUser.TenantId)
                    .Select(u => new { u.Id, u.FullName, u.UserName }).ToListAsync(ct))
                .OrderBy(u => u.FullName)
                .Select(u => new SelectListItem(string.IsNullOrWhiteSpace(u.FullName) ? u.UserName : u.FullName, u.Id.ToString(), u.Id == userId))
                .ToList();
        }
        return vm;
    }

    /// <summary>The page of the record a notification is about, or null when it no longer exists.</summary>
    private async Task<string?> TargetAsync(string? kind, Guid? refId, CancellationToken ct)
    {
        if (refId is not Guid id) return null;
        switch (NotificationLabels.Category(kind))
        {
            case NotificationLabels.CatTasks:
                return await _db.WorkTasks.AnyAsync(t => t.Id == id, ct)
                    ? Url.Action("Details", "Tasks", new { area = "Tasks", id }) : null;
            case NotificationLabels.CatRequests:
                // The request list filtered on its employee (every date), where its log / accept / refuse live.
                var v = await _db.Vacations.Where(x => x.Id == id).Select(x => (Guid?)x.EmployeeId).FirstOrDefaultAsync(ct);
                if (v is Guid ve) return await RequestListAsync("Vacations", ve, ct);
                var l = await _db.LeaveRequests.Where(x => x.Id == id).Select(x => (Guid?)x.EmployeeId).FirstOrDefaultAsync(ct);
                if (l is Guid le) return await RequestListAsync("LeaveRequests", le, ct);
                var m = await _db.Missions.Where(x => x.Id == id).Select(x => (Guid?)x.EmployeeId).FirstOrDefaultAsync(ct);
                if (m is Guid me) return await RequestListAsync("Missions", me, ct);
                return null;
            default:
                return null;
        }
    }

    private async Task<string?> RequestListAsync(string controller, Guid employeeId, CancellationToken ct)
    {
        var name = await _db.Employees.Where(e => e.Id == employeeId).Select(e => e.FullName).FirstOrDefaultAsync(ct);
        return Url.Action("Index", controller, new { area = "Hr", q = name });
    }
}

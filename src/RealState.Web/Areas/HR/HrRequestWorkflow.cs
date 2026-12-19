using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Application.Notifications;
using RealState.Infrastructure.Persistence;

namespace RealState.Web.Areas.Hr;

/// <summary>
/// The approval flow shared by the employee requests — vacations (إجازات), late / out permissions (إذن تأخير / انصراف)
/// and missions (مأموريات) — on the web pages and in the mobile API:
/// <list type="bullet">
/// <item>An employee requests (status «مقدَّم»); HR (<c>HR.Manage</c>) may also request on an employee's behalf.</item>
/// <item>The head of the employee's department (an active employee in the built-in «رئيس قسم» job role, with a login) or a
/// user holding <see cref="PermissionNames.HrRequestsApproveAll"/> accepts («مقبول») or refuses («مرفوض») it. Nobody
/// decides his own request.</item>
/// <item>Requesting is blocked while the employee has no such approver.</item>
/// <item>Once the request starts (<see cref="IHrRequest.LockAt"/>) it is frozen: no edit, delete or status change.</item>
/// <item>Every step is written to the status log (<see cref="HrRequestLog"/>) and notified (in-app + push) to the
/// people concerned — never to the person who did it.</item>
/// </list>
/// </summary>
public sealed class HrRequestWorkflow
{
    private readonly ApplicationDbContext _db;
    private readonly IUserNotifier _notifier;
    private readonly ICurrentUserService _currentUser;
    private readonly IDateTimeProvider _clock;
    private readonly ILogger<HrRequestWorkflow> _logger;

    public HrRequestWorkflow(ApplicationDbContext db, IUserNotifier notifier, ICurrentUserService currentUser,
        IDateTimeProvider clock, ILogger<HrRequestWorkflow> logger)
    {
        _db = db;
        _notifier = notifier;
        _currentUser = currentUser;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>Who is acting and what the flow lets him do.</summary>
    /// <param name="EmployeeId">The employee record linked to the user's login (null = not an employee).</param>
    /// <param name="HeadOfDepartmentId">Set when the user is the active head («رئيس قسم») of that department.</param>
    public sealed record Actor(
        Guid? UserId, string Name, Guid? EmployeeId, Guid? HeadOfDepartmentId,
        bool ApproveAll, bool HrView, bool HrManage)
    {
        /// <summary>Sees every request (HR) — otherwise his own and, for a head, his department's.</summary>
        public bool SeesAll => HrView || ApproveAll;
        /// <summary>Can decide some requests (a head or an all-departments approver).</summary>
        public bool IsApprover => ApproveAll || HeadOfDepartmentId is not null;
    }

    public async Task<Actor> ActorAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var uid = _currentUser.UserId;
        var name = user.FindFirst("full_name")?.Value ?? user.Identity?.Name ?? "—";
        var emp = uid is Guid u
            ? await _db.Employees.AsNoTracking().Where(e => e.UserId == u)
                .OrderByDescending(e => e.IsActive)
                .Select(e => new { e.Id, e.IsActive, e.DepartmentId, IsHead = e.JobRole != null && e.JobRole.IsDepartmentHead })
                .FirstOrDefaultAsync(ct)
            : null;
        return new Actor(
            uid, name, emp?.Id,
            emp is { IsActive: true, IsHead: true, DepartmentId: Guid d } ? d : null,
            user.HasClaim("permission", PermissionNames.HrRequestsApproveAll),
            user.HasClaim("permission", PermissionNames.HrView),
            user.HasClaim("permission", PermissionNames.HrManage));
    }

    // ------------------------------------------------------------------ visibility / rights

    /// <summary>The employees whose requests the actor may see — null = everyone.</summary>
    public async Task<HashSet<Guid>?> VisibleEmployeeIdsAsync(Actor a, CancellationToken ct)
    {
        if (a.SeesAll) return null;
        var ids = new HashSet<Guid>();
        if (a.EmployeeId is Guid me) ids.Add(me);
        if (a.HeadOfDepartmentId is Guid dept)
            ids.UnionWith(await _db.Employees.Where(e => e.DepartmentId == dept).Select(e => e.Id).ToListAsync(ct));
        return ids;
    }

    /// <summary>The employees the actor may file a request for: anyone active for HR, otherwise only himself.</summary>
    public async Task<List<Employee>> RequestableEmployeesAsync(Actor a, CancellationToken ct)
    {
        if (a.HrManage) return await _db.Employees.AsNoTracking().Where(e => e.IsActive).OrderBy(e => e.FullName).ToListAsync(ct);
        if (a.EmployeeId is not Guid me) return new();
        return await _db.Employees.AsNoTracking().Where(e => e.Id == me && e.IsActive).ToListAsync(ct);
    }

    public bool CanRequestFor(Actor a, Guid employeeId) => a.HrManage || a.EmployeeId == employeeId;

    /// <summary>The request has started — it can't be edited, deleted or decided any more.</summary>
    public bool IsLocked(IHrRequest r) => _clock.Now >= r.LockAt;

    /// <summary>Accept / refuse: the employee's department head or an all-departments approver — never his own request.</summary>
    public bool CanDecide(Actor a, Employee emp, IHrRequest r) =>
        !IsLocked(r)
        && emp.Id != a.EmployeeId && (emp.UserId is null || emp.UserId != a.UserId)
        && (a.ApproveAll || (a.HeadOfDepartmentId is Guid d && emp.DepartmentId == d));

    /// <summary>Edit / delete: the employee himself or HR, until the request starts.</summary>
    public bool CanModify(Actor a, IHrRequest r) =>
        !IsLocked(r) && (a.HrManage || (a.EmployeeId is Guid me && me == r.EmployeeId));

    // ------------------------------------------------------------------ approvers

    /// <summary>
    /// The login users who may accept / refuse this employee's requests: the active head(s) of his department and every
    /// active user holding <see cref="PermissionNames.HrRequestsApproveAll"/> (directly or through a role) — minus the
    /// employee himself.
    /// </summary>
    public async Task<List<Guid>> ApproverUserIdsAsync(Employee emp, CancellationToken ct)
    {
        var ids = new HashSet<Guid>();
        if (emp.DepartmentId is Guid dept)
        {
            ids.UnionWith(await _db.Employees.Where(e => e.IsActive && e.UserId != null && e.DepartmentId == dept
                                                        && e.JobRole != null && e.JobRole.IsDepartmentHead)
                .Select(e => e.UserId!.Value).ToListAsync(ct));
        }
        ids.UnionWith(await _db.UserClaims
            .Where(c => c.ClaimType == "permission" && c.ClaimValue == PermissionNames.HrRequestsApproveAll)
            .Select(c => c.UserId).ToListAsync(ct));
        ids.UnionWith(await (
            from ur in _db.UserRoles
            join rp in _db.RolePermissions on ur.RoleId equals rp.RoleId
            join p in _db.Permissions on rp.PermissionId equals p.Id
            where p.Name == PermissionNames.HrRequestsApproveAll
            select ur.UserId).ToListAsync(ct));
        if (emp.UserId is Guid self) ids.Remove(self);
        if (ids.Count == 0) return new();

        var tenant = _currentUser.TenantId;
        return await _db.Users.Where(u => ids.Contains(u.Id) && u.IsActive && u.TenantId == tenant)
            .Select(u => u.Id).ToListAsync(ct);
    }

    /// <summary>Why this employee can't file a request now (null = he can): nobody would be able to approve it.</summary>
    public async Task<string?> BlockReasonAsync(Employee emp, CancellationToken ct)
    {
        if ((await ApproverUserIdsAsync(emp, ct)).Count > 0) return null;
        var dept = emp.DepartmentId is Guid d ? await _db.Departments.Where(x => x.Id == d).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;
        return (dept is null
                   ? $"لا يمكن تقديم الطلب الآن: الموظف «{emp.FullName}» غير مرتبط بقسم"
                   : $"لا يمكن تقديم الطلب الآن: لا يوجد «رئيس قسم» لقسم «{dept}» (موظف نشط بوظيفة رئيس قسم ولديه حساب دخول)")
               + " ولا يوجد مستخدم لديه صلاحية «قبول / رفض الإجازات والأذونات والمأموريات لكل الأقسام». "
               + "يرجى التواصل مع إدارة الموارد البشرية لتعيين رئيس القسم أو منح الصلاحية لمستخدم.";
    }

    // ------------------------------------------------------------------ log

    /// <summary>Adds a status-log line (saved with the caller's SaveChanges).</summary>
    public void Log(HrRequestKind kind, Guid requestId, HrRequestStatus status, string action, Actor a, string? note = null) =>
        _db.HrRequestLogs.Add(new HrRequestLog
        {
            Kind = kind, RequestId = requestId, Status = status, Action = action, At = _clock.Now,
            ByUserId = a.UserId, ByName = a.Name, Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim()
        });

    public Task<List<HrRequestLog>> LogsAsync(HrRequestKind kind, Guid requestId, CancellationToken ct) =>
        _db.HrRequestLogs.AsNoTracking().Where(l => l.Kind == kind && l.RequestId == requestId)
            .OrderBy(l => l.At).ThenBy(l => l.CreatedAt).ToListAsync(ct);

    /// <summary>Removes a deleted request's log with it (soft delete, like every record).</summary>
    public async Task RemoveLogsAsync(HrRequestKind kind, Guid requestId, CancellationToken ct)
    {
        foreach (var l in await _db.HrRequestLogs.Where(l => l.Kind == kind && l.RequestId == requestId).ToListAsync(ct))
            _db.HrRequestLogs.Remove(l);
    }

    // ------------------------------------------------------------------ the steps

    /// <summary>A new request was added (not saved yet) → log «تقديم الطلب».</summary>
    public void Created(HrRequestKind kind, IHrRequest r, Actor a) =>
        Log(kind, r.Id, HrRequestStatus.Requested, a.EmployeeId == r.EmployeeId ? "تقديم الطلب" : "تقديم الطلب نيابة عن الموظف", a);

    /// <summary>The request was edited (not saved yet) → back to «مقدَّم» for a fresh decision, logged.</summary>
    public void Edited(HrRequestKind kind, IHrRequest r, Actor a)
    {
        var was = r.Status;
        r.Status = HrRequestStatus.Requested;
        Log(kind, r.Id, HrRequestStatus.Requested,
            was == HrRequestStatus.Requested ? "تعديل الطلب" : $"تعديل الطلب (كان {was.Ar()}) — بانتظار الموافقة من جديد", a);
    }

    /// <summary>Accept / refuse (not saved yet), logged.</summary>
    public void Decided(HrRequestKind kind, IHrRequest r, HrRequestStatus status, Actor a, string? note)
    {
        r.Status = status;
        Log(kind, r.Id, status, status == HrRequestStatus.Accepted ? "قبول الطلب" : "رفض الطلب", a, note);
    }

    // ------------------------------------------------------------------ notifications (after SaveChanges)

    /// <param name="summary">One line describing the request, e.g. «إجازة اعتيادية من 2026/12/20 إلى 2026/12/22».</param>
    public async Task NotifyCreatedAsync(HrRequestKind kind, IHrRequest r, Employee emp, string summary, Actor a, CancellationToken ct)
    {
        // The approvers — and the employee too when HR filed it on his behalf.
        var to = (await ApproverUserIdsAsync(emp, ct)).Select(x => (Guid?)x).Append(emp.UserId);
        await SendAsync(to, Draft(NotificationKinds.HrRequestCreated, kind, r,
            $"طلب {kind.Ar()} جديد — {emp.FullName}", $"{a.Name}: {summary}"), a);
    }

    public async Task NotifyUpdatedAsync(HrRequestKind kind, IHrRequest r, Employee emp, string summary, Actor a, CancellationToken ct)
    {
        var to = (await ApproverUserIdsAsync(emp, ct)).Select(x => (Guid?)x).Append(emp.UserId);
        await SendAsync(to, Draft(NotificationKinds.HrRequestUpdated, kind, r,
            $"تعديل طلب {kind.Ar()} — {emp.FullName}", $"{a.Name}: {summary} · بانتظار الموافقة"), a);
    }

    public async Task NotifyDecidedAsync(HrRequestKind kind, IHrRequest r, Employee emp, string summary, Actor a, string? note, CancellationToken ct)
    {
        var accepted = r.Status == HrRequestStatus.Accepted;
        // The employee, plus the other approvers so nobody acts on a request that was already handled.
        var to = (await ApproverUserIdsAsync(emp, ct)).Select(x => (Guid?)x).Append(emp.UserId);
        await SendAsync(to, Draft(NotificationKinds.HrRequestStatusChanged, kind, r,
            $"{(accepted ? "تم قبول" : "تم رفض")} طلب {kind.Ar()} — {emp.FullName}",
            $"{a.Name}: {summary}" + (string.IsNullOrWhiteSpace(note) ? "" : $" · {note.Trim()}"),
            accepted ? NotificationLevel.Info : NotificationLevel.Warning), a);
    }

    public async Task NotifyDeletedAsync(HrRequestKind kind, IHrRequest r, Employee emp, string summary, Actor a, CancellationToken ct)
    {
        var to = (await ApproverUserIdsAsync(emp, ct)).Select(x => (Guid?)x).Append(emp.UserId);
        await SendAsync(to, Draft(NotificationKinds.HrRequestDeleted, kind, r,
            $"حذف طلب {kind.Ar()} — {emp.FullName}", $"{a.Name}: {summary}"), a);
    }

    private static NotificationDraft Draft(string type, HrRequestKind kind, IHrRequest r, string title, string body,
        NotificationLevel level = NotificationLevel.Info) =>
        new(type, title, body, r.Id, level, new Dictionary<string, string>
        {
            ["requestKind"] = KindCode(kind),
            ["requestId"] = r.Id.ToString(),
            ["status"] = StatusCode(r.Status)
        });

    private async Task SendAsync(IEnumerable<Guid?> recipients, NotificationDraft draft, Actor a)
    {
        try
        {
            // Never notify the person who did it.
            await _notifier.NotifyAsync(recipients.Where(u => u is not null && u != a.UserId), draft);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Could not send the HR request notification {Kind} for {RequestId}.", draft.Kind, draft.RefId);
        }
    }

    // ------------------------------------------------------------------ API codes

    public static string KindCode(HrRequestKind k) => k switch
    {
        HrRequestKind.LeaveRequest => "leave",
        HrRequestKind.Mission => "mission",
        _ => "vacation"
    };

    public static string StatusCode(HrRequestStatus s) => s switch
    {
        HrRequestStatus.Accepted => "accepted",
        HrRequestStatus.Refused => "refused",
        _ => "requested"
    };
}

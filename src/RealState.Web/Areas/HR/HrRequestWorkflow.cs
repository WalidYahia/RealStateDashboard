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
/// <item>A head of the employee's department (an active employee in the built-in «رئيس قسم» job role, with a login,
/// linked to that department through <see cref="DepartmentHead"/>: an employee may head several departments) or a
/// user holding <see cref="PermissionNames.HrRequestsApproveAll"/> accepts («مقبول») or refuses («مرفوض») it. Nobody
/// decides his own request unless he also holds <see cref="PermissionNames.HrRequestsDecideOwn"/>.</item>
/// <item>Requesting is blocked while the employee has no such approver.</item>
/// <item>Once the request starts (<see cref="IHrRequest.LockAt"/>) it is frozen: no edit, delete or status change —
/// except that a mission may still be accepted / refused after its time (<see cref="IsDecisionLocked"/>).</item>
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
    /// <param name="HeadOfDepartmentIds">The departments the user actively heads («رئيس قسم») — empty when none.</param>
    /// <param name="DecideOwn">Holds <see cref="PermissionNames.HrRequestsDecideOwn"/>: may accept / refuse his own requests.</param>
    public sealed record Actor(
        Guid? UserId, string Name, Guid? EmployeeId, IReadOnlyCollection<Guid> HeadOfDepartmentIds,
        bool ApproveAll, bool HrView, bool HrManage, bool DecideOwn)
    {
        /// <summary>Sees every request (HR) — otherwise his own and, for a head, his departments'.</summary>
        public bool SeesAll => HrView || ApproveAll;
        /// <summary>Can decide some requests (a head or an all-departments approver).</summary>
        public bool IsApprover => ApproveAll || HeadOfDepartmentIds.Count > 0;
        public bool Heads(Guid? departmentId) => departmentId is Guid d && HeadOfDepartmentIds.Contains(d);
    }

    /// <summary>The active heads' departments: employee in the «رئيس قسم» role, active, with the department linked.</summary>
    private IQueryable<DepartmentHead> ActiveHeads() =>
        _db.DepartmentHeads.Where(h => h.Employee != null && h.Employee.IsActive
                                       && h.Employee.JobRole != null && h.Employee.JobRole.IsDepartmentHead);

    public async Task<Actor> ActorAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var uid = _currentUser.UserId;
        var name = user.FindFirst("full_name")?.Value ?? user.Identity?.Name ?? "—";
        var emp = uid is Guid u
            ? await _db.Employees.AsNoTracking().Where(e => e.UserId == u)
                .OrderByDescending(e => e.IsActive)
                .Select(e => new { e.Id })
                .FirstOrDefaultAsync(ct)
            : null;
        var heads = emp is null
            ? new List<Guid>()
            : await ActiveHeads().Where(h => h.EmployeeId == emp.Id).Select(h => h.DepartmentId).Distinct().ToListAsync(ct);
        return new Actor(
            uid, name, emp?.Id, heads,
            user.HasClaim("permission", PermissionNames.HrRequestsApproveAll),
            user.HasClaim("permission", PermissionNames.HrView),
            user.HasClaim("permission", PermissionNames.HrManage),
            user.HasClaim("permission", PermissionNames.HrRequestsDecideOwn));
    }

    // ------------------------------------------------------------------ visibility / rights

    /// <summary>The employees whose requests the actor may see — null = everyone.</summary>
    public async Task<HashSet<Guid>?> VisibleEmployeeIdsAsync(Actor a, CancellationToken ct)
    {
        if (a.SeesAll) return null;
        var ids = new HashSet<Guid>();
        if (a.EmployeeId is Guid me) ids.Add(me);
        ids.UnionWith(await DepartmentEmployeeIdsAsync(a, ct));
        return ids;
    }

    /// <summary>The employees of the departments the actor heads.</summary>
    public async Task<List<Guid>> DepartmentEmployeeIdsAsync(Actor a, CancellationToken ct)
    {
        if (a.HeadOfDepartmentIds.Count == 0) return new();
        var depts = a.HeadOfDepartmentIds.ToList();
        return await _db.Employees.Where(e => e.DepartmentId != null && depts.Contains(e.DepartmentId.Value))
            .Select(e => e.Id).ToListAsync(ct);
    }

    /// <summary>The employees the actor may file a request for: anyone active for HR, otherwise only himself.</summary>
    public async Task<List<Employee>> RequestableEmployeesAsync(Actor a, CancellationToken ct)
    {
        if (a.HrManage) return await _db.Employees.AsNoTracking().Where(e => e.IsActive).OrderBy(e => e.FullName).ToListAsync(ct);
        if (a.EmployeeId is not Guid me) return new();
        return await _db.Employees.AsNoTracking().Where(e => e.Id == me && e.IsActive).ToListAsync(ct);
    }

    public bool CanRequestFor(Actor a, Guid employeeId) => a.HrManage || a.EmployeeId == employeeId;

    /// <summary>The request has started — it can't be edited or deleted any more (nor decided, see <see cref="IsDecisionLocked"/>).</summary>
    public bool IsLocked(IHrRequest r) => _clock.Now >= r.LockAt;

    /// <summary>
    /// Accept / refuse is closed once the request has started — except for missions (المأموريات), which may still be
    /// accepted / refused after their time has passed.
    /// </summary>
    public bool IsDecisionLocked(IHrRequest r) => r is not Mission && IsLocked(r);

    /// <summary>The employee is the actor himself.</summary>
    public static bool IsOwn(Actor a, Employee emp) =>
        emp.Id == a.EmployeeId || (emp.UserId is not null && emp.UserId == a.UserId);

    /// <summary>
    /// Accept / refuse: a head of the employee's department or an all-departments approver. His own request only with
    /// <see cref="PermissionNames.HrRequestsDecideOwn"/> (and still only as its head / an all-departments approver).
    /// </summary>
    public bool CanDecide(Actor a, Employee emp, IHrRequest r) =>
        !IsDecisionLocked(r)
        && (!IsOwn(a, emp) || a.DecideOwn)
        && (a.ApproveAll || a.Heads(emp.DepartmentId));

    /// <summary>Edit / delete: the employee himself or HR, until the request starts.</summary>
    public bool CanModify(Actor a, IHrRequest r) =>
        !IsLocked(r) && (a.HrManage || (a.EmployeeId is Guid me && me == r.EmployeeId));

    // ------------------------------------------------------------------ approvers

    /// <summary>
    /// The login users who may accept / refuse this employee's requests: the active head(s) of his department and every
    /// active user holding <see cref="PermissionNames.HrRequestsApproveAll"/> (directly or through a role) — minus the
    /// employee himself, unless he holds <see cref="PermissionNames.HrRequestsDecideOwn"/>.
    /// </summary>
    public async Task<List<Guid>> ApproverUserIdsAsync(Employee emp, CancellationToken ct)
    {
        var ids = new HashSet<Guid>();
        if (emp.DepartmentId is Guid dept)
        {
            ids.UnionWith(await ActiveHeads().Where(h => h.DepartmentId == dept && h.Employee!.UserId != null)
                .Select(h => h.Employee!.UserId!.Value).ToListAsync(ct));
        }
        ids.UnionWith(await UsersWithPermissionAsync(PermissionNames.HrRequestsApproveAll, ct));
        if (emp.UserId is Guid self && ids.Contains(self)
            && !(await UsersWithPermissionAsync(PermissionNames.HrRequestsDecideOwn, ct)).Contains(self))
            ids.Remove(self);
        if (ids.Count == 0) return new();

        var tenant = _currentUser.TenantId;
        return await _db.Users.Where(u => ids.Contains(u.Id) && u.IsActive && u.TenantId == tenant)
            .Select(u => u.Id).ToListAsync(ct);
    }

    /// <summary>Users holding a permission directly or through a role.</summary>
    private async Task<HashSet<Guid>> UsersWithPermissionAsync(string permission, CancellationToken ct)
    {
        var ids = new HashSet<Guid>(await _db.UserClaims
            .Where(c => c.ClaimType == "permission" && c.ClaimValue == permission)
            .Select(c => c.UserId).ToListAsync(ct));
        ids.UnionWith(await (
            from ur in _db.UserRoles
            join rp in _db.RolePermissions on ur.RoleId equals rp.RoleId
            join p in _db.Permissions on rp.PermissionId equals p.Id
            where p.Name == permission
            select ur.UserId).ToListAsync(ct));
        return ids;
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

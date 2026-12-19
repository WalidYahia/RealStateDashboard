using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Hr;

namespace RealState.Web.Api.Mobile;

// ---------------------------------------------------------------- DTOs

/// <summary>What the signed-in user can do with requests, and how many wait for his decision.</summary>
/// <param name="CanRequest">He is an active employee and has an approver (head of department / all-departments approver).</param>
/// <param name="BlockReason">Why requesting is blocked (Arabic, shown as an info message) — null when he can request.</param>
public sealed record RequestsSummaryDto(
    bool IsEmployee, bool CanRequest, string? BlockReason, bool IsApprover,
    int PendingVacations, int PendingLeaves, int PendingMissions,
    IReadOnlyList<OptionDto> VacationTypes, IReadOnlyList<OptionDto> LeaveTypes);

public sealed record OptionDto(string Code, string Name);

public sealed record RequestLogDto(DateTimeOffset At, string Status, string StatusName, string Action, string? ByName, string? Note);

/// <summary>
/// One request of any kind. Kind-specific fields are null for the other kinds:
/// vacation → type / fromDate / toDate / days; leave → type / date / hours; mission → code / startAt / endAt / purpose.
/// </summary>
/// <param name="Kind">"vacation" | "leave" | "mission".</param>
/// <param name="Status">"requested" | "accepted" | "refused".</param>
/// <param name="Locked">It has started: no edit, delete or decision any more.</param>
public sealed record RequestDto(
    Guid Id, string Kind, string? Code, Guid EmployeeId, string EmployeeName, string? Department,
    string Status, string StatusName, DateOnly ApplyDate,
    string? Type, string? TypeName,
    DateOnly? FromDate, DateOnly? ToDate, int? Days,
    DateOnly? Date, decimal? Hours,
    DateTimeOffset? StartAt, DateTimeOffset? EndAt, string? Purpose,
    string? Notes, bool IsMine, bool Locked, bool CanDecide, bool CanModify,
    IReadOnlyList<RequestLogDto>? Logs = null);

/// <summary>Create / update body. Send the fields of the request's kind.</summary>
public sealed class RequestBody
{
    /// <summary>vacation: sick | normal | emergency · leave: late | earlyLeave | personal.</summary>
    public string? Type { get; set; }
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public DateOnly? Date { get; set; }
    public decimal? Hours { get; set; }
    public DateTimeOffset? StartAt { get; set; }
    public DateTimeOffset? EndAt { get; set; }
    [StringLength(1000)] public string? Purpose { get; set; }
    [StringLength(1000)] public string? Notes { get; set; }
}

public sealed class DecisionBody
{
    /// <summary>"accepted" | "refused".</summary>
    [Required] public string Status { get; set; } = string.Empty;
    [StringLength(1000)] public string? Note { get; set; }
}

/// <summary>
/// Employee requests in the mobile app — vacations, late / out permissions and missions — with the same approval flow as
/// the web pages (<see cref="HrRequestWorkflow"/>): the employee requests for himself, his department head or an
/// all-departments approver accepts / refuses, every step is logged and pushed to the people concerned.
/// <c>{kind}</c> = vacation | leave | mission.
/// </summary>
[Route("api/mobile/requests")]
public sealed class MobileRequestsController : MobileApiController
{
    private readonly IApplicationDbContext _db;
    private readonly HrRequestWorkflow _flow;
    private readonly IDateTimeProvider _clock;

    public MobileRequestsController(IApplicationDbContext db, HrRequestWorkflow flow, IDateTimeProvider clock)
    {
        _db = db;
        _flow = flow;
        _clock = clock;
    }

    private static HrRequestKind? ParseKind(string kind) => kind?.ToLowerInvariant() switch
    {
        "vacation" or "vacations" => HrRequestKind.Vacation,
        "leave" or "leaves" or "leave-request" => HrRequestKind.LeaveRequest,
        "mission" or "missions" => HrRequestKind.Mission,
        _ => null
    };

    /// <summary>GET /api/mobile/requests/summary</summary>
    [HttpGet("summary")]
    public async Task<ActionResult<RequestsSummaryDto>> Summary(CancellationToken ct)
    {
        var me = await _flow.ActorAsync(User, ct);
        string? block = null;
        var isEmployee = false;
        if (me.EmployeeId is Guid mine)
        {
            var emp = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == mine, ct);
            isEmployee = emp is { IsActive: true };
            block = !isEmployee
                ? "سجل الموظف المرتبط بحسابك غير نشط — لا يمكنك تقديم طلبات."
                : await _flow.BlockReasonAsync(emp!, ct);
        }
        else block = "حسابك غير مرتبط بسجل موظف — لا يمكنك تقديم طلبات. تواصل مع إدارة الموارد البشرية.";

        int pv = 0, pl = 0, pm = 0;
        if (me.IsApprover)
        {
            pv = (await PendingAsync(HrRequestKind.Vacation, me, ct));
            pl = (await PendingAsync(HrRequestKind.LeaveRequest, me, ct));
            pm = (await PendingAsync(HrRequestKind.Mission, me, ct));
        }
        return new RequestsSummaryDto(isEmployee, isEmployee && block is null, block, me.IsApprover, pv, pl, pm,
            Enum.GetValues<VacationType>().Select(t => new OptionDto(VacationCode(t), t.Ar())).ToList(),
            Enum.GetValues<LeaveRequestType>().Select(t => new OptionDto(LeaveCode(t), t.Ar())).ToList());
    }

    private async Task<int> PendingAsync(HrRequestKind kind, HrRequestWorkflow.Actor me, CancellationToken ct)
    {
        var rows = await LoadRowsAsync(kind, me, ct);
        return rows.Count(x => x.Dto.CanDecide && x.Dto.Status == "requested");
    }

    /// <summary>
    /// GET /api/mobile/requests/{kind}?scope=mine|approvals|all&amp;status=requested|accepted|refused&amp;from=&amp;to=
    /// — «mine»: my own requests; «approvals»: the requests I decide (my department / all departments);
    /// «all»: everything I may see. Newest first (waiting-for-my-decision first in «approvals»).
    /// </summary>
    [HttpGet("{kind}")]
    public async Task<IActionResult> List(string kind, string? scope, string? status, DateTime? from, DateTime? to, CancellationToken ct)
    {
        if (ParseKind(kind) is not HrRequestKind k) return Error(404, "unknown_kind", "نوع طلب غير معروف.");
        var me = await _flow.ActorAsync(User, ct);
        var rows = (await LoadRowsAsync(k, me, ct)).Select(x => x.Dto);
        rows = (scope ?? "mine").ToLowerInvariant() switch
        {
            "approvals" => me.IsApprover ? rows.Where(r => !r.IsMine) : Enumerable.Empty<RequestDto>(),
            "all" => rows,
            _ => rows.Where(r => r.IsMine)
        };
        if (!string.IsNullOrWhiteSpace(status)) rows = rows.Where(r => r.Status == status.ToLowerInvariant());
        if (from.HasValue) rows = rows.Where(r => Start(r) >= from.Value.Date);
        if (to.HasValue) rows = rows.Where(r => Start(r) < to.Value.Date.AddDays(1));
        return Ok(rows.OrderByDescending(r => r.CanDecide && r.Status == "requested").ThenByDescending(Start).Take(500).ToList());
    }

    private static DateTime Start(RequestDto r) =>
        r.StartAt?.DateTime ?? r.FromDate?.ToDateTime(TimeOnly.MinValue) ?? r.Date?.ToDateTime(TimeOnly.MinValue) ?? DateTime.MinValue;

    /// <summary>GET /api/mobile/requests/{kind}/{id} — with its status log.</summary>
    [HttpGet("{kind}/{id:guid}")]
    public async Task<IActionResult> Get(string kind, Guid id, CancellationToken ct)
    {
        if (ParseKind(kind) is not HrRequestKind k) return Error(404, "unknown_kind", "نوع طلب غير معروف.");
        var me = await _flow.ActorAsync(User, ct);
        var x = await LoadOneAsync(k, id, me, ct);
        if (x is null) return Error(404, "not_found", "الطلب غير موجود.");
        return Ok(await DetailAsync(k, x.Value.R, x.Value.Emp, me, ct));
    }

    /// <summary>GET /api/mobile/requests/find/{id} — a request of any kind by id (in-app notifications carry only the id).</summary>
    [HttpGet("find/{id:guid}")]
    public async Task<IActionResult> Find(Guid id, CancellationToken ct)
    {
        var me = await _flow.ActorAsync(User, ct);
        foreach (var k in new[] { HrRequestKind.Vacation, HrRequestKind.LeaveRequest, HrRequestKind.Mission })
        {
            var x = await LoadOneAsync(k, id, me, ct);
            if (x is not null) return Ok(await DetailAsync(k, x.Value.R, x.Value.Emp, me, ct));
        }
        return Error(404, "not_found", "الطلب غير موجود (ربما حُذف).");
    }

    /// <summary>POST /api/mobile/requests/{kind} — the signed-in employee requests for himself.</summary>
    [HttpPost("{kind}")]
    public async Task<IActionResult> Create(string kind, RequestBody body, CancellationToken ct)
    {
        if (ParseKind(kind) is not HrRequestKind k) return Error(404, "unknown_kind", "نوع طلب غير معروف.");
        var me = await _flow.ActorAsync(User, ct);
        if (me.EmployeeId is not Guid mine) return Error(403, "no_employee", "حسابك غير مرتبط بسجل موظف.");
        var emp = await _db.Employees.FirstOrDefaultAsync(e => e.Id == mine && e.IsActive, ct);
        if (emp is null) return Error(403, "no_employee", "سجل الموظف المرتبط بحسابك غير نشط.");
        if (await _flow.BlockReasonAsync(emp, ct) is string block) return Error(409, "no_approver", block);

        IHrRequest r;
        switch (k)
        {
            case HrRequestKind.Vacation:
            {
                var (err, type, f, t) = ValidateVacation(body);
                if (err is not null) return Error(400, "invalid", err);
                var v = new Vacation { ApplyDate = _clock.Today, EmployeeId = emp.Id, Type = type, FromDate = f, ToDate = t, Notes = Clean(body.Notes) };
                _db.Vacations.Add(v);
                r = v;
                break;
            }
            case HrRequestKind.LeaveRequest:
            {
                var (err, type, d, h) = ValidateLeave(body);
                if (err is not null) return Error(400, "invalid", err);
                var l = new LeaveRequest { EmployeeId = emp.Id, Type = type, Date = d, Hours = h, Notes = Clean(body.Notes) };
                _db.LeaveRequests.Add(l);
                r = l;
                break;
            }
            default:
            {
                var (err, s, e, purpose) = ValidateMission(body);
                if (err is not null) return Error(400, "invalid", err);
                var today = _clock.Today;
                long lo = YearSerial.Base(today.Year, 4), hi = YearSerial.End(today.Year, 4);
                var number = (int)YearSerial.Next(
                    await _db.Missions.IgnoreQueryFilters().Where(x => x.TenantId == emp.TenantId && x.Number > lo && x.Number < hi)
                        .MaxAsync(x => (int?)x.Number, ct), today.Year, 4);
                var m = new Mission { Number = number, ApplyDate = today, EmployeeId = emp.Id, StartAt = s, EndAt = e, Purpose = purpose };
                _db.Missions.Add(m);
                r = m;
                break;
            }
        }
        _flow.Created(k, r, me);
        await _db.SaveChangesAsync(ct);
        await _flow.NotifyCreatedAsync(k, r, emp, Summary(k, r), me, ct);
        return StatusCode(201, await DetailAsync(k, r, emp, me, ct));
    }

    /// <summary>PUT /api/mobile/requests/{kind}/{id} — the employee edits his request before it starts (back to «مقدَّم»).</summary>
    [HttpPut("{kind}/{id:guid}")]
    public async Task<IActionResult> Update(string kind, Guid id, RequestBody body, CancellationToken ct)
    {
        if (ParseKind(kind) is not HrRequestKind k) return Error(404, "unknown_kind", "نوع طلب غير معروف.");
        var me = await _flow.ActorAsync(User, ct);
        var x = await LoadOneAsync(k, id, me, ct);
        if (x is null) return Error(404, "not_found", "الطلب غير موجود.");
        var (r, emp) = x.Value;
        if (_flow.IsLocked(r)) return Error(409, "locked", "بدأ الطلب — لا يمكن تعديله.");
        if (!_flow.CanModify(me, r)) return Error(403, "forbidden", "ليست لديك صلاحية تعديل هذا الطلب.");

        switch (r)
        {
            case Vacation v:
            {
                var (err, type, f, t) = ValidateVacation(body);
                if (err is not null) return Error(400, "invalid", err);
                v.Type = type; v.FromDate = f; v.ToDate = t; v.Notes = Clean(body.Notes);
                break;
            }
            case LeaveRequest l:
            {
                var (err, type, d, h) = ValidateLeave(body);
                if (err is not null) return Error(400, "invalid", err);
                l.Type = type; l.Date = d; l.Hours = h; l.Notes = Clean(body.Notes);
                break;
            }
            case Mission m:
            {
                var (err, s, e, purpose) = ValidateMission(body);
                if (err is not null) return Error(400, "invalid", err);
                m.StartAt = s; m.EndAt = e; m.Purpose = purpose;
                break;
            }
        }
        _flow.Edited(k, r, me);
        await _db.SaveChangesAsync(ct);
        await _flow.NotifyUpdatedAsync(k, r, emp, Summary(k, r), me, ct);
        return Ok(await DetailAsync(k, r, emp, me, ct));
    }

    /// <summary>DELETE /api/mobile/requests/{kind}/{id} — before it starts.</summary>
    [HttpDelete("{kind}/{id:guid}")]
    public async Task<IActionResult> Delete(string kind, Guid id, CancellationToken ct)
    {
        if (ParseKind(kind) is not HrRequestKind k) return Error(404, "unknown_kind", "نوع طلب غير معروف.");
        var me = await _flow.ActorAsync(User, ct);
        var x = await LoadOneAsync(k, id, me, ct);
        if (x is null) return Error(404, "not_found", "الطلب غير موجود.");
        var (r, emp) = x.Value;
        if (_flow.IsLocked(r)) return Error(409, "locked", "بدأ الطلب — لا يمكن حذفه.");
        if (!_flow.CanModify(me, r)) return Error(403, "forbidden", "ليست لديك صلاحية حذف هذا الطلب.");
        var summary = Summary(k, r);
        switch (r)
        {
            case Vacation v: _db.Vacations.Remove(v); break;
            case LeaveRequest l: _db.LeaveRequests.Remove(l); break;
            case Mission m: _db.Missions.Remove(m); break;
        }
        await _flow.RemoveLogsAsync(k, r.Id, ct);
        await _db.SaveChangesAsync(ct);
        await _flow.NotifyDeletedAsync(k, r, emp, summary, me, ct);
        return NoContent();
    }

    /// <summary>POST /api/mobile/requests/{kind}/{id}/decision — accept / refuse (head of department / all-departments approver).</summary>
    [HttpPost("{kind}/{id:guid}/decision")]
    public async Task<IActionResult> Decide(string kind, Guid id, DecisionBody body, CancellationToken ct)
    {
        if (ParseKind(kind) is not HrRequestKind k) return Error(404, "unknown_kind", "نوع طلب غير معروف.");
        var status = body.Status?.ToLowerInvariant() switch
        {
            "accepted" or "accept" => HrRequestStatus.Accepted,
            "refused" or "refuse" or "rejected" => HrRequestStatus.Refused,
            _ => (HrRequestStatus?)null
        };
        if (status is null) return Error(400, "invalid", "القرار يجب أن يكون قبول أو رفض.");
        var me = await _flow.ActorAsync(User, ct);
        var x = await LoadOneAsync(k, id, me, ct);
        if (x is null) return Error(404, "not_found", "الطلب غير موجود.");
        var (r, emp) = x.Value;
        if (_flow.IsLocked(r)) return Error(409, "locked", "بدأ الطلب — لا يمكن تغيير حالته.");
        if (!_flow.CanDecide(me, emp, r)) return Error(403, "forbidden", "ليست لديك صلاحية قبول / رفض هذا الطلب.");
        if (r.Status == status) return Error(409, "same_status", $"الطلب {status.Value.Ar()} بالفعل.");

        _flow.Decided(k, r, status.Value, me, body.Note);
        await _db.SaveChangesAsync(ct);
        await _flow.NotifyDecidedAsync(k, r, emp, Summary(k, r), me, body.Note, ct);
        return Ok(await DetailAsync(k, r, emp, me, ct));
    }

    // ---------------------------------------------------------------- loading

    private async Task<List<(IHrRequest R, RequestDto Dto)>> LoadRowsAsync(HrRequestKind k, HrRequestWorkflow.Actor me, CancellationToken ct)
    {
        var visible = await _flow.VisibleEmployeeIdsAsync(me, ct);
        // Through the mobile app HR sees what a head would: his own + what he decides (the full lists are on the web).
        if (visible is null && !me.ApproveAll)
        {
            visible = new HashSet<Guid>();
            if (me.EmployeeId is Guid mine) visible.Add(mine);
            if (me.HeadOfDepartmentId is Guid dept)
                visible.UnionWith(await _db.Employees.Where(e => e.DepartmentId == dept).Select(e => e.Id).ToListAsync(ct));
        }
        var emps = await _db.Employees.AsNoTracking().ToDictionaryAsync(e => e.Id, ct);
        var depts = await _db.Departments.AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        List<IHrRequest> list = k switch
        {
            HrRequestKind.Vacation => (await _db.Vacations.AsNoTracking().Where(v => visible == null || visible.Contains(v.EmployeeId)).ToListAsync(ct)).Cast<IHrRequest>().ToList(),
            HrRequestKind.LeaveRequest => (await _db.LeaveRequests.AsNoTracking().Where(v => visible == null || visible.Contains(v.EmployeeId)).ToListAsync(ct)).Cast<IHrRequest>().ToList(),
            _ => (await _db.Missions.AsNoTracking().Where(v => visible == null || visible.Contains(v.EmployeeId)).ToListAsync(ct)).Cast<IHrRequest>().ToList()
        };
        return list.Where(r => emps.ContainsKey(r.EmployeeId)).Select(r =>
        {
            var e = emps[r.EmployeeId];
            return (r, ToDto(k, r, e, e.DepartmentId is Guid d ? depts.GetValueOrDefault(d) : null, me));
        }).ToList();
    }

    private async Task<(IHrRequest R, Employee Emp)?> LoadOneAsync(HrRequestKind k, Guid id, HrRequestWorkflow.Actor me, CancellationToken ct)
    {
        IHrRequest? r = k switch
        {
            HrRequestKind.Vacation => await _db.Vacations.FirstOrDefaultAsync(x => x.Id == id, ct),
            HrRequestKind.LeaveRequest => await _db.LeaveRequests.FirstOrDefaultAsync(x => x.Id == id, ct),
            _ => await _db.Missions.FirstOrDefaultAsync(x => x.Id == id, ct)
        };
        if (r is null) return null;
        var visible = await _flow.VisibleEmployeeIdsAsync(me, ct);
        if (visible is not null && !visible.Contains(r.EmployeeId)) return null;
        var emp = await _db.Employees.FirstOrDefaultAsync(e => e.Id == r.EmployeeId, ct);
        return emp is null ? null : (r, emp);
    }

    private async Task<RequestDto> DetailAsync(HrRequestKind k, IHrRequest r, Employee emp, HrRequestWorkflow.Actor me, CancellationToken ct)
    {
        var dept = emp.DepartmentId is Guid d ? await _db.Departments.Where(x => x.Id == d).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;
        var logs = await _flow.LogsAsync(k, r.Id, ct);
        return ToDto(k, r, emp, dept, me) with
        {
            Logs = logs.Select(l => new RequestLogDto(At(l.At), HrRequestWorkflow.StatusCode(l.Status), l.Status.Ar(), l.Action, l.ByName, l.Note)).ToList()
        };
    }

    private RequestDto ToDto(HrRequestKind k, IHrRequest r, Employee e, string? dept, HrRequestWorkflow.Actor me) =>
        ToDtoFor(k, r, e, dept, me, _flow, At);

    /// <summary>The API shape of a request (also used by «ملخصي»). <paramref name="at"/> makes a local time offset-aware.</summary>
    internal static RequestDto ToDtoFor(HrRequestKind k, IHrRequest r, Employee e, string? dept, HrRequestWorkflow.Actor me,
        HrRequestWorkflow flow, Func<DateTime, DateTimeOffset> at)
    {
        var common = new RequestDto(r.Id, HrRequestWorkflow.KindCode(k), null, e.Id, e.FullName, dept,
            HrRequestWorkflow.StatusCode(r.Status), r.Status.Ar(), default, null, null, null, null, null, null, null, null, null, null, null,
            me.EmployeeId == e.Id, flow.IsLocked(r), flow.CanDecide(me, e, r), flow.CanModify(me, r));
        return r switch
        {
            Vacation v => common with
            {
                ApplyDate = DateOnly.FromDateTime(v.ApplyDate), Type = VacationCode(v.Type), TypeName = v.Type.Ar(),
                FromDate = DateOnly.FromDateTime(v.FromDate), ToDate = DateOnly.FromDateTime(v.ToDate), Days = v.Days, Notes = v.Notes
            },
            LeaveRequest l => common with
            {
                ApplyDate = DateOnly.FromDateTime(l.CreatedAt == default ? l.Date : l.CreatedAt), Type = LeaveCode(l.Type), TypeName = l.Type.Ar(),
                Date = DateOnly.FromDateTime(l.Date), Hours = l.Hours, Notes = l.Notes
            },
            Mission m => common with
            {
                Code = m.Code, ApplyDate = DateOnly.FromDateTime(m.ApplyDate), TypeName = "مأمورية",
                StartAt = at(m.StartAt), EndAt = at(m.EndAt), Purpose = m.Purpose
            },
            _ => common
        };
    }

    // ---------------------------------------------------------------- validation

    private (string? Error, VacationType Type, DateTime From, DateTime To) ValidateVacation(RequestBody b)
    {
        var type = ParseVacationType(b.Type);
        if (type is null) return ("نوع الإجازة غير صحيح.", default, default, default);
        if (b.FromDate is not DateOnly f || b.ToDate is not DateOnly t) return ("تاريخ البداية والنهاية مطلوبان.", default, default, default);
        if (t < f) return ("تاريخ النهاية قبل البداية.", default, default, default);
        var from = f.ToDateTime(TimeOnly.MinValue);
        if (from < _clock.Today) return ("لا يمكن طلب إجازة تبدأ في تاريخ سابق.", default, default, default);
        return (null, type.Value, from, t.ToDateTime(TimeOnly.MinValue));
    }

    private (string? Error, LeaveRequestType Type, DateTime Date, decimal Hours) ValidateLeave(RequestBody b)
    {
        var type = ParseLeaveType(b.Type);
        if (type is null) return ("نوع الإذن غير صحيح.", default, default, default);
        if (b.Date is not DateOnly d) return ("التاريخ مطلوب.", default, default, default);
        var date = d.ToDateTime(TimeOnly.MinValue);
        if (date < _clock.Today) return ("لا يمكن طلب إذن ليوم سابق.", default, default, default);
        if (b.Hours is not decimal h || h <= 0 || h > 24) return ("عدد الساعات بين 0 و 24.", default, default, default);
        return (null, type.Value, date, h);
    }

    private (string? Error, DateTime Start, DateTime End, string Purpose) ValidateMission(RequestBody b)
    {
        if (b.StartAt is not DateTimeOffset s || b.EndAt is not DateTimeOffset e) return ("وقت البداية والنهاية مطلوبان.", default, default, "");
        if (string.IsNullOrWhiteSpace(b.Purpose)) return ("الغرض من المأمورية مطلوب.", default, default, "");
        var start = Local(s);
        var end = Local(e);
        if (end <= start) return ("النهاية يجب أن تكون بعد البداية.", default, default, "");
        if (start <= _clock.Now) return ("لا يمكن طلب مأمورية بدأت بالفعل.", default, default, "");
        return (null, start, end, b.Purpose.Trim());
    }

    /// <summary>An offset-aware time from the app → the user's local time (how moments are kept in code).</summary>
    private DateTime Local(DateTimeOffset t) =>
        DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(t, _clock.Zone).DateTime, DateTimeKind.Unspecified);

    private static string Summary(HrRequestKind k, IHrRequest r) => r switch
    {
        Vacation v => $"إجازة {v.Type.Ar()} من {v.FromDate:yyyy/MM/dd} إلى {v.ToDate:yyyy/MM/dd} ({v.Days} يوم)",
        LeaveRequest l => $"إذن {l.Type.Ar()} يوم {l.Date:yyyy/MM/dd} ({l.Hours:0.##} ساعة)",
        Mission m => $"مأمورية {m.Code} من {m.StartAt:yyyy/MM/dd HH:mm} إلى {m.EndAt:yyyy/MM/dd HH:mm}",
        _ => k.Ar()
    };

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public static string VacationCode(VacationType t) => t switch
    {
        VacationType.Sick => "sick",
        VacationType.Emergency => "emergency",
        _ => "normal"
    };

    private static VacationType? ParseVacationType(string? s) => s?.ToLowerInvariant() switch
    {
        "sick" => VacationType.Sick,
        "normal" => VacationType.Normal,
        "emergency" => VacationType.Emergency,
        _ => null
    };

    public static string LeaveCode(LeaveRequestType t) => t switch
    {
        LeaveRequestType.EarlyLeave => "earlyLeave",
        LeaveRequestType.Personal => "personal",
        _ => "late"
    };

    private static LeaveRequestType? ParseLeaveType(string? s) => s?.ToLowerInvariant() switch
    {
        "late" => LeaveRequestType.Late,
        "earlyleave" or "early_leave" => LeaveRequestType.EarlyLeave,
        "personal" => LeaveRequestType.Personal,
        _ => null
    };
}

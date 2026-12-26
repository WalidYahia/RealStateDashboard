using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Hr;
using RealState.Web.Areas.Hr.Controllers;

namespace RealState.Web.Api.Mobile;

/// <param name="Sign">"+" (addition) or "-" (deduction).</param>
public sealed record SummaryVariableDto(Guid Id, string Code, DateTimeOffset Date, string Name, string Sign, decimal Amount, string? Notes);

public sealed record SummaryTotalsDto(
    int Vacations, int VacationDaysAccepted, int Leaves, decimal LeaveHoursAccepted, int Missions, int MissionsAccepted,
    int Variables, decimal Additions, decimal Deductions);

/// <summary>
/// «ملخصي» — the signed-in employee's vacations, permissions, missions and variables in one period.
/// <paramref name="DefaultFrom"/> / <paramref name="DefaultTo"/>: the current salary month's start → today.
/// </summary>
public sealed record MySummaryDto(
    DateOnly From, DateOnly To, DateOnly DefaultFrom, DateOnly DefaultTo, SummaryTotalsDto Totals,
    IReadOnlyList<RequestDto> Vacations, IReadOnlyList<RequestDto> Leaves, IReadOnlyList<RequestDto> Missions,
    IReadOnlyList<SummaryVariableDto> Variables);

/// <summary>GET /api/mobile/me/summary?from=yyyy-MM-dd&amp;to=yyyy-MM-dd — «ملخصي» page of the app.</summary>
[Route("api/mobile/me/summary")]
public sealed class MobileSummaryController : MobileApiController
{
    private readonly IApplicationDbContext _db;
    private readonly HrRequestWorkflow _flow;
    private readonly IDateTimeProvider _clock;

    public MobileSummaryController(IApplicationDbContext db, HrRequestWorkflow flow, IDateTimeProvider clock)
    {
        _db = db;
        _flow = flow;
        _clock = clock;
    }

    [HttpGet]
    public async Task<IActionResult> Get(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var me = await _flow.ActorAsync(User, ct);
        if (me.EmployeeId is not Guid empId) return Error(403, "no_employee", "حسابك غير مرتبط بسجل موظف نشط.");
        var emp = await _db.Employees.AsNoTracking().FirstAsync(e => e.Id == empId, ct);
        var dept = emp.DepartmentId is Guid d ? await _db.Departments.Where(x => x.Id == d).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;

        // Default: from the start of the current salary month (إعدادات الرواتب → يوم بداية الشهر) to today.
        var today = _clock.Today;
        var settings = await HrSalary.EnsureSettingsAsync(_db, ct);
        var defFrom = HrSalary.PeriodOf(today, settings.MonthStartDay).From;
        var f = from?.ToDateTime(TimeOnly.MinValue) ?? defFrom;
        var t = to?.ToDateTime(TimeOnly.MinValue) ?? today;
        if (t < f) return Error(400, "invalid_range", "تاريخ البداية بعد تاريخ النهاية.");
        var tEnd = t.AddDays(1);

        RequestDto Dto(HrRequestKind k, RealState.Application.Entities.IHrRequest r) => MobileRequestsController.ToDtoFor(k, r, emp, dept, me, _flow, At);

        var vacations = (await _db.Vacations.AsNoTracking()
                .Where(v => v.EmployeeId == empId && v.FromDate < tEnd && v.ToDate >= f).OrderByDescending(v => v.FromDate).ToListAsync(ct))
            .Select(v => Dto(HrRequestKind.Vacation, v)).ToList();
        var leaves = (await _db.LeaveRequests.AsNoTracking()
                .Where(l => l.EmployeeId == empId && l.Date >= f && l.Date < tEnd).OrderByDescending(l => l.Date).ToListAsync(ct))
            .Select(l => Dto(HrRequestKind.LeaveRequest, l)).ToList();
        var missions = (await _db.Missions.AsNoTracking()
                .Where(m => m.EmployeeId == empId && m.StartAt < tEnd && m.EndAt >= f).OrderByDescending(m => m.StartAt).ToListAsync(ct))
            .Select(m => Dto(HrRequestKind.Mission, m)).ToList();
        var varNames = await _db.HrVariables.IgnoreQueryFilters().Where(v => v.TenantId == emp.TenantId).ToDictionaryAsync(v => v.Id, v => v.Name, ct);
        var variables = (await _db.EmployeeVariables.AsNoTracking()
                .Where(v => v.EmployeeId == empId && v.Date >= f && v.Date < tEnd).OrderByDescending(v => v.Date).ToListAsync(ct))
            .Select(v => new SummaryVariableDto(v.Id, "VAR-" + v.Number, At(v.Date), varNames.GetValueOrDefault(v.HrVariableId, "متغير"),
                v.Effect == HrVariableEffect.Deduction ? "-" : "+", v.Amount, v.Notes)).ToList();

        var totals = new SummaryTotalsDto(
            vacations.Count, vacations.Where(v => v.Status == "accepted").Sum(v => v.Days ?? 0),
            leaves.Count, leaves.Where(l => l.Status == "accepted").Sum(l => l.Hours ?? 0),
            missions.Count, missions.Count(m => m.Status == "accepted"),
            variables.Count, variables.Where(v => v.Sign == "+").Sum(v => v.Amount), variables.Where(v => v.Sign == "-").Sum(v => v.Amount));

        return Ok(new MySummaryDto(DateOnly.FromDateTime(f), DateOnly.FromDateTime(t), DateOnly.FromDateTime(defFrom),
            DateOnly.FromDateTime(today), totals, vacations, leaves, missions, variables));
    }
}

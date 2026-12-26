using RealState.Application.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Hr.Models;

namespace RealState.Web.Areas.Hr.Controllers;

/// <summary>
/// تقرير الموظف الشهري — everything recorded for one employee in a period: attendance, vacations, leave permissions,
/// advances and their installments, rewards, variables and custodies. Defaults to the current salary month
/// (إعدادات الرواتب → يوم بداية الشهر; the calendar month when it's 1). Printable as PDF.
/// </summary>
[Area("Hr")]
[Authorize(Policy = PermissionNames.HrView)]
public class EmployeeReportController : Controller
{
    private readonly IApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;
    public EmployeeReportController(IApplicationDbContext db, ICurrentUserService currentUser) { _db = db; _currentUser = currentUser; }

    public async Task<IActionResult> Index(Guid? employeeId, DateTime? from, DateTime? to, CancellationToken ct)
        => View(await BuildAsync(employeeId, from, to, ct));

    [HttpGet]
    public async Task<IActionResult> Print(Guid? employeeId, DateTime? from, DateTime? to, CancellationToken ct)
    {
        var vm = await BuildAsync(employeeId, from, to, ct);
        if (vm.Employee is null) return RedirectToAction(nameof(Index));
        ViewBag.TenantId = _currentUser.TenantId;
        return View(vm);
    }

    private async Task<EmployeeReportVm> BuildAsync(Guid? employeeId, DateTime? from, DateTime? to, CancellationToken ct)
    {
        var settings = await HrSalary.EnsureSettingsAsync(_db, ct);
        var period = HrSalary.PeriodOf(ClientTime.Today, settings.MonthStartDay);
        var vm = new EmployeeReportVm
        {
            EmployeeId = employeeId, MonthStartDay = settings.MonthStartDay,
            From = (from ?? period.From).Date, To = (to ?? period.To).Date,
            Employees = await _db.Employees.Where(e => e.IsActive).OrderBy(e => e.FullName)
                .Select(e => new SelectListItem { Value = e.Id.ToString(), Text = e.FullName + " — " + e.Code }).ToListAsync(ct)
        };
        if (vm.To < vm.From) (vm.From, vm.To) = (vm.To, vm.From);
        if (employeeId is not Guid id) return vm;

        var emp = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id && e.IsActive, ct);
        if (emp is null) { vm.EmployeeId = null; return vm; }
        vm.Employee = emp;
        vm.Branch = emp.BranchId is Guid b ? await _db.Branches.Where(x => x.Id == b).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;
        vm.Department = emp.DepartmentId is Guid d ? await _db.Departments.Where(x => x.Id == d).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;
        vm.Role = emp.JobRoleId is Guid r ? await _db.JobRoles.Where(x => x.Id == r).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;

        DateTime f = vm.From, t = vm.To, tEnd = vm.To.AddDays(1);   // day-only fields use [f, t]; date-time fields use [f, tEnd)

        // Attendance
        var punches = await _db.AttendanceRecords.AsNoTracking().Where(a => a.EmployeeId == id && a.Date >= f && a.Date <= t).ToListAsync(ct);
        vm.Attendance = AttendanceController.ToDayRows(punches, _ => (emp.Code, emp.FullName)).OrderBy(x => x.Date).ToList();

        // Accepted vacations overlapping the period, accepted leave permissions inside it (requests still waiting for
        // approval, or refused, don't count)
        vm.Vacations = await _db.Vacations.AsNoTracking()
            .Where(v => v.EmployeeId == id && v.Status == HrRequestStatus.Accepted && v.FromDate < tEnd && v.ToDate >= f).OrderBy(v => v.FromDate).ToListAsync(ct);
        vm.LeaveRequests = await _db.LeaveRequests.AsNoTracking()
            .Where(l => l.EmployeeId == id && l.Status == HrRequestStatus.Accepted && l.Date >= f && l.Date < tEnd).OrderBy(l => l.Date).ToListAsync(ct);

        // Advances taken in the period + installments due / paid in it
        vm.Advances = await _db.Advances.AsNoTracking()
            .Where(a => a.EmployeeId == id && a.Date >= f && a.Date < tEnd).OrderBy(a => a.Date).ToListAsync(ct);
        vm.Repayments = (await _db.AdvanceRepayments.AsNoTracking()
                .Where(p => p.Advance!.EmployeeId == id
                            && ((p.DueDate >= f && p.DueDate < tEnd) || (p.PaidDate >= f && p.PaidDate < tEnd)))
                .Select(p => new { p, p.Advance!.Number }).ToListAsync(ct))
            .OrderBy(x => x.p.DueDate ?? x.p.PaidDate).Select(x => (x.p, x.Number)).ToList();

        // Rewards and variables
        vm.Rewards = await _db.Rewards.AsNoTracking()
            .Where(r => r.EmployeeId == id && r.Date >= f && r.Date < tEnd).OrderBy(r => r.Date).ToListAsync(ct);
        var varNames = await _db.HrVariables.ToDictionaryAsync(v => v.Id, v => v.Name, ct);
        vm.Variables = (await _db.EmployeeVariables.AsNoTracking()
                .Where(v => v.EmployeeId == id && v.Date >= f && v.Date < tEnd).OrderBy(v => v.Date).ToListAsync(ct))
            .Select(v => new EmployeeVariableRow
            {
                Id = v.Id, Number = v.Number, Date = v.Date, EmployeeId = v.EmployeeId, Employee = emp.FullName,
                HrVariableId = v.HrVariableId, Variable = varNames.GetValueOrDefault(v.HrVariableId, "—"),
                Effect = v.Effect, Amount = v.Amount, Notes = v.Notes
            }).ToList();

        // Custodies: cash-custody movements in the period, material custodies handed over / returned in it
        vm.CustodyMovements = (await _db.FinancialCustodyMovements.AsNoTracking()
                .Where(m => m.Custody!.EmployeeId == id && m.Date >= f && m.Date < tEnd)
                .Select(m => new { m, m.Custody!.Number }).ToListAsync(ct))
            .OrderBy(x => x.m.Date).Select(x => (x.m, x.Number)).ToList();
        vm.MaterialCustodies = await _db.MaterialCustodies.AsNoTracking()
            .Where(c => c.EmployeeId == id && ((c.HandoverDate >= f && c.HandoverDate < tEnd) || (c.ReturnDate >= f && c.ReturnDate < tEnd)))
            .OrderBy(c => c.HandoverDate).ToListAsync(ct);
        return vm;
    }
}

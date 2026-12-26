using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Hr.Models;

namespace RealState.Web.Areas.Hr.Controllers;

/// <summary>
/// إذن تأخير / انصراف — same approval flow as the vacations (<see cref="HrRequestWorkflow"/>). A permission is usually
/// asked for on the day itself, so it stays open (editable / decidable) until that day ends.
/// </summary>
[Area("Hr")]
[Authorize]
public class LeaveRequestsController : HrRequestController
{
    public LeaveRequestsController(IApplicationDbContext db, HrRequestWorkflow flow) : base(db, flow) { }

    protected override HrRequestKind Kind => HrRequestKind.LeaveRequest;

    protected override async Task<IHrRequest?> FindAsync(Guid id, CancellationToken ct) =>
        await _db.LeaveRequests.FirstOrDefaultAsync(x => x.Id == id, ct);

    protected override string Summary(IHrRequest r)
    {
        var l = (LeaveRequest)r;
        return $"إذن {l.Type.Ar()} يوم {D(l.Date)} ({H(l.Hours)} ساعة)";
    }

    protected override void Remove(IHrRequest r) => _db.LeaveRequests.Remove((LeaveRequest)r);

    private static string H(decimal v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    public async Task<IActionResult> Index(DateTime? from, DateTime? to, string? q, HrRequestStatus? status, CancellationToken ct)
    {
        (from, to) = DateFilterDefaults.TodayIfFresh(Request, from, to);
        return View(await BuildVmAsync(from, to, q, status, ct));
    }

    [HttpGet]
    public async Task<IActionResult> PrintList(DateTime? from, DateTime? to, string? q, HrRequestStatus? status, CancellationToken ct)
        => View("PrintList", await BuildVmAsync(from, to, q, status, ct, withLogs: true));

    [HttpGet]
    public async Task<IActionResult> PrintOne(Guid id, CancellationToken ct)
    {
        var x = await LoadAsync(id, ct);
        if (x is null) return NotFound();
        var me = await ActorAsync(ct);
        var l = (LeaveRequest)x.Value.R;
        var emp = x.Value.Emp;
        var row = Rights(new LeaveRequestRow
        {
            Id = l.Id, EmployeeId = l.EmployeeId, Employee = emp.FullName, Type = l.Type, Date = l.Date, Hours = l.Hours,
            Notes = l.Notes, CreatedAt = l.CreatedAt,
            Department = emp.DepartmentId is Guid d ? await _db.Departments.Where(x => x.Id == d).Select(x => x.Name).FirstOrDefaultAsync(ct) : null
        }, l, emp, me);
        row.Logs = await _flow.LogsAsync(Kind, id, ct);
        return View("PrintOne", row);
    }

    private async Task<LeaveRequestListVm> BuildVmAsync(DateTime? from, DateTime? to, string? q, HrRequestStatus? status,
        CancellationToken ct, bool withLogs = false)
    {
        var me = await ActorAsync(ct);
        var visible = await _flow.VisibleEmployeeIdsAsync(me, ct);
        var emps = await _db.Employees.AsNoTracking().Where(e => e.IsActive).ToDictionaryAsync(e => e.Id, ct);
        var depts = await _db.Departments.AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var query = _db.LeaveRequests.AsNoTracking();
        if (visible is not null) query = query.Where(v => visible.Contains(v.EmployeeId));
        var all = (await query.ToListAsync(ct)).Where(l => emps.ContainsKey(l.EmployeeId)).Select(l =>
        {
            var e = emps[l.EmployeeId];
            return Rights(new LeaveRequestRow
            {
                Id = l.Id, EmployeeId = l.EmployeeId, Employee = e.FullName,
                Department = e.DepartmentId is Guid d ? depts.GetValueOrDefault(d) : null,
                Type = l.Type, Date = l.Date, Hours = l.Hours, Notes = l.Notes, CreatedAt = l.CreatedAt
            }, l, e, me);
        }).ToList();

        var rows = all.AsEnumerable();
        if (from.HasValue) rows = rows.Where(r => r.Date >= from.Value);
        if (to.HasValue) rows = rows.Where(r => r.Date < to.Value.Date.AddDays(1));
        if (status.HasValue) rows = rows.Where(r => r.Status == status.Value);
        if (!string.IsNullOrWhiteSpace(q)) rows = rows.Where(r => r.Employee.Contains(q, StringComparison.OrdinalIgnoreCase));

        var vm = new LeaveRequestListVm
        {
            Rows = rows.OrderByDescending(r => r.CanDecide && r.Status == HrRequestStatus.Requested)
                .ThenByDescending(r => r.Date).ThenByDescending(r => r.CreatedAt).ToList(),
            From = from, To = to, Q = q, Status = status
        };
        await FillListAsync(vm, all, ct);
        if (withLogs)
        {
            var logs = await LogsOfAsync(vm.Rows.Select(r => r.Id), ct);
            foreach (var r in vm.Rows) r.Logs = logs.GetValueOrDefault(r.Id) ?? new();
        }
        return vm;
    }

    [HttpGet]
    public async Task<IActionResult> Form(Guid? id, CancellationToken ct)
    {
        var model = new LeaveRequestFormModel();
        if (id is Guid lid)
        {
            var x = await LoadAsync(lid, ct);
            if (x is null) return NotFound();
            var l = (LeaveRequest)x.Value.R;
            if (!_flow.CanModify(await ActorAsync(ct), l))
                return Content(_flow.IsLocked(l) ? "انتهى يوم الإذن — لا يمكن تعديله." : "ليست لديك صلاحية تعديل هذا الطلب.");
            model = new LeaveRequestFormModel { Id = l.Id, EmployeeId = l.EmployeeId, Type = l.Type, Date = l.Date, Hours = l.Hours, Notes = l.Notes };
        }
        return PartialView("_LeaveRequestForm", await FillAsync(model, ct));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Form(LeaveRequestFormModel model, CancellationToken ct)
    {
        var me = await ActorAsync(ct);
        if (!me.HrManage && me.EmployeeId is Guid mine) { model.EmployeeId = mine; ModelState.Remove(nameof(model.EmployeeId)); }
        if (model.Date.Date < ClientTime.Today) ModelState.AddModelError(nameof(model.Date), "لا يمكن طلب إذن ليوم سابق.");
        if (!ModelState.IsValid) return PartialView("_LeaveRequestForm", await FillAsync(model, ct));

        var (emp, error) = await CheckRequesterAsync(model.EmployeeId, ct);
        if (emp is null) return Fail(error!);

        if (model.Id == Guid.Empty)
        {
            var l = new LeaveRequest
            {
                EmployeeId = emp.Id, Type = model.Type, Date = model.Date.Date, Hours = model.Hours,
                Notes = Clean(model.Notes), Status = HrRequestStatus.Requested
            };
            _db.LeaveRequests.Add(l);
            _flow.Created(Kind, l, me);
            await _db.SaveChangesAsync(ct);
            await _flow.NotifyCreatedAsync(Kind, l, emp, Summary(l), me, ct);
            TempData["StatusMessage"] = "تم تقديم طلب الإذن — بانتظار الموافقة.";
        }
        else
        {
            var x = await LoadAsync(model.Id, ct);
            if (x is null) return NotFound();
            var l = (LeaveRequest)x.Value.R;
            if (_flow.IsLocked(l)) return Fail("انتهى يوم الإذن — لا يمكن تعديله.");
            if (!_flow.CanModify(me, l)) return Fail("ليست لديك صلاحية تعديل هذا الطلب.");
            l.EmployeeId = emp.Id; l.Type = model.Type; l.Date = model.Date.Date; l.Hours = model.Hours; l.Notes = Clean(model.Notes);
            _flow.Edited(Kind, l, me);
            await _db.SaveChangesAsync(ct);
            await _flow.NotifyUpdatedAsync(Kind, l, emp, Summary(l), me, ct);
            TempData["StatusMessage"] = "تم تعديل طلب الإذن — بانتظار الموافقة.";
        }
        return Json(new { ok = true });
    }

    private async Task<LeaveRequestFormModel> FillAsync(LeaveRequestFormModel m, CancellationToken ct)
    {
        (m.Employees, m.SelfOnly, m.BlockReason) = await FormChoicesAsync(m.EmployeeId, ct);
        if (m.SelfOnly && m.Employees.Count > 0) m.EmployeeId = Guid.Parse(m.Employees[0].Value);
        return m;
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

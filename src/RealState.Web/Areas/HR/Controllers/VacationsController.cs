using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Hr.Models;

namespace RealState.Web.Areas.Hr.Controllers;

/// <summary>
/// الإجازات — requested by the employee (or HR on his behalf) as «مقدَّم», accepted / refused by his department head or
/// an all-departments approver, frozen from the start date on. See <see cref="HrRequestWorkflow"/>.
/// </summary>
[Area("Hr")]
[Authorize]
public class VacationsController : HrRequestController
{
    public VacationsController(IApplicationDbContext db, HrRequestWorkflow flow) : base(db, flow) { }

    protected override HrRequestKind Kind => HrRequestKind.Vacation;

    protected override async Task<IHrRequest?> FindAsync(Guid id, CancellationToken ct) =>
        await _db.Vacations.FirstOrDefaultAsync(x => x.Id == id, ct);

    protected override string Summary(IHrRequest r)
    {
        var v = (Vacation)r;
        return $"إجازة {v.Type.Ar()} من {D(v.FromDate)} إلى {D(v.ToDate)} ({v.Days} يوم)";
    }

    protected override void Remove(IHrRequest r) => _db.Vacations.Remove((Vacation)r);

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
        var row = await RowAsync((Vacation)x.Value.R, x.Value.Emp, ct);
        row.Logs = await _flow.LogsAsync(Kind, id, ct);
        return View("PrintOne", row);
    }

    private async Task<VacationRow> RowAsync(Vacation v, Employee emp, CancellationToken ct)
    {
        var me = await ActorAsync(ct);
        var dept = emp.DepartmentId is Guid d ? await _db.Departments.Where(x => x.Id == d).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;
        return Rights(new VacationRow
        {
            Id = v.Id, EmployeeId = v.EmployeeId, Employee = emp.FullName, Department = dept, Type = v.Type,
            ApplyDate = v.ApplyDate, FromDate = v.FromDate, ToDate = v.ToDate, Notes = v.Notes
        }, v, emp, me);
    }

    private async Task<VacationListVm> BuildVmAsync(DateTime? from, DateTime? to, string? q, HrRequestStatus? status,
        CancellationToken ct, bool withLogs = false)
    {
        var me = await ActorAsync(ct);
        var visible = await _flow.VisibleEmployeeIdsAsync(me, ct);
        var emps = await _db.Employees.AsNoTracking().Where(e => e.IsActive).ToDictionaryAsync(e => e.Id, ct);
        var depts = await _db.Departments.AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var query = _db.Vacations.AsNoTracking();
        if (visible is not null) query = query.Where(v => visible.Contains(v.EmployeeId));
        var all = (await query.ToListAsync(ct)).Where(v => emps.ContainsKey(v.EmployeeId)).Select(v =>
        {
            var e = emps[v.EmployeeId];
            return Rights(new VacationRow
            {
                Id = v.Id, EmployeeId = v.EmployeeId, Employee = e.FullName,
                Department = e.DepartmentId is Guid d ? depts.GetValueOrDefault(d) : null,
                Type = v.Type, ApplyDate = v.ApplyDate, FromDate = v.FromDate, ToDate = v.ToDate, Notes = v.Notes
            }, v, e, me);
        }).ToList();

        var rows = all.AsEnumerable();
        if (from.HasValue) rows = rows.Where(r => r.ApplyDate >= from.Value);
        if (to.HasValue) rows = rows.Where(r => r.ApplyDate < to.Value.Date.AddDays(1));
        if (status.HasValue) rows = rows.Where(r => r.Status == status.Value);
        if (!string.IsNullOrWhiteSpace(q)) rows = rows.Where(r => r.Employee.Contains(q, StringComparison.OrdinalIgnoreCase));

        var vm = new VacationListVm
        {
            // Waiting for my decision first, then newest.
            Rows = rows.OrderByDescending(r => r.CanDecide && r.Status == HrRequestStatus.Requested)
                .ThenByDescending(r => r.ApplyDate).ThenByDescending(r => r.FromDate).ToList(),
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
        var model = new VacationFormModel();
        if (id is Guid vid)
        {
            var x = await LoadAsync(vid, ct);
            if (x is null) return NotFound();
            var v = (Vacation)x.Value.R;
            if (!_flow.CanModify(await ActorAsync(ct), v))
                return Content(_flow.IsLocked(v) ? "بدأت الإجازة — لا يمكن تعديلها." : "ليست لديك صلاحية تعديل هذا الطلب.");
            model = new VacationFormModel
            {
                Id = v.Id, EmployeeId = v.EmployeeId, Type = v.Type, ApplyDate = v.ApplyDate,
                FromDate = v.FromDate, ToDate = v.ToDate, Notes = v.Notes
            };
        }
        return PartialView("_VacationForm", await FillAsync(model, ct));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Form(VacationFormModel model, CancellationToken ct)
    {
        var me = await ActorAsync(ct);
        if (!me.HrManage && me.EmployeeId is Guid mine) { model.EmployeeId = mine; ModelState.Remove(nameof(model.EmployeeId)); }
        if (model.ToDate < model.FromDate) ModelState.AddModelError(nameof(model.ToDate), "تاريخ النهاية قبل البداية.");
        if (model.FromDate.Date < ClientTime.Today)
            ModelState.AddModelError(nameof(model.FromDate), "لا يمكن طلب إجازة تبدأ في تاريخ سابق.");
        if (!ModelState.IsValid) return PartialView("_VacationForm", await FillAsync(model, ct));

        var (emp, error) = await CheckRequesterAsync(model.EmployeeId, ct);
        if (emp is null) return Fail(error!);

        if (model.Id == Guid.Empty)
        {
            var v = new Vacation
            {
                ApplyDate = me.HrManage ? model.ApplyDate : ClientTime.Today, EmployeeId = emp.Id, Type = model.Type,
                FromDate = model.FromDate.Date, ToDate = model.ToDate.Date, Notes = Clean(model.Notes), Status = HrRequestStatus.Requested
            };
            _db.Vacations.Add(v);
            _flow.Created(Kind, v, me);
            await _db.SaveChangesAsync(ct);
            await _flow.NotifyCreatedAsync(Kind, v, emp, Summary(v), me, ct);
            TempData["StatusMessage"] = "تم تقديم طلب الإجازة — بانتظار الموافقة.";
        }
        else
        {
            var x = await LoadAsync(model.Id, ct);
            if (x is null) return NotFound();
            var v = (Vacation)x.Value.R;
            if (_flow.IsLocked(v)) return Fail("بدأت الإجازة — لا يمكن تعديلها.");
            if (!_flow.CanModify(me, v)) return Fail("ليست لديك صلاحية تعديل هذا الطلب.");
            v.EmployeeId = emp.Id; v.Type = model.Type; v.FromDate = model.FromDate.Date; v.ToDate = model.ToDate.Date;
            v.Notes = Clean(model.Notes);
            if (me.HrManage) v.ApplyDate = model.ApplyDate;
            _flow.Edited(Kind, v, me);
            await _db.SaveChangesAsync(ct);
            await _flow.NotifyUpdatedAsync(Kind, v, emp, Summary(v), me, ct);
            TempData["StatusMessage"] = "تم تعديل طلب الإجازة — بانتظار الموافقة.";
        }
        return Json(new { ok = true });
    }

    private async Task<VacationFormModel> FillAsync(VacationFormModel m, CancellationToken ct)
    {
        (m.Employees, m.SelfOnly, m.BlockReason) = await FormChoicesAsync(m.EmployeeId, ct);
        if (m.SelfOnly && m.Employees.Count > 0) m.EmployeeId = Guid.Parse(m.Employees[0].Value);
        return m;
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

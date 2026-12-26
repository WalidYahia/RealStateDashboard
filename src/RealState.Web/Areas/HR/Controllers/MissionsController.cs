using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Hr.Models;

namespace RealState.Web.Areas.Hr.Controllers;

/// <summary>
/// المأموريات — an employee's official errand / business trip: start and end date-time and its purpose, numbered
/// MSN-{year}{4-digit seq}. Same approval flow as the vacations (<see cref="HrRequestWorkflow"/>); frozen from its start
/// time on. Printable as a list and one by one.
/// </summary>
[Area("Hr")]
[Authorize]
public class MissionsController : HrRequestController
{
    public MissionsController(IApplicationDbContext db, HrRequestWorkflow flow) : base(db, flow) { }

    protected override HrRequestKind Kind => HrRequestKind.Mission;

    protected override async Task<IHrRequest?> FindAsync(Guid id, CancellationToken ct) =>
        await _db.Missions.FirstOrDefaultAsync(x => x.Id == id, ct);

    protected override string Summary(IHrRequest r)
    {
        var m = (Mission)r;
        return $"مأمورية {m.Code} من {DT(m.StartAt)} إلى {DT(m.EndAt)} — {Short(m.Purpose)}";
    }

    protected override void Remove(IHrRequest r) => _db.Missions.Remove((Mission)r);

    private static string Short(string s, int max = 80)
    {
        s = (s ?? string.Empty).ReplaceLineEndings(" ").Trim();
        return s.Length <= max ? s : s[..max].TrimEnd() + "…";
    }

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
        var m = (Mission)x.Value.R;
        var emp = x.Value.Emp;
        var row = Rights(ToRow(m, emp,
            emp.DepartmentId is Guid d ? await _db.Departments.Where(x => x.Id == d).Select(x => x.Name).FirstOrDefaultAsync(ct) : null), m, emp, me);
        row.Logs = await _flow.LogsAsync(Kind, id, ct);
        return View("PrintOne", row);
    }

    private static MissionRow ToRow(Mission m, Employee e, string? dept) => new()
    {
        Id = m.Id, Number = m.Number, EmployeeId = m.EmployeeId, Employee = e.FullName, Department = dept,
        ApplyDate = m.ApplyDate, StartAt = m.StartAt, EndAt = m.EndAt, Purpose = m.Purpose
    };

    private async Task<MissionListVm> BuildVmAsync(DateTime? from, DateTime? to, string? q, HrRequestStatus? status,
        CancellationToken ct, bool withLogs = false)
    {
        var me = await ActorAsync(ct);
        var visible = await _flow.VisibleEmployeeIdsAsync(me, ct);
        var emps = await _db.Employees.AsNoTracking().Where(e => e.IsActive).ToDictionaryAsync(e => e.Id, ct);
        var depts = await _db.Departments.AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var query = _db.Missions.AsNoTracking();
        if (visible is not null) query = query.Where(v => visible.Contains(v.EmployeeId));
        var all = (await query.ToListAsync(ct)).Where(m => emps.ContainsKey(m.EmployeeId)).Select(m =>
        {
            var e = emps[m.EmployeeId];
            return Rights(ToRow(m, e, e.DepartmentId is Guid d ? depts.GetValueOrDefault(d) : null), m, e, me);
        }).ToList();

        // Like the vacations: the date filter is on the request date (تاريخ التقديم).
        var rows = all.AsEnumerable();
        if (from.HasValue) rows = rows.Where(r => r.ApplyDate >= from.Value);
        if (to.HasValue) rows = rows.Where(r => r.ApplyDate < to.Value.Date.AddDays(1));
        if (status.HasValue) rows = rows.Where(r => r.Status == status.Value);
        if (!string.IsNullOrWhiteSpace(q))
            rows = rows.Where(r => r.Employee.Contains(q, StringComparison.OrdinalIgnoreCase)
                                   || r.Purpose.Contains(q, StringComparison.OrdinalIgnoreCase)
                                   || r.Code.Contains(q, StringComparison.OrdinalIgnoreCase));

        var vm = new MissionListVm
        {
            Rows = rows.OrderByDescending(r => r.CanDecide && r.Status == HrRequestStatus.Requested)
                .ThenByDescending(r => r.ApplyDate).ThenByDescending(r => r.Number).ToList(),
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
        var start = ClientTime.Now.Date.AddDays(1).AddHours(9);
        var model = new MissionFormModel { StartAt = start, EndAt = start.AddHours(8) };
        if (id is Guid mid)
        {
            var x = await LoadAsync(mid, ct);
            if (x is null) return NotFound();
            var m = (Mission)x.Value.R;
            if (!_flow.CanModify(await ActorAsync(ct), m))
                return Content(_flow.IsLocked(m) ? "بدأت المأمورية — لا يمكن تعديلها." : "ليست لديك صلاحية تعديل هذا الطلب.");
            model = new MissionFormModel { Id = m.Id, EmployeeId = m.EmployeeId, StartAt = m.StartAt, EndAt = m.EndAt, Purpose = m.Purpose };
        }
        return PartialView("_MissionForm", await FillAsync(model, ct));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Form(MissionFormModel model, CancellationToken ct)
    {
        var me = await ActorAsync(ct);
        if (!me.HrManage && me.EmployeeId is Guid mine) { model.EmployeeId = mine; ModelState.Remove(nameof(model.EmployeeId)); }
        if (model.StartAt is DateTime s && model.EndAt is DateTime e)
        {
            if (e <= s) ModelState.AddModelError(nameof(model.EndAt), "النهاية يجب أن تكون بعد البداية.");
            if (s <= ClientTime.Now) ModelState.AddModelError(nameof(model.StartAt), "لا يمكن طلب مأمورية بدأت بالفعل.");
        }
        if (!ModelState.IsValid) return PartialView("_MissionForm", await FillAsync(model, ct));

        var (emp, error) = await CheckRequesterAsync(model.EmployeeId, ct);
        if (emp is null) return Fail(error!);

        if (model.Id == Guid.Empty)
        {
            var today = ClientTime.Today;
            long lo = YearSerial.Base(today.Year, 4), hi = YearSerial.End(today.Year, 4);
            var number = (int)YearSerial.Next(
                await _db.Missions.IgnoreQueryFilters().Where(x => x.TenantId == emp.TenantId && x.Number > lo && x.Number < hi)
                    .MaxAsync(x => (int?)x.Number, ct), today.Year, 4);
            var m = new Mission
            {
                Number = number, ApplyDate = today, EmployeeId = emp.Id, StartAt = model.StartAt!.Value,
                EndAt = model.EndAt!.Value, Purpose = model.Purpose.Trim(), Status = HrRequestStatus.Requested
            };
            _db.Missions.Add(m);
            _flow.Created(Kind, m, me);
            await _db.SaveChangesAsync(ct);
            await _flow.NotifyCreatedAsync(Kind, m, emp, Summary(m), me, ct);
            TempData["StatusMessage"] = $"تم تقديم طلب المأمورية {m.Code} — بانتظار الموافقة.";
        }
        else
        {
            var x = await LoadAsync(model.Id, ct);
            if (x is null) return NotFound();
            var m = (Mission)x.Value.R;
            if (_flow.IsLocked(m)) return Fail("بدأت المأمورية — لا يمكن تعديلها.");
            if (!_flow.CanModify(me, m)) return Fail("ليست لديك صلاحية تعديل هذا الطلب.");
            m.EmployeeId = emp.Id; m.StartAt = model.StartAt!.Value; m.EndAt = model.EndAt!.Value; m.Purpose = model.Purpose.Trim();
            _flow.Edited(Kind, m, me);
            await _db.SaveChangesAsync(ct);
            await _flow.NotifyUpdatedAsync(Kind, m, emp, Summary(m), me, ct);
            TempData["StatusMessage"] = $"تم تعديل طلب المأمورية {m.Code} — بانتظار الموافقة.";
        }
        return Json(new { ok = true });
    }

    private async Task<MissionFormModel> FillAsync(MissionFormModel m, CancellationToken ct)
    {
        (m.Employees, m.SelfOnly, m.BlockReason) = await FormChoicesAsync(m.EmployeeId, ct);
        if (m.SelfOnly && m.Employees.Count > 0) m.EmployeeId = Guid.Parse(m.Employees[0].Value);
        return m;
    }
}

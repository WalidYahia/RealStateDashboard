using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Hr.Models;

namespace RealState.Web.Areas.Hr.Controllers;

/// <summary>
/// The parts the three request pages (الإجازات، إذن تأخير / انصراف، المأموريات) share: who is acting, the accept / refuse
/// popup, the status log popup and delete — all following <see cref="HrRequestWorkflow"/>. The pages are open to every
/// signed-in user: HR sees every request, a department head his department's and his own, anyone else his own.
/// </summary>
public abstract class HrRequestController : Controller
{
    protected readonly IApplicationDbContext _db;
    protected readonly HrRequestWorkflow _flow;
    private HrRequestWorkflow.Actor? _actor;

    protected HrRequestController(IApplicationDbContext db, HrRequestWorkflow flow)
    {
        _db = db;
        _flow = flow;
    }

    protected abstract HrRequestKind Kind { get; }

    /// <summary>The request (tracked) with its employee, or null when missing / not visible to the user.</summary>
    protected abstract Task<IHrRequest?> FindAsync(Guid id, CancellationToken ct);

    /// <summary>One line describing the request (notifications, popups).</summary>
    protected abstract string Summary(IHrRequest r);

    protected abstract void Remove(IHrRequest r);

    protected Task<HrRequestWorkflow.Actor> ActorAsync(CancellationToken ct) =>
        _actor is not null ? Task.FromResult(_actor) : LoadActorAsync(ct);

    private async Task<HrRequestWorkflow.Actor> LoadActorAsync(CancellationToken ct) => _actor = await _flow.ActorAsync(User, ct);

    /// <summary>Loads a visible request and its employee.</summary>
    protected async Task<(IHrRequest R, Employee Emp)?> LoadAsync(Guid id, CancellationToken ct)
    {
        var r = await FindAsync(id, ct);
        if (r is null) return null;
        var me = await ActorAsync(ct);
        var visible = await _flow.VisibleEmployeeIdsAsync(me, ct);
        if (visible is not null && !visible.Contains(r.EmployeeId)) return null;
        var emp = await _db.Employees.FirstOrDefaultAsync(e => e.Id == r.EmployeeId && e.IsActive, ct);
        return emp is null ? null : (r, emp);
    }

    /// <summary>The user's rights on a row.</summary>
    protected T Rights<T>(T row, IHrRequest r, Employee emp, HrRequestWorkflow.Actor me) where T : HrRequestRights
    {
        row.Status = r.Status;
        row.Locked = _flow.IsLocked(r);
        row.CanDecide = _flow.CanDecide(me, emp, r);
        row.CanModify = _flow.CanModify(me, r);
        return row;
    }

    /// <summary>Fills the common list header data (create button, «no approver» banner, «بانتظار قرارك» count).</summary>
    protected async Task FillListAsync(HrRequestListVm vm, IEnumerable<HrRequestRights> allVisible, CancellationToken ct)
    {
        var me = await ActorAsync(ct);
        vm.IsApprover = me.IsApprover;
        vm.PendingForMe = allVisible.Count(r => r.CanDecide && r.Status == HrRequestStatus.Requested);
        vm.NoEmployee = !me.SeesAll && me.EmployeeId is null && !me.IsApprover;
        vm.CanCreate = me.HrManage || me.EmployeeId is not null;
        if (!me.HrManage && me.EmployeeId is Guid mine)
        {
            var emp = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == mine, ct);
            if (emp is not null) vm.BlockReason = await _flow.BlockReasonAsync(emp, ct);
        }
    }

    /// <summary>Who the form may file for, and the «no approver» block for a self-only request.</summary>
    protected async Task<(List<SelectListItem> Employees, bool SelfOnly, string? Block)> FormChoicesAsync(Guid? selected, CancellationToken ct)
    {
        var me = await ActorAsync(ct);
        var list = await _flow.RequestableEmployeesAsync(me, ct);
        var items = list.Select(e => new SelectListItem { Value = e.Id.ToString(), Text = e.FullName, Selected = e.Id == selected }).ToList();
        string? block = null;
        if (!me.HrManage)
        {
            block = list.Count == 0
                ? "حسابك غير مرتبط بسجل موظف نشط — لا يمكنك تقديم طلبات. تواصل مع إدارة الموارد البشرية."
                : await _flow.BlockReasonAsync(list[0], ct);
        }
        return (items, !me.HrManage, block);
    }

    /// <summary>Validates who the request is for (server side): allowed to file for him, active, and has an approver.</summary>
    protected async Task<(Employee? Emp, string? Error)> CheckRequesterAsync(Guid? employeeId, CancellationToken ct)
    {
        var me = await ActorAsync(ct);
        if (employeeId is not Guid id) return (null, "الموظف مطلوب.");
        if (!_flow.CanRequestFor(me, id)) return (null, "يمكنك تقديم الطلبات لنفسك فقط.");
        var emp = await _db.Employees.FirstOrDefaultAsync(e => e.Id == id && e.IsActive, ct);
        if (emp is null) return (null, "الموظف غير موجود أو غير نشط.");
        var block = await _flow.BlockReasonAsync(emp, ct);
        return block is null ? (emp, null) : (null, block);
    }

    protected IActionResult Fail(string message)
    {
        if (Request.Headers.XRequestedWith == "XMLHttpRequest") return Json(new { ok = false, error = message });
        TempData["ErrorMessage"] = message;
        return RedirectToAction("Index");
    }

    // ---------- Accept / refuse ----------
    [HttpGet]
    public async Task<IActionResult> Decide(Guid id, HrRequestStatus? status, CancellationToken ct)
    {
        var x = await LoadAsync(id, ct);
        if (x is null) return NotFound();
        var me = await ActorAsync(ct);
        if (!_flow.CanDecide(me, x.Value.Emp, x.Value.R))
            return Content(_flow.IsDecisionLocked(x.Value.R) ? "بدأ الطلب — لا يمكن تغيير حالته." : "ليست لديك صلاحية قبول / رفض هذا الطلب.");
        return PartialView("_HrDecisionForm", new HrDecisionFormModel
        {
            Id = id, Controller = ControllerContext.ActionDescriptor.ControllerName, Title = $"{Kind.Ar()} — {x.Value.Emp.FullName}",
            Summary = Summary(x.Value.R), Current = x.Value.R.Status,
            Status = status is HrRequestStatus.Accepted or HrRequestStatus.Refused ? status.Value
                : x.Value.R.Status == HrRequestStatus.Accepted ? HrRequestStatus.Refused : HrRequestStatus.Accepted
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Decide(HrDecisionFormModel model, CancellationToken ct)
    {
        var x = await LoadAsync(model.Id, ct);
        if (x is null) return NotFound();
        var (r, emp) = x.Value;
        var me = await ActorAsync(ct);
        if (_flow.IsDecisionLocked(r)) return Fail("بدأ الطلب — لا يمكن تغيير حالته.");
        if (!_flow.CanDecide(me, emp, r)) return Fail("ليست لديك صلاحية قبول / رفض هذا الطلب.");
        if (model.Status is not (HrRequestStatus.Accepted or HrRequestStatus.Refused)) return Fail("اختر قبول أو رفض.");
        if (model.Status == r.Status) return Fail($"الطلب {r.Status.Ar()} بالفعل.");

        _flow.Decided(Kind, r, model.Status, me, model.Note);
        await _db.SaveChangesAsync(ct);
        await _flow.NotifyDecidedAsync(Kind, r, emp, Summary(r), me, model.Note, ct);
        TempData["StatusMessage"] = model.Status == HrRequestStatus.Accepted ? "تم قبول الطلب." : "تم رفض الطلب.";
        return Json(new { ok = true });
    }

    // ---------- Status log ----------
    [HttpGet]
    public async Task<IActionResult> Log(Guid id, CancellationToken ct)
    {
        var x = await LoadAsync(id, ct);
        if (x is null) return NotFound();
        return PartialView("_HrRequestLog", new HrRequestLogVm
        {
            Title = $"{Kind.Ar()} — {x.Value.Emp.FullName}: {Summary(x.Value.R)}",
            Status = x.Value.R.Status, Locked = _flow.IsLocked(x.Value.R),
            Logs = await _flow.LogsAsync(Kind, id, ct)
        });
    }

    // ---------- Delete ----------
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var x = await LoadAsync(id, ct);
        if (x is null) return RedirectToAction("Index");
        var (r, emp) = x.Value;
        var me = await ActorAsync(ct);
        if (_flow.IsLocked(r)) return Fail("بدأ الطلب — لا يمكن حذفه.");
        if (!_flow.CanModify(me, r)) return Fail("ليست لديك صلاحية حذف هذا الطلب.");
        var summary = Summary(r);
        Remove(r);
        await _flow.RemoveLogsAsync(Kind, r.Id, ct);
        await _db.SaveChangesAsync(ct);
        await _flow.NotifyDeletedAsync(Kind, r, emp, summary, me, ct);
        TempData["StatusMessage"] = $"تم حذف طلب {Kind.Ar()}.";
        return RedirectToAction("Index");
    }

    /// <summary>The logs of many requests at once (prints).</summary>
    protected async Task<Dictionary<Guid, List<HrRequestLog>>> LogsOfAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var set = ids.ToList();
        return (await _db.HrRequestLogs.AsNoTracking().Where(l => l.Kind == Kind && set.Contains(l.RequestId))
                .OrderBy(l => l.At).ToListAsync(ct))
            .GroupBy(l => l.RequestId).ToDictionary(g => g.Key, g => g.ToList());
    }

    protected static string D(DateTime d) => d.ToString("yyyy/MM/dd", System.Globalization.CultureInfo.InvariantCulture);
    protected static string DT(DateTime d) => d.ToString("yyyy/MM/dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
}

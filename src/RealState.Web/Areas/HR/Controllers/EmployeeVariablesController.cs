using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Hr.Models;

namespace RealState.Web.Areas.Hr.Controllers;

/// <summary>
/// متغيرات الموظفين — variables recorded on employees (خصم، جزاء، بونص، مأمورية …), numbered VAR-{year}{4-digit seq}.
/// The variable types and their effect (+ / −) are defined in HR settings (المتغيرات); each entry keeps the effect it
/// was saved with.
/// </summary>
[Area("Hr")]
[Authorize(Policy = PermissionNames.HrView)]
public class EmployeeVariablesController : Controller
{
    private readonly IApplicationDbContext _db;
    public EmployeeVariablesController(IApplicationDbContext db) => _db = db;

    private bool CanManage() => User.HasClaim("permission", PermissionNames.HrManage);
    private static string VAR(int number) => "VAR-" + number;

    // ---------- List / print ----------
    public async Task<IActionResult> Index(DateTime? from, DateTime? to, Guid? employeeId, Guid? variableId,
        HrVariableEffect? effect, string? q, CancellationToken ct)
    {
        (from, to) = DateFilterDefaults.TodayIfFresh(Request, from, to);
        ViewData["CanManage"] = CanManage();
        return View(await BuildListAsync(from, to, employeeId, variableId, effect, q, ct));
    }

    /// <summary>The whole filtered list (same filters as the page).</summary>
    [HttpGet]
    public async Task<IActionResult> PrintList(DateTime? from, DateTime? to, Guid? employeeId, Guid? variableId,
        HrVariableEffect? effect, string? q, CancellationToken ct)
        => View(await BuildListAsync(from, to, employeeId, variableId, effect, q, ct));

    /// <summary>One entry (VAR-…).</summary>
    [HttpGet]
    public async Task<IActionResult> PrintOne(Guid id, CancellationToken ct)
    {
        var v = await _db.EmployeeVariables.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (v is null) return NotFound();
        var emp = await _db.Employees.Where(e => e.Id == v.EmployeeId).Select(e => new { e.FullName, e.Code }).FirstOrDefaultAsync(ct);
        var name = await _db.HrVariables.Where(x => x.Id == v.HrVariableId).Select(x => x.Name).FirstOrDefaultAsync(ct);
        return View(new EmployeeVariableRow
        {
            Id = v.Id, Number = v.Number, Date = v.Date, EmployeeId = v.EmployeeId,
            Employee = emp?.FullName ?? "—", EmployeeCode = emp?.Code,
            HrVariableId = v.HrVariableId, Variable = name ?? "—", Effect = v.Effect, Amount = v.Amount, Notes = v.Notes
        });
    }

    private async Task<EmployeeVariableListVm> BuildListAsync(DateTime? from, DateTime? to, Guid? employeeId, Guid? variableId,
        HrVariableEffect? effect, string? q, CancellationToken ct)
    {
        var empNames = await _db.Employees.Where(e => e.IsActive).ToDictionaryAsync(e => e.Id, e => e.FullName, ct);
        var variables = await _db.HrVariables.OrderBy(v => v.Name).ToListAsync(ct);
        var varNames = variables.ToDictionary(v => v.Id, v => v.Name);

        var rows = (await _db.EmployeeVariables.AsNoTracking().ToListAsync(ct)).Where(v => empNames.ContainsKey(v.EmployeeId)).Select(v => new EmployeeVariableRow
        {
            Id = v.Id, Number = v.Number, Date = v.Date,
            EmployeeId = v.EmployeeId, Employee = empNames.GetValueOrDefault(v.EmployeeId, "—"),
            HrVariableId = v.HrVariableId, Variable = varNames.GetValueOrDefault(v.HrVariableId, "—"),
            Effect = v.Effect, Amount = v.Amount, Notes = v.Notes
        }).AsEnumerable();

        if (from.HasValue) rows = rows.Where(r => r.Date >= from.Value.Date);
        if (to.HasValue) rows = rows.Where(r => r.Date < to.Value.Date.AddDays(1));
        if (employeeId.HasValue) rows = rows.Where(r => r.EmployeeId == employeeId);
        if (variableId.HasValue) rows = rows.Where(r => r.HrVariableId == variableId);
        if (effect.HasValue) rows = rows.Where(r => r.Effect == effect);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            rows = rows.Where(r => r.Employee.Contains(term, StringComparison.OrdinalIgnoreCase)
                                   || r.Variable.Contains(term, StringComparison.OrdinalIgnoreCase)
                                   || (r.Notes ?? "").Contains(term, StringComparison.OrdinalIgnoreCase)
                                   || VAR(r.Number).Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        return new EmployeeVariableListVm
        {
            Rows = rows.OrderByDescending(r => r.Date).ThenByDescending(r => r.Number).ToList(),
            From = from, To = to, EmployeeId = employeeId, VariableId = variableId, Effect = effect, Q = q,
            Employees = await _db.Employees.Where(e => e.IsActive).OrderBy(e => e.FullName)
                .Select(e => new SelectListItem { Value = e.Id.ToString(), Text = e.FullName }).ToListAsync(ct),
            Variables = variables.Select(v => new SelectListItem { Value = v.Id.ToString(), Text = $"{v.Name} ({v.Effect.Sign()})" }).ToList()
        };
    }

    // ---------- Add / edit ----------
    [HttpGet]
    public async Task<IActionResult> Form(Guid? id, CancellationToken ct)
    {
        if (!CanManage()) return Forbid();
        if (id is null) return PartialView("_EmployeeVariableForm", await FillAsync(new EmployeeVariableFormModel(), null, ct));

        var v = await _db.EmployeeVariables.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (v is null) return NotFound();
        return PartialView("_EmployeeVariableForm", await FillAsync(new EmployeeVariableFormModel
        {
            Id = v.Id, Date = v.Date, EmployeeId = v.EmployeeId, HrVariableId = v.HrVariableId, Amount = v.Amount, Notes = v.Notes
        }, v, ct));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Form(EmployeeVariableFormModel model, CancellationToken ct)
    {
        if (!CanManage()) return Forbid();

        EmployeeVariable? existing = null;
        if (model.Id != Guid.Empty)
        {
            existing = await _db.EmployeeVariables.FirstOrDefaultAsync(x => x.Id == model.Id, ct);
            if (existing is null) return NotFound();
        }

        var variable = model.HrVariableId is Guid vid ? await _db.HrVariables.FirstOrDefaultAsync(v => v.Id == vid, ct) : null;
        // An inactive variable can't be picked for a new entry — an existing entry may keep the one it already has.
        if (model.HrVariableId.HasValue && (variable is null || (!variable.IsActive && existing?.HrVariableId != variable.Id)))
            ModelState.AddModelError(nameof(model.HrVariableId), "المتغير غير متاح.");
        var keepEmp = existing?.EmployeeId;
        if (model.EmployeeId is Guid eid && !await _db.Employees.AnyAsync(e => e.Id == eid && (e.IsActive || e.Id == keepEmp), ct))
            ModelState.AddModelError(nameof(model.EmployeeId), "الموظف غير موجود.");
        if (!ModelState.IsValid) return PartialView("_EmployeeVariableForm", await FillAsync(model, existing, ct));

        if (existing is not null)
        {
            // Changing the variable re-reads its effect; otherwise the entry keeps the effect it was saved with.
            if (existing.HrVariableId != variable!.Id) existing.Effect = variable.Effect;
            existing.Date = model.Date; existing.EmployeeId = model.EmployeeId!.Value; existing.HrVariableId = variable.Id;
            existing.Amount = model.Amount; existing.Notes = model.Notes;
            await _db.SaveChangesAsync(ct);
            TempData["StatusMessage"] = $"تم تحديث المتغير {VAR(existing.Number)}.";
            return Json(new { ok = true });
        }

        // Year rule: VAR-{year}{4-digit seq} by the entry's date.
        long lo = YearSerial.Base(model.Date.Year, 4), hi = YearSerial.End(model.Date.Year, 4);
        var number = (int)YearSerial.Next(
            await _db.EmployeeVariables.Where(v => v.Number > lo && v.Number < hi).MaxAsync(v => (int?)v.Number, ct), model.Date.Year, 4);
        _db.EmployeeVariables.Add(new EmployeeVariable
        {
            Number = number, Date = model.Date, EmployeeId = model.EmployeeId!.Value, HrVariableId = variable!.Id,
            Effect = variable.Effect, Amount = model.Amount, Notes = model.Notes
        });
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم تسجيل المتغير {VAR(number)} ({variable.Name} {variable.Effect.Sign()}).";
        return Json(new { ok = true });
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.HrManage)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var v = await _db.EmployeeVariables.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (v is null) return NotFound();
        _db.EmployeeVariables.Remove(v);
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم حذف المتغير {VAR(v.Number)}.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<EmployeeVariableFormModel> FillAsync(EmployeeVariableFormModel m, EmployeeVariable? existing, CancellationToken ct)
    {
        // Active employees / variables, plus the ones the edited entry already uses.
        m.Employees = await _db.Employees.Where(e => e.IsActive || e.Id == m.EmployeeId).OrderBy(e => e.FullName)
            .Select(e => new SelectListItem { Value = e.Id.ToString(), Text = e.FullName }).ToListAsync(ct);
        var keepVar = existing?.HrVariableId;
        var vars = await _db.HrVariables.Where(v => v.IsActive || v.Id == keepVar)
            .OrderBy(v => v.Effect).ThenBy(v => v.Name).ToListAsync(ct);
        m.Variables = vars.Select(v => new SelectListItem { Value = v.Id.ToString(), Text = $"{v.Name} ({v.Effect.Sign()})" }).ToList();
        m.Effects = vars.ToDictionary(v => v.Id, v => v.Id == keepVar ? existing!.Effect : v.Effect);
        return m;
    }
}

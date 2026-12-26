using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Tasks.Models;

namespace RealState.Web.Areas.Tasks.Controllers;

/// <summary>«إعدادات المهام»: the tenant's task statuses (name, color, order, kind, default for new tasks).</summary>
[Area("Tasks")]
[Authorize(Policy = PermissionNames.TasksSettings)]
public class TaskSettingsController : Controller
{
    private readonly IApplicationDbContext _db;
    public TaskSettingsController(IApplicationDbContext db) => _db = db;

    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var all = await TaskStatuses.AllAsync(_db, ct);
        var counts = await _db.WorkTasks.Where(t => t.StatusId != null).GroupBy(t => t.StatusId!.Value)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return View(all.Select(s => new TaskStatusRow(s, counts.GetValueOrDefault(s.Id))).ToList());
    }

    [HttpGet]
    public async Task<IActionResult> StatusForm(Guid? id, CancellationToken ct)
    {
        if (id is null)
        {
            var next = (await _db.WorkTaskStatuses.MaxAsync(s => (int?)s.SortOrder, ct) ?? 0) + 1;
            return PartialView("_StatusDefForm", new TaskStatusFormModel { SortOrder = next });
        }
        var s = await _db.WorkTaskStatuses.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return NotFound();
        return PartialView("_StatusDefForm", new TaskStatusFormModel
        {
            Id = s.Id, Name = s.Name, Color = s.Color, Kind = s.Kind, SortOrder = s.SortOrder, IsDefault = s.IsDefault, IsActive = s.IsActive
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> StatusForm(TaskStatusFormModel model, CancellationToken ct)
    {
        model.Name = (model.Name ?? string.Empty).Trim();
        var all = await _db.WorkTaskStatuses.ToListAsync(ct);
        var current = model.Id == Guid.Empty ? null : all.FirstOrDefault(s => s.Id == model.Id);
        if (model.Id != Guid.Empty && current is null) return NotFound();

        if (all.Any(s => s.Id != model.Id && s.Name == model.Name))
            ModelState.AddModelError(nameof(model.Name), "اسم الحالة موجود بالفعل.");
        if (model.IsDefault && !model.IsActive)
            ModelState.AddModelError(nameof(model.IsActive), "الحالة الافتراضية يجب أن تكون مفعّلة.");
        if (current is { IsDefault: true } && !model.IsDefault)
            ModelState.AddModelError(nameof(model.IsDefault), "لتغيير الحالة الافتراضية اجعل حالة أخرى هي الافتراضية.");
        // Keep at least one active «منتهية» status, so a task can always be finished.
        var others = all.Where(s => s.Id != model.Id);
        if (!(model.IsActive && model.Kind == WorkTaskStatus.Completed) && !others.Any(s => s.IsActive && s.Kind == WorkTaskStatus.Completed))
            ModelState.AddModelError(nameof(model.Kind), "يجب أن تبقى حالة مفعّلة واحدة على الأقل من نوع «منتهية».");

        if (!ModelState.IsValid) return PartialView("_StatusDefForm", model);

        if (model.IsDefault)
            foreach (var s in all.Where(s => s.Id != model.Id && s.IsDefault)) s.IsDefault = false;

        if (current is null)
            _db.WorkTaskStatuses.Add(new WorkTaskStatusDef
            {
                Name = model.Name, Color = model.Color.ToLowerInvariant(), Kind = model.Kind, SortOrder = model.SortOrder,
                IsDefault = model.IsDefault, IsActive = model.IsActive
            });
        else
        {
            var kindChanged = current.Kind != model.Kind;
            current.Name = model.Name; current.Color = model.Color.ToLowerInvariant(); current.Kind = model.Kind;
            current.SortOrder = model.SortOrder; current.IsDefault = model.IsDefault; current.IsActive = model.IsActive;
            // Tasks in this status take its new kind (open / finished counts and overdue go by it).
            if (kindChanged)
                foreach (var t in await _db.WorkTasks.Where(t => t.StatusId == current.Id).ToListAsync(ct)) t.Status = model.Kind;
        }
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم حفظ الحالة «{model.Name}».";
        return Json(new { ok = true });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> StatusDelete(Guid id, CancellationToken ct)
    {
        var s = await _db.WorkTaskStatuses.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return RedirectToAction(nameof(Index));

        var used = await _db.WorkTasks.CountAsync(t => t.StatusId == id, ct);
        string? error =
            used > 0 ? $"لا يمكن حذف الحالة «{s.Name}» لأنها مستخدمة في {used} مهمة. يمكنك إيقافها بدلًا من الحذف." :
            s.IsDefault ? $"لا يمكن حذف «{s.Name}» لأنها الحالة الافتراضية للمهام الجديدة." :
            s.Kind == WorkTaskStatus.Completed && s.IsActive &&
                !await _db.WorkTaskStatuses.AnyAsync(x => x.Id != id && x.IsActive && x.Kind == WorkTaskStatus.Completed, ct)
                ? "يجب أن تبقى حالة مفعّلة واحدة على الأقل من نوع «منتهية»." : null;
        if (error is not null)
        {
            TempData["ErrorMessage"] = error;
            return RedirectToAction(nameof(Index));
        }

        _db.WorkTaskStatuses.Remove(s);
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم حذف الحالة «{s.Name}».";
        return RedirectToAction(nameof(Index));
    }
}

using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Interfaces;

namespace RealState.Web.Areas.Contracting.Controllers;

public class ContractorClassificationFormModel
{
    public Guid Id { get; set; }
    [Required(ErrorMessage = "اسم التصنيف مطلوب")][StringLength(150)][Display(Name = "اسم التصنيف")]
    public string Name { get; set; } = string.Empty;
}

public class ContractorClassificationRow
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Contractors { get; set; }
}

/// <summary>Contractor classifications / trades (تصنيفات المقاولين): نجار مسلح، نقاشة، مقاول عام …</summary>
internal static class ContractorClassifications
{
    /// <summary>
    /// The tenant's «مقاول عام», created when missing; every contractor without a classification is put on it (the
    /// migration did this for existing data — this covers companies created later).
    /// </summary>
    public static async Task<ContractorClassification> EnsureDefaultAsync(IApplicationDbContext db, CancellationToken ct)
    {
        var general = await db.ContractorClassifications.FirstOrDefaultAsync(c => c.Name == ContractorClassification.GeneralName, ct);
        var changed = false;
        if (general is null)
        {
            general = new ContractorClassification { Name = ContractorClassification.GeneralName };
            db.ContractorClassifications.Add(general);
            changed = true;
        }
        foreach (var c in await db.Contractors.Where(c => c.ClassificationId == null).ToListAsync(ct))
        {
            c.ClassificationId = general.Id;
            changed = true;
        }
        if (changed) await db.SaveChangesAsync(ct);
        return general;
    }

    public static async Task<List<SelectListItem>> OptionsAsync(IApplicationDbContext db, Guid? selected, CancellationToken ct) =>
        (await db.ContractorClassifications.OrderBy(c => c.Name).Select(c => new { c.Id, c.Name }).ToListAsync(ct))
        .Select(c => new SelectListItem(c.Name, c.Id.ToString(), c.Id == selected)).ToList();
}

[Area("Contracting")]
[Authorize(Policy = PermissionNames.ContractingView)]
public class ContractorClassificationsController : Controller
{
    private readonly IApplicationDbContext _db;
    public ContractorClassificationsController(IApplicationDbContext db) => _db = db;

    private bool Can(string permission) => User.HasClaim("permission", permission);

    public async Task<IActionResult> Index(CancellationToken ct)
    {
        await ContractorClassifications.EnsureDefaultAsync(_db, ct);
        var counts = await _db.Contractors.Where(c => c.ClassificationId != null)
            .GroupBy(c => c.ClassificationId!.Value).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var rows = (await _db.ContractorClassifications.OrderBy(c => c.Name).ToListAsync(ct))
            .Select(c => new ContractorClassificationRow { Id = c.Id, Name = c.Name, Contractors = counts.GetValueOrDefault(c.Id) })
            .ToList();
        return View(rows);
    }

    [HttpGet]
    public async Task<IActionResult> Form(Guid? id, CancellationToken ct)
    {
        if (!Can(id is null ? PermissionNames.ContractingCreate : PermissionNames.ContractingEdit)) return Forbid();
        if (id is null) return PartialView("_ClassificationForm", new ContractorClassificationFormModel());
        var c = await _db.ContractorClassifications.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return NotFound();
        return PartialView("_ClassificationForm", new ContractorClassificationFormModel { Id = c.Id, Name = c.Name });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Form(ContractorClassificationFormModel model, CancellationToken ct)
    {
        if (!Can(model.Id == Guid.Empty ? PermissionNames.ContractingCreate : PermissionNames.ContractingEdit)) return Forbid();
        model.Name = (model.Name ?? string.Empty).Trim();
        if (await _db.ContractorClassifications.AnyAsync(c => c.Id != model.Id && c.Name == model.Name, ct))
            ModelState.AddModelError(nameof(model.Name), "يوجد تصنيف بنفس الاسم.");
        if (!ModelState.IsValid) return PartialView("_ClassificationForm", model);

        if (model.Id == Guid.Empty)
            _db.ContractorClassifications.Add(new ContractorClassification { Name = model.Name });
        else
        {
            var c = await _db.ContractorClassifications.FirstOrDefaultAsync(x => x.Id == model.Id, ct);
            if (c is null) return NotFound();
            c.Name = model.Name;
        }
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم حفظ التصنيف «{model.Name}».";
        return Json(new { ok = true });
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.ContractingDelete)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var c = await _db.ContractorClassifications.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return RedirectToAction(nameof(Index));
        var used = await _db.Contractors.CountAsync(x => x.ClassificationId == id, ct);
        if (used > 0)
            TempData["ErrorMessage"] = $"لا يمكن حذف التصنيف «{c.Name}» لأنه مرتبط بـ{used} مقاول — غيّر تصنيفهم أولًا.";
        else
        {
            _db.ContractorClassifications.Remove(c);
            await _db.SaveChangesAsync(ct);
            TempData["StatusMessage"] = $"تم حذف التصنيف «{c.Name}».";
        }
        return RedirectToAction(nameof(Index));
    }
}

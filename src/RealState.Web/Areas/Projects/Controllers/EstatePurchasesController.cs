using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Accounting;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Projects.Models;

namespace RealState.Web.Areas.Projects.Controllers;

/// <summary>
/// «عقد شراء العقار» of a «شراء و بيع» project: the building bought from a supplier to resell its units. Like a purchase
/// invoice, it is a supplier obligation charged to the project as an expense (Dr المشتريات — the project / Cr the supplier)
/// and shows on the supplier's statement; the supplier is paid from their account page. The schedule is the agreed payment
/// plan (due dates).
/// </summary>
[Area("Projects")]
[Authorize(Policy = PermissionNames.ProjectsView)]
public class EstatePurchasesController : Controller
{
    private const string ScheduleKey = "ManualSchedule";

    private readonly IApplicationDbContext _db;
    private readonly IAccountingService _accounting;
    public EstatePurchasesController(IApplicationDbContext db, IAccountingService accounting)
    {
        _db = db; _accounting = accounting;
    }

    private IActionResult BackToProject(Guid projectId) => Redirect(Url.Action("Details", "Projects", new { id = projectId }) + "#purchase");

    // ---------- Create / edit ----------
    [HttpGet]
    [Authorize(Policy = PermissionNames.ProjectsEdit)]
    public async Task<IActionResult> Form(Guid projectId, CancellationToken ct)
    {
        var project = await _db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null) return NotFound();
        if (!project.IsBuySell) return BadRequest();

        var model = new EstatePurchaseFormModel { ProjectId = project.Id, ProjectName = project.Name };
        var purchase = await _db.RealEstatePurchases.FirstOrDefaultAsync(x => x.ProjectId == projectId, ct);
        if (purchase is not null)
        {
            model.Id = purchase.Id; model.SupplierId = purchase.SupplierId; model.PurchaseDate = purchase.PurchaseDate;
            model.Description = purchase.Description;
            model.TotalPrice = purchase.TotalPrice; model.Notes = purchase.Notes; model.Step = purchase.Step;
            model.InstallmentsCount = purchase.InstallmentsCount;
            model.FirstInstallmentDate = purchase.FirstInstallmentDate ?? model.FirstInstallmentDate;
            foreach (var i in (await ScheduleAsync(purchase.Id, ct)).Where(i => !i.IsAuto))
            {
                model.ManualTypes.Add(i.Type); model.ManualDates.Add(i.DueDate); model.ManualAmounts.Add(i.Amount);
            }
        }
        return PartialView("_EstatePurchaseForm", await FillAsync(model, ct));
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.ProjectsEdit)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Form(EstatePurchaseFormModel model, CancellationToken ct)
    {
        var project = await _db.Projects.FirstOrDefaultAsync(p => p.Id == model.ProjectId, ct);
        if (project is null) return NotFound();
        if (!project.IsBuySell) return BadRequest();
        model.ProjectName = project.Name;

        var purchase = await _db.RealEstatePurchases.FirstOrDefaultAsync(x => x.ProjectId == project.Id, ct);
        if (purchase is not null && purchase.Id != model.Id) return Conflict();   // one purchase per project

        if (model.SupplierId is null || !await _db.Suppliers.AnyAsync(s => s.Id == model.SupplierId && !s.IsDefaultCash, ct))
            ModelState.AddModelError(nameof(model.SupplierId), "اختر المورد (البائع).");
        if (model.PurchaseDate.Date > ClientTime.Today)
            ModelState.AddModelError(nameof(model.PurchaseDate), "لا يمكن تسجيل شراء بتاريخ مستقبلي.");
        model.Description = model.Description?.Trim();
        if (string.IsNullOrEmpty(model.Description) && !ModelState.ContainsKey(nameof(model.Description)))
            ModelState.AddModelError(nameof(model.Description), "التفاصيل مطلوبة");
        var schedule = BuildSchedule(model);
        if (!ModelState.IsValid) return PartialView("_EstatePurchaseForm", await FillAsync(model, ct));

        var isNew = purchase is null;
        if (purchase is null)
        {
            purchase = new RealEstatePurchase { ProjectId = project.Id };
            _db.RealEstatePurchases.Add(purchase);
        }
        else
            _db.RealEstatePurchaseInstallments.RemoveRange(await _db.RealEstatePurchaseInstallments.Where(i => i.PurchaseId == purchase.Id).ToListAsync(ct));

        purchase.SupplierId = model.SupplierId!.Value;
        purchase.PurchaseDate = model.PurchaseDate;
        purchase.Description = model.Description!;
        purchase.TotalPrice = model.TotalPrice;
        purchase.InstallmentsCount = model.InstallmentsCount;
        purchase.Step = model.Step;
        purchase.FirstInstallmentDate = model.InstallmentsCount > 0 ? model.FirstInstallmentDate : null;
        purchase.Notes = model.Notes;
        var seq = new Dictionary<InstallmentType, int>();
        foreach (var r in schedule)
        {
            seq[r.Type] = seq.GetValueOrDefault(r.Type) + 1;
            _db.RealEstatePurchaseInstallments.Add(new RealEstatePurchaseInstallment
            {
                PurchaseId = purchase.Id, Number = seq[r.Type], Type = r.Type, IsAuto = r.IsAuto, DueDate = r.DueDate, Amount = r.Amount
            });
        }
        await _accounting.SyncEstatePurchaseAsync(purchase, ct);   // Dr المشتريات (المشروع) / Cr المورد
        // The project's «التعاقد على الشراء» stage — started and completed at the contract's date.
        var supName = await _db.Suppliers.Where(s => s.Id == purchase.SupplierId).Select(s => s.Name).FirstOrDefaultAsync(ct);
        var stageAdded = await ProjectStages.SyncPurchaseContractStageAsync(_db, project.Id, purchase.PurchaseDate,
            $"أُضيفت تلقائيًا مع عقد شراء العقار ({purchase.Description}) من المورد «{supName}» بقيمة {purchase.TotalPrice:N2} ج.م.", ct);
        await _db.SaveChangesAsync(ct);
        await ProjectStages.RecalcProjectActualsAsync(_db, project.Id, ct);   // the project's actual start / end follow its stages
        await _db.SaveChangesAsync(ct);

        TempData["StatusMessage"] = (isNew
            ? $"تم تسجيل عقد شراء العقار لمشروع «{project.Name}» بقيمة {purchase.TotalPrice:N2} ج.م على المورد، وجدول سداد من {schedule.Count} دفعة"
            : $"تم تعديل عقد شراء العقار لمشروع «{project.Name}»")
            + (stageAdded ? $"، وأُضيفت مرحلة «{ProjectStageDefaults.PurchaseContract}» بتاريخ العقد." : ".");
        return Json(new { ok = true });   // reloads the project page, which keeps its #purchase tab
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.ProjectsDelete)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid projectId, CancellationToken ct)
    {
        var purchase = await _db.RealEstatePurchases.FirstOrDefaultAsync(x => x.ProjectId == projectId, ct);
        if (purchase is null) return BackToProject(projectId);
        _db.RealEstatePurchaseInstallments.RemoveRange(await _db.RealEstatePurchaseInstallments.Where(i => i.PurchaseId == purchase.Id).ToListAsync(ct));
        await _accounting.RemoveObligationAsync(AccountingSources.EstatePurchase, purchase.Id, ct);   // the purchase entry
        _db.RealEstatePurchases.Remove(purchase);
        var stageRemoved = await ProjectStages.RemovePurchaseContractStageAsync(_db, projectId, ct);
        await _db.SaveChangesAsync(ct);
        if (stageRemoved)
        {
            await ProjectStages.RecalcProjectActualsAsync(_db, projectId, ct);
            await _db.SaveChangesAsync(ct);
        }
        TempData["StatusMessage"] = "تم حذف عقد شراء العقار وعكس قيده (خُصمت قيمته من رصيد المورد ومصاريف المشروع)"
            + (stageRemoved ? $" وحُذفت مرحلة «{ProjectStageDefaults.PurchaseContract}»." : ".");
        return BackToProject(projectId);
    }

    // ---------- Print (open in a new tab, Save as PDF) ----------
    [HttpGet]
    public async Task<IActionResult> Print(Guid projectId, CancellationToken ct)
    {
        var purchase = await _db.RealEstatePurchases.FirstOrDefaultAsync(x => x.ProjectId == projectId, ct);
        if (purchase is null) return NotFound();
        ViewBag.Project = await _db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, ct);
        ViewBag.Supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == purchase.SupplierId, ct);
        ViewBag.Schedule = await ScheduleAsync(purchase.Id, ct);
        return View("PrintContract", purchase);
    }

    // ---------- helpers ----------
    private sealed record ScheduleRow(DateTime DueDate, decimal Amount, InstallmentType Type, bool IsAuto);

    /// <summary>The hand-entered rows, then «تلقائي للمتبقي»: what's left split into equal installments — the same rules as the
    /// sale contract form. Adds model errors when the rows don't add up to the price.</summary>
    private List<ScheduleRow> BuildSchedule(EstatePurchaseFormModel model)
    {
        var rows = new List<ScheduleRow>();
        var count = Math.Max(model.ManualDates.Count, model.ManualAmounts.Count);
        for (var i = 0; i < count; i++)
        {
            var date = i < model.ManualDates.Count ? model.ManualDates[i] : null;
            var amount = i < model.ManualAmounts.Count ? model.ManualAmounts[i] : null;
            var type = (i < model.ManualTypes.Count ? model.ManualTypes[i] : null) ?? InstallmentType.Installment;
            if (type == InstallmentType.Maintenance) type = InstallmentType.Installment;   // no صيانة on a purchase
            if (date is null && amount is null) continue;
            if (date is null || amount is null || amount <= 0)
            {
                ModelState.AddModelError(ScheduleKey, $"الصف {i + 1}: أدخل التاريخ وقيمة أكبر من صفر.");
                continue;
            }
            rows.Add(new ScheduleRow(date.Value.Date, Math.Round(amount.Value, 2), type, false));
        }

        var remaining = model.TotalPrice - rows.Sum(r => r.Amount);
        if (remaining < -0.005m)
            ModelState.AddModelError(ScheduleKey, $"مجموع الدفعات ({rows.Sum(r => r.Amount):N2}) يتجاوز سعر الشراء ({model.TotalPrice:N2} ج.م) بمقدار {-remaining:N2}.");
        else if (remaining > 0.005m && model.InstallmentsCount <= 0)
            ModelState.AddModelError(ScheduleKey, $"المتبقي ({remaining:N2} ج.م) غير موزّع — أدخل عدد الأقساط التلقائية أو أضف دفعات يدوية.");
        else if (remaining > 0.005m)
        {
            var n = model.InstallmentsCount;
            var per = Math.Round(remaining / n, 2);
            var months = model.Step.Months();
            for (var i = 1; i <= n; i++)
                rows.Add(new ScheduleRow(model.FirstInstallmentDate.Date.AddMonths(months * (i - 1)),
                    i == n ? remaining - per * (n - 1) : per, InstallmentType.Installment, true));
        }
        if (rows.Count > 600) ModelState.AddModelError(ScheduleKey, "عدد الدفعات بين 0 و600.");
        return rows.OrderBy(r => r.DueDate).ThenBy(r => r.Type == InstallmentType.DownPayment ? 0 : 1).ThenBy(r => r.IsAuto).ToList();
    }

    private Task<List<RealEstatePurchaseInstallment>> ScheduleAsync(Guid purchaseId, CancellationToken ct)
        => _db.RealEstatePurchaseInstallments.Where(i => i.PurchaseId == purchaseId)
            .OrderBy(i => i.DueDate).ThenBy(i => i.Type == InstallmentType.DownPayment ? 0 : 1).ThenBy(i => i.Number).ToListAsync(ct);

    private async Task<EstatePurchaseFormModel> FillAsync(EstatePurchaseFormModel model, CancellationToken ct)
    {
        // The built-in «مورد نقدي» is for cash invoices only — a building is bought from a named seller.
        model.Suppliers = await _db.Suppliers.Where(s => !s.IsDefaultCash).OrderBy(s => s.Name)
            .Select(s => new SelectListItem { Value = s.Id.ToString(), Text = s.Name }).ToListAsync(ct);
        return model;
    }
}

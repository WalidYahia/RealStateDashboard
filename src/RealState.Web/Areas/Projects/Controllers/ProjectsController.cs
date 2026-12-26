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
using RealState.Web.Areas.Sales.Models;

namespace RealState.Web.Areas.Projects.Controllers;

[Area("Projects")]
[Authorize(Policy = PermissionNames.ProjectsView)]
public class ProjectsController : Controller
{
    private bool Can(string permission) => User.HasClaim("permission", permission);

    private static readonly string[] ImageTypes = { "image/png", "image/jpeg", "image/gif", "image/webp" };
    private static readonly string[] AttachmentTypes =
    {
        "image/png", "image/jpeg", "image/gif", "image/webp",
        "application/pdf", "text/plain",
        "application/msword", "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        "application/vnd.ms-excel", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
    };
    private const long MaxImageBytes = 3 * 1024 * 1024;   // 3 MB
    private const long MaxFileBytes = 15 * 1024 * 1024;   // 15 MB

    private readonly IApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly IAccountingService _accounting;
    private readonly ISafeBalanceGuard _guard;
    public ProjectsController(IApplicationDbContext db, ICurrentUserService currentUser, IAccountingService accounting, ISafeBalanceGuard guard)
    {
        _db = db;
        _currentUser = currentUser;
        _accounting = accounting;
        _guard = guard;
    }

    // ---------- All-projects summary print ----------
    [HttpGet]
    public async Task<IActionResult> PrintAll(CancellationToken ct)
    {
        var projects = await _db.Projects.OrderBy(p => p.Code).ToListAsync(ct);
        var ids = projects.Select(p => p.Id).ToList();

        var unitStats = (await _db.ProjectUnits.Where(u => ids.Contains(u.ProjectId))
            .GroupBy(u => u.ProjectId)
            .Select(g => new { g.Key, Total = g.Count(), Sold = g.Count(x => x.Status == UnitStatus.Sold) }).ToListAsync(ct))
            .ToDictionary(x => x.Key, x => (x.Total, x.Sold));
        var stageCounts = (await _db.ProjectStages.Where(s => ids.Contains(s.ProjectId))
            .GroupBy(s => s.ProjectId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct))
            .ToDictionary(x => x.Key, x => x.Count);

        var expByProject = await ProjectExpenses.TotalsAsync(_db, ids, ct);

        var typeNames = await _db.ProjectTypes.ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        var rows = projects.Select(p => new ProjectSummaryRow
        {
            Code = p.Code, Name = p.Name, Type = p.Type, TypeName = TypeName(p, typeNames), Location = p.Location,
            UnitsTotal = unitStats.TryGetValue(p.Id, out var u) ? u.Total : 0,
            UnitsSold = unitStats.TryGetValue(p.Id, out var u2) ? u2.Sold : 0,
            StagesCount = stageCounts.TryGetValue(p.Id, out var sc) ? sc : 0,
            TotalExpenses = expByProject.TryGetValue(p.Id, out var ex) ? ex : 0,
            PlannedEnd = p.PlannedEndDate, ActualEnd = p.ActualEndDate
        }).ToList();

        ViewBag.TenantId = _currentUser.TenantId;
        return View("PrintAll", rows);
    }

    // ---------- Dashboard + list ----------
    public async Task<IActionResult> Index(DateTime? from, DateTime? to, CancellationToken ct)
    {
        // Projects are long-lived — on a fresh open default to the last year; explicit filters are respected.
        if (Request.Query.Count == 0) { from = ClientTime.Today.AddYears(-1); to = ClientTime.Today.AddDays(1).AddMinutes(-1); }
        var pq = _db.Projects.AsQueryable();
        if (from.HasValue) pq = pq.Where(p => p.CreatedAt >= from.Value.Date);
        if (to.HasValue) pq = pq.Where(p => p.CreatedAt < to.Value.Date.AddDays(1));
        var projects = await pq.OrderBy(p => p.Code).ToListAsync(ct);
        var ids = projects.Select(p => p.Id).ToList();

        var unitStats = await _db.ProjectUnits
            .Where(u => ids.Contains(u.ProjectId))
            .GroupBy(u => u.ProjectId)
            .Select(g => new
            {
                ProjectId = g.Key,
                Total = g.Count(),
                Sold = g.Count(x => x.Status == UnitStatus.Sold),
                Available = g.Count(x => x.Status == UnitStatus.Available),
            })
            .ToListAsync(ct);
        var us = unitStats.ToDictionary(x => x.ProjectId);

        var stageCounts = await _db.ProjectStages
            .Where(s => ids.Contains(s.ProjectId))
            .GroupBy(s => s.ProjectId).Select(g => new { g.Key, Count = g.Count() })
            .ToListAsync(ct);
        var sc = stageCounts.ToDictionary(x => x.Key, x => x.Count);
        var typeNames = await _db.ProjectTypes.ToDictionaryAsync(t => t.Id, t => t.Name, ct);

        var items = projects.Select(p =>
        {
            us.TryGetValue(p.Id, out var u);
            return new ProjectListItem
            {
                Id = p.Id, Code = p.Code, Name = p.Name, Type = p.Type, TypeName = TypeName(p, typeNames), Location = p.Location,
                IsBuySell = p.IsBuySell, HasHero = p.HeroImageData != null, PlannedEndDate = p.PlannedEndDate, ActualEndDate = p.ActualEndDate,
                UnitsTotal = u?.Total ?? 0, UnitsSold = u?.Sold ?? 0, UnitsAvailable = u?.Available ?? 0,
                StagesCount = sc.TryGetValue(p.Id, out var n) ? n : 0
            };
        }).ToList();

        var vm = new ProjectsIndexVm
        {
            Projects = items,
            TotalProjects = items.Count,
            Buildings = items.Count(i => i.Type == ProjectType.Building),
            Malls = items.Count(i => i.Type == ProjectType.Mall),
            Lands = items.Count(i => i.Type == ProjectType.Land),
            BuySell = projects.Count(p => p.IsBuySell),
            TotalUnits = items.Sum(i => i.UnitsTotal),
            SoldUnits = items.Sum(i => i.UnitsSold),
            AvailableUnits = items.Sum(i => i.UnitsAvailable),
            From = from,
            To = to,
        };
        return View(vm);
    }

    // ---------- Details ----------
    // from / to / status filter the «عقود البيع» tab only (all of the project's contracts by default).
    public async Task<IActionResult> Details(Guid id, DateTime? from, DateTime? to, List<SaleContractState>? status, CancellationToken ct)
    {
        var vm = await BuildDetailsVmAsync(id, ct);
        if (vm is null) return NotFound();
        if (Can(PermissionNames.PartnershipsView))
        {
            vm.ShowPartners = true;
            DateTime day = ClientTime.Today, next = day.AddDays(1);
            vm.Partnership = await _db.PartnershipAgreements.Include(a => a.Members)
                .Where(a => a.ProjectId == id && a.EffectiveFrom < next && (a.EffectiveTo == null || a.EffectiveTo >= day))
                .OrderByDescending(a => a.EffectiveFrom).ThenByDescending(a => a.Version).FirstOrDefaultAsync(ct);
            if (vm.Partnership is not null)
            {
                foreach (var o in await _db.CompanyOwners.Select(o => new { o.Id, o.Name }).ToListAsync(ct)) vm.PartnerNames[o.Id] = o.Name;
                foreach (var p in await _db.ExternalPartners.Select(p => new { p.Id, p.Name }).ToListAsync(ct)) vm.PartnerNames[p.Id] = p.Name;
                if (Can(PermissionNames.ReportsProjectProfits))
                    vm.PartnersNetProfit = (await RealState.Web.Areas.Reports.Controllers.ProjectProfitsController.BuildAsync(_db, id, ct)).TotNetProfit;
            }
        }
        if (Can(PermissionNames.ProjectsContracts))
            vm.Contracts = new RealState.Web.Areas.Sales.Models.SalesListVm
            {
                Rows = await RealState.Web.Areas.Sales.SaleRows.BuildAsync(_db, from, to, status, id, ct),
                From = from, To = to, Status = status ?? new()
            };
        return View(vm);
    }

    // ---- «عقود البيع» tab exports (same filters as the tab) ----
    [HttpGet]
    [Authorize(Policy = PermissionNames.ProjectsContracts)]
    public async Task<IActionResult> PrintContracts(Guid id, DateTime? from, DateTime? to, List<SaleContractState>? status, CancellationToken ct)
    {
        var project = await _db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();
        ViewBag.Project = project;
        ViewBag.TenantId = _currentUser.TenantId;
        return View("PrintContracts", new RealState.Web.Areas.Sales.Models.SalesListVm
        {
            Rows = await RealState.Web.Areas.Sales.SaleRows.BuildAsync(_db, from, to, status, id, ct),
            From = from, To = to, Status = status ?? new()
        });
    }

    [HttpGet]
    [Authorize(Policy = PermissionNames.ProjectsContracts)]
    public async Task<IActionResult> ContractsExcel(Guid id, DateTime? from, DateTime? to, List<SaleContractState>? status, CancellationToken ct)
    {
        var project = await _db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();
        var rows = await RealState.Web.Areas.Sales.SaleRows.BuildAsync(_db, from, to, status, id, ct);
        var headers = new[] { "الكود", "الحالة", "العميل", "الوحدة", "تاريخ العقد", "تاريخ الاستلام", "الإجمالي", "المدفوع", "المتبقي", "مستحق للعميل" };
        var data = rows.Select(r => (IReadOnlyList<object?>)new object?[]
        {
            r.Code, r.IsCancelled ? "مفسوخ" : "ساري", r.Customer, r.Unit, r.ContractDate.ToString("yyyy/MM/dd", System.Globalization.CultureInfo.InvariantCulture), r.ReceiveDate.ToString("yyyy/MM/dd", System.Globalization.CultureInfo.InvariantCulture),
            r.TotalPrice, r.Paid, r.Remaining, r.RefundRemaining > 0 ? r.RefundRemaining : null
        });
        var totals = new object?[] { $"الإجمالي ({rows.Count} عقد)", null, null, null, null, null,
            rows.Sum(r => r.TotalPrice), rows.Sum(r => r.Paid), rows.Sum(r => r.Remaining), null };
        var name = string.Join("_", $"عقود البيع - {project.Name}".Split(Path.GetInvalidFileNameChars()));
        return RealState.Web.Common.Xlsx.File($"{name}.xlsx", "عقود البيع", headers, data, totals);
    }

    private async Task<ProjectDetailsVm?> BuildDetailsVmAsync(Guid id, CancellationToken ct)
    {
        var project = await _db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return null;

        var typeName = project.ProjectTypeId is Guid tid
            ? (await _db.ProjectTypes.Where(t => t.Id == tid).Select(t => t.Name).FirstOrDefaultAsync(ct) ?? project.Type.Ar())
            : project.Type.Ar();

        var vm = new ProjectDetailsVm
        {
            Project = project,
            TypeName = typeName,
            Units = await _db.ProjectUnits.Where(u => u.ProjectId == id).OrderBy(u => u.Number).ToListAsync(ct),
            Attachments = await _db.ProjectAttachments.Where(a => a.ProjectId == id).OrderByDescending(a => a.CreatedAt).ToListAsync(ct),
            Stages = await _db.ProjectStages.Where(s => s.ProjectId == id).OrderBy(s => s.PlannedStartDate).ThenBy(s => s.CreatedAt).ToListAsync(ct),
        };

        var stageIds0 = vm.Stages.Select(s => s.Id).ToList();
        vm.StageActivityCounts = (await _db.StageActivities.Where(a => stageIds0.Contains(a.StageId))
            .GroupBy(a => a.StageId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct))
            .ToDictionary(x => x.Key, x => x.Count);

        // Project expenses = expense movements charged to this project + its purchase invoices (نقدي / آجل).
        vm.Expenses = await ProjectExpenses.ForProjectsAsync(_db, new[] { id }, ct);
        vm.TotalExpenses = vm.Expenses.Sum(e => e.Amount);
        vm.LastExpenseDate = vm.Expenses.Count > 0 ? vm.Expenses.Max(e => e.Date) : null;

        // Current stage: an in-progress stage (actual start passed, not yet ended), else the last started, else the earliest planned.
        var today = ClientTime.Today;
        vm.CurrentStage =
            vm.Stages.Where(s => s.ActualStartDate.HasValue && s.ActualStartDate.Value.Date <= today
                                 && (!s.ActualEndDate.HasValue || s.ActualEndDate.Value.Date >= today))
                     .OrderByDescending(s => s.ActualStartDate).FirstOrDefault()
            ?? vm.Stages.Where(s => s.ActualStartDate.HasValue).OrderByDescending(s => s.ActualStartDate).FirstOrDefault()
            ?? vm.Stages.OrderBy(s => s.PlannedStartDate).FirstOrDefault();

        // «شراء و بيع»: the building purchase and its payment plan (paid from the supplier's account, like invoices).
        if (project.IsBuySell
            && await _db.RealEstatePurchases.FirstOrDefaultAsync(x => x.ProjectId == id, ct) is { } purchase)
        {
            vm.Purchase = purchase;
            vm.PurchaseSupplierName = await _db.Suppliers.Where(s => s.Id == purchase.SupplierId).Select(s => s.Name).FirstOrDefaultAsync(ct);
            vm.PurchaseSchedule = await _db.RealEstatePurchaseInstallments.Where(i => i.PurchaseId == purchase.Id)
                .OrderBy(i => i.DueDate).ThenBy(i => i.Type == InstallmentType.DownPayment ? 0 : 1).ThenBy(i => i.Number).ToListAsync(ct);
        }

        // Delay notes (any stage started/ended later than planned).
        foreach (var s in vm.Stages)
        {
            if (s.PlannedStartDate.HasValue && s.ActualStartDate.HasValue && s.ActualStartDate.Value.Date > s.PlannedStartDate.Value.Date)
                vm.DelayedStageNotes.Add($"{s.Name}: تأخر البدء {(s.ActualStartDate.Value.Date - s.PlannedStartDate.Value.Date).Days} يوم");
            if (s.PlannedEndDate.HasValue && s.ActualEndDate.HasValue && s.ActualEndDate.Value.Date > s.PlannedEndDate.Value.Date)
                vm.DelayedStageNotes.Add($"{s.Name}: تأخر الانتهاء {(s.ActualEndDate.Value.Date - s.PlannedEndDate.Value.Date).Days} يوم");
        }

        return vm;
    }

    // ---------- Project expenses (المصاريف tab) ----------
    [HttpGet]
    [Authorize(Policy = PermissionNames.ProjectsEdit)]
    public async Task<IActionResult> ExpenseForm(Guid projectId, CancellationToken ct)
        => PartialView("_ProjectExpenseForm", new ProjectExpenseFormModel { ProjectId = projectId, Safes = await SafesAsync(ct) });

    [HttpPost]
    [Authorize(Policy = PermissionNames.ProjectsEdit)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ExpenseForm(ProjectExpenseFormModel model, CancellationToken ct)
    {
        if (model.SafeId is null || !await _db.Safes.AnyAsync(s => s.Id == model.SafeId && s.IsActive, ct))
            ModelState.AddModelError(nameof(model.SafeId), "اختر خزنة صالحة.");
        var project = await _db.Projects.FirstOrDefaultAsync(p => p.Id == model.ProjectId, ct);
        if (project is null) return NotFound();
        if (ModelState.IsValid && await _guard.CheckWithdrawalAsync(model.SafeId!.Value, model.Value, ct) is string overdraw)
            ModelState.AddModelError(nameof(model.Value), overdraw);   // «سحب على المكشوف»
        if (!ModelState.IsValid) { model.Safes = await SafesAsync(ct); return PartialView("_ProjectExpenseForm", model); }

        var desc = string.IsNullOrWhiteSpace(model.Description)
            ? $"مصروف مشروع {project.Name}"
            : $"{model.Description} — مشروع {project.Name}";
        await _accounting.AddTransactionAsync(model.SafeId!.Value, TxnType.Expense, TxnSource.ProjectExpense,
            model.Value, model.Date, desc, projectId: project.Id, ct: ct);
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم تسجيل مصروف بقيمة {model.Value:N0} ج.م لمشروع {project.Name}.";
        return Json(new { ok = true });
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.ProjectsEdit)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ExpenseDelete(Guid id, Guid projectId, CancellationToken ct)
    {
        // Only manual project expenses (no stage/installment link) may be deleted here.
        var t = await _db.SafeTransactions.FirstOrDefaultAsync(
            x => x.Id == id && x.Type == TxnType.Expense && x.Source == TxnSource.ProjectExpense && x.StageExpenseId == null, ct);
        if (t is not null) { await _accounting.RemoveTransactionAsync(t, ct); await _db.SaveChangesAsync(ct); TempData["StatusMessage"] = "تم حذف المصروف."; }
        return RedirectToAction(nameof(Details), new { id = projectId });
    }

    private async Task<List<SelectListItem>> SafesAsync(CancellationToken ct) =>
        await _db.Safes.Where(s => s.IsActive).OrderBy(s => s.Name)
            .Select(s => new SelectListItem { Value = s.Id.ToString(), Text = s.Name }).ToListAsync(ct);

    // ---------- Print (open in new tab, Save as PDF) ----------
    [HttpGet]
    public async Task<IActionResult> PrintSummary(Guid id, CancellationToken ct)
    {
        var vm = await BuildDetailsVmAsync(id, ct);
        if (vm is null) return NotFound();
        var stageIds = vm.Stages.Select(s => s.Id).ToList();
        vm.StageActivities = (await _db.StageActivities.Where(a => stageIds.Contains(a.StageId))
                .OrderBy(a => a.Date).ThenBy(a => a.CreatedAt).ToListAsync(ct))
            .GroupBy(a => a.StageId).ToDictionary(g => g.Key, g => g.ToList());
        ViewBag.TenantId = _currentUser.TenantId;
        return View("PrintSummary", vm);
    }

    [HttpGet]
    [Authorize(Policy = PermissionNames.ProjectsUnits)]
    public async Task<IActionResult> PrintUnits(Guid id, CancellationToken ct)
    {
        var project = await _db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();
        ViewBag.Project = project;
        var units = await _db.ProjectUnits.Where(u => u.ProjectId == id).OrderBy(u => u.Number).ToListAsync(ct);
        return View("PrintUnits", units);
    }

    [HttpGet]
    [Authorize(Policy = PermissionNames.ProjectsAttachments)]
    public async Task<IActionResult> PrintAttachments(Guid id, CancellationToken ct)
    {
        var project = await _db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();
        ViewBag.Project = project;
        var atts = await _db.ProjectAttachments.Where(a => a.ProjectId == id).OrderByDescending(a => a.CreatedAt).ToListAsync(ct);
        return View("PrintAttachments", atts);
    }

    // ---------- Create / edit (modal) ----------
    [HttpGet]
    public async Task<IActionResult> Form(Guid? id, CancellationToken ct)
    {
        if (!Can(id is null ? PermissionNames.ProjectsCreate : PermissionNames.ProjectsEdit)) return Forbid();
        if (id is null) return PartialView("_ProjectForm", new ProjectFormModel { Types = await ProjectTypesAsync(ct) });
        var p = await _db.Projects.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return NotFound();
        return PartialView("_ProjectForm", new ProjectFormModel
        {
            Id = p.Id, Code = p.Code, Name = p.Name, ProjectTypeId = p.ProjectTypeId, Location = p.Location,
            PlannedStartDate = p.PlannedStartDate, ActualStartDate = p.ActualStartDate,
            PlannedEndDate = p.PlannedEndDate, ActualEndDate = p.ActualEndDate,
            Notes = p.Notes, HasHeroImage = p.HeroImageData != null, IsBuySell = p.IsBuySell,
            Types = await ProjectTypesAsync(ct)
        });
    }

    /// <summary>Active project-type definitions (from Settings) for the النوع dropdown.</summary>
    private async Task<List<SelectListItem>> ProjectTypesAsync(CancellationToken ct)
    {
        await ProjectTypeDefaults.EnsureAsync(_db, ct);   // covers tenants created after the seed migration
        return await _db.ProjectTypes.Where(t => t.IsActive).OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new SelectListItem { Value = t.Id.ToString(), Text = t.Name }).ToListAsync(ct);
    }

    /// <summary>Display name of a project's type — the chosen definition's name, falling back to the built-in label.</summary>
    private static string TypeName(Project p, IReadOnlyDictionary<Guid, string> names) =>
        p.ProjectTypeId is Guid id && names.TryGetValue(id, out var n) ? n : p.Type.Ar();

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Form(ProjectFormModel model, IFormFile? heroImage, CancellationToken ct)
    {
        if (!Can(model.Id == Guid.Empty ? PermissionNames.ProjectsCreate : PermissionNames.ProjectsEdit)) return Forbid();
        var (imgData, imgType) = await ReadImageAsync(heroImage, ct);

        // Project code is a mandatory, unique (per tenant) user input.
        model.Code = model.Code?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(model.Code)
            && await _db.Projects.AnyAsync(p => p.Id != model.Id && p.Code == model.Code, ct))
            ModelState.AddModelError(nameof(model.Code), "كود المشروع مستخدم بالفعل.");

        // Resolve the chosen settings-defined type; its BaseType keeps Project.Type (units/dashboard) in sync.
        var def = model.ProjectTypeId is null ? null
            : await _db.ProjectTypes.FirstOrDefaultAsync(t => t.Id == model.ProjectTypeId, ct);
        if (def is null) ModelState.AddModelError(nameof(model.ProjectTypeId), "اختر نوع مشروع صالحًا.");
        // The building purchase lives on the «شراء و بيع» tab — the option stays on while the project has one.
        if (model.Id != Guid.Empty && !model.IsBuySell && await _db.RealEstatePurchases.AnyAsync(x => x.ProjectId == model.Id, ct))
            ModelState.AddModelError(nameof(model.IsBuySell), "لا يمكن إلغاء خيار «شراء و بيع» والمشروع عليه عقد شراء — احذف عقد الشراء أولًا.");

        if (!ModelState.IsValid) { model.HasHeroImage = model.HasHeroImage || imgData != null; model.Types = await ProjectTypesAsync(ct); return PartialView("_ProjectForm", model); }

        if (model.Id == Guid.Empty)
        {
            // Actual start/end are computed from the stages (first started / last ended), never from this form.
            var project = new Project
            {
                Name = model.Name, Code = model.Code, ProjectTypeId = def!.Id, Type = def.BaseType, Location = model.Location,
                IsBuySell = model.IsBuySell,
                PlannedStartDate = model.PlannedStartDate, PlannedEndDate = model.PlannedEndDate,
                Notes = model.Notes, HeroImageData = imgData, HeroImageContentType = imgType
            };
            _db.Projects.Add(project);
        }
        else
        {
            var p = await _db.Projects.FirstOrDefaultAsync(x => x.Id == model.Id, ct);
            if (p is null) return NotFound();
            p.Name = model.Name; p.Code = model.Code; p.ProjectTypeId = def!.Id; p.Type = def.BaseType; p.Location = model.Location;
            p.IsBuySell = model.IsBuySell;
            p.PlannedStartDate = model.PlannedStartDate;
            p.PlannedEndDate = model.PlannedEndDate;
            p.Notes = model.Notes;
            if (imgData != null) { p.HeroImageData = imgData; p.HeroImageContentType = imgType; }
            else if (model.RemoveHeroImage) { p.HeroImageData = null; p.HeroImageContentType = null; }
        }

        await _db.SaveChangesAsync(ct);
        return Json(new { ok = true });
    }

    [HttpGet]
    public async Task<IActionResult> HeroImage(Guid id, CancellationToken ct)
    {
        var p = await _db.Projects.Where(x => x.Id == id).Select(x => new { x.HeroImageData, x.HeroImageContentType }).FirstOrDefaultAsync(ct);
        if (p?.HeroImageData is null) return NotFound();
        return File(p.HeroImageData, p.HeroImageContentType ?? "image/png");
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.ProjectsDelete)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var p = await _db.Projects.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return NotFound();

        // A project with any sale contract cannot be deleted (delete/handle the contracts first).
        var contractCount = await _db.SaleContracts.CountAsync(c => c.ProjectId == id, ct);
        if (contractCount > 0)
        {
            // Stay on the project page so the user sees the message in context.
            TempData["ErrorMessage"] = $"لا يمكن حذف المشروع «{p.Name}» لارتباطه بعقود بيع (عدد: {contractCount}). يجب حذف العقود المرتبطة أولًا.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // Partnerships, their partners' money and distributed profits stay readable: the project can't go from under them.
        if (await _db.PartnershipAgreements.AnyAsync(x => x.ProjectId == id, ct) || await _db.ProfitDistributions.AnyAsync(x => x.ProjectId == id, ct)
            || await _db.ProfitSharingAgreements.AnyAsync(x => x.ProjectId == id, ct) || await _db.CompanyInvestments.AnyAsync(x => x.ProjectId == id, ct))
        {
            TempData["ErrorMessage"] = $"لا يمكن حذف المشروع «{p.Name}» لارتباطه باتفاقية شراكة أو توزيع أرباح أو استثمار للشركة.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // Purchase invoices are supplier obligations (with journal entries + payments) — they must be handled first.
        var invoiceCount = await _db.PurchaseInvoices.CountAsync(i => i.ProjectId == id, ct);
        if (invoiceCount > 0)
        {
            TempData["ErrorMessage"] = $"لا يمكن حذف المشروع «{p.Name}» لارتباطه بفواتير مشتريات (عدد: {invoiceCount}). يجب حذف الفواتير المرتبطة أو نقلها لمشروع آخر أولًا.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // سمسرة: the building purchase is a supplier obligation with its own payments — it is removed from its own section.
        if (await _db.RealEstatePurchases.AnyAsync(x => x.ProjectId == id, ct))
        {
            TempData["ErrorMessage"] = $"لا يمكن حذف المشروع «{p.Name}» لارتباطه بعقد شراء العقار. احذف عقد الشراء أولًا (من تبويب «عقد الشراء»).";
            return RedirectToAction(nameof(Details), new { id });
        }

        // Work orders are contractor obligations (journal entries + payments whose cash movements carry the project) —
        // removing only the project's movements below would leave the contractor's ledger paid with no cash behind it.
        var workOrderCount = await _db.WorkOrders.CountAsync(o => o.ProjectId == id, ct);
        if (workOrderCount > 0)
        {
            TempData["ErrorMessage"] = $"لا يمكن حذف المشروع «{p.Name}» لارتباطه بأوامر شغل (عدد: {workOrderCount}). يجب حذف أوامر الشغل المرتبطة أولًا.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var stageIds = await _db.ProjectStages.Where(s => s.ProjectId == id).Select(s => s.Id).ToListAsync(ct);
        var orderIds = await _db.SupplierOrders.Where(o => o.ProjectId == id).Select(o => o.Id).ToListAsync(ct);

        // Reverse the project-charged money (stage expenses + supplier-order payments) — safe balances
        // recompute since they're derived from these transactions. Each also removes its journal entry.
        var projectTxns = await _db.SafeTransactions.Where(t => t.ProjectId == id).ToListAsync(ct);
        // Removing a project income takes money back out of its safe — «سحب على المكشوف» applies to the net change.
        if (await _guard.CheckChangesAsync(projectTxns.Select(t => (t.SafeId, t.Type == TxnType.Income ? -t.Amount : t.Amount)), ct) is string overdraw)
        {
            TempData["ErrorMessage"] = $"لا يمكن حذف المشروع «{p.Name}»: {overdraw}";
            return RedirectToAction(nameof(Details), new { id });
        }
        foreach (var t in projectTxns)
            await _accounting.RemoveTransactionAsync(t, ct);

        // Supplier orders tied to this project (+ their items and payments).
        _db.SupplierPayments.RemoveRange(await _db.SupplierPayments.Where(x => x.SupplierOrderId != null && orderIds.Contains(x.SupplierOrderId.Value)).ToListAsync(ct));
        _db.SupplierOrderItems.RemoveRange(await _db.SupplierOrderItems.Where(x => orderIds.Contains(x.SupplierOrderId)).ToListAsync(ct));
        foreach (var oid in orderIds) await _accounting.RemoveObligationAsync("SupplierOrder", oid, ct);   // legacy orders' purchase entries
        foreach (var inv in await _db.PurchaseInvoices.Where(i => i.PurchaseOrderId != null && orderIds.Contains(i.PurchaseOrderId!.Value)).ToListAsync(ct))
            inv.PurchaseOrderId = null;   // other projects' invoices that billed these orders just lose the link
        _db.SupplierOrders.RemoveRange(await _db.SupplierOrders.Where(o => o.ProjectId == id).ToListAsync(ct));

        // Stages + their activities/expenses, then units and attachments.
        _db.StageActivities.RemoveRange(await _db.StageActivities.Where(a => stageIds.Contains(a.StageId)).ToListAsync(ct));
        _db.StageExpenses.RemoveRange(await _db.StageExpenses.Where(e => stageIds.Contains(e.StageId)).ToListAsync(ct));
        _db.ProjectStages.RemoveRange(await _db.ProjectStages.Where(s => s.ProjectId == id).ToListAsync(ct));
        var delUnitIds = await _db.ProjectUnits.Where(u => u.ProjectId == id).Select(u => u.Id).ToListAsync(ct);
        _db.ProjectUnitAttachments.RemoveRange(await _db.ProjectUnitAttachments.Where(a => delUnitIds.Contains(a.UnitId)).ToListAsync(ct));
        foreach (var uid in delUnitIds) await _accounting.RemoveObligationAsync("UnitInventory", uid, ct);
        _db.ProjectUnits.RemoveRange(await _db.ProjectUnits.Where(u => u.ProjectId == id).ToListAsync(ct));
        _db.ProjectAttachments.RemoveRange(await _db.ProjectAttachments.Where(a => a.ProjectId == id).ToListAsync(ct));

        _db.Projects.Remove(p);
        await _db.SaveChangesAsync(ct);   // one transactional soft-delete of the whole graph

        TempData["StatusMessage"] = $"تم حذف المشروع «{p.Name}» وكل بياناته وعكس المصروفات المرتبطة به.";
        return RedirectToAction(nameof(Index));
    }

    // ---------- Units ----------
    [HttpGet]
    public async Task<IActionResult> UnitForm(Guid projectId, Guid? id, CancellationToken ct)
    {
        if (!Can(id is null ? PermissionNames.ProjectsCreate : PermissionNames.ProjectsEdit)) return Forbid();
        if (id is null) return PartialView("_UnitForm", new UnitFormModel { ProjectId = projectId });
        var u = await _db.ProjectUnits.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (u is null) return NotFound();
        return PartialView("_UnitForm", new UnitFormModel { Id = u.Id, ProjectId = u.ProjectId, Name = u.Name, Number = u.Number, Status = u.Status, AreaSqm = u.AreaSqm, Price = u.Price, Cost = u.Cost, Description = u.Description, Notes = u.Notes });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UnitForm(UnitFormModel model, CancellationToken ct)
    {
        if (!Can(model.Id == Guid.Empty ? PermissionNames.ProjectsCreate : PermissionNames.ProjectsEdit)) return Forbid();
        if (!ModelState.IsValid) return PartialView("_UnitForm", model);

        ProjectUnit unit;
        if (model.Id == Guid.Empty)
        {
            unit = new ProjectUnit { ProjectId = model.ProjectId, Name = model.Name, Number = model.Number, Status = model.Status, AreaSqm = model.AreaSqm, Price = model.Price, Cost = model.Cost, Description = model.Description, Notes = model.Notes };
            _db.ProjectUnits.Add(unit);
        }
        else
        {
            unit = await _db.ProjectUnits.FirstOrDefaultAsync(x => x.Id == model.Id, ct);
            if (unit is null) return NotFound();
            unit.Name = model.Name; unit.Number = model.Number; unit.Status = model.Status;
            unit.AreaSqm = model.AreaSqm; unit.Price = model.Price; unit.Cost = model.Cost; unit.Description = model.Description; unit.Notes = model.Notes;
        }
        await _accounting.SyncUnitInventoryAsync(unit, ct);   // Dr مخزون العقارات  Cr رصيد افتتاحي
        await _db.SaveChangesAsync(ct);

        // A sold unit's contract relieves the unit's cost (Dr تكلفة المبيعات / Cr مخزون العقارات) — re-post it with the
        // new cost (after the save, since the contract entry reads the unit's stored cost).
        var contracts = await _db.SaleContracts.Where(c => c.UnitId == unit.Id).ToListAsync(ct);
        if (contracts.Count > 0)
        {
            foreach (var c in contracts)
            {
                await _accounting.RemoveObligationAsync("SaleContract", c.Id, ct);
                await _accounting.PostSaleContractAsync(c, ct);
                await _accounting.SyncSaleContractCancellationAsync(c, ct);   // a cancelled one put the cost back on stock
            }
            await _db.SaveChangesAsync(ct);
        }
        return Json(new { ok = true });
    }

    // Full-page unit view (المعاينة) — includes the unit's attachments.
    [HttpGet]
    [Authorize(Policy = PermissionNames.ProjectsUnits)]
    public async Task<IActionResult> UnitDetails(Guid id, CancellationToken ct)
    {
        var u = await _db.ProjectUnits.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (u is null) return NotFound();
        var proj = await _db.Projects.Where(p => p.Id == u.ProjectId).Select(p => new { p.Name, p.Code }).FirstOrDefaultAsync(ct);
        return View("UnitDetails", new UnitDetailsVm
        {
            Unit = u,
            ProjectName = proj?.Name ?? "—",
            ProjectCode = proj?.Code ?? string.Empty,
            Attachments = await _db.ProjectUnitAttachments.Where(a => a.UnitId == id).OrderByDescending(a => a.CreatedAt).ToListAsync(ct)
        });
    }

    // ---------- Unit attachments ----------
    [HttpPost]
    [Authorize(Policy = PermissionNames.ProjectsEdit)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UnitAttachmentUpload(Guid unitId, IFormFile? file, CancellationToken ct)
    {
        if (file is { Length: > 0 })
        {
            if (file.Length > MaxFileBytes)
                TempData["StatusMessage"] = "حجم الملف يتجاوز 15 ميجابايت.";
            else if (!AttachmentTypes.Contains(file.ContentType))
                TempData["StatusMessage"] = "صيغة الملف غير مدعومة.";
            else
            {
                using var ms = new MemoryStream();
                await file.CopyToAsync(ms, ct);
                _db.ProjectUnitAttachments.Add(new ProjectUnitAttachment
                {
                    UnitId = unitId, FileName = file.FileName, ContentType = file.ContentType,
                    Size = file.Length, Data = ms.ToArray()
                });
                await _db.SaveChangesAsync(ct);
                TempData["StatusMessage"] = "تم رفع مرفق الوحدة.";
            }
        }
        return RedirectToAction(nameof(UnitDetails), new { id = unitId });
    }

    [HttpGet]
    [Authorize(Policy = PermissionNames.ProjectsUnits)]
    public async Task<IActionResult> UnitAttachmentDownload(Guid id, CancellationToken ct)
    {
        var a = await _db.ProjectUnitAttachments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return NotFound();
        return File(a.Data, a.ContentType ?? "application/octet-stream", a.FileName);
    }

    [HttpGet]
    [Authorize(Policy = PermissionNames.ProjectsUnits)]
    public async Task<IActionResult> UnitAttachmentPreview(Guid id, CancellationToken ct)
    {
        var a = await _db.ProjectUnitAttachments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return NotFound();
        return File(a.Data, a.ContentType ?? "application/octet-stream");
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.ProjectsEdit)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UnitAttachmentDelete(Guid id, Guid unitId, CancellationToken ct)
    {
        var a = await _db.ProjectUnitAttachments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is not null) { _db.ProjectUnitAttachments.Remove(a); await _db.SaveChangesAsync(ct); TempData["StatusMessage"] = "تم حذف مرفق الوحدة."; }
        return RedirectToAction(nameof(UnitDetails), new { id = unitId });
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.ProjectsDelete)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UnitDelete(Guid id, Guid projectId, CancellationToken ct)
    {
        var u = await _db.ProjectUnits.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (u is null) return DetailsTab(projectId, "units");

        // A unit that's on a sale contract cannot be deleted — tell the user which contract/customer.
        var contract = await _db.SaleContracts.FirstOrDefaultAsync(c => c.UnitId == id, ct);
        if (contract is not null)
        {
            var custName = await _db.Customers.Where(c => c.Id == contract.CustomerId).Select(c => c.FullName).FirstOrDefaultAsync(ct) ?? "—";
            TempData["ErrorMessage"] = $"لا يمكن حذف الوحدة «{u.Name}» لأنها مرتبطة بعقد بيع رقم «{contract.Code}» للعميل «{custName}». يجب حذف العقد أولًا.";
            return DetailsTab(projectId, "units");
        }

        _db.ProjectUnitAttachments.RemoveRange(await _db.ProjectUnitAttachments.Where(a => a.UnitId == id).ToListAsync(ct));
        await _accounting.RemoveObligationAsync("UnitInventory", u.Id, ct);   // reverse the unit's inventory entry
        _db.ProjectUnits.Remove(u);
        await _db.SaveChangesAsync(ct);
        // Descriptive status → the activity-log filter records it as the delete action's description.
        TempData["StatusMessage"] = $"تم حذف الوحدة «{u.Name}»{(string.IsNullOrEmpty(u.Number) ? "" : $" ({u.Number})")} — المساحة: {u.AreaSqm:0.##} م² — السعر: {u.Price:N0} ج.م — الحالة: {u.Status.Ar()}";
        return DetailsTab(projectId, "units");
    }

    // ---------- Attachments ----------
    [HttpPost]
    [Authorize(Policy = PermissionNames.ProjectsEdit)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AttachmentUpload(Guid projectId, IFormFile? file, CancellationToken ct)
    {
        if (file is { Length: > 0 })
        {
            if (file.Length > MaxFileBytes)
                TempData["StatusMessage"] = "حجم الملف يتجاوز 15 ميجابايت.";
            else if (!AttachmentTypes.Contains(file.ContentType))
                TempData["StatusMessage"] = "صيغة الملف غير مدعومة.";
            else
            {
                using var ms = new MemoryStream();
                await file.CopyToAsync(ms, ct);
                _db.ProjectAttachments.Add(new ProjectAttachment
                {
                    ProjectId = projectId, FileName = file.FileName, ContentType = file.ContentType,
                    Size = file.Length, Data = ms.ToArray()
                });
                await _db.SaveChangesAsync(ct);
                TempData["StatusMessage"] = "تم رفع المرفق.";
            }
        }
        return DetailsTab(projectId, "files");
    }

    [HttpGet]
    [Authorize(Policy = PermissionNames.ProjectsAttachments)]
    public async Task<IActionResult> AttachmentDownload(Guid id, CancellationToken ct)
    {
        var a = await _db.ProjectAttachments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return NotFound();
        return File(a.Data, a.ContentType ?? "application/octet-stream", a.FileName);
    }

    // Inline preview (no download filename) — browser renders images / PDF / text.
    [HttpGet]
    [Authorize(Policy = PermissionNames.ProjectsAttachments)]
    public async Task<IActionResult> AttachmentPreview(Guid id, CancellationToken ct)
    {
        var a = await _db.ProjectAttachments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return NotFound();
        return File(a.Data, a.ContentType ?? "application/octet-stream");
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.ProjectsEdit)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AttachmentDelete(Guid id, Guid projectId, CancellationToken ct)
    {
        var a = await _db.ProjectAttachments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is not null) { _db.ProjectAttachments.Remove(a); await _db.SaveChangesAsync(ct); }
        return DetailsTab(projectId, "files");
    }

    /// <summary>Redirect back to Details opening a specific tab (via URL hash).</summary>
    private IActionResult DetailsTab(Guid projectId, string tab)
        => Redirect(Url.Action(nameof(Details), new { id = projectId }) + "#" + tab);

    // ---------- helpers ----------
    private async Task<(byte[]? data, string? type)> ReadImageAsync(IFormFile? img, CancellationToken ct)
    {
        if (img is not { Length: > 0 }) return (null, null);
        if (img.Length > MaxImageBytes) { ModelState.AddModelError("heroImage", "حجم الصورة يجب ألا يتجاوز 3 ميجابايت."); return (null, null); }
        if (!ImageTypes.Contains(img.ContentType)) { ModelState.AddModelError("heroImage", "صيغة الصورة غير مدعومة."); return (null, null); }
        using var ms = new MemoryStream();
        await img.CopyToAsync(ms, ct);
        return (ms.ToArray(), img.ContentType);
    }
}

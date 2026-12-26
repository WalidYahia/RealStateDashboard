using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Identity;
using RealState.Infrastructure.Persistence;
using RealState.Web.Areas.Admin.Models;

namespace RealState.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Policy = PermissionNames.TenantsManage)]
public class TenantsController : Controller
{
    private static readonly string[] AllowedLogoTypes = { "image/png", "image/jpeg", "image/gif", "image/webp", "image/svg+xml" };
    private const long MaxLogoBytes = 2 * 1024 * 1024; // 2 MB

    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;

    public TenantsController(ApplicationDbContext db, UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _userManager = userManager;
    }

    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var userCounts = await _userManager.Users
            .GroupBy(u => u.TenantId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToListAsync(ct);
        var counts = userCounts.ToDictionary(x => x.Key, x => x.Count);

        // Exclude any soft-deleted tenants (Tenant is auditable but not tenant-filtered).
        var tenants = await _db.Tenants
            .Where(t => !t.IsDeleted)
            .OrderBy(t => t.Name)
            .Select(t => new TenantListItem
            {
                Id = t.Id,
                Name = t.Name,
                IsActive = t.IsActive,
                HasLogo = t.LogoData != null,
                CreatedAt = t.CreatedAt
            })
            .ToListAsync(ct);

        foreach (var t in tenants)
            t.UserCount = counts.TryGetValue(t.Id, out var c) ? c : 0;

        return View(tenants);
    }

    [HttpGet]
    public IActionResult Create() => View(new CreateTenantViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateTenantViewModel model, IFormFile? logo, CancellationToken ct)
    {
        var (logoData, logoType) = await ReadLogoAsync(logo, ct);

        if (await _userManager.FindByEmailAsync(model.AdminEmail) is not null)
            ModelState.AddModelError(nameof(model.AdminEmail), "البريد الإلكتروني مستخدم بالفعل.");
        if (await _userManager.Users.AnyAsync(u => u.PhoneNumber == model.AdminPhone, ct))
            ModelState.AddModelError(nameof(model.AdminPhone), "رقم الهاتف مستخدم بالفعل.");

        if (!ModelState.IsValid) return View(model);

        // Create the tenant, then its admin. No explicit DB transaction: the retrying execution
        // strategy configured for Azure SQL forbids user-initiated transactions. If admin creation
        // fails we remove the just-created tenant so no orphan rows remain.
        var tenant = new Tenant
        {
            Name = model.Name,
            IsActive = true,
            LogoData = logoData,
            LogoContentType = logoType
        };
        _db.Tenants.Add(tenant);
        await _db.SaveChangesAsync(ct);
        // Its built-in «عميل نقدي» / «مورد نقدي» (the default party of cash invoices).
        if (await CashParties.EnsureAsync(_db, tenant.Id, ct)) await _db.SaveChangesAsync(ct);
        // Its built-in project stage definitions («التعاقد على الشراء»).
        if (await ProjectStageDefaults.EnsureAsync(_db, tenant.Id, ct)) await _db.SaveChangesAsync(ct);

        var admin = new ApplicationUser
        {
            UserName = model.AdminEmail,          // email is the internal login handle
            Email = model.AdminEmail,
            EmailConfirmed = true,
            PhoneNumber = model.AdminPhone,
            PhoneNumberConfirmed = true,
            FullName = model.AdminDisplayName,     // display "user name"
            TenantId = tenant.Id,
            IsActive = true,
            CreatedAt = ClientTime.Now
        };

        var result = await _userManager.CreateAsync(admin, model.AdminPassword);
        if (!result.Succeeded)
        {
            _db.Tenants.Remove(tenant);           // roll back the orphan tenant
            await _db.SaveChangesAsync(ct);
            foreach (var e in result.Errors) ModelState.AddModelError(string.Empty, e.Description);
            return View(model);
        }

        // Grant the tenant's admin full in-tenant access as direct permission claims. Roles are
        // no longer seeded (the seeder creates only the permission catalog), so access is
        // claim-based. ForTenantAdmin = every permission except cross-tenant management.
        await _userManager.AddClaimsAsync(admin,
            PermissionNames.ForTenantAdmin.Select(p => new Claim("permission", p)));

        // Host bootstrap: the host created a tenant before selecting one. Sign it out so the
        // login → select-tenant flow restarts and it can now pick this tenant.
        if (User.IsHost() && !User.HasTenant())
        {
            await HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
            TempData["StatusMessage"] = "تم إنشاء المؤسسة. سجّل الدخول مرة أخرى لاختيارها.";
            return RedirectToAction("Login", "Account", new { area = "" });
        }

        TempData["StatusMessage"] = $"تم إنشاء المؤسسة «{tenant.Name}» ومديرها.";
        HttpContext.Items[RealState.Web.Filters.ActivityLogFilter.TenantItem] = tenant.Id;   // logged in the new tenant's log
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var tenant = await _db.Tenants.FirstOrDefaultAsync(t => t.Id == id && !t.IsDeleted, ct);
        if (tenant is null) return NotFound();

        return View(new EditTenantViewModel
        {
            Id = tenant.Id,
            Name = tenant.Name,
            IsActive = tenant.IsActive,
            HasLogo = tenant.LogoData != null
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(EditTenantViewModel model, IFormFile? logo, CancellationToken ct)
    {
        var tenant = await _db.Tenants.FirstOrDefaultAsync(t => t.Id == model.Id && !t.IsDeleted, ct);
        if (tenant is null) return NotFound();

        var (logoData, logoType) = await ReadLogoAsync(logo, ct);
        if (!ModelState.IsValid)
        {
            model.HasLogo = tenant.LogoData != null;
            return View(model);
        }

        tenant.Name = model.Name;
        tenant.IsActive = model.IsActive;
        if (logoData is not null)
        {
            tenant.LogoData = logoData;
            tenant.LogoContentType = logoType;
        }
        else if (model.RemoveLogo)
        {
            tenant.LogoData = null;
            tenant.LogoContentType = null;
        }

        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم تحديث المؤسسة «{tenant.Name}».";
        HttpContext.Items[RealState.Web.Filters.ActivityLogFilter.TenantItem] = tenant.Id;   // logged in that tenant's log
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        if (id == AppConstants.DefaultTenantId)
        {
            TempData["StatusMessage"] = "لا يمكن حذف المؤسسة الافتراضية.";
            return RedirectToAction(nameof(Index));
        }

        var tenant = await _db.Tenants.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (tenant is null) return NotFound();

        // Hard-delete the tenant and everything scoped to it. ExecuteDelete bypasses the soft-delete
        // interceptor; IgnoreQueryFilters is required so we hit the target tenant's rows, not the caller's.
        // The whole thing runs inside the retrying execution strategy (required with EnableRetryOnFailure);
        // ExecuteDelete is idempotent, so a retried attempt is safe.
        var strategy = _db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _db.Database.BeginTransactionAsync(ct);

            // Delete every tenant-scoped table, children before parents so the Restrict FKs pass. Every table with a
            // TenantId must be listed here — the QC checks that no row of a deleted tenant is left behind.
            // --- Ledger (lines -> entries; before Accounts) ---
            await _db.JournalLines.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.JournalEntries.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            // --- Inventory subledger + documents (lines -> documents; before Warehouses / Products / invoices / returns) ---
            await _db.InventoryMovements.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.CostRevaluationLines.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.CostRevaluations.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.GoodsReceiptLines.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.GoodsIssueLines.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.StockTransferLines.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.InventoryAdjustmentLines.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.StockCountLines.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.GoodsReceipts.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.GoodsIssues.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.StockTransfers.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.InventoryAdjustments.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.StockCounts.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            // --- Owners & investments (lines -> documents -> parties) ---
            await _db.OwnerAttachments.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.ExternalInvestmentPartners.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.ExternalOwnerInvestments.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.InvestmentTransactions.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.CompanyInvestments.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.ProfitDistributionPayments.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.ProfitDistributionLines.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.ProfitDistributions.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.ProfitSharingMembers.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.ProfitSharingAgreements.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.PartnerCashMovements.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.PartnershipMembers.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.PartnershipAgreements.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.ExternalPartners.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.OwnerCashMovements.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.OwnershipChangeLines.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.OwnershipChanges.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.OwnerCapitalTransactions.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.OwnerCapitalCommitments.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.CompanyCapitalChanges.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.CompanyOwners.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.YearClosings.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            // --- Cash (transfers -> movements; before Safe / Project) ---
            await _db.SafeTransfers.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.SafeTransactions.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.BalanceAdjustments.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            // --- Returns (items -> returns; before their invoices) ---
            await _db.ProductSalesReturnItems.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.ProductSalesReturns.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.PurchaseReturnItems.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.PurchaseReturns.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            // --- Purchasing (payments -> invoice items -> invoices -> order items/attachments -> orders -> suppliers) ---
            await _db.SupplierPayments.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            // سمسرة building purchases (installments -> purchases; before Project / Supplier)
            await _db.RealEstatePurchaseInstallments.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.RealEstatePurchases.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.PurchaseInvoiceItems.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.PurchaseInvoices.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.SupplierOrderAttachments.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.SupplierOrderItems.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.SupplierOrders.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.Suppliers.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            // --- Contracting (payments/logs -> work orders -> contractors; before Safe / Project) ---
            await _db.WorkOrderPayments.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.WorkOrderLogs.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.WorkOrderItems.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.WorkOrders.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.Contractors.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.ContractorClassifications.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            // --- Sales (installments -> contracts) + legacy invoices ---
            await _db.Installments.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.SaleContracts.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.SalesInvoices.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            // --- Product sales invoices (collections -> items -> invoices; before Customer / Safe / Warehouse) ---
            await _db.SalesInvoiceCollections.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.ProductSalesInvoiceItems.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.ProductSalesInvoices.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            // --- Tasks (logs/attachments -> tasks; before Employee / Department) ---
            await _db.WorkTaskLogs.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.WorkTaskAttachments.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.WorkTasks.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.WorkTaskLogVoices.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.WorkTaskStatuses.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            // --- Projects (stage activities/expenses -> stages; unit attachments -> units; attachments) ---
            await _db.StageActivities.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.StageExpenses.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.ProjectStages.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.ProjectUnitAttachments.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.ProjectUnits.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.ProjectAttachments.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.StageDefinitions.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            // --- HR (repayments -> advances; employee dependents -> employees -> dept/role) ---
            await _db.AdvanceRepayments.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.Advances.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.Rewards.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.Vacations.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.LeaveRequests.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.Missions.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.HrRequestLogs.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.EmployeeAttachments.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.Employees.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.Departments.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.Branches.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.JobRoles.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.AttendanceSettings.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.LateDeductionRules.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            // --- CRM + marketing (logs/imports -> customers; updates -> campaigns) ---
            await _db.CustomerLogs.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.CampaignLeads.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.CampaignUpdates.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.Campaigns.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.Customers.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.Leads.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            // --- Inventory masters (products -> categories / units; warehouses; posting profile) ---
            await _db.Products.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.ProductCategories.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.UnitsOfMeasure.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.Warehouses.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.InventoryPostingProfiles.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            // --- Parents referenced above ---
            await _db.Safes.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.Projects.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.ProjectTypes.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            // --- Chart of accounts (one statement, so parent/child rows go together) + categories ---
            await _db.Accounts.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.TxnCategories.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            // --- Standalone tenant records ---
            await _db.Incomes.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.Expenses.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.Tasks.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.Notifications.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.MobileSessions.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.Attachments.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.Settings.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.ReportTemplates.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.AuditLogs.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.ActivityLogs.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);
            await _db.UserNavItems.IgnoreQueryFilters().Where(x => x.TenantId == id).ExecuteDeleteAsync(ct);

            // Users (cascades to their roles/claims/logins/tokens via the Identity schema).
            await _db.Users.Where(u => u.TenantId == id).ExecuteDeleteAsync(ct);

            await _db.Tenants.Where(t => t.Id == id).ExecuteDeleteAsync(ct);

            await tx.CommitAsync(ct);
        });

        TempData["StatusMessage"] = $"تم حذف المؤسسة «{tenant.Name}» وكل بياناتها ومستخدميها.";
        HttpContext.Items[RealState.Web.Filters.ActivityLogFilter.SkipItem] = true;   // its log is deleted with it — don't log into another tenant
        return RedirectToAction(nameof(Index));
    }

    private async Task<(byte[]? data, string? contentType)> ReadLogoAsync(IFormFile? logo, CancellationToken ct)
    {
        if (logo is not { Length: > 0 }) return (null, null);

        if (logo.Length > MaxLogoBytes)
        {
            ModelState.AddModelError("logo", "حجم الشعار يجب ألا يتجاوز 2 ميجابايت.");
            return (null, null);
        }
        if (!AllowedLogoTypes.Contains(logo.ContentType))
        {
            ModelState.AddModelError("logo", "صيغة الشعار غير مدعومة (PNG, JPG, GIF, WEBP, SVG).");
            return (null, null);
        }

        using var ms = new MemoryStream();
        await logo.CopyToAsync(ms, ct);
        return (ms.ToArray(), logo.ContentType);
    }
}

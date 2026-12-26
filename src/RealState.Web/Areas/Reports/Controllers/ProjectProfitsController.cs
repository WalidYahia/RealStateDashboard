using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Activity;
using RealState.Application.Common;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Reports.Models;

namespace RealState.Web.Areas.Reports.Controllers;

/// <summary>
/// تقرير أرباح المشاريع — one line per project:
/// <list type="bullet">
/// <item>سعر المشروع: the project's purchase contract (عقد شراء العقار) price, 0 when it has none;</item>
/// <item>إجمالي المبيعات: the price of its sale contracts that are not cancelled;</item>
/// <item>إجمالي المدفوع: the installment collections on those contracts;</item>
/// <item>المصروفات موردين + مقاولين: purchase invoices, supplier and contractor payments charged to the project;</item>
/// <item>إجمالي المصروف: every expense charged to the project (as on the project page), except the purchase contract —
/// that is سعر المشروع, so counting it here too would count it twice;</item>
/// <item>صافي الربح = المبيعات − سعر المشروع − إجمالي المصروف; صافي الربح بدون سعر الشراء = المدفوع − إجمالي المصروف.</item>
/// </list>
/// </summary>
[Area("Reports")]
[Authorize(Policy = PermissionNames.ReportsProjectProfits)]
public class ProjectProfitsController : Controller
{
    private readonly IApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly IActivityLogger _activity;

    public ProjectProfitsController(IApplicationDbContext db, ICurrentUserService currentUser, IActivityLogger activity)
    {
        _db = db;
        _currentUser = currentUser;
        _activity = activity;
    }

    public async Task<IActionResult> Index(CancellationToken ct)
        => View(await BuildAsync(_db, null, ct));

    [HttpGet]
    public async Task<IActionResult> Print(CancellationToken ct)
    {
        var vm = await BuildAsync(_db, null, ct);
        await LogExportAsync("طباعة", vm, ct);
        ViewBag.TenantId = _currentUser.TenantId;
        return View("Print", vm);
    }

    [HttpGet]
    public async Task<IActionResult> Excel(CancellationToken ct)
    {
        var vm = await BuildAsync(_db, null, ct);
        await LogExportAsync("تصدير Excel", vm, ct);
        var headers = new[]
        {
            "اسم المشروع", "كود المشروع", "سعر المشروع", "إجمالي المبيعات", "إجمالي المدفوع",
            "المصروفات (موردين + مقاولين)", "إجمالي المصروف", "صافي الربح", "صافي الربح بدون سعر الشراء"
        };
        var rows = vm.Rows.Select(r => (IReadOnlyList<object?>)new object?[]
        {
            r.Name, r.Code, r.PurchasePrice, r.Sales, r.Paid, r.SuppliersContractors, r.Expenses, r.NetProfit, r.NetWithoutPurchase
        });
        var totals = new object?[]
        {
            "الإجمالي", null, vm.TotPurchasePrice, vm.TotSales, vm.TotPaid, vm.TotSuppliersContractors, vm.TotExpenses,
            vm.TotNetProfit, vm.TotNetWithoutPurchase
        };
        return RealState.Web.Common.Xlsx.File($"تقرير أرباح المشاريع {ClientTime.Now:yyyy-MM-dd}.xlsx", "أرباح المشاريع", headers, rows, totals);
    }

    // Reading the report changes nothing, but taking its profit figures out of the system is recorded.
    private async Task LogExportAsync(string what, ProjectProfitsReportVm vm, CancellationToken ct)
    {
        try
        {
            await _activity.LogAsync(new ActivityEntry(
                ActionType: ActivityActionType.Other, Controller: "ProjectProfits", Action: what == "طباعة" ? "Print" : "Excel",
                Method: Request.Method, Area: "Reports", Path: Request.Path.Value,
                Description: $"{what} تقرير أرباح المشاريع — {vm.Rows.Count} مشروع، صافي الربح {vm.TotNetProfit:N2} ج.م",
                IpAddress: HttpContext.Connection.RemoteIpAddress?.ToString()), ct);
        }
        catch
        {
            // Never let audit logging break the export.
        }
    }

    // Supplier and contractor sources of a project expense line (purchase invoices are listed as SupplierPayment).
    private static readonly TxnSource[] SupplierContractorSources =
        { TxnSource.SupplierPayment, TxnSource.SupplierAccount, TxnSource.ContractorPayment, TxnSource.ContractorAccount };

    /// <summary>Also used for the partners' shares and for distributing one project's profit (<paramref name="only"/>).</summary>
    internal static async Task<ProjectProfitsReportVm> BuildAsync(IApplicationDbContext db, Guid? only, CancellationToken ct)
    {
        var projects = await db.Projects.Where(p => only == null || p.Id == only).OrderBy(p => p.Code).Select(p => new { p.Id, p.Code, p.Name }).ToListAsync(ct);
        var ids = projects.Select(p => p.Id).ToList();

        // سعر المشروع: the purchase contract (one per project at most; summed to be safe).
        var purchase = (await db.RealEstatePurchases.Where(p => ids.Contains(p.ProjectId))
                .Select(p => new { p.ProjectId, p.TotalPrice }).ToListAsync(ct))
            .GroupBy(p => p.ProjectId).ToDictionary(g => g.Key, g => g.Sum(x => x.TotalPrice));

        // إجمالي المبيعات: live (not cancelled) sale contracts.
        var contracts = await db.SaleContracts.Where(c => !c.IsCancelled && ids.Contains(c.ProjectId))
            .Select(c => new { c.Id, c.ProjectId, c.TotalPrice }).ToListAsync(ct);
        var sales = contracts.GroupBy(c => c.ProjectId).ToDictionary(g => g.Key, g => g.Sum(x => x.TotalPrice));
        var contractProject = contracts.ToDictionary(c => c.Id, c => c.ProjectId);

        // إجمالي المدفوع: installment collections on those contracts (Collection → Installment → SaleContract → Project).
        var contractIds = contracts.Select(c => c.Id).ToList();
        var collected = await (from t in db.SafeTransactions
                               join i in db.Installments on t.InstallmentId equals i.Id
                               where t.Type == TxnType.Income && t.Source == TxnSource.Collection && contractIds.Contains(i.SaleContractId)
                               select new { i.SaleContractId, t.Amount }).ToListAsync(ct);
        var paid = collected.GroupBy(x => contractProject[x.SaleContractId]).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        // Expenses: the project page's expense lines, without the purchase contract (it is سعر المشروع).
        var expenseRows = (await RealState.Web.Areas.Projects.ProjectExpenses.ForProjectsAsync(db, ids, ct))
            .Where(r => !r.IsEstatePurchase).ToList();
        var expenses = expenseRows.GroupBy(r => r.ProjectId).ToDictionary(g => g.Key, g => g.Sum(r => r.Amount));
        var supCon = expenseRows.Where(r => SupplierContractorSources.Contains(r.Source))
            .GroupBy(r => r.ProjectId).ToDictionary(g => g.Key, g => g.Sum(r => r.Amount));

        return new ProjectProfitsReportVm
        {
            Rows = projects.Select(p => new ProjectProfitRow
            {
                Id = p.Id,
                Code = p.Code,
                Name = p.Name,
                PurchasePrice = purchase.GetValueOrDefault(p.Id),
                Sales = sales.GetValueOrDefault(p.Id),
                Paid = paid.GetValueOrDefault(p.Id),
                SuppliersContractors = supCon.GetValueOrDefault(p.Id),
                Expenses = expenses.GetValueOrDefault(p.Id),
            }).ToList()
        };
    }
}

using Microsoft.EntityFrameworkCore;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Projects.Models;

namespace RealState.Web.Areas.Projects;

/// <summary>
/// A project's expenses (المصاريف), shared by the project page, its prints and the projects report:
/// <list type="bullet">
/// <item>expense movements charged to the project (manual / stage expenses, contractor payments, legacy order payments, …);</item>
/// <item>every purchase invoice charged to the project — نقدي or آجل — at its total, as «فاتورة مشتريات رقم PI-…»;</item>
/// <item>a «شراء و بيع» project's building purchase (عقد شراء العقار) at its price.</item>
/// </list>
/// A payment made on one of those invoices (e.g. the automatic payment of a cash invoice) is not listed again — the
/// invoice already counts the cost, so listing its payment would count it twice.
/// </summary>
public static class ProjectExpenses
{
    public static async Task<List<ProjectExpenseRow>> ForProjectsAsync(IApplicationDbContext db, ICollection<Guid> projectIds, CancellationToken ct)
    {
        var ids = projectIds.Distinct().ToList();
        if (ids.Count == 0) return new();

        var invoices = await db.PurchaseInvoices
            .Where(i => i.ProjectId != null && ids.Contains(i.ProjectId.Value))
            .Select(i => new
            {
                i.Id, i.Number, i.InvoiceDate, ProjectId = i.ProjectId!.Value, i.PaymentType,
                Supplier = i.Supplier != null ? i.Supplier.Name : null,
                Total = i.Items.Sum(x => (decimal?)x.LineTotal) ?? 0m
            }).ToListAsync(ct);

        // Receipt numbers of the payments made on those invoices — their expense movements are covered by the invoice.
        var invoiceIds = invoices.Select(i => i.Id).ToList();
        var coveredReceipts = (await db.SupplierPayments
            .Where(p => p.PurchaseInvoiceId != null && invoiceIds.Contains(p.PurchaseInvoiceId.Value))
            .Select(p => p.ReceiptNo).ToListAsync(ct)).ToHashSet();

        var txns = await db.SafeTransactions
            .Where(t => t.Type == TxnType.Expense && t.ProjectId != null && ids.Contains(t.ProjectId.Value))
            .ToListAsync(ct);

        var rows = txns
            .Where(t => !(t.Source == TxnSource.SupplierPayment && coveredReceipts.Contains(t.Serial)))
            .Select(t => new ProjectExpenseRow
            {
                Id = t.Id, ProjectId = t.ProjectId!.Value, Serial = t.Serial, Date = t.OccurredAt,
                Description = t.Description, Amount = t.Amount, Source = t.Source,
                // Only manual project expenses (no stage/installment link) can be deleted from the project page.
                CanDelete = t.Source == TxnSource.ProjectExpense && t.StageExpenseId == null
            }).ToList();

        rows.AddRange(invoices.Select(i => new ProjectExpenseRow
        {
            Id = i.Id, ProjectId = i.ProjectId, Serial = i.Number, Date = i.InvoiceDate,
            Description = $"فاتورة مشتريات رقم PI-{i.Number}" + (string.IsNullOrWhiteSpace(i.Supplier) ? "" : $" — {i.Supplier}"),
            Amount = i.Total, Source = TxnSource.SupplierPayment,
            PurchaseInvoiceId = i.Id, PaymentType = i.PaymentType
        }));

        // «شراء و بيع»: the project's building purchase (عقد شراء العقار) at its price — a supplier obligation like an invoice.
        var estates = await db.RealEstatePurchases
            .Where(p => ids.Contains(p.ProjectId))
            .Select(p => new { p.Id, p.ProjectId, p.PurchaseDate, p.TotalPrice, p.Description, Supplier = p.Supplier != null ? p.Supplier.Name : null })
            .ToListAsync(ct);
        rows.AddRange(estates.Select(e => new ProjectExpenseRow
        {
            Id = e.Id, ProjectId = e.ProjectId, Date = e.PurchaseDate,
            Description = "عقد شراء العقار: " + e.Description + (string.IsNullOrWhiteSpace(e.Supplier) ? "" : $" — {e.Supplier}"),
            Amount = e.TotalPrice, Source = TxnSource.SupplierPayment, IsEstatePurchase = true
        }));

        return rows.OrderByDescending(r => r.Date).ToList();
    }

    /// <summary>Total expenses per project (same rules as <see cref="ForProjectsAsync"/>).</summary>
    public static async Task<Dictionary<Guid, decimal>> TotalsAsync(IApplicationDbContext db, ICollection<Guid> projectIds, CancellationToken ct)
        => (await ForProjectsAsync(db, projectIds, ct)).GroupBy(r => r.ProjectId).ToDictionary(g => g.Key, g => g.Sum(r => r.Amount));
}

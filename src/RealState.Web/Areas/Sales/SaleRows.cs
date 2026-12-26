using Microsoft.EntityFrameworkCore;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Sales.Models;

namespace RealState.Web.Areas.Sales;

/// <summary>
/// The sale-contract list rows, shared by the contracts page (Sales/Index, PrintList) and the project page's
/// «عقود البيع» tab (Projects/Details, PrintContracts, ContractsExcel), so both show the same numbers.
/// </summary>
public static class SaleRows
{
    public static async Task<List<SaleListItem>> BuildAsync(IApplicationDbContext db, DateTime? from, DateTime? to,
        List<SaleContractState>? status, Guid? projectId, CancellationToken ct)
    {
        var q = db.SaleContracts.AsQueryable();
        if (projectId.HasValue) q = q.Where(s => s.ProjectId == projectId.Value);
        if (from.HasValue) q = q.Where(s => s.ContractDate >= from.Value.Date);
        if (to.HasValue) q = q.Where(s => s.ContractDate < to.Value.Date.AddDays(1));
        // الحالة: سارٍ / مفسوخ — one of them ticked filters; none or both = all.
        if (status is { Count: > 0 } && status.Distinct().Count() == 1)
        {
            var cancelled = status[0] == SaleContractState.Cancelled;
            q = q.Where(s => s.IsCancelled == cancelled);
        }
        var contracts = await q.OrderByDescending(s => s.ContractDate).ThenByDescending(s => s.CreatedAt).ToListAsync(ct);
        if (contracts.Count == 0) return new();
        var ids = contracts.Select(c => c.Id).ToList();
        var refunded = await RefundedByContractAsync(db, ct);

        var custNames = await db.Customers.ToDictionaryAsync(c => c.Id, c => c.FullName, ct);
        var projNames = await db.Projects.ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var unitNames = await db.ProjectUnits.ToDictionaryAsync(u => u.Id, u => u.Name + (string.IsNullOrEmpty(u.Number) ? "" : $" ({u.Number})"), ct);
        var paidById = (await db.Installments.Where(i => ids.Contains(i.SaleContractId)).GroupBy(i => i.SaleContractId)
            .Select(g => new { g.Key, Paid = g.Sum(x => x.PaidAmount) }).ToListAsync(ct))
            .ToDictionary(x => x.Key, x => x.Paid);

        return contracts.Select(s => new SaleListItem
        {
            Id = s.Id, Code = s.Code, ContractDate = s.ContractDate, ReceiveDate = s.ReceiveDate, TotalPrice = s.TotalPrice,
            Customer = custNames.GetValueOrDefault(s.CustomerId, "—"),
            Project = projNames.GetValueOrDefault(s.ProjectId, "—"),
            Unit = unitNames.GetValueOrDefault(s.UnitId, "—"),
            Paid = paidById.TryGetValue(s.Id, out var p) ? p : 0,   // collected installments only (down payment is scheduled)
            IsCancelled = s.IsCancelled,
            RefundRemaining = s.IsCancelled ? s.CancelRefundDue - refunded.GetValueOrDefault(s.Id) : 0
        }).ToList();
    }

    /// <summary>Σ refunds paid back per cancelled contract.</summary>
    public static async Task<Dictionary<Guid, decimal>> RefundedByContractAsync(IApplicationDbContext db, CancellationToken ct)
        => (await db.SafeTransactions.Where(t => t.Source == TxnSource.ContractCancelRefund && t.SaleContractId != null)
                .GroupBy(t => t.SaleContractId!.Value).Select(g => new { g.Key, Sum = g.Sum(x => x.Amount) }).ToListAsync(ct))
            .ToDictionary(x => x.Key, x => x.Sum);
}

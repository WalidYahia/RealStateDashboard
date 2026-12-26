using Microsoft.EntityFrameworkCore;
using RealState.Application.Enums;
using RealState.Application.Interfaces;

namespace RealState.Application.Accounting;

public sealed record LedgerBackfillResult(int Safes, int Units, int Sales, int SupplierOrders, int WorkOrders, int Movements);

public interface ILedgerBackfillService
{
    /// <summary>Reconstructs journal entries for all existing records of the CURRENT tenant. Idempotent
    /// (skips records that already have an entry) and reuses the same posting logic as live actions. Manual
    /// incomes / expenses and HR movements are always re-posted from their current values (earlier versions didn't
    /// re-post manual ones on edit nor post them to their category's account, and posted HR ones without the employee).</summary>
    Task<LedgerBackfillResult> RunAsync(CancellationToken ct = default);
}

public class LedgerBackfillService : ILedgerBackfillService
{
    private readonly IApplicationDbContext _db;
    private readonly IAccountingEngine _engine;
    private readonly IAccountingService _accounting;
    public LedgerBackfillService(IApplicationDbContext db, IAccountingEngine engine, IAccountingService accounting)
    {
        _db = db;
        _engine = engine;
        _accounting = accounting;
    }

    public async Task<LedgerBackfillResult> RunAsync(CancellationToken ct = default)
    {
        await _engine.EnsureChartAsync(ct);

        // Ensure an account exists for every user-defined expense/income category (بند).
        foreach (var cat in await _db.TxnCategories.Where(c => !c.IsBuiltIn).ToListAsync(ct))
            await _accounting.EnsureCategoryAccountAsync(cat, ct);

        var posted = (await _db.JournalEntries.Where(e => e.SourceId != null)
                .Select(e => new { e.SourceType, e.SourceId }).ToListAsync(ct))
            .Select(x => (x.SourceType, x.SourceId!.Value)).ToHashSet();
        bool Has(string type, Guid id) => posted.Contains((type, id));

        int safes = 0, units = 0, sales = 0, orders = 0, works = 0, moves = 0;

        // 1) Safe opening balances
        foreach (var s in await _db.Safes.ToListAsync(ct))
            if (s.InitialAmount != 0 && !Has("SafeOpening", s.Id)) { await _accounting.PostSafeOpeningBalanceAsync(s, ct); safes++; }

        // 2) Unit inventory (units carrying a cost)
        foreach (var u in await _db.ProjectUnits.Where(x => x.Cost > 0).ToListAsync(ct))
            if (!Has("UnitInventory", u.Id)) { await _accounting.SyncUnitInventoryAsync(u, ct); units++; }

        // 3) Sale contracts (A/R + revenue + COGS)
        foreach (var c in await _db.SaleContracts.ToListAsync(ct))
        {
            if (!Has("SaleContract", c.Id)) { await _accounting.PostSaleContractAsync(c, ct); sales++; }
            // …and the reversal of a cancelled one (فسخ التعاقد).
            if (c.IsCancelled && !Has(AccountingSources.SaleContractCancel, c.Id)) { await _accounting.SyncSaleContractCancellationAsync(c, ct); sales++; }
        }

        // 4) Supplier orders (Dr المشتريات / Cr الموردون)
        var orderVals = (await _db.SupplierOrderItems.GroupBy(i => i.SupplierOrderId)
                .Select(g => new { g.Key, V = g.Sum(x => x.Cost * x.Quantity) }).ToListAsync(ct))
            .ToDictionary(x => x.Key, x => x.V);
        foreach (var o in await _db.SupplierOrders.ToListAsync(ct))
            if (!Has("SupplierOrder", o.Id)) { await _accounting.SyncSupplierOrderAsync(o, orderVals.GetValueOrDefault(o.Id), ct); orders++; }

        // 5) Work orders (Dr أعمال المقاولات / Cr المقاولون at الإجمالي الفعلي)
        foreach (var o in await _db.WorkOrders.Include(o => o.Items).ToListAsync(ct))
            if (!Has("WorkOrder", o.Id)) { await _accounting.SyncWorkOrderAsync(o, ct); works++; }

        // 6) Cash movements — settlement entries with dimensions derived from the linked business records
        var instToContract = await _db.Installments.ToDictionaryAsync(i => i.Id, i => i.SaleContractId, ct);
        var contracts = await _db.SaleContracts.ToDictionaryAsync(c => c.Id, c => c, ct);
        var supPayByReceipt = (await _db.SupplierPayments.ToListAsync(ct)).GroupBy(p => p.ReceiptNo).ToDictionary(g => g.Key, g => g.First());
        var wopByReceipt = (await _db.WorkOrderPayments.ToListAsync(ct)).GroupBy(p => p.ReceiptNo).ToDictionary(g => g.Key, g => g.First());
        var advByExpTxn = (await _db.Advances.Where(a => a.ExpenseTxnId != null).ToListAsync(ct)).ToDictionary(a => a.ExpenseTxnId!.Value, a => a);
        var advEmp = await _db.Advances.ToDictionaryAsync(a => a.Id, a => a.EmployeeId, ct);
        var repByIncTxn = (await _db.AdvanceRepayments.Where(r => r.IncomeTxnId != null).ToListAsync(ct)).ToDictionary(r => r.IncomeTxnId!.Value, r => r);
        var sicByTxn = (await _db.SalesInvoiceCollections.Where(c => c.SafeTransactionId != null).ToListAsync(ct)).ToDictionary(c => c.SafeTransactionId!.Value, c => c);
        var rewByExpTxn = (await _db.Rewards.Where(r => r.ExpenseTxnId != null).ToListAsync(ct)).ToDictionary(r => r.ExpenseTxnId!.Value, r => r);
        var srByTxn = (await _db.ProductSalesReturns.Where(r => r.RefundTransactionId != null).ToListAsync(ct)).ToDictionary(r => r.RefundTransactionId!.Value, r => r);
        var prByTxn = (await _db.PurchaseReturns.Where(r => r.RefundTransactionId != null).ToListAsync(ct)).ToDictionary(r => r.RefundTransactionId!.Value, r => r);
        var custodyEmpByTxn = (await _db.FinancialCustodyMovements.Where(m => m.SafeTransactionId != null)
                .Join(_db.FinancialCustodies, m => m.FinancialCustodyId, c => c.Id, (m, c) => new { Txn = m.SafeTransactionId!.Value, c.EmployeeId })
                .ToListAsync(ct))
            .GroupBy(x => x.Txn).ToDictionary(g => g.Key, g => g.First().EmployeeId);

        foreach (var t in await _db.SafeTransactions.OrderBy(t => t.OccurredAt).ThenBy(t => t.Serial).ToListAsync(ct))
        {
            // Manual and HR movements are always re-posted: earlier versions posted manual ones without their category and
            // edits without re-posting, and HR ones (advance paid / repaid, reward) without the employee — so to مصروفات
            // عامة / إيرادات أخرى instead of سلف الموظفين.
            if (t.Source is TxnSource.Manual or TxnSource.AdvanceDisbursement or TxnSource.AdvanceRepayment or TxnSource.RewardPayment
                && Has("SafeTransaction", t.Id))
                await _engine.RemoveBySourceAsync("SafeTransaction", t.Id, ct);   // re-posted below from its current values
            else if (Has("SafeTransaction", t.Id)) continue;
            Guid? projectId = t.ProjectId, customerId = null, supplierId = null, contractorId = null, employeeId = null, unitId = null;
            switch (t.Source)
            {
                case TxnSource.Collection:
                    if (t.InstallmentId is Guid iid && instToContract.TryGetValue(iid, out var cid) && contracts.TryGetValue(cid, out var con))
                    { customerId = con.CustomerId; projectId ??= con.ProjectId; unitId = con.UnitId; }
                    break;
                case TxnSource.SafeTransfer:
                    continue;   // posted once per transfer (Dr to-safe / Cr from-safe), not per movement
                case TxnSource.FixedAssetSale:
                    continue;   // its cash line is part of the asset's disposal entry
                case TxnSource.OwnerCapital: case TxnSource.OwnerCash: case TxnSource.PartnerCash:
                case TxnSource.DividendPayment: case TxnSource.Investment:
                    continue;   // posted by their own documents (OwnerAccounting)
                case TxnSource.SupplierPayment:
                    if (supPayByReceipt.TryGetValue(t.Serial, out var sp)) supplierId = sp.SupplierId;
                    break;
                case TxnSource.ContractorPayment:
                    if (wopByReceipt.TryGetValue(t.Serial, out var wp)) contractorId = wp.ContractorId;
                    break;
                case TxnSource.AdvanceDisbursement:
                    if (advByExpTxn.TryGetValue(t.Id, out var adv)) employeeId = adv.EmployeeId;
                    break;
                case TxnSource.AdvanceRepayment:
                    if (repByIncTxn.TryGetValue(t.Id, out var rep) && advEmp.TryGetValue(rep.AdvanceId, out var eid)) employeeId = eid;
                    break;
                case TxnSource.SalesInvoiceCollection:
                    if (sicByTxn.TryGetValue(t.Id, out var sic)) customerId = sic.CustomerId;
                    break;
                case TxnSource.RewardPayment:
                    if (rewByExpTxn.TryGetValue(t.Id, out var rw)) employeeId = rw.EmployeeId;
                    break;
                case TxnSource.SalesReturnRefund:
                    if (srByTxn.TryGetValue(t.Id, out var sr)) customerId = sr.CustomerId;
                    break;
                case TxnSource.PurchaseReturnRefund:
                    if (prByTxn.TryGetValue(t.Id, out var pr)) supplierId = pr.SupplierId;
                    break;
                case TxnSource.CustodyDisbursement:
                case TxnSource.CustodyReturn:
                    if (custodyEmpByTxn.TryGetValue(t.Id, out var custodian)) employeeId = custodian;
                    break;
            }
            await _accounting.PostCashSettlementAsync(t, projectId, customerId, supplierId, contractorId, employeeId, unitId, t.CategoryId, ct);
            moves++;
        }

        // 7) From-salary advance installments marked paid (they now post Dr رواتب / Cr سلف الموظفين).
        var advances = await _db.Advances.Where(a => a.Status == DisbursementStatus.Disbursed).ToDictionaryAsync(a => a.Id, ct);
        foreach (var r in await _db.AdvanceRepayments.Where(r => r.Status == PayStatus.Paid && r.IncomeTxnId == null).ToListAsync(ct))
            if (advances.TryGetValue(r.AdvanceId, out var a) && !Has(AccountingSources.AdvanceSalaryDeduction, r.Id))
            { await _accounting.SyncAdvanceSalaryDeductionAsync(r, a, ct); moves++; }

        await _db.SaveChangesAsync(ct);
        return new LedgerBackfillResult(safes, units, sales, orders, works, moves);
    }
}

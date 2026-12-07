using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;

namespace RealState.Application.Accounting;

public class AccountingService : IAccountingService
{
    private readonly IApplicationDbContext _db;
    private readonly IAccountingEngine _engine;
    private readonly IDateTimeProvider _clock;
    public AccountingService(IApplicationDbContext db, IAccountingEngine engine, IDateTimeProvider clock)
    {
        _db = db;
        _engine = engine;
        _clock = clock;
    }

    public async Task<SafeTransaction> AddTransactionAsync(
        Guid safeId, TxnType type, TxnSource source, decimal amount, DateTime occurredAt, string description,
        Guid? installmentId = null, Guid? stageExpenseId = null, Guid? projectId = null,
        Guid? customerId = null, Guid? supplierId = null, Guid? contractorId = null, Guid? employeeId = null,
        Guid? unitId = null, Guid? categoryId = null, CancellationToken ct = default)
    {
        var txn = await AddVoucherAsync(safeId, type, source, amount, occurredAt, description, ct);
        txn.InstallmentId = installmentId;
        txn.StageExpenseId = stageExpenseId;
        txn.ProjectId = projectId;

        // Collections carry the customer via the installment's contract.
        if (source == TxnSource.Collection && customerId is null && installmentId is Guid iid)
            customerId = await _db.Installments.Where(i => i.Id == iid)
                .Join(_db.SaleContracts, i => i.SaleContractId, c => c.Id, (i, c) => (Guid?)c.CustomerId)
                .FirstOrDefaultAsync(ct);
        // The party the voucher is about (statements of on-account vouchers read it; re-posting falls back to it).
        txn.CustomerId = customerId;
        txn.SupplierId = supplierId;
        txn.ContractorId = contractorId;

        await PostCashSettlementAsync(txn, projectId, customerId, supplierId, contractorId, employeeId, unitId, categoryId, ct);

        return txn;
    }

    public async Task<SafeTransaction> AddVoucherAsync(Guid safeId, TxnType type, TxnSource source, decimal amount, DateTime occurredAt,
        string description, CancellationToken ct = default)
    {
        // Voucher serial (سند قبض / سند صرف) is year-prefixed and resets each year, per transaction type:
        // year × 10,000,000 + sequence (e.g. 2026 + 0000001 = 20260000001). Unsaved local vouchers count too.
        var yearBase = occurredAt.Year * VoucherSerials.YearMultiplier;
        bool InYear(SafeTransaction t) => t.Type == type && t.Serial >= yearBase && t.Serial < yearBase + VoucherSerials.YearMultiplier;
        var maxSaved = await _db.SafeTransactions
            .Where(t => t.Type == type && t.Serial >= yearBase && t.Serial < yearBase + VoucherSerials.YearMultiplier)
            .MaxAsync(t => (long?)t.Serial, ct) ?? yearBase;
        var maxLocal = _db.SafeTransactions.Local.Where(InYear).Select(t => (long?)t.Serial).Max() ?? yearBase;
        var txn = new SafeTransaction
        {
            SafeId = safeId, Type = type, Source = source, Serial = Math.Max(maxSaved, maxLocal) + 1,
            Amount = amount, OccurredAt = occurredAt, Description = description
        };
        _db.SafeTransactions.Add(txn);
        return txn;
    }

    /// <summary>
    /// Posts the balanced journal entry for a cash movement: the safe's cash account on one side and the
    /// source-specific counter account on the other. Income debits cash / credits the counter; expense
    /// credits cash / debits the counter. Reused by the one-time backfill for existing movements.
    /// </summary>
    public async Task PostCashSettlementAsync(
        SafeTransaction txn,
        Guid? projectId = null, Guid? customerId = null, Guid? supplierId = null, Guid? contractorId = null, Guid? employeeId = null, Guid? unitId = null,
        Guid? categoryId = null, CancellationToken ct = default)
    {
        var description = txn.Description;
        var safeName = await _db.Safes.Where(s => s.Id == txn.SafeId).Select(s => s.Name).FirstOrDefaultAsync(ct);
        // A re-post (edit / backfill) of a party voucher finds its party on the voucher itself.
        customerId ??= txn.CustomerId;
        supplierId ??= txn.SupplierId;
        contractorId ??= txn.ContractorId;

        // The counter (non-cash) side, chosen by source.
        var counter = await BuildCounterAsync(txn.Source, txn, projectId, customerId, supplierId, contractorId, employeeId, unitId, categoryId, ct);

        var cash = new LedgerLine(LedgerAccounts.CashAndBanks, 0, 0, description,
            SubKind: "Safe", SubRefId: txn.SafeId, SubName: safeName, ProjectId: projectId);

        LedgerLine cashLine, counterLine;
        if (txn.Type == TxnType.Income)
        {
            cashLine = cash with { Debit = txn.Amount };
            counterLine = counter with { Credit = txn.Amount };
        }
        else
        {
            cashLine = cash with { Credit = txn.Amount };
            counterLine = counter with { Debit = txn.Amount };
        }

        await _engine.PostAsync(txn.OccurredAt, description, "SafeTransaction", txn.Id,
            new[] { counterLine, cashLine }, ct);
    }

    private async Task<LedgerLine> BuildCounterAsync(
        TxnSource source, SafeTransaction txn,
        Guid? projectId, Guid? customerId, Guid? supplierId, Guid? contractorId, Guid? employeeId, Guid? unitId, Guid? categoryId,
        CancellationToken ct)
    {
        async Task<string?> NameAsync(string kind, Guid id) => kind switch
        {
            "Customer" => await _db.Customers.Where(c => c.Id == id).Select(c => c.FullName).FirstOrDefaultAsync(ct),
            "Supplier" => await _db.Suppliers.Where(s => s.Id == id).Select(s => s.Name).FirstOrDefaultAsync(ct),
            "Contractor" => await _db.Contractors.Where(c => c.Id == id).Select(c => c.Name).FirstOrDefaultAsync(ct),
            "Employee" => await _db.Employees.Where(e => e.Id == id).Select(e => e.FullName).FirstOrDefaultAsync(ct),
            _ => null
        };

        switch (source)
        {
            case TxnSource.Collection when customerId is Guid cust:
                // Cash receipt settles the customer's receivable.
                return new LedgerLine(LedgerAccounts.AccountsReceivable, 0, 0,
                    SubKind: "Customer", SubRefId: cust, SubName: await NameAsync("Customer", cust), CustomerId: cust);

            case TxnSource.SalesInvoiceCollection when customerId is Guid invCust:
                // Collection on a product sales invoice settles the same customer receivable.
                return new LedgerLine(LedgerAccounts.AccountsReceivable, 0, 0,
                    SubKind: "Customer", SubRefId: invCust, SubName: await NameAsync("Customer", invCust), CustomerId: invCust);

            case TxnSource.SalesReturnRefund when customerId is Guid retCust:
                // Cash refunded to the customer for a sales return gives back the credit the return booked (Dr العملاء).
                return new LedgerLine(LedgerAccounts.AccountsReceivable, 0, 0,
                    SubKind: "Customer", SubRefId: retCust, SubName: await NameAsync("Customer", retCust), CustomerId: retCust);

            case TxnSource.ContractCancelRefund when customerId is Guid canCust:
                // Paying back a cancelled contract's balance settles what the cancellation left owed to the customer (Dr العملاء).
                return new LedgerLine(LedgerAccounts.AccountsReceivable, 0, 0,
                    SubKind: "Customer", SubRefId: canCust, SubName: await NameAsync("Customer", canCust), CustomerId: canCust, ProjectId: projectId);

            case TxnSource.PurchaseReturnRefund when supplierId is Guid retSup:
                // Cash the supplier paid back for a purchase return settles what the return left them owing (Cr الموردون).
                return new LedgerLine(LedgerAccounts.AccountsPayable, 0, 0,
                    SubKind: "Supplier", SubRefId: retSup, SubName: await NameAsync("Supplier", retSup), SupplierId: retSup, ProjectId: projectId);

            case TxnSource.CustomerAccount when customerId is Guid accCust:
                // On-account voucher with a customer: a receipt credits / a payment debits the customer's receivable.
                return new LedgerLine(LedgerAccounts.AccountsReceivable, 0, 0,
                    SubKind: "Customer", SubRefId: accCust, SubName: await NameAsync("Customer", accCust), CustomerId: accCust, ProjectId: projectId);

            case TxnSource.SupplierAccount when supplierId is Guid accSup:
                // On-account voucher with a supplier: a payment debits / a receipt credits the supplier's payable.
                return new LedgerLine(LedgerAccounts.AccountsPayable, 0, 0,
                    SubKind: "Supplier", SubRefId: accSup, SubName: await NameAsync("Supplier", accSup), SupplierId: accSup, ProjectId: projectId);

            case TxnSource.ContractorAccount when contractorId is Guid accCon:
                // On-account voucher with a contractor: a payment debits / a receipt credits what is owed to the contractor.
                return new LedgerLine(LedgerAccounts.ContractorsPayable, 0, 0,
                    SubKind: "Contractor", SubRefId: accCon, SubName: await NameAsync("Contractor", accCon), ContractorId: accCon, ProjectId: projectId);

            case TxnSource.SupplierPayment when supplierId is Guid sup:
                return new LedgerLine(LedgerAccounts.AccountsPayable, 0, 0,
                    SubKind: "Supplier", SubRefId: sup, SubName: await NameAsync("Supplier", sup), SupplierId: sup);

            case TxnSource.ContractorPayment when contractorId is Guid con:
                return new LedgerLine(LedgerAccounts.ContractorsPayable, 0, 0,
                    SubKind: "Contractor", SubRefId: con, SubName: await NameAsync("Contractor", con), ContractorId: con);

            case TxnSource.AdvanceDisbursement when employeeId is not null:
            case TxnSource.AdvanceRepayment when employeeId is not null:
            {
                var empId = employeeId.Value;
                return new LedgerLine(LedgerAccounts.EmployeeAdvances, 0, 0,
                    SubKind: "Employee", SubRefId: empId, SubName: await NameAsync("Employee", empId), EmployeeId: empId);
            }

            case TxnSource.RewardPayment:
                return new LedgerLine(LedgerAccounts.SalariesAndRewards, 0, 0, EmployeeId: employeeId);

            case TxnSource.SalaryPayment:
                // Paying a month's salary sheet clears what its accrual put on «رواتب مستحقة الدفع».
                return new LedgerLine(LedgerAccounts.SalariesPayable, 0, 0);

            case TxnSource.FixedAssetPurchase:
                if (await _db.FixedAssets.Where(a => a.PurchaseTransactionId == txn.Id)
                        .Join(_db.FixedAssetCategories, a => a.CategoryId, c => (Guid?)c.Id, (a, c) => c.AssetAccountId)
                        .FirstOrDefaultAsync(ct) is Guid assetAccountId
                    && await _db.Accounts.Where(x => x.Id == assetAccountId).Select(x => x.Code).FirstOrDefaultAsync(ct) is string assetCode)
                    return new LedgerLine(assetCode, 0, 0);
                return new LedgerLine(LedgerAccounts.GeneralExpenses, 0, 0, ProjectId: projectId);

            case TxnSource.CustodyDisbursement when employeeId is not null:
            case TxnSource.CustodyReturn when employeeId is not null:
                // Cash handed to / returned by a custodian moves the balance of their «العُهد المالية» subsidiary.
                return await CustodianLineAsync(employeeId.Value, ct);

            case TxnSource.ProjectExpense:
                return new LedgerLine(LedgerAccounts.ProjectCosts, 0, 0, ProjectId: projectId);

            // Manual income / expense, or any source missing its dimension: post to the chosen category (بند)
            // account when it's a user-defined one, else a generic P&L account.
            default:
                if (categoryId is Guid catId)
                {
                    var cat = await _db.TxnCategories.FirstOrDefaultAsync(c => c.Id == catId, ct);
                    if (cat is not null && !cat.IsBuiltIn)
                    {
                        var groupCode = txn.Type == TxnType.Income ? LedgerAccounts.RevenueGroup : LedgerAccounts.ExpensesGroup;
                        return new LedgerLine(groupCode, 0, 0, SubKind: "TxnCategory", SubRefId: catId, SubName: cat.Name, ProjectId: projectId);
                    }
                }
                return txn.Type == TxnType.Income
                    ? new LedgerLine(LedgerAccounts.OtherRevenue, 0, 0, ProjectId: projectId)
                    : new LedgerLine(LedgerAccounts.GeneralExpenses, 0, 0, ProjectId: projectId);
        }
    }

    /// <summary>The custodian's subsidiary of «العُهد المالية» (kept apart from their «سلف الموظفين» account).</summary>
    private async Task<LedgerLine> CustodianLineAsync(Guid employeeId, CancellationToken ct)
    {
        var name = await _db.Employees.Where(e => e.Id == employeeId).Select(e => e.FullName).FirstOrDefaultAsync(ct);
        return new LedgerLine(LedgerAccounts.FinancialCustody, 0, 0,
            SubKind: "Custodian", SubRefId: employeeId, SubName: name is null ? null : $"عهدة — {name}", EmployeeId: employeeId);
    }

    public async Task PostCustodyExpenseAsync(FinancialCustodyMovement expense, Guid employeeId, string description, CancellationToken ct = default)
    {
        if (expense.Amount <= 0) return;

        // Expense side: the user-defined category's account, else مصروفات عامة (like a manual expense voucher).
        var debit = new LedgerLine(LedgerAccounts.GeneralExpenses, expense.Amount, 0, description, ProjectId: expense.ProjectId, EmployeeId: employeeId);
        if (expense.CategoryId is Guid catId
            && await _db.TxnCategories.FirstOrDefaultAsync(c => c.Id == catId, ct) is { IsBuiltIn: false } cat)
            debit = new LedgerLine(LedgerAccounts.ExpensesGroup, expense.Amount, 0, description,
                SubKind: "TxnCategory", SubRefId: catId, SubName: cat.Name, ProjectId: expense.ProjectId, EmployeeId: employeeId);

        var credit = (await CustodianLineAsync(employeeId, ct)) with { Credit = expense.Amount, Memo = description };
        await _engine.PostAsync(expense.Date, description, AccountingSources.CustodyExpense, expense.Id, new[] { debit, credit }, ct);
    }

    public async Task EnsureCategoryAccountAsync(TxnCategory category, CancellationToken ct = default)
    {
        if (category.IsBuiltIn) return;   // built-in kinds (عام/سلفة/مكافأة) map to existing accounts
        var groupCode = category.Type == TxnType.Income ? LedgerAccounts.RevenueGroup : LedgerAccounts.ExpensesGroup;
        var acc = await _engine.ResolveAccountAsync(groupCode, "TxnCategory", category.Id, category.Name, ct);
        if (acc.Name != category.Name) acc.Name = category.Name;   // keep in sync on rename
    }

    public async Task RemoveByInstallmentAsync(Guid installmentId, CancellationToken ct = default)
    {
        var linked = await _db.SafeTransactions.Where(t => t.InstallmentId == installmentId).ToListAsync(ct);
        foreach (var t in linked) await RemoveTransactionAsync(t, ct);
    }

    public async Task RemoveTransactionAsync(SafeTransaction txn, CancellationToken ct = default)
    {
        await _engine.RemoveBySourceAsync("SafeTransaction", txn.Id, ct);
        _db.SafeTransactions.Remove(txn);
    }

    public async Task PostSaleContractAsync(SaleContract c, CancellationToken ct = default)
    {
        if (c.TotalPrice <= 0) return;
        var custName = await _db.Customers.Where(x => x.Id == c.CustomerId).Select(x => x.FullName).FirstOrDefaultAsync(ct);
        var unitCost = await _db.ProjectUnits.Where(u => u.Id == c.UnitId).Select(u => u.Cost).FirstOrDefaultAsync(ct);
        var desc = $"عقد بيع {c.Code}";

        var lines = new List<LedgerLine>
        {
            new(LedgerAccounts.AccountsReceivable, c.TotalPrice, 0, desc,
                SubKind: "Customer", SubRefId: c.CustomerId, SubName: custName,
                CustomerId: c.CustomerId, ProjectId: c.ProjectId, UnitId: c.UnitId),
            new(LedgerAccounts.SalesRevenue, 0, c.TotalPrice, desc,
                CustomerId: c.CustomerId, ProjectId: c.ProjectId, UnitId: c.UnitId),
        };
        // Relieve the sold unit's inventory to cost of sales.
        if (unitCost > 0)
        {
            lines.Add(new LedgerLine(LedgerAccounts.CostOfSales, unitCost, 0, desc,
                CustomerId: c.CustomerId, ProjectId: c.ProjectId, UnitId: c.UnitId));
            lines.Add(new LedgerLine(LedgerAccounts.RealEstateInventory, 0, unitCost, desc,
                ProjectId: c.ProjectId, UnitId: c.UnitId));
        }
        await _engine.PostAsync(c.ContractDate, desc, "SaleContract", c.Id, lines, ct);
    }

    public async Task SyncSaleContractCancellationAsync(SaleContract c, CancellationToken ct = default)
    {
        await _engine.RemoveBySourceAsync(AccountingSources.SaleContractCancel, c.Id, ct);
        if (!c.IsCancelled || c.TotalPrice <= 0) return;
        var custName = await _db.Customers.Where(x => x.Id == c.CustomerId).Select(x => x.FullName).FirstOrDefaultAsync(ct);
        var unitCost = await _db.ProjectUnits.Where(u => u.Id == c.UnitId).Select(u => u.Cost).FirstOrDefaultAsync(ct);
        var desc = $"فسخ عقد بيع {c.Code}";
        LedgerLine Customer(decimal dr, decimal cr, string memo) => new(LedgerAccounts.AccountsReceivable, dr, cr, memo,
            SubKind: "Customer", SubRefId: c.CustomerId, SubName: custName, CustomerId: c.CustomerId, ProjectId: c.ProjectId, UnitId: c.UnitId);

        var lines = new List<LedgerLine>
        {
            // Reverse the sale (what PostSaleContractAsync accrued).
            new(LedgerAccounts.SalesRevenue, c.TotalPrice, 0, desc, CustomerId: c.CustomerId, ProjectId: c.ProjectId, UnitId: c.UnitId),
            Customer(0, c.TotalPrice, desc),
        };
        // The unit goes back on stock.
        if (unitCost > 0)
        {
            lines.Add(new LedgerLine(LedgerAccounts.RealEstateInventory, unitCost, 0, desc, ProjectId: c.ProjectId, UnitId: c.UnitId));
            lines.Add(new LedgerLine(LedgerAccounts.CostOfSales, 0, unitCost, desc, CustomerId: c.CustomerId, ProjectId: c.ProjectId, UnitId: c.UnitId));
        }
        // The cancellation fee is kept out of what's owed back to the customer.
        if (c.CancelFeeAmount > 0)
        {
            var feeDesc = $"رسوم فسخ عقد بيع {c.Code} ({c.CancelFeePercent:0.##}%)";
            lines.Add(Customer(c.CancelFeeAmount, 0, feeDesc));
            lines.Add(new LedgerLine(LedgerAccounts.ContractCancellationFees, 0, c.CancelFeeAmount, feeDesc,
                CustomerId: c.CustomerId, ProjectId: c.ProjectId, UnitId: c.UnitId));
        }
        await _engine.PostAsync(c.CancelledAt ?? c.ContractDate, desc, AccountingSources.SaleContractCancel, c.Id, lines, ct);
    }

    public async Task SyncUnitInventoryAsync(ProjectUnit unit, CancellationToken ct = default)
    {
        await _engine.RemoveBySourceAsync("UnitInventory", unit.Id, ct);
        if (unit.Cost <= 0) return;
        var desc = $"مخزون وحدة {unit.Name}";
        var date = unit.CreatedAt == default ? DateTime.Today : unit.CreatedAt;
        await _engine.PostAsync(date, desc, "UnitInventory", unit.Id, new[]
        {
            new LedgerLine(LedgerAccounts.RealEstateInventory, unit.Cost, 0, desc, ProjectId: unit.ProjectId, UnitId: unit.Id),
            new LedgerLine(LedgerAccounts.OpeningBalanceEquity, 0, unit.Cost, desc, ProjectId: unit.ProjectId, UnitId: unit.Id),
        }, ct);
    }

    public async Task SyncEstatePurchaseAsync(RealEstatePurchase purchase, CancellationToken ct = default)
    {
        await _engine.RemoveBySourceAsync(AccountingSources.EstatePurchase, purchase.Id, ct);
        if (purchase.TotalPrice <= 0) return;
        var supName = await _db.Suppliers.Where(s => s.Id == purchase.SupplierId).Select(s => s.Name).FirstOrDefaultAsync(ct);
        var projName = await _db.Projects.Where(p => p.Id == purchase.ProjectId).Select(p => p.Name).FirstOrDefaultAsync(ct);
        var desc = $"عقد شراء عقار: {purchase.Description} — مشروع {projName}";
        await _engine.PostAsync(purchase.PurchaseDate, desc, AccountingSources.EstatePurchase, purchase.Id, new[]
        {
            // Charged to the project like a purchase invoice's non-stock lines (المشتريات), not to inventory.
            new LedgerLine(LedgerAccounts.Purchases, purchase.TotalPrice, 0, desc, SupplierId: purchase.SupplierId, ProjectId: purchase.ProjectId),
            new LedgerLine(LedgerAccounts.AccountsPayable, 0, purchase.TotalPrice, desc,
                SubKind: "Supplier", SubRefId: purchase.SupplierId, SubName: supName, SupplierId: purchase.SupplierId, ProjectId: purchase.ProjectId),
        }, ct);
    }

    public async Task SyncSupplierOrderAsync(SupplierOrder o, decimal orderValue, CancellationToken ct = default)
    {
        await _engine.RemoveBySourceAsync("SupplierOrder", o.Id, ct);
        // Only legacy orders (with a supplier) own a payable; new orders are plain requests.
        if (orderValue <= 0 || o.SupplierId is not Guid supplierId) return;
        var supName = await _db.Suppliers.Where(s => s.Id == supplierId).Select(s => s.Name).FirstOrDefaultAsync(ct);
        var desc = $"أمر توريد PO-{o.Number:D4}";
        await _engine.PostAsync(o.OrderDate, desc, "SupplierOrder", o.Id, new[]
        {
            new LedgerLine(LedgerAccounts.Purchases, orderValue, 0, desc, SupplierId: supplierId, ProjectId: o.ProjectId),
            new LedgerLine(LedgerAccounts.AccountsPayable, 0, orderValue, desc,
                SubKind: "Supplier", SubRefId: supplierId, SubName: supName, SupplierId: supplierId, ProjectId: o.ProjectId),
        }, ct);
    }

    public async Task SyncPurchaseInvoiceAsync(PurchaseInvoice inv, IReadOnlyList<PurchaseInvoiceItem> items, CancellationToken ct = default)
    {
        await _engine.RemoveBySourceAsync(AccountingSources.PurchaseInvoice, inv.Id, ct);
        var total = items.Sum(i => i.LineTotal);
        if (total <= 0) return;

        // Stock-tracked products clear the GRNI liability that goods receipts credit (Dr Inventory / Cr GRNI);
        // non-stock products (services, consumables) are expensed straight to المشتريات.
        var productIds = items.Select(i => i.ProductId).Distinct().ToList();
        var stocked = (await _db.Products.Where(p => productIds.Contains(p.Id) && p.TrackInventory)
            .Select(p => p.Id).ToListAsync(ct)).ToHashSet();
        var grniCode = await _db.InventoryPostingProfiles.Select(p => p.PurchaseGrniCode).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(grniCode)) grniCode = LedgerAccounts.GoodsReceivedNotInvoiced;

        var stockValue = items.Where(i => stocked.Contains(i.ProductId)).Sum(i => i.LineTotal);
        var otherValue = total - stockValue;
        var supName = await _db.Suppliers.Where(s => s.Id == inv.SupplierId).Select(s => s.Name).FirstOrDefaultAsync(ct);
        var desc = $"فاتورة مشتريات PI-{inv.Number}";

        var lines = new List<LedgerLine>();
        if (stockValue > 0)
            lines.Add(new LedgerLine(grniCode, stockValue, 0, $"{desc} — أصناف مخزنية", SupplierId: inv.SupplierId, ProjectId: inv.ProjectId));
        if (otherValue > 0)
            lines.Add(new LedgerLine(LedgerAccounts.Purchases, otherValue, 0, $"{desc} — أصناف غير مخزنية", SupplierId: inv.SupplierId, ProjectId: inv.ProjectId));
        lines.Add(new LedgerLine(LedgerAccounts.AccountsPayable, 0, total, desc,
            SubKind: "Supplier", SubRefId: inv.SupplierId, SubName: supName, SupplierId: inv.SupplierId, ProjectId: inv.ProjectId));

        await _engine.PostAsync(inv.InvoiceDate, desc, AccountingSources.PurchaseInvoice, inv.Id, lines, ct);
    }

    public async Task SyncSalesInvoiceAsync(ProductSalesInvoice inv, IReadOnlyList<ProductSalesInvoiceItem> items, CancellationToken ct = default)
    {
        await _engine.RemoveBySourceAsync(AccountingSources.SalesInvoice, inv.Id, ct);
        var total = items.Sum(i => i.LineTotal);
        if (total <= 0) return;

        var revenueCode = await _db.InventoryPostingProfiles.Select(p => p.SalesRevenueCode).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(revenueCode)) revenueCode = LedgerAccounts.GoodsSalesRevenue;
        var custName = await _db.Customers.IgnoreQueryFilters().Where(c => c.Id == inv.CustomerId).Select(c => c.FullName).FirstOrDefaultAsync(ct);
        var desc = $"فاتورة مبيعات SI-{inv.Number}";

        await _engine.PostAsync(inv.InvoiceDate, desc, AccountingSources.SalesInvoice, inv.Id, new[]
        {
            new LedgerLine(LedgerAccounts.AccountsReceivable, total, 0, desc,
                SubKind: "Customer", SubRefId: inv.CustomerId, SubName: custName, CustomerId: inv.CustomerId),
            new LedgerLine(revenueCode, 0, total, desc, CustomerId: inv.CustomerId),
        }, ct);
    }

    public async Task SyncBalanceAdjustmentAsync(BalanceAdjustment a, CancellationToken ct = default)
    {
        await _engine.RemoveBySourceAsync(AccountingSources.BalanceAdjustment, a.Id, ct);
        if (a.Amount <= 0) return;
        var isCustomer = a.CustomerId is not null;
        // Its effect on the party's account in that account's terms: a customer's balance is a debit, a supplier's /
        // contractor's a credit.
        var partyDebit = isCustomer ? a.Increase : !a.Increase;
        var counterCode = a.CounterAccountId is Guid cid
            ? await _db.Accounts.Where(x => x.Id == cid).Select(x => x.Code).FirstOrDefaultAsync(ct)
            : null;
        counterCode ??= partyDebit ? LedgerAccounts.AdjustmentsRevenue : LedgerAccounts.AdjustmentsExpense;
        var desc = $"تسوية رصيد ADJ-{a.Number}" + (string.IsNullOrWhiteSpace(a.Reason) ? "" : $" — {a.Reason}");
        LedgerLine party;
        if (isCustomer)
        {
            var name = await _db.Customers.IgnoreQueryFilters().Where(c => c.Id == a.CustomerId).Select(c => c.FullName).FirstOrDefaultAsync(ct);
            party = new LedgerLine(LedgerAccounts.AccountsReceivable, partyDebit ? a.Amount : 0, partyDebit ? 0 : a.Amount, desc,
                SubKind: "Customer", SubRefId: a.CustomerId, SubName: name, CustomerId: a.CustomerId);
        }
        else if (a.ContractorId is not null)
        {
            var name = await _db.Contractors.IgnoreQueryFilters().Where(c => c.Id == a.ContractorId).Select(c => c.Name).FirstOrDefaultAsync(ct);
            party = new LedgerLine(LedgerAccounts.ContractorsPayable, partyDebit ? a.Amount : 0, partyDebit ? 0 : a.Amount, desc,
                SubKind: "Contractor", SubRefId: a.ContractorId, SubName: name, ContractorId: a.ContractorId);
        }
        else
        {
            var name = await _db.Suppliers.IgnoreQueryFilters().Where(s => s.Id == a.SupplierId).Select(s => s.Name).FirstOrDefaultAsync(ct);
            party = new LedgerLine(LedgerAccounts.AccountsPayable, partyDebit ? a.Amount : 0, partyDebit ? 0 : a.Amount, desc,
                SubKind: "Supplier", SubRefId: a.SupplierId, SubName: name, SupplierId: a.SupplierId);
        }
        var counter = new LedgerLine(counterCode, partyDebit ? 0 : a.Amount, partyDebit ? a.Amount : 0, desc);
        await _engine.PostAsync(a.Date, desc, AccountingSources.BalanceAdjustment, a.Id, new[] { party, counter }, ct);
    }

    public async Task SyncSalesReturnAsync(ProductSalesReturn ret, int invoiceNumber, IReadOnlyList<ProductSalesReturnItem> items, CancellationToken ct = default)
    {
        await _engine.RemoveBySourceAsync(AccountingSources.SalesReturn, ret.Id, ct);
        var total = items.Sum(i => i.LineTotal);
        if (total <= 0) return;
        var custName = await _db.Customers.IgnoreQueryFilters().Where(c => c.Id == ret.CustomerId).Select(c => c.FullName).FirstOrDefaultAsync(ct);
        var desc = $"مرتجع مبيعات SR-{ret.Number} على الفاتورة SI-{invoiceNumber}";

        // Dr مردودات المبيعات / Cr العملاء — the return is a credit on the customer's receivable. The stock side
        // (Dr المخزون / Cr تكلفة المبيعات) is posted by the return's automatic goods receipt.
        await _engine.PostAsync(ret.ReturnDate, desc, AccountingSources.SalesReturn, ret.Id, new[]
        {
            new LedgerLine(LedgerAccounts.SalesReturns, total, 0, desc, CustomerId: ret.CustomerId),
            new LedgerLine(LedgerAccounts.AccountsReceivable, 0, total, desc,
                SubKind: "Customer", SubRefId: ret.CustomerId, SubName: custName, CustomerId: ret.CustomerId),
        }, ct);
    }

    public async Task SyncPurchaseReturnAsync(PurchaseReturn ret, int invoiceNumber, IReadOnlyList<PurchaseReturnItem> items,
        decimal stockValue, decimal stockIssueCost, CancellationToken ct = default)
    {
        await _engine.RemoveBySourceAsync(AccountingSources.PurchaseReturn, ret.Id, ct);
        var total = items.Sum(i => i.LineTotal);
        if (total <= 0) return;
        var grniCode = await _db.InventoryPostingProfiles.Select(p => p.PurchaseGrniCode).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(grniCode)) grniCode = LedgerAccounts.GoodsReceivedNotInvoiced;
        var supName = await _db.Suppliers.IgnoreQueryFilters().Where(s => s.Id == ret.SupplierId).Select(s => s.Name).FirstOrDefaultAsync(ct);
        var desc = $"مرتجع مشتريات PR-{ret.Number} على الفاتورة PI-{invoiceNumber}";

        // Dr الموردون (the whole return) / Cr GRNI by what the goods issue took out of stock (it debited GRNI by the
        // same amount, so GRNI nets to zero) / Cr مردودات المشتريات for non-stock lines. The issue takes the goods out
        // at their invoice cost; only if the stock on hand was worth less does a difference remain, booked as an
        // inventory loss / gain so the entry stays balanced.
        var otherValue = total - stockValue;
        var diff = stockValue - stockIssueCost;
        var lines = new List<LedgerLine>
        {
            new(LedgerAccounts.AccountsPayable, total, 0, desc,
                SubKind: "Supplier", SubRefId: ret.SupplierId, SubName: supName, SupplierId: ret.SupplierId, ProjectId: ret.ProjectId),
        };
        if (stockIssueCost > 0)
            lines.Add(new LedgerLine(grniCode, 0, stockIssueCost, $"{desc} — أصناف مخزنية", SupplierId: ret.SupplierId, ProjectId: ret.ProjectId));
        if (otherValue > 0)
            lines.Add(new LedgerLine(LedgerAccounts.PurchaseReturns, 0, otherValue, $"{desc} — أصناف غير مخزنية", SupplierId: ret.SupplierId, ProjectId: ret.ProjectId));
        if (diff > 0)
            lines.Add(new LedgerLine(LedgerAccounts.OtherRevenue, 0, diff, $"{desc} — فرق تكلفة المرتجع", ProjectId: ret.ProjectId));
        else if (diff < 0)
            lines.Add(new LedgerLine(LedgerAccounts.GeneralExpenses, -diff, 0, $"{desc} — فرق تكلفة المرتجع", ProjectId: ret.ProjectId));

        await _engine.PostAsync(ret.ReturnDate, desc, AccountingSources.PurchaseReturn, ret.Id, lines, ct);
    }

    public async Task SyncAdvanceSalaryDeductionAsync(AdvanceRepayment repayment, Advance advance, CancellationToken ct = default)
    {
        await _engine.RemoveBySourceAsync(AccountingSources.AdvanceSalaryDeduction, repayment.Id, ct);
        if (repayment.Status != PayStatus.Paid || repayment.IncomeTxnId is not null || repayment.Amount <= 0) return;
        var empName = await _db.Employees.IgnoreQueryFilters().Where(e => e.Id == advance.EmployeeId).Select(e => e.FullName).FirstOrDefaultAsync(ct);
        var desc = $"خصم قسط السلفة ADV-{advance.Number:D4} رقم {repayment.SeqNo} من الراتب";
        // The installment was withheld from the employee's salary: the salary it settles is an expense, and the
        // advance the employee owed goes down by it.
        await _engine.PostAsync(repayment.PaidDate ?? _clock.Today, desc, AccountingSources.AdvanceSalaryDeduction, repayment.Id, new[]
        {
            new LedgerLine(LedgerAccounts.SalariesAndRewards, repayment.Amount, 0, desc, EmployeeId: advance.EmployeeId),
            new LedgerLine(LedgerAccounts.EmployeeAdvances, 0, repayment.Amount, desc,
                SubKind: "Employee", SubRefId: advance.EmployeeId, SubName: empName, EmployeeId: advance.EmployeeId),
        }, ct);
    }

    public async Task SyncSalarySheetAsync(SalarySheet sheet, IReadOnlyList<SalarySheetLine> lines, DateTime date, CancellationToken ct = default)
    {
        await _engine.RemoveBySourceAsync(AccountingSources.SalarySheet, sheet.Id, ct);
        var desc = $"استحقاق رواتب شهر {sheet.Month:D2}/{sheet.Year}";
        var entry = new List<LedgerLine>();
        decimal net = 0m;
        foreach (var l in lines)
        {
            // Each employee's cost of the month (salary ± variables, rewards included) is an expense …
            var gross = l.Salary + l.Additions - l.Deductions;
            if (gross != 0)
                entry.Add(new LedgerLine(LedgerAccounts.SalariesAndRewards, Math.Max(gross, 0), Math.Max(-gross, 0), $"{desc} — {l.EmployeeName}", EmployeeId: l.EmployeeId));
            // … the advance installments it withholds lower what the employee owes …
            if (l.AdvanceRepayment > 0)
                entry.Add(new LedgerLine(LedgerAccounts.EmployeeAdvances, 0, l.AdvanceRepayment, $"خصم أقساط سلف من راتب {l.EmployeeName}",
                    SubKind: "Employee", SubRefId: l.EmployeeId, SubName: l.EmployeeName, EmployeeId: l.EmployeeId));
            net += l.NetSalary;
        }
        // … and the rest is owed to the employees until the sheet is paid.
        if (net != 0)
            entry.Add(new LedgerLine(LedgerAccounts.SalariesPayable, Math.Max(-net, 0), Math.Max(net, 0), desc));
        if (entry.Count >= 2)
            await _engine.PostAsync(date, desc, AccountingSources.SalarySheet, sheet.Id, entry, ct);
    }

    public async Task PostSafeTransferAsync(SafeTransfer transfer, SafeTransaction outTxn, SafeTransaction inTxn, CancellationToken ct = default)
    {
        await RemoveSafeTransferEntriesAsync(transfer, outTxn, inTxn, ct);
        var fromName = await _db.Safes.Where(s => s.Id == outTxn.SafeId).Select(s => s.Name).FirstOrDefaultAsync(ct);
        var toName = await _db.Safes.Where(s => s.Id == inTxn.SafeId).Select(s => s.Name).FirstOrDefaultAsync(ct);

        // One direct entry for the whole transfer: Dr destination safe / Cr source safe.
        await _engine.PostAsync(transfer.OccurredAt, outTxn.Description, AccountingSources.SafeTransfer, transfer.Id, new[]
        {
            new LedgerLine(LedgerAccounts.CashAndBanks, transfer.Amount, 0, outTxn.Description, SubKind: "Safe", SubRefId: inTxn.SafeId, SubName: toName),
            new LedgerLine(LedgerAccounts.CashAndBanks, 0, transfer.Amount, outTxn.Description, SubKind: "Safe", SubRefId: outTxn.SafeId, SubName: fromName),
        }, ct);
    }

    public async Task RemoveSafeTransferAsync(SafeTransfer transfer, SafeTransaction outTxn, SafeTransaction inTxn, CancellationToken ct = default)
    {
        await RemoveSafeTransferEntriesAsync(transfer, outTxn, inTxn, ct);
        _db.SafeTransactions.Remove(outTxn);
        _db.SafeTransactions.Remove(inTxn);
    }

    private async Task RemoveSafeTransferEntriesAsync(SafeTransfer transfer, SafeTransaction outTxn, SafeTransaction inTxn, CancellationToken ct)
    {
        await _engine.RemoveBySourceAsync(AccountingSources.SafeTransfer, transfer.Id, ct);
        // Transfers saved before the direct entry was introduced had one entry per movement — clear those too.
        await _engine.RemoveBySourceAsync("SafeTransaction", outTxn.Id, ct);
        await _engine.RemoveBySourceAsync("SafeTransaction", inTxn.Id, ct);
    }

    public async Task SyncWorkOrderAsync(WorkOrder o, CancellationToken ct = default)
    {
        await _engine.RemoveBySourceAsync("WorkOrder", o.Id, ct);
        // The amount is the sum of the order's rows — load them if the caller didn't (an order always has ≥ 1 row).
        var items = o.Items.Count > 0 ? o.Items : await _db.WorkOrderItems.Where(i => i.WorkOrderId == o.Id).ToListAsync(ct);
        var amount = items.Sum(i => i.ActualTotal);
        if (amount <= 0) return;
        var conName = await _db.Contractors.Where(c => c.Id == o.ContractorId).Select(c => c.Name).FirstOrDefaultAsync(ct);
        var desc = $"أمر شغل WO-{o.Number}";
        await _engine.PostAsync(o.OrderDate, desc, "WorkOrder", o.Id, new[]
        {
            new LedgerLine(LedgerAccounts.ContractingCosts, amount, 0, desc, ContractorId: o.ContractorId, ProjectId: o.ProjectId),
            new LedgerLine(LedgerAccounts.ContractorsPayable, 0, amount, desc,
                SubKind: "Contractor", SubRefId: o.ContractorId, SubName: conName, ContractorId: o.ContractorId, ProjectId: o.ProjectId),
        }, ct);
    }

    public Task RemoveObligationAsync(string sourceType, Guid sourceId, CancellationToken ct = default)
        => _engine.RemoveBySourceAsync(sourceType, sourceId, ct);

    public async Task PostSafeOpeningBalanceAsync(Safe safe, CancellationToken ct = default, DateTime? date = null)
    {
        await _engine.RemoveBySourceAsync("SafeOpening", safe.Id, ct);
        if (safe.InitialAmount == 0) return;
        var desc = $"رصيد افتتاحي للخزنة {safe.Name}";
        var abs = Math.Abs(safe.InitialAmount);
        var positive = safe.InitialAmount > 0;
        // Dated the tenant's opening date (الأرصدة الافتتاحية) once one is set, else when the safe was created.
        date ??= await _db.AccountOpeningBalances.Select(b => (DateTime?)b.Date).MinAsync(ct)
                 ?? (safe.CreatedAt == default ? _clock.Now : safe.CreatedAt);
        await _engine.PostAsync(date.Value, desc, "SafeOpening", safe.Id, new[]
        {
            new LedgerLine(LedgerAccounts.CashAndBanks, positive ? abs : 0, positive ? 0 : abs, desc,
                SubKind: "Safe", SubRefId: safe.Id, SubName: safe.Name),
            new LedgerLine(LedgerAccounts.OpeningBalanceEquity, positive ? 0 : abs, positive ? abs : 0, desc),
        }, ct);
    }
}

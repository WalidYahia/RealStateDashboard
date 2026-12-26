using RealState.Application.Entities;
using RealState.Application.Enums;

namespace RealState.Application.Accounting;

/// <summary>Numbering of income / expense vouchers (سند قبض / سند صرف) — <see cref="Entities.SafeTransaction.Serial"/>.</summary>
public static class VoucherSerials
{
    /// <summary>Serial = year × this + sequence (7 digits), e.g. 20260000001; resets each year per voucher type.</summary>
    public const long YearMultiplier = 10_000_000L;
}

/// <summary>Journal source tags for business documents whose entries are removed/re-posted by source.</summary>
public static class AccountingSources
{
    public const string PurchaseInvoice = "PurchaseInvoice";
    public const string SafeTransfer = "SafeTransfer";
    public const string SalesInvoice = "ProductSalesInvoice";
    public const string SalesReturn = "ProductSalesReturn";
    public const string PurchaseReturn = "PurchaseReturn";
    public const string AdvanceSalaryDeduction = "AdvanceSalaryDeduction";
    public const string CustodyExpense = "CustodyExpense";
    /// <summary>A sale contract's cancellation (فسخ التعاقد) — SourceId = the contract.</summary>
    public const string SaleContractCancel = "SaleContractCancel";
    /// <summary>An account's opening balance (SourceId = the account) — safes use "SafeOpening".</summary>
    public const string OpeningBalance = "OpeningBalance";
    /// <summary>A customer / supplier balance adjustment (تسوية رصيد) — SourceId = the adjustment.</summary>
    public const string BalanceAdjustment = "BalanceAdjustment";
    /// <summary>A سمسرة project's building purchase (عقد شراء العقار) — SourceId = the purchase.</summary>
    public const string EstatePurchase = "RealEstatePurchase";
    /// <summary>A month's salary sheet accrual (كشف رواتب) — SourceId = the sheet.</summary>
    public const string SalarySheet = "SalarySheet";
    /// <summary>Non-cash owner capital entries (عينية / افتتاحي / تخصيص) — SourceId = the capital transaction.</summary>
    public const string OwnerCapital = "OwnerCapital";
    /// <summary>Non-cash investment entries (تسوية / استبعاد بلا متحصلات) — SourceId = the movement.</summary>
    public const string Investment = "CompanyInvestment";
    /// <summary>An approved profit distribution — SourceId = the distribution.</summary>
    public const string ProfitDistribution = "ProfitDistribution";
    /// <summary>A year's closing entry and its reversal — SourceId = the closing. Income statements leave it out.</summary>
    public const string YearClose = "YearClose";
}

public interface IAccountingService
{
    /// <summary>
    /// Records a cash movement (SafeTransaction) AND posts its balanced journal entry through the ledger
    /// engine — both added to the current unit of work so the caller's SaveChanges commits them atomically.
    /// The optional dimension ids let the entry settle the right subsidiary (customer / supplier / contractor
    /// / employee) and carry analysis dimensions.
    /// </summary>
    Task<SafeTransaction> AddTransactionAsync(
        Guid safeId, TxnType type, TxnSource source, decimal amount, DateTime occurredAt, string description,
        Guid? installmentId = null, Guid? stageExpenseId = null, Guid? projectId = null,
        Guid? customerId = null, Guid? supplierId = null, Guid? contractorId = null, Guid? employeeId = null,
        Guid? unitId = null, Guid? categoryId = null, CancellationToken ct = default);

    /// <summary>
    /// Records a numbered cash movement (سند صرف / سند قبض) WITHOUT posting a journal entry — for callers that post their
    /// own entry (fixed-asset purchase / sale). Added to the unit of work; no SaveChanges.
    /// </summary>
    Task<SafeTransaction> AddVoucherAsync(Guid safeId, TxnType type, TxnSource source, decimal amount, DateTime occurredAt,
        string description, CancellationToken ct = default);

    /// <summary>Ensures a chart-of-accounts account exists for a user-defined expense/income category (بند).</summary>
    Task EnsureCategoryAccountAsync(TxnCategory category, CancellationToken ct = default);

    Task RemoveByInstallmentAsync(Guid installmentId, CancellationToken ct = default);

    /// <summary>Removes a cash movement AND its journal entry (used when a movement is deleted).</summary>
    Task RemoveTransactionAsync(SafeTransaction txn, CancellationToken ct = default);

    /// <summary>Posts the settlement entry for an existing cash movement (used by the one-time backfill).</summary>
    Task PostCashSettlementAsync(SafeTransaction txn,
        Guid? projectId = null, Guid? customerId = null, Guid? supplierId = null, Guid? contractorId = null, Guid? employeeId = null, Guid? unitId = null,
        Guid? categoryId = null, CancellationToken ct = default);

    /// <summary>Safe opening balance → Dr النقدية / Cr رصيد افتتاحي for the safe's InitialAmount.</summary>
    Task PostSafeOpeningBalanceAsync(Safe safe, CancellationToken ct = default, DateTime? date = null);

    // ---- accrual obligation postings (create the receivable/payable side) ----

    /// <summary>Sale contract → Dr العملاء (ذمم مدينة) / Cr إيرادات المبيعات (accrues revenue + receivable).</summary>
    Task PostSaleContractAsync(SaleContract contract, CancellationToken ct = default);

    /// <summary>
    /// Cancelled sale contract (فسخ التعاقد) → reverses the sale: Dr إيرادات المبيعات / Cr العملاء (the customer) for the
    /// total price, and Dr مخزون العقارات / Cr تكلفة المبيعات for the unit's cost (back on stock); the fee kept is
    /// Dr العملاء / Cr إيرادات رسوم فسخ التعاقد. The customer is left owed (دائن) what they paid less the fee, settled
    /// by <see cref="TxnSource.ContractCancelRefund"/> vouchers. Re-posts (removes old first); posts nothing while the
    /// contract isn't cancelled. No SaveChanges.
    /// </summary>
    Task SyncSaleContractCancellationAsync(SaleContract contract, CancellationToken ct = default);

    /// <summary>Legacy supplier order (one that still has a supplier) → Dr المشتريات / Cr الموردون. Re-posts
    /// (removes old first) so edits stay in sync; orders without a supplier post nothing.</summary>
    Task SyncSupplierOrderAsync(SupplierOrder order, decimal orderValue, CancellationToken ct = default);

    /// <summary>Purchase invoice → Dr بضاعة واردة لم تُفوتر (stock products) / Dr المشتريات (non-stock products),
    /// Cr الموردون (the supplier's payable). Re-posts (removes old first) so edits stay in sync.</summary>
    Task SyncPurchaseInvoiceAsync(PurchaseInvoice invoice, IReadOnlyList<PurchaseInvoiceItem> items, CancellationToken ct = default);

    /// <summary>Product sales invoice → Dr العملاء (the customer's receivable) / Cr the inventory posting profile's
    /// sales-revenue account (إيرادات مبيعات البضائع by default). Re-posts (removes old first) so edits stay in sync.
    /// The cost side (Dr تكلفة المبيعات / Cr المخزون) is posted by the invoice's automatic goods issue.</summary>
    Task SyncSalesInvoiceAsync(ProductSalesInvoice invoice, IReadOnlyList<ProductSalesInvoiceItem> items, CancellationToken ct = default);

    /// <summary>Sales return → Dr مردودات المبيعات / Cr العملاء (a credit on the customer's receivable). The stock side
    /// (Dr المخزون / Cr تكلفة المبيعات) is posted by the return's automatic goods receipt. Re-posts (removes old first).</summary>
    /// <summary>
    /// Posts (re-posts) a balance adjustment: customer up — Dr العملاء / Cr counter; customer down — Dr counter / Cr العملاء;
    /// supplier (contractor) up — Dr counter / Cr الموردون (المقاولون); down — the reverse. The counter is the picked account,
    /// else «تسويات أرصدة دائنة» (4930) / «تسويات أرصدة مدينة» (5930) for the direction.
    /// </summary>
    Task SyncBalanceAdjustmentAsync(BalanceAdjustment adjustment, CancellationToken ct = default);

    Task SyncSalesReturnAsync(ProductSalesReturn ret, int invoiceNumber, IReadOnlyList<ProductSalesReturnItem> items, CancellationToken ct = default);

    /// <summary>Purchase return → Dr الموردون / Cr بضاعة واردة لم تُفوتر (by <paramref name="stockIssueCost"/>, what the
    /// return's goods issue took out of stock — that issue debited GRNI by the same amount) / Cr مردودات المشتريات
    /// (non-stock lines); a difference between the stock lines' invoice value <paramref name="stockValue"/> and the issue
    /// cost goes to إيرادات أخرى / مصروفات عامة. Re-posts (removes old first).</summary>
    Task SyncPurchaseReturnAsync(PurchaseReturn ret, int invoiceNumber, IReadOnlyList<PurchaseReturnItem> items,
        decimal stockValue, decimal stockIssueCost, CancellationToken ct = default);

    /// <summary>A from-salary advance installment marked paid → Dr رواتب ومكافآت / Cr سلف الموظفين (the employee);
    /// marked unpaid → the entry is removed. Re-posts (removes old first). Cash repayments post through their income.</summary>
    Task SyncAdvanceSalaryDeductionAsync(AdvanceRepayment repayment, Advance advance, CancellationToken ct = default);

    /// <summary>
    /// A month's salary sheet (accrual) → per employee Dr الرواتب والمكافآت (salary ± variables, rewards included) and
    /// Cr سلف الموظفين (the advance installments withheld); Cr رواتب مستحقة الدفع for the total net. Re-posts (removes the
    /// old entry first). Paying the sheet (TxnSource.SalaryPayment) clears رواتب مستحقة. No SaveChanges.
    /// </summary>
    Task SyncSalarySheetAsync(SalarySheet sheet, IReadOnlyList<SalarySheetLine> lines, DateTime date, CancellationToken ct = default);

    /// <summary>An expense settled from a cash custody → Dr its category's expense account (مصروفات عامة when none) /
    /// Cr «العُهد المالية» (the custodian). Tagged <see cref="AccountingSources.CustodyExpense"/> + the movement id; removed
    /// with <see cref="RemoveObligationAsync"/>. No SaveChanges.</summary>
    Task PostCustodyExpenseAsync(FinancialCustodyMovement expense, Guid employeeId, string description, CancellationToken ct = default);

    /// <summary>Work order → Dr أعمال المقاولات / Cr المقاولون at its current الإجمالي الفعلي. Re-posts on progress/edit.</summary>
    Task SyncWorkOrderAsync(WorkOrder order, CancellationToken ct = default);

    /// <summary>Unit cost → Dr مخزون العقارات / Cr رصيد افتتاحي (brings the unit onto inventory). Re-posts on cost change.</summary>
    Task SyncUnitInventoryAsync(ProjectUnit unit, CancellationToken ct = default);

    /// <summary>«شراء و بيع» building purchase → Dr المشتريات (the project) / Cr الموردون (the supplier) for the full price —
    /// a project expense, like a purchase invoice. Re-posts on edit. No SaveChanges.</summary>
    Task SyncEstatePurchaseAsync(RealEstatePurchase purchase, CancellationToken ct = default);

    // ---- safe transfers (تحويل بين الخزائن) ----

    /// <summary>(Re-)posts a transfer as one direct entry — Dr destination safe / Cr source safe — tagged with the
    /// transfer (its two movements carry no entry of their own). No SaveChanges.</summary>
    Task PostSafeTransferAsync(SafeTransfer transfer, SafeTransaction outTxn, SafeTransaction inTxn, CancellationToken ct = default);

    /// <summary>Removes a transfer's two movements and its journal entry. No SaveChanges.</summary>
    Task RemoveSafeTransferAsync(SafeTransfer transfer, SafeTransaction outTxn, SafeTransaction inTxn, CancellationToken ct = default);

    /// <summary>Removes the journal entries produced by a business record (sale/order/work order) on delete.</summary>
    Task RemoveObligationAsync(string sourceType, Guid sourceId, CancellationToken ct = default);
}

using RealState.Application.Enums;

namespace RealState.Application.Common;

/// <summary>One row of the default chart of accounts used to seed a tenant.</summary>
public sealed record AccountDef(string Code, string Name, AccountType Type, string? ParentCode, bool IsPostable, string? SubKind = null);

/// <summary>
/// Well-known account codes referenced by the accounting engine, plus the default chart of accounts
/// seeded per tenant. Control accounts (A/R, A/P, advances, contractors, cash) are non-postable groups;
/// the engine posts to a per-entity subsidiary child created on demand (<see cref="AccountDef.SubKind"/>).
/// </summary>
public static class LedgerAccounts
{
    // --- control / parent accounts (non-postable) ---
    public const string CashAndBanks = "1100";          // safes are postable children (SubKind=Safe)
    public const string AccountsReceivable = "1200";    // customers (SubKind=Customer)
    public const string EmployeeAdvances = "1300";      // employees (SubKind=Employee)
    public const string FinancialCustody = "1350";      // cash custodies / imprest funds — custodians (SubKind=Custodian)
    public const string FixedAssetsCost = "1500";       // fixed assets at cost — one child per asset category (SubKind=AssetCategory)
    public const string AccumulatedDepreciation = "1590"; // contra-asset — one child per asset category (SubKind=AssetCategoryDepreciation)
    public const string DepreciationExpense = "5600";   // مصروف الإهلاك
    public const string AssetDisposalGain = "4960";     // أرباح استبعاد الأصول
    public const string AssetDisposalLoss = "5960";     // خسائر استبعاد الأصول
    public const string AccountsPayable = "2100";       // suppliers (SubKind=Supplier)
    public const string ContractorsPayable = "2200";    // contractors (SubKind=Contractor)

    /// <summary>Goods Received Not Invoiced — the liability credited when stock is received before the supplier invoice.</summary>
    public const string GoodsReceivedNotInvoiced = "2300";

    /// <summary>رواتب مستحقة الدفع — credited when a month's salary sheet is saved (accrued), cleared when it's paid.</summary>
    public const string SalariesPayable = "2400";

    // --- owners & investments (الملاك والاستثمارات) ---
    public const string OwnerAdvances = "1370";         // سلف على الملاك (SubKind=OwnerAdvance)
    public const string Investments = "1600";           // group
    public const string InvestmentProperty = "1610";    // one child per investment (SubKind=Investment)
    public const string FinancialInvestments = "1620";
    public const string JointVentures = "1630";
    public const string OtherInvestments = "1690";
    public const string DividendsPayable = "2500";      // SubKind=OwnerDividend / PartnerDividend
    public const string OwnerLoans = "2600";            // SubKind=OwnerLoan
    public const string PartnersCurrent = "2650";       // SubKind=PartnerCurrent
    public const string OwnersCurrent = "3150";         // SubKind=OwnerCurrent
    public const string RetainedEarnings = "3300";      // الأرباح المحتجزة
    public const string InvestmentIncome = "4970";
    public const string InvestmentGain = "4975";
    public const string InvestmentExpense = "5970";
    public const string InvestmentLoss = "5975";
    /// <summary>Capital that was on 3100 before it was split per owner (رأس المال — غير موزَّع على الملاك).</summary>
    public const string UnallocatedCapital = "3100.0";
    public const string UnallocatedCapitalName = "رأس المال — غير موزَّع على الملاك";

    // --- group parents that user-defined categories (بنود) hang under ---
    public const string RevenueGroup = "4000";
    public const string ExpensesGroup = "5000";

    // --- postable leaf accounts ---
    public const string RealEstateInventory = "1400";
    public const string GoodsInventory = "1410";        // control account; per-warehouse subsidiaries hang under it
    public const string OwnerCapital = "3100";          // control: one child per owner (SubKind=OwnerCapital)
    public const string OpeningBalanceEquity = "3200";
    public const string SalesRevenue = "4100";         // real-estate sales (عقود البيع)
    public const string GoodsSalesRevenue = "4200";    // product sales invoices (فواتير المبيعات)
    public const string SalesReturns = "4250";         // مردودات المبيعات — contra-revenue (debit balance), sales returns
    public const string PurchaseReturns = "5350";      // مردودات المشتريات — contra-expense (credit balance), non-stock purchase returns
    public const string InventoryCostGain = "4950";    // أرباح تسوية تكلفة المخزون — cost updates that raise stock value
    public const string InventoryCostLoss = "5950";    // خسائر تسوية تكلفة المخزون — cost updates that lower stock value
    public const string OtherRevenue = "4900";
    public const string AdjustmentsRevenue = "4930";   // تسويات أرصدة دائنة — a customer balance raised / a supplier balance lowered
    public const string ContractCancellationFees = "4910";   // إيرادات رسوم فسخ التعاقد — the fee kept when a sale contract is cancelled
    public const string CostOfSales = "5100";
    public const string ProjectCosts = "5200";
    public const string Purchases = "5300";
    public const string ContractingCosts = "5400";
    public const string SalariesAndRewards = "5500";
    public const string GeneralExpenses = "5900";
    public const string AdjustmentsExpense = "5930";   // تسويات أرصدة مدينة — a customer balance lowered / a supplier balance raised

    /// <summary>Control accounts whose children are per-entity subsidiaries — added only from their own
    /// pages (customers / suppliers / contractors / safes / employees / fixed-asset categories), never hand-added in the chart.</summary>
    public static readonly IReadOnlyList<string> SubsidiaryControls =
        new[] { CashAndBanks, AccountsReceivable, EmployeeAdvances, FinancialCustody, AccountsPayable, ContractorsPayable, GoodsInventory,
                FixedAssetsCost, AccumulatedDepreciation, OwnerCapital, OwnersCurrent, OwnerAdvances, OwnerLoans, DividendsPayable,
                PartnersCurrent, InvestmentProperty, FinancialInvestments, JointVentures, OtherInvestments };

    public static readonly IReadOnlyList<AccountDef> Defaults = new List<AccountDef>
    {
        // Assets
        new("1000", "الأصول", AccountType.Asset, null, false),
        new(CashAndBanks, "النقدية والبنوك", AccountType.Asset, "1000", false),
        new(AccountsReceivable, "العملاء (ذمم مدينة)", AccountType.Asset, "1000", false),
        new(EmployeeAdvances, "سلف الموظفين", AccountType.Asset, "1000", false),
        new(FinancialCustody, "العُهد المالية", AccountType.Asset, "1000", false),
        new(RealEstateInventory, "مخزون العقارات", AccountType.Asset, "1000", true),
        new(FixedAssetsCost, "الأصول الثابتة", AccountType.Asset, "1000", false),
        new(AccumulatedDepreciation, "مجمع إهلاك الأصول الثابتة", AccountType.Asset, "1000", false),
        new(GoodsInventory, "المخزون", AccountType.Asset, "1000", false),   // control; per-warehouse subsidiaries
        new(OwnerAdvances, "سلف على الملاك", AccountType.Asset, "1000", false),
        new(Investments, "الاستثمارات", AccountType.Asset, "1000", false),
        new(InvestmentProperty, "استثمارات عقارية", AccountType.Asset, Investments, false),
        new(FinancialInvestments, "استثمارات مالية وحصص في شركات", AccountType.Asset, Investments, false),
        new(JointVentures, "مشروعات مشتركة", AccountType.Asset, Investments, false),
        new(OtherInvestments, "استثمارات أخرى", AccountType.Asset, Investments, false),

        // Liabilities
        new("2000", "الخصوم", AccountType.Liability, null, false),
        new(AccountsPayable, "الموردون (ذمم دائنة)", AccountType.Liability, "2000", false),
        new(ContractorsPayable, "المقاولون (ذمم دائنة)", AccountType.Liability, "2000", false),
        new(GoodsReceivedNotInvoiced, "بضاعة واردة لم تُفوتر", AccountType.Liability, "2000", true),
        new(SalariesPayable, "رواتب مستحقة الدفع", AccountType.Liability, "2000", true),
        new(DividendsPayable, "توزيعات أرباح مستحقة", AccountType.Liability, "2000", false),
        new(OwnerLoans, "قروض الملاك", AccountType.Liability, "2000", false),
        new(PartnersCurrent, "جاري الشركاء الخارجيين", AccountType.Liability, "2000", false),

        // Equity
        new("3000", "حقوق الملكية", AccountType.Equity, null, false),
        new(OwnerCapital, "رأس المال", AccountType.Equity, "3000", false),
        new(OwnersCurrent, "جاري الملاك", AccountType.Equity, "3000", false),
        new(OpeningBalanceEquity, "رصيد افتتاحي", AccountType.Equity, "3000", true),
        new(RetainedEarnings, "الأرباح المحتجزة (المرحلة)", AccountType.Equity, "3000", true),

        // Revenue
        new("4000", "الإيرادات", AccountType.Revenue, null, false),
        new(SalesRevenue, "إيرادات المبيعات", AccountType.Revenue, "4000", true),
        new(GoodsSalesRevenue, "إيرادات مبيعات البضائع", AccountType.Revenue, "4000", true),
        new(SalesReturns, "مردودات المبيعات", AccountType.Revenue, "4000", true),
        new(InventoryCostGain, "أرباح تسوية تكلفة المخزون", AccountType.Revenue, "4000", true),
        new(AssetDisposalGain, "أرباح استبعاد الأصول", AccountType.Revenue, "4000", true),
        new(OtherRevenue, "إيرادات أخرى", AccountType.Revenue, "4000", true),
        new(AdjustmentsRevenue, "تسويات أرصدة دائنة", AccountType.Revenue, "4000", true),
        new(ContractCancellationFees, "إيرادات رسوم فسخ التعاقد", AccountType.Revenue, "4000", true),
        new(InvestmentIncome, "إيرادات الاستثمارات", AccountType.Revenue, "4000", true),
        new(InvestmentGain, "أرباح بيع وتسوية الاستثمارات", AccountType.Revenue, "4000", true),

        // Expenses
        new("5000", "المصروفات", AccountType.Expense, null, false),
        new(CostOfSales, "تكلفة المبيعات", AccountType.Expense, "5000", true),
        new(ProjectCosts, "مصروفات المشاريع", AccountType.Expense, "5000", true),
        new(Purchases, "المشتريات", AccountType.Expense, "5000", true),
        new(PurchaseReturns, "مردودات المشتريات", AccountType.Expense, "5000", true),
        new(ContractingCosts, "أعمال المقاولات", AccountType.Expense, "5000", true),
        new(SalariesAndRewards, "رواتب ومكافآت", AccountType.Expense, "5000", true),
        new(DepreciationExpense, "مصروف الإهلاك", AccountType.Expense, "5000", true),
        new(AssetDisposalLoss, "خسائر استبعاد الأصول", AccountType.Expense, "5000", true),
        new(InventoryCostLoss, "خسائر تسوية تكلفة المخزون", AccountType.Expense, "5000", true),
        new(GeneralExpenses, "مصروفات عامة", AccountType.Expense, "5000", true),
        new(AdjustmentsExpense, "تسويات أرصدة مدينة", AccountType.Expense, "5000", true),
        new(InvestmentExpense, "مصروفات الاستثمارات", AccountType.Expense, "5000", true),
        new(InvestmentLoss, "خسائر بيع وتسوية الاستثمارات", AccountType.Expense, "5000", true),
    };
}

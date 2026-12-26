using RealState.Application.Common;

namespace RealState.Web.Assistant;

/// <summary>One side of an entry: «من ح/» (debit) or «إلى ح/» (credit), with the account code in the chart.</summary>
public sealed record LedgerGuideLine(string Side, string Account, string Code, string? Note = null);

/// <summary>
/// How an operation in the app posts to the ledger — written for users who are not accountants. <see cref="PageKey"/> is
/// the <see cref="Navigation.NavigationCatalog"/> page where the operation is done (linked only when the user can see it).
/// </summary>
public sealed record LedgerGuideEntry(string Key, string Title, string[] Aliases, string When, LedgerGuideLine[] Lines,
    string? Notes, string? PageKey);

/// <summary>
/// The posting rules the app applies automatically (AccountingService / InventoryEngine / FixedAssetAccounting), as a
/// read-only reference for the assistant. Keep it in step with those services when a posting rule changes.
/// The assistant only explains these: every entry is posted by the app itself when the user saves the document.
/// </summary>
public static class LedgerGuide
{
    private const string Dr = "مدين";
    private const string Cr = "دائن";
    private static LedgerGuideLine D(string account, string code, string? note = null) => new(Dr, account, code, note);
    private static LedgerGuideLine C(string account, string code, string? note = null) => new(Cr, account, code, note);

    private const string Safe = "الخزنة / البنك المختار (حساب فرعي)";
    private const string SafeCode = LedgerAccounts.CashAndBanks;
    private const string Customer = "العميل (حساب فرعي تحت العملاء - ذمم مدينة)";
    private const string Supplier = "المورد (حساب فرعي تحت الموردون - ذمم دائنة)";
    private const string Contractor = "المقاول (حساب فرعي تحت المقاولون - ذمم دائنة)";
    private const string Employee = "الموظف (حساب فرعي تحت سلف الموظفين)";
    private const string Custodian = "عهدة الموظف (حساب فرعي تحت العُهد المالية)";
    private const string Warehouse = "مخزون المخزن (حساب فرعي تحت المخزون)";

    public static readonly IReadOnlyList<LedgerGuideEntry> Entries = new LedgerGuideEntry[]
    {
        // ---- العقارات والعقود ----
        new("sale-contract", "عقد بيع وحدة", new[] { "عقد", "بيع وحدة", "تعاقد", "sale contract", "contract" },
            "عند حفظ عقد بيع وحدة لعميل (بيع آجل بأقساط أو نقدًا).",
            new[]
            {
                D(Customer, LedgerAccounts.AccountsReceivable, "بإجمالي سعر العقد"),
                C("إيرادات المبيعات", LedgerAccounts.SalesRevenue, "بإجمالي سعر العقد"),
                D("تكلفة المبيعات", LedgerAccounts.CostOfSales, "بتكلفة الوحدة"),
                C("مخزون العقارات", LedgerAccounts.RealEstateInventory, "بتكلفة الوحدة (خروج الوحدة من المخزون)"),
            },
            "التحصيل لاحقًا يتم من «تحصيلات المشاريع» ويقفل ذمة العميل.", "contracts"),
        new("installment-collection", "تحصيل قسط", new[] { "قسط", "تحصيل", "أقساط", "collection", "installment" },
            "عند تحصيل قسط من عميل على عقد بيع.",
            new[] { D(Safe, SafeCode), C(Customer, LedgerAccounts.AccountsReceivable, "يقلل المستحق على العميل") },
            "يصدر سند قبض مرقم تلقائيًا.", "collections"),
        new("contract-cancellation", "فسخ عقد بيع", new[] { "فسخ", "إلغاء عقد", "cancel contract" },
            "عند فسخ عقد بيع.",
            new[]
            {
                D("إيرادات المبيعات", LedgerAccounts.SalesRevenue, "عكس إيراد العقد"),
                C(Customer, LedgerAccounts.AccountsReceivable),
                D("مخزون العقارات", LedgerAccounts.RealEstateInventory, "عودة الوحدة للمخزون بتكلفتها"),
                C("تكلفة المبيعات", LedgerAccounts.CostOfSales),
                D(Customer, LedgerAccounts.AccountsReceivable, "رسوم الفسخ المحتجزة"),
                C("إيرادات رسوم فسخ التعاقد", LedgerAccounts.ContractCancellationFees),
            },
            "يبقى للعميل رصيد دائن (ما دفعه ناقص الرسوم) يُرد له بسند صرف «رد مستحقات فسخ»: من ح/ العميل إلى ح/ الخزنة.", "contracts"),
        new("unit-cost", "تكلفة وحدة في مشروع", new[] { "تكلفة الوحدة", "وحدة", "unit cost" },
            "عند إدخال / تعديل تكلفة وحدة في مشروع (إدخالها للمخزون).",
            new[] { D("مخزون العقارات", LedgerAccounts.RealEstateInventory), C("رصيد افتتاحي", LedgerAccounts.OpeningBalanceEquity) },
            null, "projects"),
        new("estate-purchase", "شراء عقار (مشروع شراء وبيع)", new[] { "شراء عقار", "سمسرة", "شراء وبيع" },
            "عند تسجيل عقد شراء العقار لمشروع «شراء و بيع».",
            new[] { D("المشتريات (على المشروع)", LedgerAccounts.Purchases), C(Supplier, LedgerAccounts.AccountsPayable) },
            null, "projects"),
        new("project-expense", "مصروف مرحلة مشروع", new[] { "مصروف مشروع", "مرحلة", "تكاليف المشروع", "project expense" },
            "عند صرف مصروف على مرحلة من مراحل مشروع.",
            new[] { D("تكاليف المشاريع (على المشروع)", LedgerAccounts.ProjectCosts), C(Safe, SafeCode) },
            null, "projects"),

        // ---- المبيعات ----
        new("sales-invoice", "فاتورة مبيعات أصناف", new[] { "فاتورة مبيعات", "بيع أصناف", "sales invoice" },
            "عند حفظ فاتورة مبيعات (تصدر معها إذن صرف تلقائي من المخزن).",
            new[]
            {
                D(Customer, LedgerAccounts.AccountsReceivable, "بقيمة الفاتورة"),
                C("إيرادات مبيعات البضائع", LedgerAccounts.GoodsSalesRevenue),
                D("تكلفة المبيعات", LedgerAccounts.CostOfSales, "بتكلفة الأصناف (متوسط مرجح) — من إذن الصرف"),
                C(Warehouse, LedgerAccounts.GoodsInventory),
            },
            "الفاتورة النقدية يُحصَّل ثمنها فورًا: من ح/ الخزنة إلى ح/ العميل. الآجلة تبقى على العميل حتى التحصيل.", "sales-invoices"),
        new("sales-invoice-collection", "تحصيل فاتورة مبيعات", new[] { "تحصيل فاتورة", "تحصيل من عميل" },
            "عند تحصيل مبلغ من عميل على فاتورة مبيعات آجلة.",
            new[] { D(Safe, SafeCode), C(Customer, LedgerAccounts.AccountsReceivable) }, null, "sales-invoices"),
        new("sales-return", "مرتجع مبيعات", new[] { "مرتجع مبيعات", "إرجاع من عميل", "sales return" },
            "عند إرجاع أصناف من عميل (تصدر معه إذن استلام تلقائي).",
            new[]
            {
                D("مردودات المبيعات", LedgerAccounts.SalesReturns),
                C(Customer, LedgerAccounts.AccountsReceivable, "يقلل المستحق على العميل"),
                D(Warehouse, LedgerAccounts.GoodsInventory, "عودة الأصناف للمخزن بتكلفتها"),
                C("تكلفة المبيعات", LedgerAccounts.CostOfSales),
            },
            "رد النقدية للعميل: من ح/ العميل إلى ح/ الخزنة.", "sales-returns"),

        // ---- المشتريات ----
        new("goods-receipt", "إذن استلام أصناف", new[] { "إذن استلام", "استلام", "توريد للمخزن", "goods receipt" },
            "عند استلام أصناف في المخزن (من مورد قبل الفاتورة أو تلقائيًا مع فاتورة المشتريات).",
            new[] { D(Warehouse, LedgerAccounts.GoodsInventory), C("بضاعة واردة لم تُفوتر", LedgerAccounts.GoodsReceivedNotInvoiced) },
            "حساب «بضاعة واردة لم تُفوتر» وسيط يقفل عند تسجيل فاتورة المورد.", "goods-receipts"),
        new("purchase-invoice", "فاتورة مشتريات", new[] { "فاتورة مشتريات", "شراء", "فاتورة مورد", "purchase invoice" },
            "عند حفظ فاتورة مشتريات من مورد.",
            new[]
            {
                D("بضاعة واردة لم تُفوتر", LedgerAccounts.GoodsReceivedNotInvoiced, "للأصناف المخزنية"),
                D("المشتريات", LedgerAccounts.Purchases, "للأصناف غير المخزنية / الخدمات"),
                C(Supplier, LedgerAccounts.AccountsPayable, "بإجمالي الفاتورة"),
            },
            "الفاتورة النقدية تُسدَّد فورًا: من ح/ المورد إلى ح/ الخزنة.", "purchase-invoices"),
        new("supplier-payment", "سداد لمورد", new[] { "سداد مورد", "دفع لمورد", "supplier payment" },
            "عند سداد دفعة لمورد.",
            new[] { D(Supplier, LedgerAccounts.AccountsPayable, "يقلل المستحق للمورد"), C(Safe, SafeCode) }, null, "suppliers"),
        new("purchase-return", "مرتجع مشتريات", new[] { "مرتجع مشتريات", "رد لمورد", "purchase return" },
            "عند رد أصناف لمورد (يصدر معه إذن صرف تلقائي من المخزن).",
            new[]
            {
                D(Supplier, LedgerAccounts.AccountsPayable),
                C("بضاعة واردة لم تُفوتر", LedgerAccounts.GoodsReceivedNotInvoiced, "للأصناف المخزنية"),
                C("مردودات المشتريات", LedgerAccounts.PurchaseReturns, "للأصناف غير المخزنية"),
            },
            "إذن الصرف: من ح/ بضاعة واردة لم تُفوتر إلى ح/ المخزون. استرداد النقدية من المورد: من ح/ الخزنة إلى ح/ المورد.", "purchase-returns"),

        // ---- المقاولات ----
        new("work-order", "أمر شغل لمقاول", new[] { "أمر شغل", "مقاول", "مقاولات", "work order" },
            "عند تسجيل / تحديث تنفيذ أمر شغل (بالإجمالي الفعلي).",
            new[] { D("أعمال المقاولات", LedgerAccounts.ContractingCosts), C(Contractor, LedgerAccounts.ContractorsPayable) }, null, "work-orders"),
        new("contractor-payment", "سداد لمقاول", new[] { "سداد مقاول", "دفع لمقاول" },
            "عند سداد دفعة لمقاول على أمر شغل.",
            new[] { D(Contractor, LedgerAccounts.ContractorsPayable), C(Safe, SafeCode) }, null, "work-orders"),

        // ---- المخزون ----
        new("goods-issue", "إذن صرف أصناف", new[] { "إذن صرف", "صرف من المخزن", "goods issue" },
            "عند صرف أصناف من المخزن (لمشروع / استهلاك / تالف / بيع).",
            new[]
            {
                D("حسب سبب الصرف: تكلفة المبيعات (بيع) / مصروفات عامة (استهلاك أو مشروع) / خسارة (تالف)", "5100 / 5900"),
                C(Warehouse, LedgerAccounts.GoodsInventory, "بتكلفة الأصناف (متوسط مرجح)"),
            },
            null, "goods-issues"),
        new("stock-transfer", "تحويل مخزني", new[] { "تحويل مخزني", "نقل بين المخازن" },
            "عند نقل أصناف من مخزن لآخر.",
            new[] { D("مخزون المخزن المستلم", LedgerAccounts.GoodsInventory), C("مخزون المخزن المرسل", LedgerAccounts.GoodsInventory) },
            "لا يؤثر على الأرباح — نقل قيمة بين مخزنين فقط.", "stock-transfers"),
        new("stock-adjustment", "تسوية / جرد مخزون", new[] { "تسوية", "جرد", "عجز", "زيادة مخزون", "stock count" },
            "عند تسوية كميات المخزون أو اعتماد جرد.",
            new[]
            {
                D(Warehouse, LedgerAccounts.GoodsInventory, "في حالة الزيادة"), C("إيرادات أخرى", LedgerAccounts.OtherRevenue),
                D("مصروفات عامة (عجز)", LedgerAccounts.GeneralExpenses, "في حالة العجز"), C(Warehouse, LedgerAccounts.GoodsInventory),
            },
            "تسوية الرصيد الافتتاحي تُقابَل بحساب «رصيد افتتاحي» (3200) بدل الإيرادات الأخرى.", "adjustments"),
        new("cost-update", "تحديث تكلفة الأصناف", new[] { "تحديث التكلفة", "إعادة تقييم" },
            "عند تغيير تكلفة أصناف موجودة بالمخزن.",
            new[]
            {
                D(Warehouse, LedgerAccounts.GoodsInventory, "عند رفع القيمة"), C("أرباح تسوية تكلفة المخزون", LedgerAccounts.InventoryCostGain),
                D("خسائر تسوية تكلفة المخزون", LedgerAccounts.InventoryCostLoss, "عند خفض القيمة"), C(Warehouse, LedgerAccounts.GoodsInventory),
            },
            null, "cost-update"),

        // ---- الخزائن والسندات ----
        new("income-voucher", "سند قبض (إيراد)", new[] { "سند قبض", "إيراد", "إيرادات", "income" },
            "عند تسجيل إيراد يدوي من صفحة الإيرادات.",
            new[] { D(Safe, SafeCode), C("حساب بند الإيراد المختار (تحت الإيرادات) أو إيرادات أخرى", $"{LedgerAccounts.RevenueGroup} / {LedgerAccounts.OtherRevenue}") },
            "إذا كان السند «على حساب عميل / مورد / مقاول» يكون الطرف الدائن هو حساب ذلك الطرف بدل البند.", "incomes"),
        new("expense-voucher", "سند صرف (مصروف)", new[] { "سند صرف", "مصروف", "مصروفات", "expense" },
            "عند تسجيل مصروف يدوي من صفحة المصروفات.",
            new[] { D("حساب بند المصروف المختار (تحت المصروفات) أو مصروفات عامة", $"{LedgerAccounts.ExpensesGroup} / {LedgerAccounts.GeneralExpenses}"), C(Safe, SafeCode) },
            "إذا كان السند «على حساب عميل / مورد / مقاول» يكون الطرف المدين هو حساب ذلك الطرف بدل البند.", "expenses"),
        new("safe-transfer", "تحويل بين الخزائن", new[] { "تحويل بين الخزائن", "تحويل نقدية", "safe transfer" },
            "عند نقل نقدية من خزنة / بنك لآخر.",
            new[] { D("الخزنة المحوَّل إليها", SafeCode), C("الخزنة المحوَّل منها", SafeCode) },
            "ليس إيرادًا ولا مصروفًا.", "safe-transfers"),
        new("safe-opening", "رصيد افتتاحي لخزنة", new[] { "رصيد افتتاحي خزنة", "رصيد بداية" },
            "عند إنشاء خزنة برصيد ابتدائي.",
            new[] { D(Safe, SafeCode), C("رصيد افتتاحي", LedgerAccounts.OpeningBalanceEquity) }, null, "safes"),
        new("opening-balance", "رصيد افتتاحي لحساب", new[] { "أرصدة افتتاحية", "رصيد افتتاحي", "opening balance" },
            "عند إدخال الرصيد الافتتاحي لعميل / مورد / أي حساب عند بدء العمل على البرنامج.",
            new[] { D("الحساب (إن كان رصيده مدينًا)", "—"), C("رصيد افتتاحي", LedgerAccounts.OpeningBalanceEquity, "والعكس إن كان الرصيد دائنًا") },
            null, "opening-balances"),
        new("balance-adjustment", "تسوية رصيد عميل / مورد", new[] { "تسوية رصيد", "تعديل رصيد" },
            "عند تعديل رصيد عميل أو مورد أو مقاول يدويًا.",
            new[]
            {
                D(Customer + " (رفع رصيد العميل)", LedgerAccounts.AccountsReceivable), C("تسويات أرصدة دائنة أو الحساب المختار", LedgerAccounts.AdjustmentsRevenue),
                D("تسويات أرصدة مدينة أو الحساب المختار (خفض رصيد العميل)", LedgerAccounts.AdjustmentsExpense), C(Customer, LedgerAccounts.AccountsReceivable),
            },
            "للمورد / المقاول: رفع الرصيد = من ح/ التسويات المدينة إلى ح/ المورد، والخفض بالعكس.", "customers"),
        new("manual-journal", "قيد يدوي", new[] { "قيد يدوي", "قيد", "journal" },
            "عندما يسجل المحاسب قيدًا بنفسه في «القيود المحاسبية».",
            new[] { D("الحسابات التي يختارها المحاسب", "—"), C("الحسابات التي يختارها المحاسب", "—", "يجب أن يتساوى المدين والدائن") },
            "يحتاج صلاحية ترحيل القيود. معظم العمليات لا تحتاج قيدًا يدويًا لأن البرنامج يرحّلها تلقائيًا.", "general-ledger"),

        // ---- الموارد البشرية ----
        new("advance-disbursement", "صرف سلفة لموظف", new[] { "سلفة", "سلف", "advance" },
            "عند صرف سلفة لموظف من خزنة.",
            new[] { D(Employee, LedgerAccounts.EmployeeAdvances), C(Safe, SafeCode) },
            "السداد نقدًا: من ح/ الخزنة إلى ح/ الموظف. الخصم من الراتب: يُخصم ضمن كشف الرواتب (إلى ح/ سلف الموظفين).", "advances"),
        new("reward-payment", "صرف مكافأة", new[] { "مكافأة", "مكافآت", "reward" },
            "عند صرف مكافأة لموظف نقدًا.",
            new[] { D("الرواتب والمكافآت", LedgerAccounts.SalariesAndRewards), C(Safe, SafeCode) }, null, "rewards"),
        new("salary-sheet", "كشف رواتب الشهر", new[] { "رواتب", "كشف رواتب", "مرتبات", "salary" },
            "عند حفظ كشف رواتب شهر (استحقاق).",
            new[]
            {
                D("الرواتب والمكافآت", LedgerAccounts.SalariesAndRewards, "إجمالي المستحق لكل موظف"),
                C(Employee, LedgerAccounts.EmployeeAdvances, "أقساط السلف المخصومة"),
                C("رواتب مستحقة الدفع", LedgerAccounts.SalariesPayable, "صافي الرواتب"),
            },
            "عند صرف الكشف: من ح/ رواتب مستحقة الدفع إلى ح/ الخزنة.", "salaries"),

        // ---- العُهد والأصول ----
        new("custody-disbursement", "صرف عهدة مالية", new[] { "عهدة", "عهدة مالية", "custody" },
            "عند تسليم موظف عهدة نقدية.",
            new[] { D(Custodian, LedgerAccounts.FinancialCustody), C(Safe, SafeCode) },
            "مصروفات العهدة: من ح/ بند المصروف إلى ح/ العهدة. رد الباقي: من ح/ الخزنة إلى ح/ العهدة.", "financial-custody"),
        new("material-custody", "عهدة عينية", new[] { "عهدة عينية" },
            "عند تسليم أصل من أصول الشركة لموظف.",
            Array.Empty<LedgerGuideLine>(),
            "لا يُرحَّل أي قيد — العهدة العينية تتابع المسؤولية فقط.", "material-custody"),
        new("fixed-asset-purchase", "شراء أصل ثابت", new[] { "أصل ثابت", "أصول ثابتة", "fixed asset" },
            "عند تسجيل شراء أصل ثابت نقدًا.",
            new[] { D("حساب الأصل (تحت فئته في الأصول الثابتة)", LedgerAccounts.FixedAssetsCost), C(Safe, SafeCode) },
            "الأصل المسجل كرصيد افتتاحي: من ح/ الأصل إلى ح/ مجمع الإهلاك (الإهلاك السابق) وح/ رصيد افتتاحي.", "fixed-assets"),
        new("depreciation", "إهلاك أصل ثابت", new[] { "إهلاك", "استهلاك أصل", "depreciation" },
            "عند تسجيل إهلاك على أصل.",
            new[] { D("مصروف الإهلاك", LedgerAccounts.DepreciationExpense), C("مجمع إهلاك الأصل", LedgerAccounts.AccumulatedDepreciation) },
            null, "fixed-asset-depreciation"),
        new("asset-disposal", "بيع / استبعاد أصل ثابت", new[] { "بيع أصل", "استبعاد أصل" },
            "عند بيع أصل أو استبعاده.",
            new[]
            {
                D("مجمع إهلاك الأصل", LedgerAccounts.AccumulatedDepreciation), D(Safe + " (متحصلات البيع)", SafeCode),
                C("حساب الأصل (التكلفة)", LedgerAccounts.FixedAssetsCost),
                C("أرباح استبعاد الأصول (أو مدين خسائر استبعاد الأصول)", $"{LedgerAccounts.AssetDisposalGain} / {LedgerAccounts.AssetDisposalLoss}"),
            },
            null, "fixed-assets"),

        // ---- الملاك والاستثمارات (OwnerAccounting) ----
        new("owner-capital", "مساهمة المالك في رأس المال", new[] { "رأس المال", "مساهمة مالك", "زيادة رأس المال", "capital" },
            "عند تسجيل مساهمة نقدية من «رأس المال».",
            new[] { D(Safe, SafeCode), C("رأس مال المالك (حساب فرعي)", LedgerAccounts.OwnerCapital) },
            "المساهمة العينية: من ح/ رصيد افتتاحي (3200) إلى ح/ رأس مال المالك بعد تسجيل الأصل كأصل مملوك مسبقًا. تغيير رأس المال المتفق عليه بلا قيد.", "owner-capital"),
        new("owner-capital-return", "رد رأس مال لمالك", new[] { "رد رأس المال", "تخفيض رأس المال" },
            "عند رد جزء من رأس المال نقدًا.",
            new[] { D("رأس مال المالك (حساب فرعي)", LedgerAccounts.OwnerCapital), C(Safe, SafeCode) },
            "لا يتعدى ما دفعه المالك.", "owner-capital"),
        new("owner-withdrawal", "سحب المالك على الجاري", new[] { "مسحوبات المالك", "سحب مالك", "المالك سحب", "drawings" },
            "عند سحب مالك مبلغًا من «سحوبات وإيداعات الملاك».",
            new[] { D("جاري المالك (حساب فرعي)", LedgerAccounts.OwnersCurrent), C(Safe, SafeCode) },
            "الإيداع عكس ذلك. ليس مصروفًا على الشركة.", "owner-cash"),
        new("owner-advance", "سلفة على المالك", new[] { "سلفة مالك" },
            "عند صرف سلفة لمالك يلتزم بردّها.",
            new[] { D("سلف على الملاك (حساب فرعي)", LedgerAccounts.OwnerAdvances), C(Safe, SafeCode) },
            "السداد عكس القيد.", "owner-cash"),
        new("owner-loan", "قرض من المالك للشركة", new[] { "قرض مالك", "المالك سلف الشركة" },
            "عند إقراض المالك الشركة.",
            new[] { D(Safe, SafeCode), C("قروض من الملاك (حساب فرعي)", LedgerAccounts.OwnerLoans) },
            "السداد عكس القيد.", "owner-cash"),
        new("partner-cash", "مساهمة شريك خارجي", new[] { "شريك خارجي", "مساهمة شريك", "تسوية شريك" },
            "عند تسجيل حركة شريك من صفحة اتفاقية الشراكة.",
            new[] { D(Safe, SafeCode), C("جاري الشريك (حساب فرعي)", LedgerAccounts.PartnersCurrent) },
            "التسوية المردودة للشريك عكس القيد.", "partnerships"),
        new("year-close", "إقفال السنة", new[] { "إقفال السنة", "قفل السنة", "ترحيل الأرباح", "year close" },
            "عند الضغط على «إقفال» في صفحة إقفال السنة (بتاريخ 31/12).",
            new[] { D("كل حسابات الإيرادات", "4xxx", "بأرصدتها"), C("كل حسابات المصروفات", "5xxx", "بأرصدتها"), C("الأرباح المحتجزة", LedgerAccounts.RetainedEarnings, "بصافي الربح (مدين عند الخسارة)") },
            "إعادة الفتح قيد عكسي بنفس التاريخ.", "year-close"),
        new("profit-distribution", "اعتماد توزيع أرباح", new[] { "توزيع أرباح", "توزيعات", "dividends" },
            "عند اعتماد توزيع الأرباح.",
            new[] { D("الأرباح المحتجزة", LedgerAccounts.RetainedEarnings), C("توزيعات أرباح مستحقة (لكل مستفيد)", LedgerAccounts.DividendsPayable) },
            "المسودة بلا قيد.", "profit-distributions"),
        new("dividend-payment", "صرف أرباح لمالك أو شريك", new[] { "صرف أرباح", "صرف توزيعات" },
            "عند الصرف من صفحة التوزيع.",
            new[] { D("توزيعات أرباح مستحقة (المستفيد)", LedgerAccounts.DividendsPayable), C(Safe, SafeCode) },
            "يمكن الصرف على دفعات.", "profit-distributions"),
        new("investment-contribution", "شراء استثمار أو زيادته", new[] { "استثمار", "مساهمة في استثمار", "شراء أسهم", "investment" },
            "عند تسجيل مساهمة أو تكلفة مباشرة على استثمار للشركة.",
            new[] { D("الاستثمار (حساب فرعي حسب تصنيفه)", LedgerAccounts.Investments), C(Safe, SafeCode) },
            "التصنيفات: عقاري 1610، مالي 1620، مشترك 1630، أخرى 1690. الاسترداد عكس القيد.", "company-investments"),
        new("investment-income", "إيراد استثمار ومصروفه", new[] { "عائد استثمار", "إيراد استثمار", "مصروف استثمار" },
            "عند تحصيل عائد من استثمار.",
            new[] { D(Safe, SafeCode), C("إيرادات الاستثمارات", LedgerAccounts.InvestmentIncome) },
            "المصروف: من ح/ مصروفات الاستثمارات (5970) إلى ح/ الخزنة.", "company-investments"),
        new("investment-sale", "بيع استثمار", new[] { "بيع استثمار", "استبعاد استثمار", "ربح بيع استثمار" },
            "عند بيع الاستثمار أو جزء منه.",
            new[] { D(Safe, SafeCode, "بالمتحصلات"), C("الاستثمار (حساب فرعي)", LedgerAccounts.Investments, "بتكلفة الجزء المباع"), C("أرباح بيع وتقييم الاستثمارات", LedgerAccounts.InvestmentGain, "بالفرق إن كان ربحًا") },
            "عند الخسارة: الفرق مدين على خسائر الاستثمارات (5975).", "company-investments"),
    };

    /// <summary>The entry for a key, or the best match for free text (title / aliases), or null.</summary>
    public static LedgerGuideEntry? Find(string? keyOrText)
    {
        if (string.IsNullOrWhiteSpace(keyOrText)) return null;
        var exact = Entries.FirstOrDefault(e => string.Equals(e.Key, keyOrText.Trim(), StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;
        var q = TextMatch.Normalize(keyOrText);
        return Entries
            .Select(e => (e, score: TextMatch.Score(q, e.Title) * 2 + e.Aliases.Max(a => TextMatch.Score(q, a))))
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score)
            .Select(x => x.e)
            .FirstOrDefault();
    }
}

/// <summary>Loose Arabic / English matching: no diacritics, one alef / ya / ta-marbuta form, case-insensitive.</summary>
public static class TextMatch
{
    public static string Normalize(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (var ch in s.ToLowerInvariant())
        {
            if (ch is >= '\u064B' and <= '\u0652' or '\u0640') continue;   // tashkeel, tatweel
            sb.Append(ch switch
            {
                'أ' or 'إ' or 'آ' => 'ا',
                'ى' => 'ي',
                'ة' => 'ه',
                'ؤ' => 'و',
                'ئ' => 'ي',
                '«' or '»' or '/' or '-' or '،' or ',' => ' ',
                _ => ch
            });
        }
        return sb.ToString().Trim();
    }

    /// <summary>How well normalized query <paramref name="q"/> matches <paramref name="text"/>: whole phrase, then words.</summary>
    public static int Score(string q, string text)
    {
        if (q.Length == 0) return 0;
        var t = Normalize(text);
        if (t.Length == 0) return 0;
        var score = t.Contains(q) ? 10 : 0;
        foreach (var w in q.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var word = w.StartsWith("ال") && w.Length > 3 ? w[2..] : w;   // drop the article
            if (word.Length >= 2 && t.Contains(word)) score += 2;
        }
        return score;
    }
}

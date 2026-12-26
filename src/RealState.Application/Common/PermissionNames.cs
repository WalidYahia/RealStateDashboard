namespace RealState.Application.Common;

/// <summary>Metadata for a single permission: its stable name, Arabic label and the Arabic group it belongs to.</summary>
public sealed record PermissionInfo(string Name, string Display, string Group);

/// <summary>
/// Central catalog of granular permissions. Each permission is one authorization policy and one
/// assignable privilege (checkbox) on the user screen. Grouped by feature so the UI can render
/// sections. The SuperAdmin role is seeded with every permission.
/// </summary>
public static class PermissionNames
{
    // ----- Home / dashboard -----
    public const string DashboardView = "Dashboard.View";

    // ----- Admin / security -----
    public const string TenantsManage = "Tenants.Manage";   // SuperAdmin only — create/manage tenants
    public const string SettingsManage = "Settings.Manage";

    public const string UsersView = "Users.View";
    public const string UsersCreate = "Users.Create";
    public const string UsersEdit = "Users.Edit";
    public const string UsersDelete = "Users.Delete";
    public const string UsersResetPassword = "Users.ResetPassword";   // set another user's password (own password: always)

    public const string ActivityLogView = "ActivityLog.View";
    public const string NotificationsViewAll = "Notifications.ViewAll";   // سجل الإشعارات: every user's, not just mine

    // ----- AI assistant (chatbot) — granted to a person on purpose: no role or seeded user gets it -----
    public const string AssistantUse = "Assistant.Use";

    // ----- Projects (projects + units + stages) -----
    public const string ProjectsView = "Projects.View";
    public const string ProjectsCreate = "Projects.Create";
    public const string ProjectsEdit = "Projects.Edit";
    public const string ProjectsDelete = "Projects.Delete";
    // Per-tab view permissions on the project details page.
    public const string ProjectsStages = "Projects.Stages";
    public const string ProjectsExpenses = "Projects.Expenses";
    public const string ProjectsAttachments = "Projects.Attachments";
    public const string ProjectsUnits = "Projects.Units";
    public const string ProjectsContracts = "Projects.Contracts";

    // ----- Sales contracts -----
    public const string SalesView = "Sales.View";
    public const string SalesCreate = "Sales.Create";
    public const string SalesEdit = "Sales.Edit";
    public const string SalesDelete = "Sales.Delete";
    public const string SalesCancel = "Sales.Cancel";             // فسخ التعاقد — release the unit, reverse the sale, owe the customer
    public const string SalesUncancel = "Sales.Uncancel";         // إلغاء الفسخ — put a cancelled contract back as it was
    public const string SalesRefund = "Sales.Refund";             // pay a cancelled contract's refund to the customer (سند صرف)
    public const string SalesDeleteRefund = "Sales.DeleteRefund"; // delete such a refund voucher

    // ----- Product sales invoices (فواتير المبيعات) — products sold to customers, separate from real-estate contracts -----
    public const string SalesInvoicesView = "SalesInvoices.View";
    public const string SalesInvoicesCreate = "SalesInvoices.Create";
    public const string SalesInvoicesEdit = "SalesInvoices.Edit";
    public const string SalesInvoicesDelete = "SalesInvoices.Delete";
    public const string SalesInvoicesCollect = "SalesInvoices.Collect";   // record collections (تحصيل) against an invoice
    public const string SalesInvoicesDeleteCollection = "SalesInvoices.DeleteCollection";   // delete a collection (سند قبض) — its income + entry

    // ----- Sales returns (مرتجعات المبيعات) — against a product sales invoice (stock back in, customer credited / refunded) -----
    public const string SalesReturnsView = "SalesReturns.View";
    public const string SalesReturnsCreate = "SalesReturns.Create";
    public const string SalesReturnsDelete = "SalesReturns.Delete";
    public const string SalesReturnsDeleteRefund = "SalesReturns.DeleteRefund";   // delete a return's cash refund only (the return stays)

    // ----- Collections -----
    public const string CollectionsView = "Collections.View";
    public const string CollectionsCollect = "Collections.Collect";
    public const string CollectionsCancel = "Collections.Cancel";

    // ----- Accounting: safes -----
    public const string SafesView = "Safes.View";
    public const string SafesCreate = "Safes.Create";
    public const string SafesEdit = "Safes.Edit";
    public const string SafesDelete = "Safes.Delete";
    public const string SafesTransfer = "Safes.Transfer";   // create/edit/delete transfers between safes (viewing needs Safes.View)
    public const string SafesOverdraft = "Safes.Overdraft"; // turn a safe's «سحب على المكشوف» option on/off

    // ----- Accounting: expenses -----
    public const string ExpensesView = "Expenses.View";
    public const string ExpensesCreate = "Expenses.Create";
    public const string ExpensesEdit = "Expenses.Edit";
    public const string ExpensesDelete = "Expenses.Delete";

    // ----- Accounting: incomes -----
    public const string IncomesView = "Incomes.View";
    public const string IncomesCreate = "Incomes.Create";
    public const string IncomesEdit = "Incomes.Edit";
    public const string IncomesDelete = "Incomes.Delete";

    // ----- CRM: customers -----
    public const string CustomersView = "Customers.View";
    public const string CustomersCreate = "Customers.Create";
    public const string CustomersEdit = "Customers.Edit";
    public const string CustomersDelete = "Customers.Delete";
    public const string CustomersAdjustBalance = "Customers.AdjustBalance";         // تسوية رصيد (up / down, non-cash)
    public const string CustomersDeleteAdjustment = "Customers.DeleteAdjustment";

    // ----- CRM: salespersons -----
    public const string SalespersonsView = "Salespersons.View";
    public const string SalespersonsCreate = "Salespersons.Create";
    public const string SalespersonsEdit = "Salespersons.Edit";
    public const string SalespersonsDelete = "Salespersons.Delete";

    // ----- CRM: leads (potential customers) ----- (in addition to a lead's own assigned salesperson)
    public const string LeadsControl = "Leads.Control";  // manage leads + status
    public const string LeadsConvert = "Leads.Convert";  // convert a lead into a customer
    public const string LeadsImport = "Leads.Import";    // import campaign leads from an Excel export
    public const string LeadsUpdate = "Leads.Update";    // edit a lead's data
    public const string LeadsDelete = "Leads.Delete";    // delete a lead
    public const string LeadsAssign = "Leads.Assign";    // bulk-assign a salesperson to selected leads

    /// <summary>Composite authorization policy for reaching the Leads section:
    /// satisfied by Customers.View, Leads.Control, or Leads.Convert. Not a grantable permission.</summary>
    public const string LeadsAccessPolicy = "LeadsAccess";

    // ----- Suppliers / contractors + orders -----
    public const string SuppliersView = "Suppliers.View";
    public const string SuppliersCreate = "Suppliers.Create";
    public const string SuppliersEdit = "Suppliers.Edit";
    public const string SuppliersDelete = "Suppliers.Delete";
    public const string SuppliersPay = "Suppliers.Pay";
    public const string SuppliersAdjustBalance = "Suppliers.AdjustBalance";         // تسوية رصيد (up / down, non-cash)
    public const string SuppliersDeleteAdjustment = "Suppliers.DeleteAdjustment";

    // ----- Purchasing: purchase invoices (فواتير المشتريات) ----- (paying an invoice uses Suppliers.Pay)
    public const string PurchaseInvoicesView = "PurchaseInvoices.View";
    public const string PurchaseInvoicesCreate = "PurchaseInvoices.Create";
    public const string PurchaseInvoicesEdit = "PurchaseInvoices.Edit";
    public const string PurchaseInvoicesDelete = "PurchaseInvoices.Delete";
    public const string PurchaseInvoicesDeletePayment = "PurchaseInvoices.DeletePayment";   // delete a payment (سند صرف) on an invoice — its expense + entry

    // ----- Purchase returns (مرتجعات المشتريات) — against a purchase invoice (stock back out, supplier debited / refund received) -----
    public const string PurchaseReturnsView = "PurchaseReturns.View";
    public const string PurchaseReturnsCreate = "PurchaseReturns.Create";
    public const string PurchaseReturnsDelete = "PurchaseReturns.Delete";
    public const string PurchaseReturnsDeleteRefund = "PurchaseReturns.DeleteRefund";   // delete a return's cash refund only (the return stays)

    // ----- Contracting: contractors + work orders (المقاولات) -----
    public const string ContractingView = "Contracting.View";
    public const string ContractingCreate = "Contracting.Create";
    public const string ContractingEdit = "Contracting.Edit";   // edit contractors/orders + update execution/uplift/deductions + logs
    public const string ContractingDelete = "Contracting.Delete";
    public const string ContractingPay = "Contracting.Pay";
    public const string ContractingDeletePayment = "Contracting.DeletePayment";   // delete a payment (سند صرف) made on a work order
    public const string ContractingAdjustBalance = "Contracting.AdjustBalance";     // تسوية رصيد مقاول (up / down, non-cash)
    public const string ContractingDeleteAdjustment = "Contracting.DeleteAdjustment";

    // ----- Human Resources ----- (HR.View already exists in some DBs; keep that exact name to avoid
    // a case-insensitive unique-index collision on the Permissions table)
    public const string HrView = "HR.View";     // view HR pages (employees, vacations, advances, rewards, settings)
    public const string HrManage = "HR.Manage"; // create/edit/delete + manage settings
    // Activate / deactivate an employee (نشط / غير نشط) — on its own, so it can be given or withheld apart from HrManage.
    public const string HrEmployeesActivate = "HR.Employees.Activate";
    // Accept / refuse employee requests (vacations, late/out permissions, missions) of every department — like the
    // head («رئيس قسم») of each department. Granted explicitly (never by the admin roles) so it names a real approver.
    public const string HrRequestsApproveAll = "HR.Requests.ApproveAll";
    // Accept / refuse one's OWN requests (as a department head or an all-departments approver). Without it nobody decides
    // his own request. Granted explicitly, like HrRequestsApproveAll (not given to the admin roles).
    public const string HrRequestsDecideOwn = "HR.Requests.DecideOwn";
    // كشوف الرواتب — one permission per action (paying a sheet is done from the Expenses page with its add permission)
    public const string SalariesView = "Salaries.View";       // the list, a sheet's details and its prints
    public const string SalariesCreate = "Salaries.Create";   // build + save a month's sheet
    public const string SalariesEdit = "Salaries.Edit";       // recalculate an unpaid sheet
    public const string SalariesDelete = "Salaries.Delete";   // delete an unpaid sheet

    // ----- Accounting: general ledger + chart of accounts (المحاسبة) -----
    public const string AccountsView = "Accounts.View";     // view chart of accounts + general ledger
    public const string AccountsManage = "Accounts.Manage"; // add/edit/delete/reorder chart of accounts
    public const string AccountsPostJournal = "Accounts.PostJournal"; // add/edit/delete manual journal entries (قيد يدوي)
    public const string AccountsOpeningBalances = "Accounts.OpeningBalances"; // set the accounts' opening balances (الأرصدة الافتتاحية)

    // ----- Fixed assets (الأصول الثابتة) — the items physical custodies are handed over from; one permission per action -----
    public const string FixedAssetsView = "FixedAssets.View";
    public const string FixedAssetsCreate = "FixedAssets.Create";                 // add an asset + post its acquisition
    public const string FixedAssetsEdit = "FixedAssets.Edit";                     // edit its data / take it out of service
    public const string FixedAssetsDelete = "FixedAssets.Delete";                 // delete one entered by mistake
    public const string FixedAssetsDepreciate = "FixedAssets.Depreciate";         // record depreciation on an asset
    public const string FixedAssetsDeleteDepreciation = "FixedAssets.DeleteDepreciation";
    public const string FixedAssetsDispose = "FixedAssets.Dispose";               // sell (with proceeds)
    public const string FixedAssetsWriteOff = "FixedAssets.WriteOff";             // write off / destroy (no proceeds)
    public const string FixedAssetsUndoDispose = "FixedAssets.UndoDispose";       // undo a sale / write-off
    public const string FixedAssetCategoriesCreate = "FixedAssets.CategoriesCreate";
    public const string FixedAssetCategoriesEdit = "FixedAssets.CategoriesEdit";
    public const string FixedAssetCategoriesDelete = "FixedAssets.CategoriesDelete";
    /// <summary>Retired (split into the per-action permissions above) — kept only to grant them to its holders.</summary>
    private const string LegacyFixedAssetsManage = "FixedAssets.Manage";

    // ----- Custodies (العُهد) — one permission per action -----
    public const string MaterialCustodyView = "MaterialCustody.View";             // view the physical custody register
    public const string MaterialCustodyCreate = "MaterialCustody.Create";         // hand over a new custody
    public const string MaterialCustodyEdit = "MaterialCustody.Edit";
    public const string MaterialCustodyReturn = "MaterialCustody.Return";         // receive it back in good condition / correct it
    public const string MaterialCustodyDamage = "MaterialCustody.Damage";         // record it damaged / lost
    public const string MaterialCustodyTransfer = "MaterialCustody.Transfer";     // move it to another employee
    public const string MaterialCustodyAttachments = "MaterialCustody.Attachments";
    public const string MaterialCustodyDelete = "MaterialCustody.Delete";         // cancel one recorded by mistake
    /// <summary>Retired (split into the per-action permissions above) — kept only to grant them to its holders.</summary>
    private const string LegacyMaterialCustodyManage = "MaterialCustody.Manage";
    public const string FinancialCustodyView = "FinancialCustody.View";           // view cash custodies and their statements
    public const string FinancialCustodyCreate = "FinancialCustody.Create";       // open a custody + disburse its first amount
    public const string FinancialCustodyEdit = "FinancialCustody.Edit";
    public const string FinancialCustodyDisburse = "FinancialCustody.Disburse";   // disburse an extra amount from a safe
    public const string FinancialCustodySettle = "FinancialCustody.Settle";       // the accountant: approve the expenses
    public const string FinancialCustodyReceiveCash = "FinancialCustody.ReceiveCash"; // receive unspent cash back into a safe
    public const string FinancialCustodyClose = "FinancialCustody.Close";         // close / reopen
    public const string FinancialCustodyDelete = "FinancialCustody.Delete";       // delete a custody (reverses everything)
    public const string FinancialCustodyDeleteMovement = "FinancialCustody.DeleteMovement"; // reverse one movement

    // ----- Inventory (المخزون) -----
    public const string InventoryView = "Inventory.View";           // view inventory pages
    public const string InventoryManage = "Inventory.Manage";       // manage masters (products/categories/UOM/warehouses) + posting profile
    public const string InventoryUpdateCost = "Inventory.UpdateCost";   // تحديث تكلفة الأصناف (revalues stock; posts to the GL)
    public const string InventoryOpeningStock = "Inventory.OpeningStock"; // الرصيد الافتتاحي للأصناف (adds stock; posts to the GL)
    public const string InventoryDocuments = "Inventory.Documents"; // create/post/reverse inventory documents (IN/OUT/transfer/adjust/count)
    public const string InventoryReports = "Inventory.Reports";     // inventory reports

    // ----- Reports -----
    public const string ReportsView = "Reports.View";
    public const string ReportsProjects = "Reports.Projects";   // projects report (units / inventory / expenses / incomes)
    public const string ReportsSalesProfits = "Reports.SalesProfits";   // sales profits report (per sales invoice, net of returns)
    public const string ReportsProjectProfits = "Reports.ProjectProfits";   // project profits report (purchase price, sales, collected, expenses, net profit)

    // ----- Accounting: owners & investments (الملاك والاستثمارات) -----
    public const string OwnersView = "Owners.View";
    public const string OwnersCreate = "Owners.Create";
    public const string OwnersEdit = "Owners.Edit";
    public const string OwnersDelete = "Owners.Delete";
    public const string CapitalView = "Capital.View";
    public const string CapitalCreate = "Capital.Create";
    public const string CapitalCancel = "Capital.Cancel";
    public const string OwnershipView = "Ownership.View";
    public const string OwnershipCreate = "Ownership.Create";
    public const string OwnershipCancel = "Ownership.Cancel";
    public const string OwnerCashView = "OwnerCash.View";
    public const string OwnerCashCreate = "OwnerCash.Create";
    public const string OwnerCashCancel = "OwnerCash.Cancel";
    public const string PartnershipsView = "Partnerships.View";
    public const string PartnershipsCreate = "Partnerships.Create";
    public const string PartnershipsEdit = "Partnerships.Edit";
    public const string PartnershipsCancel = "Partnerships.Cancel";
    public const string ProfitSharingView = "ProfitSharing.View";
    public const string ProfitSharingCreate = "ProfitSharing.Create";
    public const string ProfitSharingEdit = "ProfitSharing.Edit";
    public const string ProfitDistributionView = "ProfitDistribution.View";
    public const string ProfitDistributionCreate = "ProfitDistribution.Create";
    public const string ProfitDistributionApprove = "ProfitDistribution.Approve";
    public const string ProfitDistributionPay = "ProfitDistribution.Pay";
    public const string ProfitDistributionCancel = "ProfitDistribution.Cancel";
    public const string YearClosePost = "YearClose.Post";
    public const string InvestmentsView = "Investments.View";
    public const string InvestmentsCreate = "Investments.Create";
    public const string InvestmentsEdit = "Investments.Edit";
    public const string InvestmentsCancel = "Investments.Cancel";
    public const string OwnersReportsView = "OwnersReports.View";
    public const string ExternalInvestmentsView = "ExternalOwnerInvestments.View";
    public const string ExternalInvestmentsCreate = "ExternalOwnerInvestments.Create";
    public const string ExternalInvestmentsEdit = "ExternalOwnerInvestments.Edit";
    public const string ExternalInvestmentsDelete = "ExternalOwnerInvestments.Delete";

    // ----- Accounting: expense/income categories (بنود) -----
    public const string TxnCategoriesManage = "TxnCategories.Manage";

    // ----- Tasks management ----- (personal "my tasks" is available to every signed-in user;
    // these gate the all-tasks list and its management actions)
    public const string TasksView = "Tasks.View";        // reach the tasks list page (scoped to own tasks by default)
    public const string TasksViewAll = "Tasks.ViewAll";  // see everyone's tasks, not just mine/by-me
    public const string TasksCreate = "Tasks.Create";
    public const string TasksEdit = "Tasks.Edit";
    public const string TasksDelete = "Tasks.Delete";
    public const string TasksSettings = "Tasks.Settings"; // «إعدادات المهام»: define the task statuses

    // ----- Marketing: campaigns -----
    public const string CampaignsView = "Campaigns.View";
    public const string CampaignsCreate = "Campaigns.Create";
    public const string CampaignsEdit = "Campaigns.Edit";
    public const string CampaignsDelete = "Campaigns.Delete";

    // Group labels (Arabic).
    private const string GHome = "الرئيسية";
    private const string GProjects = "المشاريع";
    private const string GSales = "المبيعات (العقود)";
    private const string GCollections = "التحصيلات";
    private const string GSalesInvoices = "فواتير المبيعات (الأصناف)";
    private const string GSafes = "الخزائن";
    private const string GExpenses = "المصروفات";
    private const string GIncomes = "الإيرادات";
    private const string GCustomers = "العملاء";
    private const string GLeads = "العملاء المحتملون";
    private const string GSalespersons = "مندوبو المبيعات";
    private const string GSuppliers = "المشتريات";
    private const string GContracting = "المقاولات";
    private const string GAccounting = "المحاسبة";
    private const string GMaterialCustody = "العُهد العينية";
    private const string GFinancialCustody = "العُهد المالية";
    private const string GFixedAssets = "الأصول الثابتة";
    private const string GOwners = "الملاك والاستثمارات";
    private const string GInventory = "المخزون";
    private const string GReports = "التقارير";
    private const string GTasks = "إدارة المهام";
    private const string GHr = "الموارد البشرية";
    private const string GMarketing = "التسويق";
    private const string GUsers = "المستخدمون والصلاحيات";
    private const string GAdmin = "إدارة النظام";
    private const string GAssistant = "المساعد الذكي";

    /// <summary>Full catalog with Arabic labels and groups, in display order.</summary>
    public static IReadOnlyList<PermissionInfo> Catalog { get; } = new[]
    {
        new PermissionInfo(DashboardView, "عرض الصفحة الرئيسية (لوحة القيادة)", GHome),

        new PermissionInfo(ProjectsView,   "عرض المشاريع",                    GProjects),
        new PermissionInfo(ProjectsCreate, "إضافة مشروع / وحدة / مرحلة",       GProjects),
        new PermissionInfo(ProjectsEdit,   "تعديل المشاريع والوحدات والمراحل", GProjects),
        new PermissionInfo(ProjectsDelete, "حذف المشاريع والوحدات والمراحل",   GProjects),
        new PermissionInfo(ProjectsStages,      "عرض تبويب مراحل المشروع",  GProjects),
        new PermissionInfo(ProjectsExpenses,    "عرض تبويب مصاريف المشروع", GProjects),
        new PermissionInfo(ProjectsAttachments, "عرض تبويب مرفقات المشروع", GProjects),
        new PermissionInfo(ProjectsUnits,       "عرض تبويب وحدات المشروع",  GProjects),
        new PermissionInfo(ProjectsContracts,   "عرض تبويب عقود البيع للمشروع (مع الطباعة و Excel)", GProjects),

        new PermissionInfo(SalesView,   "عرض عقود البيع", GSales),
        new PermissionInfo(SalesCreate, "إنشاء عقد بيع",  GSales),
        new PermissionInfo(SalesEdit,   "تعديل عقود البيع", GSales),
        new PermissionInfo(SalesDelete, "حذف عقود البيع", GSales),
        new PermissionInfo(SalesCancel, "فسخ عقود البيع (إرجاع الوحدة متاحة وتحديد رسوم الفسخ)", GSales),
        new PermissionInfo(SalesUncancel, "إلغاء فسخ عقود البيع (إعادة العقد كما كان قبل الفسخ)", GSales),
        new PermissionInfo(SalesRefund, "صرف مستحقات العملاء عن العقود المفسوخة", GSales),
        new PermissionInfo(SalesDeleteRefund, "حذف دفعات رد مستحقات العقود المفسوخة", GSales),

        new PermissionInfo(SalesInvoicesView,    "عرض فواتير المبيعات",            GSalesInvoices),
        new PermissionInfo(SalesInvoicesCreate,  "إضافة فاتورة مبيعات",            GSalesInvoices),
        new PermissionInfo(SalesInvoicesEdit,    "تعديل فواتير المبيعات",          GSalesInvoices),
        new PermissionInfo(SalesInvoicesDelete,  "حذف فواتير المبيعات",            GSalesInvoices),
        new PermissionInfo(SalesInvoicesCollect, "تحصيل مبالغ فواتير المبيعات من العملاء", GSalesInvoices),
        new PermissionInfo(SalesInvoicesDeleteCollection, "حذف تحصيلات فواتير المبيعات (سندات القبض)", GSalesInvoices),
        new PermissionInfo(SalesReturnsView,     "عرض مرتجعات المبيعات",           GSalesInvoices),
        new PermissionInfo(SalesReturnsCreate,   "إضافة مرتجع مبيعات (ورد النقدية للعميل)", GSalesInvoices),
        new PermissionInfo(SalesReturnsDelete,   "حذف مرتجعات المبيعات",           GSalesInvoices),
        new PermissionInfo(SalesReturnsDeleteRefund, "حذف المبلغ النقدي المردود في مرتجعات المبيعات", GSalesInvoices),

        new PermissionInfo(CollectionsView,    "عرض التحصيلات", GCollections),
        new PermissionInfo(CollectionsCollect, "تحصيل الأقساط", GCollections),
        new PermissionInfo(CollectionsCancel,  "إلغاء التحصيل", GCollections),

        new PermissionInfo(SafesView,   "عرض الخزائن وحركاتها", GSafes),
        new PermissionInfo(SafesCreate, "إضافة خزنة",           GSafes),
        new PermissionInfo(SafesEdit,   "تعديل الخزائن",        GSafes),
        new PermissionInfo(SafesDelete, "حذف الخزائن",          GSafes),
        new PermissionInfo(SafesTransfer, "تحويل الأموال بين الخزائن (إضافة/تعديل/حذف)", GSafes),
        new PermissionInfo(SafesOverdraft, "تفعيل/إلغاء «السحب على المكشوف» للخزائن", GSafes),

        new PermissionInfo(ExpensesView,   "عرض المصروفات",  GExpenses),
        new PermissionInfo(ExpensesCreate, "إضافة مصروف",    GExpenses),
        new PermissionInfo(ExpensesEdit,   "تعديل المصروفات", GExpenses),
        new PermissionInfo(ExpensesDelete, "حذف المصروفات",  GExpenses),

        new PermissionInfo(IncomesView,   "عرض الإيرادات",  GIncomes),
        new PermissionInfo(IncomesCreate, "إضافة إيراد",    GIncomes),
        new PermissionInfo(IncomesEdit,   "تعديل الإيرادات", GIncomes),
        new PermissionInfo(IncomesDelete, "حذف الإيرادات",  GIncomes),

        new PermissionInfo(CustomersView,   "عرض العملاء وكشوف الحساب", GCustomers),
        new PermissionInfo(CustomersCreate, "إضافة عميل",               GCustomers),
        new PermissionInfo(CustomersEdit,   "تعديل العملاء",            GCustomers),
        new PermissionInfo(CustomersDelete, "حذف العملاء",              GCustomers),
        new PermissionInfo(CustomersAdjustBalance, "تسوية رصيد العميل (زيادة / تخفيض)", GCustomers),
        new PermissionInfo(CustomersDeleteAdjustment, "حذف تسوية رصيد العميل", GCustomers),

        new PermissionInfo(SalespersonsView,   "عرض المندوبين", GSalespersons),
        new PermissionInfo(SalespersonsCreate, "إضافة مندوب",   GSalespersons),
        new PermissionInfo(SalespersonsEdit,   "تعديل المندوبين", GSalespersons),
        new PermissionInfo(SalespersonsDelete, "حذف المندوبين", GSalespersons),

        new PermissionInfo(LeadsControl, "التحكم في العملاء المحتملين (سجل التواصل والحالة)", GLeads),
        new PermissionInfo(LeadsConvert, "تحويل العميل المحتمل إلى عميل",                     GLeads),
        new PermissionInfo(LeadsImport,  "استيراد عملاء الحملات من ملف Excel",                GLeads),
        new PermissionInfo(LeadsUpdate,  "تعديل العميل المحتمل",                              GLeads),
        new PermissionInfo(LeadsDelete,  "حذف العميل المحتمل",                                GLeads),
        new PermissionInfo(LeadsAssign,  "إسناد جماعي للعملاء المحتملين لمندوب",              GLeads),

        new PermissionInfo(SuppliersView,   "عرض الموردين وأوامر التوريد وكشوف الحساب", GSuppliers),
        new PermissionInfo(SuppliersCreate, "إضافة مورد / أمر توريد",                  GSuppliers),
        new PermissionInfo(SuppliersEdit,   "تعديل الموردين وأوامر التوريد",           GSuppliers),
        new PermissionInfo(SuppliersDelete, "حذف الموردين وأوامر التوريد",             GSuppliers),
        new PermissionInfo(SuppliersPay,    "سداد دفعات للموردين",                     GSuppliers),
        new PermissionInfo(SuppliersAdjustBalance, "تسوية رصيد المورد (زيادة / تخفيض)", GSuppliers),
        new PermissionInfo(SuppliersDeleteAdjustment, "حذف تسوية رصيد المورد", GSuppliers),
        new PermissionInfo(PurchaseInvoicesView,   "عرض فواتير المشتريات",  GSuppliers),
        new PermissionInfo(PurchaseInvoicesCreate, "إضافة فاتورة مشتريات",  GSuppliers),
        new PermissionInfo(PurchaseInvoicesEdit,   "تعديل فواتير المشتريات", GSuppliers),
        new PermissionInfo(PurchaseInvoicesDelete, "حذف فواتير المشتريات",  GSuppliers),
        new PermissionInfo(PurchaseInvoicesDeletePayment, "حذف دفعات فواتير المشتريات (سندات الصرف)", GSuppliers),
        new PermissionInfo(PurchaseReturnsView,    "عرض مرتجعات المشتريات", GSuppliers),
        new PermissionInfo(PurchaseReturnsCreate,  "إضافة مرتجع مشتريات (واسترداد النقدية من المورد)", GSuppliers),
        new PermissionInfo(PurchaseReturnsDelete,  "حذف مرتجعات المشتريات", GSuppliers),
        new PermissionInfo(PurchaseReturnsDeleteRefund, "حذف المبلغ النقدي المسترد في مرتجعات المشتريات", GSuppliers),

        new PermissionInfo(ContractingView,   "عرض المقاولين وأوامر الشغل وكشوف الحساب", GContracting),
        new PermissionInfo(ContractingCreate, "إضافة مقاول / أمر شغل",                  GContracting),
        new PermissionInfo(ContractingEdit,   "تعديل المقاولين وأوامر الشغل",           GContracting),
        new PermissionInfo(ContractingDelete, "حذف المقاولين وأوامر الشغل",             GContracting),
        new PermissionInfo(ContractingPay,    "سداد دفعات للمقاولين",                   GContracting),
        new PermissionInfo(ContractingDeletePayment, "حذف دفعات المقاولين (سندات الصرف)", GContracting),
        new PermissionInfo(ContractingAdjustBalance, "تسوية رصيد المقاول (زيادة / تخفيض)", GContracting),
        new PermissionInfo(ContractingDeleteAdjustment, "حذف تسوية رصيد المقاول", GContracting),

        new PermissionInfo(AccountsView,   "عرض دليل الحسابات ودفتر الأستاذ", GAccounting),
        new PermissionInfo(AccountsManage, "إدارة دليل الحسابات (إضافة/تعديل/ترتيب)", GAccounting),
        new PermissionInfo(AccountsPostJournal, "تسجيل القيود اليدوية (إضافة/تعديل/حذف)", GAccounting),
        new PermissionInfo(AccountsOpeningBalances, "تعديل الأرصدة الافتتاحية للحسابات", GAccounting),

        new PermissionInfo(FixedAssetsView,   "عرض الأصول الثابتة وسجل الإهلاك", GFixedAssets),
        new PermissionInfo(FixedAssetsCreate, "إضافة أصل ثابت (وترحيل قيد اقتنائه)", GFixedAssets),
        new PermissionInfo(FixedAssetsEdit,   "تعديل بيانات الأصل الثابت (وإخراجه من الخدمة)", GFixedAssets),
        new PermissionInfo(FixedAssetsDelete, "حذف الأصل الثابت المُدخل بالخطأ (بلا عُهد أو إهلاك)", GFixedAssets),
        new PermissionInfo(FixedAssetsDepreciate, "تسجيل إهلاك على الأصول", GFixedAssets),
        new PermissionInfo(FixedAssetsDeleteDepreciation, "حذف قيد إهلاك", GFixedAssets),
        new PermissionInfo(FixedAssetsDispose, "بيع الأصل الثابت (بمتحصلات)", GFixedAssets),
        new PermissionInfo(FixedAssetsWriteOff, "شطب / إتلاف الأصل الثابت (استبعاد بلا متحصلات)", GFixedAssets),
        new PermissionInfo(FixedAssetsUndoDispose, "إلغاء بيع / استبعاد الأصل الثابت", GFixedAssets),
        new PermissionInfo(FixedAssetCategoriesCreate, "إضافة فئات الأصول", GFixedAssets),
        new PermissionInfo(FixedAssetCategoriesEdit, "تعديل فئات الأصول", GFixedAssets),
        new PermissionInfo(FixedAssetCategoriesDelete, "حذف فئات الأصول", GFixedAssets),

        new PermissionInfo(OwnersView, "عرض الملاك وبطاقاتهم", GOwners),
        new PermissionInfo(OwnersCreate, "إضافة مالك", GOwners),
        new PermissionInfo(OwnersEdit, "تعديل بيانات المالك (وإيقافه) ومرفقاته", GOwners),
        new PermissionInfo(OwnersDelete, "حذف مالك لا حركات له", GOwners),
        new PermissionInfo(CapitalView, "عرض رأس المال وحركاته", GOwners),
        new PermissionInfo(CapitalCreate, "تسجيل تغيير رأس المال ومساهمات الملاك وردّها", GOwners),
        new PermissionInfo(CapitalCancel, "إلغاء حركات رأس المال (بقيد عكسي)", GOwners),
        new PermissionInfo(OwnershipView, "عرض نسب الملكية وتاريخها", GOwners),
        new PermissionInfo(OwnershipCreate, "تسجيل تغيير نسب الملكية", GOwners),
        new PermissionInfo(OwnershipCancel, "إلغاء تغيير نسب الملكية", GOwners),
        new PermissionInfo(OwnerCashView, "عرض سحوبات وإيداعات الملاك", GOwners),
        new PermissionInfo(OwnerCashCreate, "تسجيل سحب / إيداع / سلفة / قرض مالك", GOwners),
        new PermissionInfo(OwnerCashCancel, "إلغاء حركات الملاك النقدية (بقيد عكسي)", GOwners),
        new PermissionInfo(PartnershipsView, "عرض الشركاء الخارجيين واتفاقيات الشراكة", GOwners),
        new PermissionInfo(PartnershipsCreate, "إضافة شركاء واتفاقيات شراكة وحركاتهم النقدية", GOwners),
        new PermissionInfo(PartnershipsEdit, "تعديل الشركاء وإصدار نسخة جديدة من الاتفاقية أو إنهاؤها", GOwners),
        new PermissionInfo(PartnershipsCancel, "إلغاء حركات الشركاء النقدية (بقيد عكسي) وحذف شريك بلا حركات", GOwners),
        new PermissionInfo(ProfitSharingView, "عرض اتفاقيات توزيع الأرباح", GOwners),
        new PermissionInfo(ProfitSharingCreate, "إضافة اتفاقية توزيع أرباح", GOwners),
        new PermissionInfo(ProfitSharingEdit, "تعديل / إيقاف / حذف اتفاقية توزيع أرباح", GOwners),
        new PermissionInfo(ProfitDistributionView, "عرض توزيعات الأرباح", GOwners),
        new PermissionInfo(ProfitDistributionCreate, "إعداد مسودة توزيع أرباح وتعديلها وحذفها", GOwners),
        new PermissionInfo(ProfitDistributionApprove, "اعتماد توزيع الأرباح (ترحيل القيد)", GOwners),
        new PermissionInfo(ProfitDistributionPay, "صرف توزيعات الأرباح المعتمدة", GOwners),
        new PermissionInfo(ProfitDistributionCancel, "إلغاء توزيع معتمد أو صرف منه (بقيد عكسي)", GOwners),
        new PermissionInfo(YearClosePost, "إقفال السنة المالية وإعادة فتحها", GOwners),
        new PermissionInfo(InvestmentsView, "عرض استثمارات الشركة", GOwners),
        new PermissionInfo(InvestmentsCreate, "إضافة استثمار وتسجيل حركاته", GOwners),
        new PermissionInfo(InvestmentsEdit, "تعديل بيانات الاستثمار ومرفقاته", GOwners),
        new PermissionInfo(InvestmentsCancel, "إلغاء حركات الاستثمار (بقيد عكسي) وحذف استثمار بلا حركات", GOwners),
        new PermissionInfo(OwnersReportsView, "عرض تقارير الملاك والاستثمارات", GOwners),
        new PermissionInfo(ExternalInvestmentsView, "عرض استثمارات الملاك الخارجية (سرّية)", GOwners),
        new PermissionInfo(ExternalInvestmentsCreate, "إضافة استثمار خارجي لمالك", GOwners),
        new PermissionInfo(ExternalInvestmentsEdit, "تعديل استثمار خارجي لمالك", GOwners),
        new PermissionInfo(ExternalInvestmentsDelete, "حذف استثمار خارجي لمالك", GOwners),

        new PermissionInfo(MaterialCustodyView,   "عرض العُهد العينية", GMaterialCustody),
        new PermissionInfo(MaterialCustodyCreate, "تسليم عهدة عينية جديدة", GMaterialCustody),
        new PermissionInfo(MaterialCustodyEdit,   "تعديل بيانات العهدة العينية", GMaterialCustody),
        new PermissionInfo(MaterialCustodyReturn, "استلام العهدة العينية سليمة (وتصحيح الاستلام)", GMaterialCustody),
        new PermissionInfo(MaterialCustodyDamage, "تسجيل العهدة العينية تالفة أو مفقودة", GMaterialCustody),
        new PermissionInfo(MaterialCustodyTransfer, "تحويل العهدة العينية لموظف آخر", GMaterialCustody),
        new PermissionInfo(MaterialCustodyAttachments, "إضافة وحذف مرفقات العهدة العينية", GMaterialCustody),
        new PermissionInfo(MaterialCustodyDelete, "إلغاء العهدة العينية المسجَّلة بالخطأ", GMaterialCustody),
        new PermissionInfo(FinancialCustodyView,   "عرض العُهد المالية وكشوفها", GFinancialCustody),
        new PermissionInfo(FinancialCustodyCreate, "فتح عهدة مالية وصرف مبلغها من خزنة", GFinancialCustody),
        new PermissionInfo(FinancialCustodyEdit,   "تعديل بيانات العهدة المالية", GFinancialCustody),
        new PermissionInfo(FinancialCustodyDisburse, "صرف مبلغ إضافي على العهدة المالية", GFinancialCustody),
        new PermissionInfo(FinancialCustodySettle, "تسوية مصروفات العهدة المالية (اعتمادها)", GFinancialCustody),
        new PermissionInfo(FinancialCustodyReceiveCash, "استلام النقدية المردودة من العهدة المالية", GFinancialCustody),
        new PermissionInfo(FinancialCustodyClose, "إقفال العهدة المالية وإعادة فتحها", GFinancialCustody),
        new PermissionInfo(FinancialCustodyDelete, "حذف العهدة المالية (بعكس كل حركاتها)", GFinancialCustody),
        new PermissionInfo(FinancialCustodyDeleteMovement, "حذف حركة على العهدة المالية", GFinancialCustody),

        new PermissionInfo(InventoryView,      "عرض المخزون", GInventory),
        new PermissionInfo(InventoryManage,    "إدارة الأصناف والتصنيفات ووحدات القياس والمخازن والإعدادات", GInventory),
        new PermissionInfo(InventoryDocuments, "إنشاء وترحيل مستندات المخزون (استلام/صرف/تحويل/تسوية/جرد)", GInventory),
        new PermissionInfo(InventoryOpeningStock, "إدخال الرصيد الافتتاحي للأصناف (حفظ وترحيل)", GInventory),
        new PermissionInfo(InventoryUpdateCost, "تحديث تكلفة الأصناف (إعادة تقييم المخزون)", GInventory),
        new PermissionInfo(InventoryReports,   "عرض تقارير المخزون", GInventory),

        new PermissionInfo(ReportsView,     "عرض التقارير (اليومي، العملاء، الموردين)", GReports),
        new PermissionInfo(ReportsProjects, "عرض تقرير المشاريع",                       GReports),
        new PermissionInfo(ReportsSalesProfits, "عرض تقرير أرباح المبيعات (أرباح فواتير المبيعات)", GReports),
        new PermissionInfo(ReportsProjectProfits, "عرض تقرير أرباح المشاريع", GReports),

        new PermissionInfo(TxnCategoriesManage, "إدارة بنود المصروفات والإيرادات", GExpenses),

        new PermissionInfo(TasksView,    "عرض قائمة المهام (مهامي فقط افتراضيًا)", GTasks),
        new PermissionInfo(TasksViewAll, "عرض كل المهام (لكل المستخدمين)",          GTasks),
        new PermissionInfo(TasksCreate, "إسناد / إنشاء مهمة", GTasks),
        new PermissionInfo(TasksEdit,   "تعديل المهام", GTasks),
        new PermissionInfo(TasksDelete, "حذف المهام", GTasks),
        new PermissionInfo(TasksSettings, "إعدادات المهام (تعريف حالات المهام)", GTasks),

        new PermissionInfo(HrView,   "عرض الموارد البشرية (الموظفون، الإجازات، السلف، المكافآت)", GHr),
        new PermissionInfo(HrManage, "إدارة الموارد البشرية والإعدادات",                        GHr),
        new PermissionInfo(HrEmployeesActivate, "تفعيل / تعطيل الموظفين", GHr),
        new PermissionInfo(HrRequestsApproveAll, "قبول / رفض الإجازات والأذونات والمأموريات لكل الأقسام", GHr),
        new PermissionInfo(HrRequestsDecideOwn, "قبول / رفض طلباتي (الإجازات والأذونات والمأموريات) بنفسي", GHr),
        new PermissionInfo(SalariesView,   "عرض كشوف الرواتب وطباعتها", GHr),
        new PermissionInfo(SalariesCreate, "إضافة كشف رواتب شهر",       GHr),
        new PermissionInfo(SalariesEdit,   "تعديل (إعادة احتساب) كشف رواتب لم يُصرف", GHr),
        new PermissionInfo(SalariesDelete, "حذف كشف رواتب لم يُصرف",   GHr),

        new PermissionInfo(CampaignsView,   "عرض الحملات التسويقية", GMarketing),
        new PermissionInfo(CampaignsCreate, "إضافة حملة",            GMarketing),
        new PermissionInfo(CampaignsEdit,   "تعديل الحملات وتحديث بياناتها", GMarketing),
        new PermissionInfo(CampaignsDelete, "حذف الحملات",           GMarketing),

        new PermissionInfo(UsersView,   "عرض المستخدمين",           GUsers),
        new PermissionInfo(UsersCreate, "إضافة مستخدم",             GUsers),
        new PermissionInfo(UsersEdit,   "تعديل المستخدمين وصلاحياتهم", GUsers),
        new PermissionInfo(UsersDelete, "حذف / تعطيل المستخدمين",   GUsers),
        new PermissionInfo(UsersResetPassword, "تغيير كلمة مرور المستخدمين الآخرين", GUsers),

        new PermissionInfo(ActivityLogView, "عرض سجل نشاط المستخدمين", GAdmin),
        new PermissionInfo(AssistantUse, "استخدام المساعد الذكي (الشات بوت) في الموقع والموبايل", GAssistant),
        new PermissionInfo(NotificationsViewAll, "عرض إشعارات كل المستخدمين (سجل الإشعارات)", GAdmin),
        new PermissionInfo(SettingsManage,  "إدارة الإعدادات وبيانات المؤسسة", GAdmin),
        new PermissionInfo(TenantsManage,  "إدارة المؤسسات (مدير عام)",       GAdmin),
    };

    /// <summary>Every permission string, for policy registration and SuperAdmin seeding.</summary>
    public static IReadOnlyList<string> All { get; } = Catalog.Select(p => p.Name).ToArray();

    /// <summary>
    /// Permissions split off an existing one. When such a permission is first seeded, every role that holds
    /// the source permission is granted it too, so an upgrade doesn't hide a screen users already reached.
    /// </summary>
    public static IReadOnlyDictionary<string, string> InheritedFrom { get; } = new Dictionary<string, string>
    {
        [NotificationsViewAll] = ActivityLogView,   // سجل الإشعارات (كل المستخدمين): whoever reads the activity log
        [PurchaseInvoicesView] = SuppliersView,
        [SalariesView] = HrView,          // الرواتب: whoever reached HR keeps reaching its new salaries page
        [HrEmployeesActivate] = HrManage,   // whoever manages employees can activate them, until it's taken away
        [SalariesCreate] = HrManage,
        [SalariesEdit] = HrManage,
        [SalariesDelete] = HrManage,
        [AccountsOpeningBalances] = AccountsManage,
        [PurchaseInvoicesCreate] = SuppliersCreate,
        [PurchaseInvoicesEdit] = SuppliersEdit,
        [PurchaseInvoicesDelete] = SuppliersDelete,
        [SafesTransfer] = SafesEdit,
        [InventoryUpdateCost] = InventoryManage,
        [InventoryOpeningStock] = InventoryDocuments,   // opening stock used to be an adjustment document
        [SalesReturnsView] = SalesInvoicesView,
        [SalesReturnsCreate] = SalesInvoicesCreate,
        [SalesReturnsDelete] = SalesInvoicesDelete,
        [PurchaseReturnsView] = PurchaseInvoicesView,
        [PurchaseReturnsCreate] = PurchaseInvoicesCreate,
        [PurchaseReturnsDelete] = PurchaseInvoicesDelete,
        // Deleting money vouchers: whoever could cancel / pay / delete them before keeps it.
        [SalesInvoicesDeleteCollection] = SalesInvoicesCollect,
        [PurchaseInvoicesDeletePayment] = SuppliersPay,
        [SalesReturnsDeleteRefund] = SalesReturnsDelete,
        [PurchaseReturnsDeleteRefund] = PurchaseReturnsDelete,
        // Contract cancellation: whoever could delete contracts gets it (and its refunds).
        [SalesCancel] = SalesDelete,
        [ReportsSalesProfits] = ReportsView,   // the invoice page's profit card moved into this report
        [ReportsProjectProfits] = ReportsProjects,   // whoever saw the projects report sees the projects' profits
        [SalesUncancel] = SalesDelete,
        [SalesRefund] = SalesDelete,
        [SalesDeleteRefund] = SalesDelete,
        // Fixed assets / custodies: one permission per action — whoever held the broader one keeps each of its actions.
        [FixedAssetsCreate] = LegacyFixedAssetsManage,
        [FixedAssetsEdit] = LegacyFixedAssetsManage,
        [FixedAssetCategoriesCreate] = LegacyFixedAssetsManage,
        [FixedAssetCategoriesEdit] = LegacyFixedAssetsManage,
        [FixedAssetCategoriesDelete] = LegacyFixedAssetsManage,
        [FixedAssetsDeleteDepreciation] = FixedAssetsDepreciate,
        [FixedAssetsWriteOff] = FixedAssetsDispose,
        [FixedAssetsUndoDispose] = FixedAssetsDispose,
        [MaterialCustodyCreate] = LegacyMaterialCustodyManage,
        [MaterialCustodyEdit] = LegacyMaterialCustodyManage,
        [MaterialCustodyReturn] = LegacyMaterialCustodyManage,
        [MaterialCustodyDamage] = LegacyMaterialCustodyManage,
        [MaterialCustodyTransfer] = LegacyMaterialCustodyManage,
        [MaterialCustodyAttachments] = LegacyMaterialCustodyManage,
        [FinancialCustodyEdit] = FinancialCustodyCreate,
        [FinancialCustodyDisburse] = FinancialCustodyCreate,
        [FinancialCustodyReceiveCash] = FinancialCustodySettle,
        [FinancialCustodyClose] = FinancialCustodySettle,
        [FinancialCustodyDeleteMovement] = FinancialCustodyDelete,
        // Balance adjustments (تسوية رصيد): whoever could edit the party gets them, so existing admins aren't locked out.
        [CustomersAdjustBalance] = CustomersEdit,
        [CustomersDeleteAdjustment] = CustomersEdit,
        [SuppliersAdjustBalance] = SuppliersEdit,
        [SuppliersDeleteAdjustment] = SuppliersEdit,
        [ContractingAdjustBalance] = ContractingEdit,
        [ContractingDeleteAdjustment] = ContractingEdit,
        // Owners & investments: new and sensitive, so only whoever manages users (and could grant it anyway) gets it at first;
        // owners' external investments are granted to a person on purpose — never automatically.
        [OwnersView] = UsersEdit,
        [OwnersCreate] = UsersEdit,
        [OwnersEdit] = UsersEdit,
        [OwnersDelete] = UsersEdit,
        [CapitalView] = UsersEdit,
        [CapitalCreate] = UsersEdit,
        [CapitalCancel] = UsersEdit,
        [OwnershipView] = UsersEdit,
        [OwnershipCreate] = UsersEdit,
        [OwnershipCancel] = UsersEdit,
        [OwnerCashView] = UsersEdit,
        [OwnerCashCreate] = UsersEdit,
        [OwnerCashCancel] = UsersEdit,
        [PartnershipsView] = UsersEdit,
        [PartnershipsCreate] = UsersEdit,
        [PartnershipsEdit] = UsersEdit,
        [PartnershipsCancel] = UsersEdit,
        [ProfitSharingView] = UsersEdit,
        [ProfitSharingCreate] = UsersEdit,
        [ProfitSharingEdit] = UsersEdit,
        [ProfitDistributionView] = UsersEdit,
        [ProfitDistributionCreate] = UsersEdit,
        [ProfitDistributionApprove] = UsersEdit,
        [ProfitDistributionPay] = UsersEdit,
        [ProfitDistributionCancel] = UsersEdit,
        [YearClosePost] = UsersEdit,
        [InvestmentsView] = UsersEdit,
        [InvestmentsCreate] = UsersEdit,
        [InvestmentsEdit] = UsersEdit,
        [InvestmentsCancel] = UsersEdit,
        [OwnersReportsView] = UsersEdit,
    };

    /// <summary>استثمارات الملاك الخارجية: private to the owners — no built-in role holds it.</summary>
    private static bool IsExternalInvestments(string p) => p.StartsWith("ExternalOwnerInvestments.", StringComparison.Ordinal);

    /// <summary>Permissions granted to a TenantAdmin: everything except cross-tenant management.</summary>
    public static IReadOnlyList<string> ForTenantAdmin { get; } =
        All.Where(p => p != TenantsManage && p != HrRequestsApproveAll && p != HrRequestsDecideOwn && p != AssistantUse && !IsExternalInvestments(p)).ToArray();

    // Nor AssistantUse: the chatbot is switched on per user by whoever manages users (it costs model quota).
    // The built-in admin roles don't get HrRequestsApproveAll automatically: holding it makes the user an approver of
    // every department's requests (and lifts the «no approver» block), so it's granted to a person on purpose.
    /// <summary>Permissions granted to the SuperAdmin role (see the note above: not <see cref="HrRequestsApproveAll"/> nor <see cref="HrRequestsDecideOwn"/>).</summary>
    public static IReadOnlyList<string> ForSuperAdmin { get; } =
        All.Where(p => p != HrRequestsApproveAll && p != HrRequestsDecideOwn && p != AssistantUse && !IsExternalInvestments(p)).ToArray();
}

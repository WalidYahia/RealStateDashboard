using System.Linq.Expressions;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Identity;
using RealState.Application.Interfaces;

namespace RealState.Infrastructure.Persistence;

/// <summary>
/// EF Core context. Adds ASP.NET Identity (Guid keys) and applies two global query filters to every
/// tenant-scoped entity: soft-delete (IsDeleted == false) and tenant isolation (TenantId == current).
/// Audit fields, soft-delete conversion and tenant stamping are handled in <see cref="SaveChangesAsync"/>.
/// </summary>
public class ApplicationDbContext
    : IdentityDbContext<ApplicationUser, ApplicationRole, Guid>, IApplicationDbContext
{
    private readonly ICurrentUserService _currentUser;
    private readonly IDateTimeProvider _clock;

    public ApplicationDbContext(
        DbContextOptions<ApplicationDbContext> options,
        ICurrentUserService currentUser,
        IDateTimeProvider clock)
        : base(options)
    {
        _currentUser = currentUser;
        _clock = clock;
    }

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<ReportTemplate> ReportTemplates => Set<ReportTemplate>();
    public DbSet<TxnCategory> TxnCategories => Set<TxnCategory>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();

    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();
    public DbSet<JournalLine> JournalLines => Set<JournalLine>();
    public DbSet<AccountOpeningBalance> AccountOpeningBalances => Set<AccountOpeningBalance>();

    public DbSet<ProductCategory> ProductCategories => Set<ProductCategory>();
    public DbSet<UnitOfMeasure> UnitsOfMeasure => Set<UnitOfMeasure>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<InventoryMovement> InventoryMovements => Set<InventoryMovement>();
    public DbSet<ProductOpeningStock> ProductOpeningStocks => Set<ProductOpeningStock>();
    public DbSet<GoodsReceipt> GoodsReceipts => Set<GoodsReceipt>();
    public DbSet<GoodsReceiptLine> GoodsReceiptLines => Set<GoodsReceiptLine>();
    public DbSet<GoodsIssue> GoodsIssues => Set<GoodsIssue>();
    public DbSet<GoodsIssueLine> GoodsIssueLines => Set<GoodsIssueLine>();
    public DbSet<StockTransfer> StockTransfers => Set<StockTransfer>();
    public DbSet<StockTransferLine> StockTransferLines => Set<StockTransferLine>();
    public DbSet<InventoryAdjustment> InventoryAdjustments => Set<InventoryAdjustment>();
    public DbSet<InventoryAdjustmentLine> InventoryAdjustmentLines => Set<InventoryAdjustmentLine>();
    public DbSet<StockCount> StockCounts => Set<StockCount>();
    public DbSet<StockCountLine> StockCountLines => Set<StockCountLine>();
    public DbSet<InventoryPostingProfile> InventoryPostingProfiles => Set<InventoryPostingProfile>();

    public DbSet<Country> Countries => Set<Country>();
    public DbSet<City> Cities => Set<City>();
    public DbSet<Currency> Currencies => Set<Currency>();
    public DbSet<Section> Sections => Set<Section>();

    public DbSet<Project> Projects => Set<Project>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<CustomerLog> CustomerLogs => Set<CustomerLog>();
    public DbSet<CampaignLead> CampaignLeads => Set<CampaignLead>();
    public DbSet<Lead> Leads => Set<Lead>();
    public DbSet<Campaign> Campaigns => Set<Campaign>();
    public DbSet<CampaignUpdate> CampaignUpdates => Set<CampaignUpdate>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<DepartmentHead> DepartmentHeads => Set<DepartmentHead>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<JobRole> JobRoles => Set<JobRole>();
    public DbSet<AttendanceSetting> AttendanceSettings => Set<AttendanceSetting>();
    public DbSet<LateDeductionRule> LateDeductionRules => Set<LateDeductionRule>();
    public DbSet<EmployeeAttachment> EmployeeAttachments => Set<EmployeeAttachment>();
    public DbSet<Vacation> Vacations => Set<Vacation>();
    public DbSet<LeaveRequest> LeaveRequests => Set<LeaveRequest>();
    public DbSet<Mission> Missions => Set<Mission>();
    public DbSet<HrRequestLog> HrRequestLogs => Set<HrRequestLog>();
    public DbSet<Advance> Advances => Set<Advance>();
    public DbSet<AdvanceRepayment> AdvanceRepayments => Set<AdvanceRepayment>();
    public DbSet<Reward> Rewards => Set<Reward>();
    public DbSet<HrVariable> HrVariables => Set<HrVariable>();
    public DbSet<EmployeeVariable> EmployeeVariables => Set<EmployeeVariable>();
    public DbSet<SalarySetting> SalarySettings => Set<SalarySetting>();
    public DbSet<AttendanceRecord> AttendanceRecords => Set<AttendanceRecord>();
    public DbSet<SalarySheet> SalarySheets => Set<SalarySheet>();
    public DbSet<SalarySheetLine> SalarySheetLines => Set<SalarySheetLine>();
    public DbSet<SalarySheetItem> SalarySheetItems => Set<SalarySheetItem>();
    public DbSet<SalarySheetPayment> SalarySheetPayments => Set<SalarySheetPayment>();
    public DbSet<WorkTaskLogVoice> WorkTaskLogVoices => Set<WorkTaskLogVoice>();
    public DbSet<SaleContract> SaleContracts => Set<SaleContract>();
    public DbSet<Installment> Installments => Set<Installment>();
    public DbSet<Safe> Safes => Set<Safe>();
    public DbSet<SafeTransaction> SafeTransactions => Set<SafeTransaction>();
    public DbSet<BalanceAdjustment> BalanceAdjustments => Set<BalanceAdjustment>();
    public DbSet<SafeTransfer> SafeTransfers => Set<SafeTransfer>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<SupplierOrder> SupplierOrders => Set<SupplierOrder>();
    public DbSet<SupplierOrderItem> SupplierOrderItems => Set<SupplierOrderItem>();
    public DbSet<SupplierOrderAttachment> SupplierOrderAttachments => Set<SupplierOrderAttachment>();
    public DbSet<SupplierPayment> SupplierPayments => Set<SupplierPayment>();
    public DbSet<Contractor> Contractors => Set<Contractor>();
    public DbSet<ContractorClassification> ContractorClassifications => Set<ContractorClassification>();
    public DbSet<WorkOrder> WorkOrders => Set<WorkOrder>();
    public DbSet<WorkOrderItem> WorkOrderItems => Set<WorkOrderItem>();
    public DbSet<WorkOrderLog> WorkOrderLogs => Set<WorkOrderLog>();
    public DbSet<WorkOrderPayment> WorkOrderPayments => Set<WorkOrderPayment>();
    public DbSet<StageDefinition> StageDefinitions => Set<StageDefinition>();
    public DbSet<ProjectTypeDefinition> ProjectTypes => Set<ProjectTypeDefinition>();
    public DbSet<ProjectStage> ProjectStages => Set<ProjectStage>();
    public DbSet<StageActivity> StageActivities => Set<StageActivity>();
    public DbSet<StageExpense> StageExpenses => Set<StageExpense>();
    public DbSet<ProjectUnit> ProjectUnits => Set<ProjectUnit>();
    public DbSet<ProjectAttachment> ProjectAttachments => Set<ProjectAttachment>();
    public DbSet<ProjectUnitAttachment> ProjectUnitAttachments => Set<ProjectUnitAttachment>();
    public DbSet<RealEstatePurchase> RealEstatePurchases => Set<RealEstatePurchase>();
    public DbSet<RealEstatePurchaseInstallment> RealEstatePurchaseInstallments => Set<RealEstatePurchaseInstallment>();
    public DbSet<SalesInvoice> SalesInvoices => Set<SalesInvoice>();
    public DbSet<PurchaseInvoice> PurchaseInvoices => Set<PurchaseInvoice>();
    public DbSet<PurchaseInvoiceItem> PurchaseInvoiceItems => Set<PurchaseInvoiceItem>();
    public DbSet<ProductSalesInvoice> ProductSalesInvoices => Set<ProductSalesInvoice>();
    public DbSet<ProductSalesInvoiceItem> ProductSalesInvoiceItems => Set<ProductSalesInvoiceItem>();
    public DbSet<SalesInvoiceCollection> SalesInvoiceCollections => Set<SalesInvoiceCollection>();
    public DbSet<CostRevaluation> CostRevaluations => Set<CostRevaluation>();
    public DbSet<CostRevaluationLine> CostRevaluationLines => Set<CostRevaluationLine>();
    public DbSet<ProductSalesReturn> ProductSalesReturns => Set<ProductSalesReturn>();
    public DbSet<ProductSalesReturnItem> ProductSalesReturnItems => Set<ProductSalesReturnItem>();
    public DbSet<PurchaseReturn> PurchaseReturns => Set<PurchaseReturn>();
    public DbSet<PurchaseReturnItem> PurchaseReturnItems => Set<PurchaseReturnItem>();
    public DbSet<UserNavItem> UserNavItems => Set<UserNavItem>();
    public DbSet<Income> Incomes => Set<Income>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<TaskItem> Tasks => Set<TaskItem>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<MobileSession> MobileSessions => Set<MobileSession>();
    public DbSet<Attachment> Attachments => Set<Attachment>();

    public DbSet<WorkTask> WorkTasks => Set<WorkTask>();
    public DbSet<WorkTaskStatusDef> WorkTaskStatuses => Set<WorkTaskStatusDef>();
    public DbSet<WorkTaskLog> WorkTaskLogs => Set<WorkTaskLog>();
    public DbSet<WorkTaskAttachment> WorkTaskAttachments => Set<WorkTaskAttachment>();
    public DbSet<FixedAsset> FixedAssets => Set<FixedAsset>();
    public DbSet<FixedAssetCategory> FixedAssetCategories => Set<FixedAssetCategory>();
    public DbSet<FixedAssetDepreciation> FixedAssetDepreciations => Set<FixedAssetDepreciation>();
    public DbSet<MaterialCustody> MaterialCustodies => Set<MaterialCustody>();
    public DbSet<MaterialCustodyAttachment> MaterialCustodyAttachments => Set<MaterialCustodyAttachment>();
    public DbSet<FinancialCustody> FinancialCustodies => Set<FinancialCustody>();
    public DbSet<FinancialCustodyMovement> FinancialCustodyMovements => Set<FinancialCustodyMovement>();

    // الملاك والاستثمارات
    public DbSet<CompanyOwner> CompanyOwners => Set<CompanyOwner>();
    public DbSet<CompanyCapitalChange> CompanyCapitalChanges => Set<CompanyCapitalChange>();
    public DbSet<OwnerCapitalCommitment> OwnerCapitalCommitments => Set<OwnerCapitalCommitment>();
    public DbSet<OwnerCapitalTransaction> OwnerCapitalTransactions => Set<OwnerCapitalTransaction>();
    public DbSet<OwnershipChange> OwnershipChanges => Set<OwnershipChange>();
    public DbSet<OwnershipChangeLine> OwnershipChangeLines => Set<OwnershipChangeLine>();
    public DbSet<OwnerCashMovement> OwnerCashMovements => Set<OwnerCashMovement>();
    public DbSet<ExternalPartner> ExternalPartners => Set<ExternalPartner>();
    public DbSet<PartnershipAgreement> PartnershipAgreements => Set<PartnershipAgreement>();
    public DbSet<PartnershipMember> PartnershipMembers => Set<PartnershipMember>();
    public DbSet<PartnerCashMovement> PartnerCashMovements => Set<PartnerCashMovement>();
    public DbSet<ProfitSharingAgreement> ProfitSharingAgreements => Set<ProfitSharingAgreement>();
    public DbSet<ProfitSharingMember> ProfitSharingMembers => Set<ProfitSharingMember>();
    public DbSet<ProfitDistribution> ProfitDistributions => Set<ProfitDistribution>();
    public DbSet<ProfitDistributionLine> ProfitDistributionLines => Set<ProfitDistributionLine>();
    public DbSet<ProfitDistributionPayment> ProfitDistributionPayments => Set<ProfitDistributionPayment>();
    public DbSet<CompanyInvestment> CompanyInvestments => Set<CompanyInvestment>();
    public DbSet<InvestmentTransaction> InvestmentTransactions => Set<InvestmentTransaction>();
    public DbSet<ExternalOwnerInvestment> ExternalOwnerInvestments => Set<ExternalOwnerInvestment>();
    public DbSet<ExternalInvestmentPartner> ExternalInvestmentPartners => Set<ExternalInvestmentPartner>();
    public DbSet<YearClosing> YearClosings => Set<YearClosing>();
    public DbSet<OwnerAttachment> OwnerAttachments => Set<OwnerAttachment>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Every date/time is stored in UTC and handled in code in the user's time zone (AppTimeZone): converted on save,
        // on load, and for values compared in queries. Code never sees UTC.
        var utc = new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>(
            v => AppTimeZone.ToUtc(v), v => AppTimeZone.FromUtc(v));
        foreach (var property in builder.Model.GetEntityTypes()
                     .SelectMany(t => t.GetProperties())
                     .Where(p => p.ClrType == typeof(DateTime) || p.ClrType == typeof(DateTime?)))
            property.SetValueConverter(utc);

        // Money precision for all decimal properties.
        foreach (var property in builder.Model.GetEntityTypes()
                     .SelectMany(t => t.GetProperties())
                     .Where(p => p.ClrType == typeof(decimal) || p.ClrType == typeof(decimal?)))
        {
            property.SetPrecision(18);
            property.SetScale(2);
        }

        // rowversion concurrency token on every auditable entity.
        foreach (var entityType in builder.Model.GetEntityTypes()
                     .Where(t => typeof(AuditableEntity).IsAssignableFrom(t.ClrType)))
        {
            builder.Entity(entityType.ClrType)
                .Property(nameof(AuditableEntity.RowVersion))
                .IsRowVersion();
        }

        // Global query filters: soft-delete + tenant isolation on tenant-scoped business/admin entities.
        // Identity types (ApplicationUser/ApplicationRole) are excluded so login works before a tenant is established.
        foreach (var entityType in builder.Model.GetEntityTypes()
                     .Where(t => typeof(ITenantEntity).IsAssignableFrom(t.ClrType)
                                 && t.ClrType != typeof(ApplicationUser)
                                 && t.ClrType != typeof(ApplicationRole)
                                 && t.BaseType is null))
        {
            entityType.SetQueryFilter(BuildTenantFilter(entityType.ClrType));
        }

        builder.Entity<ActivityLog>().HasIndex(l => l.Timestamp);
        builder.Entity<ActivityLog>().HasIndex(l => l.UserId);

        builder.Entity<Permission>().HasIndex(p => p.Name).IsUnique();
        builder.Entity<RolePermission>().HasIndex(rp => new { rp.RoleId, rp.PermissionId }).IsUnique();
        // «عميل ومورد»: a customer linked to the supplier record of the same party (no FK — both sides soft-delete independently).
        builder.Entity<Customer>().HasIndex(c => c.SupplierId);

        // Double-entry ledger: unique code/number per tenant, subsidiary + source lookups, cascade lines.
        builder.Entity<Account>().HasIndex(a => new { a.TenantId, a.Code }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<Account>().HasIndex(a => new { a.TenantId, a.SubKind, a.SubRefId });
        builder.Entity<Account>().HasOne(a => a.Parent).WithMany().HasForeignKey(a => a.ParentId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<JournalEntry>().HasIndex(e => new { e.TenantId, e.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        // One opening balance per account.
        builder.Entity<AccountOpeningBalance>().HasIndex(b => new { b.TenantId, b.AccountId }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<AccountOpeningBalance>().HasOne(b => b.Account).WithMany().HasForeignKey(b => b.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<JournalEntry>().HasIndex(e => new { e.SourceType, e.SourceId });
        builder.Entity<JournalLine>().HasOne(l => l.Entry).WithMany(e => e.Lines).HasForeignKey(l => l.JournalEntryId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<JournalLine>().HasOne(l => l.Account).WithMany().HasForeignKey(l => l.AccountId).OnDelete(DeleteBehavior.Restrict);

        // Inventory quantities and unit costs need more than 2 decimals (fractional units, low unit costs).
        // Money totals stay (18,2) from the global convention above.
        builder.Entity<InventoryMovement>().Property(m => m.QuantityIn).HasPrecision(18, 4);
        builder.Entity<InventoryMovement>().Property(m => m.QuantityOut).HasPrecision(18, 4);
        builder.Entity<InventoryMovement>().Property(m => m.UnitCost).HasPrecision(18, 6);
        builder.Entity<GoodsReceiptLine>().Property(l => l.Quantity).HasPrecision(18, 4);
        builder.Entity<GoodsReceiptLine>().Property(l => l.UnitCost).HasPrecision(18, 6);
        builder.Entity<GoodsIssueLine>().Property(l => l.Quantity).HasPrecision(18, 4);
        builder.Entity<GoodsIssueLine>().Property(l => l.UnitCost).HasPrecision(18, 6);
        builder.Entity<StockTransferLine>().Property(l => l.Quantity).HasPrecision(18, 4);
        builder.Entity<StockTransferLine>().Property(l => l.UnitCost).HasPrecision(18, 6);
        builder.Entity<ProductOpeningStock>().Property(o => o.Quantity).HasPrecision(18, 4);
        builder.Entity<ProductOpeningStock>().Property(o => o.UnitCost).HasPrecision(18, 6);
        builder.Entity<ProductOpeningStock>().Property(o => o.UnitFactor).HasPrecision(18, 6);
        builder.Entity<ProductOpeningStock>().HasIndex(o => new { o.TenantId, o.ProductId, o.WarehouseId }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<ProductOpeningStock>().HasOne(o => o.Product).WithMany().HasForeignKey(o => o.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ProductOpeningStock>().HasOne(o => o.Warehouse).WithMany().HasForeignKey(o => o.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<InventoryAdjustmentLine>().Property(l => l.QuantityDelta).HasPrecision(18, 4);
        builder.Entity<InventoryAdjustmentLine>().Property(l => l.UnitCost).HasPrecision(18, 6);
        builder.Entity<StockCountLine>().Property(l => l.SystemQty).HasPrecision(18, 4);
        builder.Entity<StockCountLine>().Property(l => l.CountedQty).HasPrecision(18, 4);

        // Multi-unit products: factors to the smallest unit (e.g. كيلو = 1000 متر = 100000 سم), on the product and
        // snapshotted on every document line.
        builder.Entity<Product>().Property(p => p.Unit2Factor).HasPrecision(18, 6);
        builder.Entity<Product>().Property(p => p.Unit3Factor).HasPrecision(18, 6);
        builder.Entity<Product>().Property(p => p.SalePrice).HasPrecision(18, 4);
        builder.Entity<Product>().Property(p => p.SalePrice2).HasPrecision(18, 4);
        builder.Entity<Product>().Property(p => p.SalePrice3).HasPrecision(18, 4);
        builder.Entity<GoodsReceiptLine>().Property(l => l.UnitFactor).HasPrecision(18, 6);
        builder.Entity<GoodsIssueLine>().Property(l => l.UnitFactor).HasPrecision(18, 6);
        builder.Entity<StockTransferLine>().Property(l => l.UnitFactor).HasPrecision(18, 6);
        builder.Entity<InventoryAdjustmentLine>().Property(l => l.UnitFactor).HasPrecision(18, 6);
        builder.Entity<StockCountLine>().Property(l => l.UnitFactor).HasPrecision(18, 6);
        builder.Entity<SupplierOrderItem>().Property(l => l.UnitFactor).HasPrecision(18, 6);
        builder.Entity<PurchaseInvoiceItem>().Property(l => l.UnitFactor).HasPrecision(18, 6);
        builder.Entity<ProductSalesInvoiceItem>().Property(l => l.UnitFactor).HasPrecision(18, 6);

        // Inventory: unique master codes + document numbers per tenant; subledger lookup; cascade doc lines.
        builder.Entity<Product>().HasIndex(p => new { p.TenantId, p.Sku }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<Warehouse>().HasIndex(w => new { w.TenantId, w.Code }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<UnitOfMeasure>().HasIndex(u => new { u.TenantId, u.Code }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<InventoryPostingProfile>().HasIndex(p => p.TenantId).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<InventoryMovement>().HasIndex(m => new { m.TenantId, m.ProductId, m.WarehouseId, m.Date });
        builder.Entity<InventoryMovement>().HasIndex(m => new { m.ReferenceType, m.ReferenceId });

        builder.Entity<GoodsReceipt>().HasIndex(d => new { d.TenantId, d.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<GoodsIssue>().HasIndex(d => new { d.TenantId, d.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<StockTransfer>().HasIndex(d => new { d.TenantId, d.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<InventoryAdjustment>().HasIndex(d => new { d.TenantId, d.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<StockCount>().HasIndex(d => new { d.TenantId, d.Number }).IsUnique().HasFilter("[IsDeleted] = 0");

        builder.Entity<GoodsReceiptLine>().HasOne<GoodsReceipt>().WithMany(d => d.Lines).HasForeignKey(l => l.GoodsReceiptId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<GoodsIssueLine>().HasOne<GoodsIssue>().WithMany(d => d.Lines).HasForeignKey(l => l.GoodsIssueId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<StockTransferLine>().HasOne<StockTransfer>().WithMany(d => d.Lines).HasForeignKey(l => l.StockTransferId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<InventoryAdjustmentLine>().HasOne<InventoryAdjustment>().WithMany(d => d.Lines).HasForeignKey(l => l.InventoryAdjustmentId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<StockCountLine>().HasOne<StockCount>().WithMany(d => d.Lines).HasForeignKey(l => l.StockCountId).OnDelete(DeleteBehavior.Cascade);

        // Product FKs restricted (deletes handled in code); movement → product/warehouse restricted.
        builder.Entity<Product>().HasOne(p => p.Category).WithMany().HasForeignKey(p => p.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Product>().HasOne(p => p.UnitOfMeasure).WithMany().HasForeignKey(p => p.UnitOfMeasureId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Product>().HasOne(p => p.Unit2).WithMany().HasForeignKey(p => p.Unit2Id).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Product>().HasOne(p => p.Unit3).WithMany().HasForeignKey(p => p.Unit3Id).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<InventoryMovement>().HasOne(m => m.Product).WithMany().HasForeignKey(m => m.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<InventoryMovement>().HasOne(m => m.Warehouse).WithMany().HasForeignKey(m => m.WarehouseId).OnDelete(DeleteBehavior.Restrict);

        // Sale contract references three parents — avoid multiple SQL Server cascade paths; deletes are handled in code.
        builder.Entity<SaleContract>().HasOne(s => s.Customer).WithMany().HasForeignKey(s => s.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<SaleContract>().HasOne(s => s.Project).WithMany().HasForeignKey(s => s.ProjectId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<SaleContract>().HasOne(s => s.Unit).WithMany().HasForeignKey(s => s.UnitId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Installment>().HasOne(i => i.SaleContract).WithMany(s => s.Installments).HasForeignKey(i => i.SaleContractId).OnDelete(DeleteBehavior.Cascade);

        // سمسرة: one building purchase per project (supplier + project restricted; deletes handled in code), its schedule cascades.
        builder.Entity<RealEstatePurchase>().HasIndex(p => new { p.TenantId, p.ProjectId }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<RealEstatePurchase>().Property(p => p.Description).HasMaxLength(500);
        builder.Entity<RealEstatePurchase>().HasOne(p => p.Project).WithMany().HasForeignKey(p => p.ProjectId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<RealEstatePurchase>().HasOne(p => p.Supplier).WithMany().HasForeignKey(p => p.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<RealEstatePurchaseInstallment>().HasOne(i => i.Purchase).WithMany(p => p.Installments).HasForeignKey(i => i.PurchaseId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<SafeTransaction>().HasOne(t => t.Safe).WithMany().HasForeignKey(t => t.SafeId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<SafeTransaction>().HasOne(t => t.Project).WithMany().HasForeignKey(t => t.ProjectId).OnDelete(DeleteBehavior.Restrict);

        // Safe transfers: unique number per tenant; both safes + both movements restricted (deletes handled in code).
        builder.Entity<SafeTransfer>().HasIndex(t => new { t.TenantId, t.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<SafeTransfer>().HasOne(t => t.FromSafe).WithMany().HasForeignKey(t => t.FromSafeId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<SafeTransfer>().HasOne(t => t.ToSafe).WithMany().HasForeignKey(t => t.ToSafeId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<SafeTransfer>().HasOne<SafeTransaction>().WithMany().HasForeignKey(t => t.OutTransactionId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<SafeTransfer>().HasOne<SafeTransaction>().WithMany().HasForeignKey(t => t.InTransactionId).OnDelete(DeleteBehavior.Restrict);

        // Supplier orders reference a supplier and (optionally) a project — restrict to avoid multiple
        // cascade paths; items cascade with their order, payments/safe are restricted (handled in code).
        builder.Entity<SupplierOrder>().HasOne(o => o.Supplier).WithMany().HasForeignKey(o => o.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<SupplierOrder>().HasOne(o => o.Project).WithMany().HasForeignKey(o => o.ProjectId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<SupplierOrderItem>().HasOne(i => i.Order).WithMany(o => o.Items).HasForeignKey(i => i.SupplierOrderId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<SupplierOrderAttachment>().HasOne(a => a.Order).WithMany().HasForeignKey(a => a.SupplierOrderId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<SupplierOrderItem>().HasOne(i => i.Product).WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<SupplierOrderItem>().Property(i => i.Quantity).HasPrecision(18, 4);
        builder.Entity<SupplierOrderItem>().Property(i => i.Cost).HasPrecision(18, 4);

        // Purchase invoices reference a supplier, and optionally a project and a purchase order — all
        // restricted (deletes handled in code); items cascade with their invoice.
        builder.Entity<PurchaseInvoice>().HasIndex(i => new { i.TenantId, i.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<PurchaseInvoice>().HasOne(i => i.Supplier).WithMany().HasForeignKey(i => i.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<PurchaseInvoice>().HasOne(i => i.Project).WithMany().HasForeignKey(i => i.ProjectId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<PurchaseInvoice>().HasOne(i => i.PurchaseOrder).WithMany().HasForeignKey(i => i.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<PurchaseInvoice>().HasOne(i => i.Warehouse).WithMany().HasForeignKey(i => i.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        // An invoice's automatic goods receipts point back at it (SET NULL so a hard tenant purge of invoices can't be blocked).
        builder.Entity<GoodsReceipt>().HasOne<PurchaseInvoice>().WithMany().HasForeignKey(r => r.PurchaseInvoiceId).OnDelete(DeleteBehavior.SetNull);
        builder.Entity<PurchaseInvoiceItem>().HasOne(i => i.Invoice).WithMany(v => v.Items).HasForeignKey(i => i.PurchaseInvoiceId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<PurchaseInvoiceItem>().HasOne(i => i.Product).WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<PurchaseInvoiceItem>().Property(i => i.Quantity).HasPrecision(18, 4);
        builder.Entity<PurchaseInvoiceItem>().Property(i => i.Cost).HasPrecision(18, 4);

        // Product sales invoices mirror purchase invoices: customer / warehouse restricted (deletes
        // handled in code); items cascade with their invoice; collections restrict.
        builder.Entity<ProductSalesInvoice>().HasIndex(i => new { i.TenantId, i.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<ProductSalesInvoice>().HasOne(i => i.Customer).WithMany().HasForeignKey(i => i.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ProductSalesInvoice>().HasOne(i => i.Warehouse).WithMany().HasForeignKey(i => i.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        // An invoice's automatic goods issues point back at it (SET NULL so a hard tenant purge of invoices can't be blocked).
        builder.Entity<GoodsIssue>().HasOne<ProductSalesInvoice>().WithMany().HasForeignKey(r => r.SalesInvoiceId).OnDelete(DeleteBehavior.SetNull);
        builder.Entity<ProductSalesInvoiceItem>().HasOne(i => i.Invoice).WithMany(v => v.Items).HasForeignKey(i => i.SalesInvoiceId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ProductSalesInvoiceItem>().HasOne(i => i.Product).WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ProductSalesInvoiceItem>().Property(i => i.Quantity).HasPrecision(18, 4);
        builder.Entity<ProductSalesInvoiceItem>().Property(i => i.Price).HasPrecision(18, 4);
        builder.Entity<SalesInvoiceCollection>().HasOne(c => c.Customer).WithMany().HasForeignKey(c => c.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<SalesInvoiceCollection>().HasOne(c => c.Invoice).WithMany(i => i.Collections).HasForeignKey(c => c.SalesInvoiceId).OnDelete(DeleteBehavior.Restrict);
        // Navigation shortcuts (favorites / recent pages) per user.
        builder.Entity<UserNavItem>().HasIndex(x => new { x.TenantId, x.UserKey, x.Kind });
        builder.Entity<UserNavItem>().Property(x => x.UserKey).HasMaxLength(100);
        builder.Entity<UserNavItem>().Property(x => x.Key).HasMaxLength(400);
        builder.Entity<UserNavItem>().Property(x => x.Title).HasMaxLength(200);
        builder.Entity<UserNavItem>().Property(x => x.Url).HasMaxLength(400);
        builder.Entity<SalesInvoiceCollection>().HasOne<Safe>().WithMany().HasForeignKey(c => c.SafeId).OnDelete(DeleteBehavior.Restrict);

        // Cost updates (تحديث تكلفة الأصناف): numbered per tenant; lines cascade with their document.
        builder.Entity<CostRevaluation>().HasIndex(d => new { d.TenantId, d.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<CostRevaluationLine>().HasOne<CostRevaluation>().WithMany(d => d.Lines).HasForeignKey(l => l.CostRevaluationId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<CostRevaluationLine>().HasOne(l => l.Product).WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<CostRevaluationLine>().Property(l => l.Quantity).HasPrecision(18, 4);
        builder.Entity<CostRevaluationLine>().Property(l => l.OldUnitCost).HasPrecision(18, 6);
        builder.Entity<CostRevaluationLine>().Property(l => l.NewUnitCost).HasPrecision(18, 6);

        // Returns (sales / purchase): one invoice each (restrict — an invoice with returns can't be deleted), the
        // invoice's party + warehouse (restrict); items cascade with their return. The automatic stock documents
        // point back at their return (SET NULL, like the invoices' ones).
        builder.Entity<ProductSalesReturn>().HasIndex(r => new { r.TenantId, r.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<ProductSalesReturn>().HasOne(r => r.Invoice).WithMany().HasForeignKey(r => r.SalesInvoiceId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ProductSalesReturn>().HasOne(r => r.Customer).WithMany().HasForeignKey(r => r.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ProductSalesReturn>().HasOne(r => r.Warehouse).WithMany().HasForeignKey(r => r.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ProductSalesReturnItem>().HasOne(i => i.Return).WithMany(r => r.Items).HasForeignKey(i => i.SalesReturnId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ProductSalesReturnItem>().HasOne(i => i.Product).WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ProductSalesReturnItem>().HasIndex(i => i.InvoiceItemId);
        builder.Entity<ProductSalesReturnItem>().Property(i => i.Quantity).HasPrecision(18, 4);
        builder.Entity<ProductSalesReturnItem>().Property(i => i.Price).HasPrecision(18, 4);
        builder.Entity<ProductSalesReturnItem>().Property(i => i.UnitFactor).HasPrecision(18, 6);
        builder.Entity<GoodsReceipt>().HasOne<ProductSalesReturn>().WithMany().HasForeignKey(r => r.SalesReturnId).OnDelete(DeleteBehavior.SetNull);

        builder.Entity<PurchaseReturn>().HasIndex(r => new { r.TenantId, r.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<PurchaseReturn>().HasOne(r => r.Invoice).WithMany().HasForeignKey(r => r.PurchaseInvoiceId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<PurchaseReturn>().HasOne(r => r.Supplier).WithMany().HasForeignKey(r => r.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<PurchaseReturn>().HasOne(r => r.Warehouse).WithMany().HasForeignKey(r => r.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<PurchaseReturnItem>().HasOne(i => i.Return).WithMany(r => r.Items).HasForeignKey(i => i.PurchaseReturnId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<PurchaseReturnItem>().HasOne(i => i.Product).WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<PurchaseReturnItem>().HasIndex(i => i.InvoiceItemId);
        builder.Entity<PurchaseReturnItem>().Property(i => i.Quantity).HasPrecision(18, 4);
        builder.Entity<PurchaseReturnItem>().Property(i => i.Cost).HasPrecision(18, 4);
        builder.Entity<PurchaseReturnItem>().Property(i => i.UnitFactor).HasPrecision(18, 6);
        builder.Entity<GoodsIssue>().HasOne<PurchaseReturn>().WithMany().HasForeignKey(r => r.PurchaseReturnId).OnDelete(DeleteBehavior.SetNull);

        // Contractor classifications (تصنيفات المقاولين): a classification in use can't be deleted.
        builder.Entity<Contractor>().HasOne(c => c.Classification).WithMany().HasForeignKey(c => c.ClassificationId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ContractorClassification>().Property(c => c.Name).HasMaxLength(150);
        // Contracting: work orders reference a contractor + project (restrict); logs cascade with their order;
        // payments restrict (deletes handled in code).
        builder.Entity<WorkOrder>().HasOne(o => o.Contractor).WithMany().HasForeignKey(o => o.ContractorId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<WorkOrder>().HasOne(o => o.Project).WithMany().HasForeignKey(o => o.ProjectId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<WorkOrderItem>().HasOne(i => i.Order).WithMany(o => o.Items).HasForeignKey(i => i.WorkOrderId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<WorkOrderLog>().HasOne(l => l.Order).WithMany().HasForeignKey(l => l.WorkOrderId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<WorkOrderPayment>().HasOne(p => p.Contractor).WithMany().HasForeignKey(p => p.ContractorId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<WorkOrderPayment>().HasOne(p => p.Order).WithMany().HasForeignKey(p => p.WorkOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<WorkOrderPayment>().HasOne<Safe>().WithMany().HasForeignKey(p => p.SafeId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<SupplierPayment>().HasOne(p => p.Supplier).WithMany().HasForeignKey(p => p.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<SupplierPayment>().HasOne(p => p.Order).WithMany(o => o.Payments).HasForeignKey(p => p.SupplierOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<SupplierPayment>().HasOne(p => p.Invoice).WithMany(i => i.Payments).HasForeignKey(p => p.PurchaseInvoiceId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<SupplierPayment>().HasOne<Safe>().WithMany().HasForeignKey(p => p.SafeId).OnDelete(DeleteBehavior.Restrict);

        // HR relationships — restrict most (deletes handled in code); employee attachments & advance
        // repayments cascade with their parent.
        builder.Entity<Employee>().HasOne(e => e.Department).WithMany().HasForeignKey(e => e.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Employee>().HasOne(e => e.Branch).WithMany().HasForeignKey(e => e.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Branch>().HasIndex(b => new { b.TenantId, b.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<Employee>().HasOne(e => e.JobRole).WithMany().HasForeignKey(e => e.JobRoleId).OnDelete(DeleteBehavior.Restrict);
        // Employee code — unique per tenant among live employees (defaults to the Id when left empty).
        builder.Entity<Employee>().Property(e => e.Code).HasMaxLength(50).IsRequired();
        builder.Entity<Employee>().HasIndex(e => new { e.TenantId, e.Code }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<DepartmentHead>().HasOne(h => h.Employee).WithMany(e => e.HeadOf).HasForeignKey(h => h.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<DepartmentHead>().HasOne(h => h.Department).WithMany().HasForeignKey(h => h.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<DepartmentHead>().HasIndex(h => new { h.TenantId, h.EmployeeId, h.DepartmentId }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<EmployeeAttachment>().HasOne(a => a.Employee).WithMany(e => e.Attachments).HasForeignKey(a => a.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<Vacation>().HasOne(v => v.Employee).WithMany().HasForeignKey(v => v.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<LeaveRequest>().HasOne(l => l.Employee).WithMany().HasForeignKey(l => l.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Mission>().HasOne(m => m.Employee).WithMany().HasForeignKey(m => m.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Mission>().Property(m => m.Purpose).HasMaxLength(1000);
        builder.Entity<Mission>().HasIndex(m => new { m.TenantId, m.Number });
        builder.Entity<Vacation>().HasIndex(v => new { v.TenantId, v.Status });
        builder.Entity<LeaveRequest>().HasIndex(l => new { l.TenantId, l.Status });
        builder.Entity<HrRequestLog>().HasIndex(l => new { l.Kind, l.RequestId });
        builder.Entity<HrRequestLog>().Property(l => l.Action).HasMaxLength(100);
        builder.Entity<HrRequestLog>().Property(l => l.Note).HasMaxLength(1000);
        builder.Entity<Advance>().HasOne(a => a.Employee).WithMany().HasForeignKey(a => a.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<AdvanceRepayment>().HasOne(r => r.Advance).WithMany(a => a.Repayments).HasForeignKey(r => r.AdvanceId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<Reward>().HasOne(r => r.Employee).WithMany().HasForeignKey(r => r.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        // Variables (المتغيرات) — a variable type used by entries can't be deleted; entry numbers are unique per tenant.
        builder.Entity<HrVariable>().Property(v => v.Name).HasMaxLength(150);
        builder.Entity<EmployeeVariable>().HasOne(v => v.Employee).WithMany().HasForeignKey(v => v.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<EmployeeVariable>().HasOne(v => v.Variable).WithMany().HasForeignKey(v => v.HrVariableId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<EmployeeVariable>().HasIndex(v => new { v.TenantId, v.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        // Salary settings (one row per tenant) + attendance punches (looked up by employee and day).
        builder.Entity<SalarySetting>().Property(s => s.SheetCodeColumn).HasMaxLength(100);
        builder.Entity<SalarySetting>().Property(s => s.SheetCheckInColumn).HasMaxLength(100);
        builder.Entity<SalarySetting>().Property(s => s.SheetCheckOutColumn).HasMaxLength(100);
        builder.Entity<SalarySetting>().Property(s => s.SheetDateColumn).HasMaxLength(100);
        builder.Entity<AttendanceRecord>().Property(a => a.EmployeeCode).HasMaxLength(50);
        builder.Entity<AttendanceRecord>().HasOne(a => a.Employee).WithMany().HasForeignKey(a => a.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<AttendanceRecord>().HasIndex(a => new { a.TenantId, a.EmployeeId, a.Date });
        builder.Entity<AttendanceRecord>().HasIndex(a => new { a.TenantId, a.Date });
        // Mobile sessions (one per signed-in device) + in-app notifications (looked up per user).
        builder.Entity<MobileSession>().Property(s => s.DeviceId).HasMaxLength(200);
        builder.Entity<MobileSession>().Property(s => s.DeviceName).HasMaxLength(200);
        builder.Entity<MobileSession>().Property(s => s.AppVersion).HasMaxLength(50);
        builder.Entity<MobileSession>().Property(s => s.PushToken).HasMaxLength(1024);
        builder.Entity<MobileSession>().Property(s => s.RefreshTokenHash).HasMaxLength(64);
        builder.Entity<MobileSession>().HasIndex(s => s.RefreshTokenHash);
        builder.Entity<MobileSession>().HasIndex(s => new { s.TenantId, s.UserId });
        builder.Entity<Notification>().Property(n => n.Kind).HasMaxLength(50);
        builder.Entity<Notification>().HasIndex(n => new { n.TenantId, n.UserId, n.IsRead });

        // كشوف الرواتب: one per salary month; lines and their detail items cascade with the sheet.
        builder.Entity<SalarySheet>().HasIndex(s => new { s.TenantId, s.Year, s.Month }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<SalarySheetLine>().HasOne(l => l.Sheet).WithMany(s => s.Lines).HasForeignKey(l => l.SheetId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<SalarySheetLine>().Property(l => l.EmployeeCode).HasMaxLength(50);
        builder.Entity<SalarySheetLine>().Property(l => l.EmployeeName).HasMaxLength(200);
        builder.Entity<SalarySheetLine>().Property(l => l.Department).HasMaxLength(200);
        builder.Entity<SalarySheetLine>().Property(l => l.Branch).HasMaxLength(200);
        builder.Entity<SalarySheetItem>().HasOne(i => i.Line).WithMany(l => l.Items).HasForeignKey(i => i.LineId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<SalarySheetItem>().Property(i => i.Label).HasMaxLength(300);
        builder.Entity<WorkTaskLogVoice>().HasIndex(v => v.LogId);
        builder.Entity<WorkTaskLogVoice>().HasIndex(v => v.WorkTaskId);
        builder.Entity<WorkTaskLogVoice>().Property(v => v.ContentType).HasMaxLength(100);
        builder.Entity<SalarySheetPayment>().HasIndex(p => p.SheetId);
        builder.Entity<SalarySheetPayment>().HasIndex(p => p.LineId);
        builder.Entity<SalarySheetPayment>().HasIndex(p => p.TxnId);
        builder.Entity<AdvanceRepayment>().HasIndex(r => r.SalarySheetId);
        builder.Entity<Reward>().HasIndex(r => r.SalarySheetId);

        // Tasks — restrict the department/assignee references (deletes handled in code); logs and
        // attachments cascade with their parent task.
        builder.Entity<WorkTask>().HasOne(t => t.Department).WithMany().HasForeignKey(t => t.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<WorkTask>().HasOne(t => t.Assignee).WithMany().HasForeignKey(t => t.AssigneeEmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<WorkTask>().HasOne(t => t.StatusRef).WithMany().HasForeignKey(t => t.StatusId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<WorkTaskStatusDef>().Property(s => s.Name).HasMaxLength(100);
        builder.Entity<WorkTaskStatusDef>().Property(s => s.Color).HasMaxLength(20);
        builder.Entity<WorkTaskStatusDef>().HasIndex(s => new { s.TenantId, s.SortOrder });
        builder.Entity<WorkTaskLog>().HasOne(l => l.Task).WithMany(t => t.Logs).HasForeignKey(l => l.WorkTaskId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<WorkTaskAttachment>().HasOne(a => a.Task).WithMany(t => t.Attachments).HasForeignKey(a => a.WorkTaskId).OnDelete(DeleteBehavior.Cascade);

        // Custodies — the employee is restricted (an employee holding custody can't be deleted); attachments and
        // movements go with their custody. Numbers are unique per tenant.
        builder.Entity<MaterialCustody>().HasOne(c => c.Employee).WithMany().HasForeignKey(c => c.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<MaterialCustody>().HasIndex(c => new { c.TenantId, c.Number });
        // An asset with custody history can't be deleted (handled in code — it's deactivated instead).
        builder.Entity<MaterialCustody>().HasOne(c => c.FixedAsset).WithMany().HasForeignKey(c => c.FixedAssetId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<FixedAsset>().HasIndex(a => new { a.TenantId, a.Number });
        builder.Entity<FixedAsset>().HasOne(a => a.Category).WithMany().HasForeignKey(a => a.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<FixedAssetDepreciation>().HasOne(d => d.Asset).WithMany().HasForeignKey(d => d.FixedAssetId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<FixedAssetDepreciation>().HasIndex(d => new { d.FixedAssetId, d.Date });
        builder.Entity<BalanceAdjustment>().HasIndex(a => new { a.TenantId, a.Number });
        builder.Entity<BalanceAdjustment>().HasIndex(a => a.CustomerId);
        builder.Entity<BalanceAdjustment>().HasIndex(a => a.SupplierId);
        builder.Entity<BalanceAdjustment>().HasIndex(a => a.ContractorId);
        builder.Entity<MaterialCustodyAttachment>().HasOne(a => a.Custody).WithMany(c => c.Attachments).HasForeignKey(a => a.MaterialCustodyId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<FinancialCustody>().HasOne(c => c.Employee).WithMany().HasForeignKey(c => c.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<FinancialCustody>().HasIndex(c => new { c.TenantId, c.Number });
        builder.Entity<FinancialCustodyMovement>().HasOne(m => m.Custody).WithMany(c => c.Movements).HasForeignKey(m => m.FinancialCustodyId).OnDelete(DeleteBehavior.Cascade);

        // Project references its settings-defined type (restrict — a type in use can't be deleted);
        // unit attachments cascade with their unit.
        builder.Entity<Project>().HasOne(p => p.ProjectTypeRef).WithMany().HasForeignKey(p => p.ProjectTypeId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ProjectUnitAttachment>().HasOne(a => a.Unit).WithMany().HasForeignKey(a => a.UnitId).OnDelete(DeleteBehavior.Cascade);

        // Owners & investments: numbers unique per tenant, parties restricted (handled in code), lines go with their document,
        // percentages keep 4 decimals.
        // Two saves at the same moment: one owner / partner per name, one ownership split per day.
        builder.Entity<CompanyOwner>().Property(x => x.Name).HasMaxLength(200);
        builder.Entity<ExternalPartner>().Property(x => x.Name).HasMaxLength(200);
        builder.Entity<CompanyOwner>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<ExternalPartner>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<OwnershipChange>().HasIndex(x => new { x.TenantId, x.EffectiveDate }).IsUnique().HasFilter("[IsDeleted] = 0 AND [Status] = 0");
        builder.Entity<CompanyCapitalChange>().HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<OwnerCapitalTransaction>().HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<OwnershipChange>().HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<OwnerCashMovement>().HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<PartnerCashMovement>().HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<ProfitDistribution>().HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<ProfitDistributionPayment>().HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<CompanyInvestment>().HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<InvestmentTransaction>().HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<ExternalOwnerInvestment>().HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<PartnershipAgreement>().HasIndex(x => new { x.TenantId, x.Number, x.Version }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.Entity<OwnerCapitalTransaction>().HasIndex(x => x.SafeTransactionId);
        builder.Entity<OwnerCashMovement>().HasIndex(x => x.SafeTransactionId);
        builder.Entity<PartnerCashMovement>().HasIndex(x => x.SafeTransactionId);
        builder.Entity<ProfitDistributionPayment>().HasIndex(x => x.SafeTransactionId);
        builder.Entity<InvestmentTransaction>().HasIndex(x => x.SafeTransactionId);
        builder.Entity<OwnerCapitalCommitment>().HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<OwnerCapitalTransaction>().HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<OwnershipChangeLine>().HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<OwnerCashMovement>().HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<PartnerCashMovement>().HasOne(x => x.Agreement).WithMany().HasForeignKey(x => x.AgreementId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<PartnerCashMovement>().HasOne(x => x.Partner).WithMany().HasForeignKey(x => x.ExternalPartnerId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ProfitDistributionPayment>().HasOne(x => x.Line).WithMany().HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<InvestmentTransaction>().HasOne(x => x.Investment).WithMany().HasForeignKey(x => x.InvestmentId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ExternalOwnerInvestment>().HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<OwnerCapitalCommitment>().HasOne(x => x.Change).WithMany(p => p.Lines).HasForeignKey(x => x.CapitalChangeId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<OwnershipChangeLine>().HasOne(x => x.Change).WithMany(p => p.Lines).HasForeignKey(x => x.OwnershipChangeId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<PartnershipMember>().HasOne(x => x.Agreement).WithMany(p => p.Members).HasForeignKey(x => x.AgreementId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ProfitSharingMember>().HasOne(x => x.Agreement).WithMany(p => p.Members).HasForeignKey(x => x.AgreementId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ProfitDistributionLine>().HasOne(x => x.Distribution).WithMany(p => p.Lines).HasForeignKey(x => x.DistributionId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ExternalInvestmentPartner>().HasOne(x => x.Investment).WithMany(p => p.Partners).HasForeignKey(x => x.InvestmentId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<OwnershipChangeLine>().Property(x => x.Percentage).HasPrecision(9, 4);
        builder.Entity<PartnershipMember>().Property(x => x.PartnershipPct).HasPrecision(9, 4);
        builder.Entity<PartnershipMember>().Property(x => x.ProfitPct).HasPrecision(9, 4);
        builder.Entity<PartnershipMember>().Property(x => x.LossPct).HasPrecision(9, 4);
        builder.Entity<ProfitSharingMember>().Property(x => x.Percentage).HasPrecision(9, 4);
        builder.Entity<ProfitDistributionLine>().Property(x => x.Percentage).HasPrecision(9, 4);
        builder.Entity<ExternalOwnerInvestment>().Property(x => x.ParticipationPct).HasPrecision(9, 4);
        builder.Entity<ExternalInvestmentPartner>().Property(x => x.Percentage).HasPrecision(9, 4);
        // Two users paying / cancelling / approving the same document at once: the second save fails instead of posting twice.
        builder.Entity<OwnerCapitalTransaction>().Property(x => x.Status).IsConcurrencyToken();
        builder.Entity<OwnerCashMovement>().Property(x => x.Status).IsConcurrencyToken();
        builder.Entity<PartnerCashMovement>().Property(x => x.Status).IsConcurrencyToken();
        builder.Entity<ProfitDistributionPayment>().Property(x => x.Status).IsConcurrencyToken();
        builder.Entity<InvestmentTransaction>().Property(x => x.Status).IsConcurrencyToken();
        builder.Entity<ProfitDistribution>().Property(x => x.Status).IsConcurrencyToken();
        builder.Entity<YearClosing>().Property(x => x.Status).IsConcurrencyToken();
        builder.Entity<ProfitDistributionLine>().Property(x => x.PaidAmount).IsConcurrencyToken();
        builder.Entity<YearClosing>().HasIndex(x => new { x.TenantId, x.Year });
        builder.Entity<OwnerAttachment>().HasIndex(x => new { x.RecordType, x.RecordId });

        // Customer communication log cascades with its customer.
        builder.Entity<CustomerLog>().HasOne(l => l.Customer).WithMany().HasForeignKey(l => l.CustomerId).OnDelete(DeleteBehavior.Cascade);

        // Imported campaign leads: one per platform record (unique ExternalId per tenant), cascades with its lead/customer.
        builder.Entity<CampaignLead>().HasOne(c => c.Customer).WithMany().HasForeignKey(c => c.CustomerId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<CampaignLead>().HasIndex(c => new { c.TenantId, c.ExternalId }).IsUnique();
    }

    /// <summary>Builds `e =&gt; !e.IsDeleted &amp;&amp; e.TenantId == currentTenant` for a tenant entity type.</summary>
    private LambdaExpression BuildTenantFilter(Type entityType)
    {
        var parameter = Expression.Parameter(entityType, "e");

        // Auditable entities also carry IsDeleted — combine both predicates when present.
        Expression body = Expression.Equal(
            Expression.Property(parameter, nameof(ITenantEntity.TenantId)),
            Expression.Property(Expression.Constant(this), nameof(CurrentTenantId)));

        if (typeof(AuditableEntity).IsAssignableFrom(entityType))
        {
            var notDeleted = Expression.Not(Expression.Property(parameter, nameof(AuditableEntity.IsDeleted)));
            body = Expression.AndAlso(notDeleted, body);
        }

        return Expression.Lambda(body, parameter);
    }

    /// <summary>Read by the compiled query filter; re-evaluated per query so tenant switches are honored.</summary>
    public Guid CurrentTenantId => _currentUser.TenantId;

    public IEnumerable<TEntity> PendingAdds<TEntity>() where TEntity : class
        => ChangeTracker.Entries<TEntity>().Where(e => e.State == EntityState.Added).Select(e => e.Entity);

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        ApplyAuditAndTenant();
        return base.SaveChangesAsync(cancellationToken);
    }

    public override int SaveChanges()
    {
        ApplyAuditAndTenant();
        return base.SaveChanges();
    }

    private void ApplyAuditAndTenant()
    {
        var now = _clock.Now;   // CreationTime / LastUpdateTime: the user's local now, stored in UTC by the converter
        var user = _currentUser.UserName ?? "system";
        var tenantId = _currentUser.TenantId;

        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.Entity is ITenantEntity tenantEntity && entry.State == EntityState.Added && tenantEntity.TenantId == Guid.Empty)
                tenantEntity.TenantId = tenantId;

            if (entry.Entity is not AuditableEntity auditable) continue;

            switch (entry.State)
            {
                case EntityState.Added:
                    // Preserve explicit values (e.g. historical dates set by the seeder).
                    if (auditable.CreatedAt == default) auditable.CreatedAt = now;
                    auditable.CreatedBy ??= user;
                    break;
                case EntityState.Modified:
                    auditable.UpdatedAt = now;
                    auditable.UpdatedBy = user;
                    break;
                case EntityState.Deleted:
                    // Convert hard deletes to soft deletes.
                    entry.State = EntityState.Modified;
                    auditable.IsDeleted = true;
                    auditable.DeletedAt = now;
                    auditable.DeletedBy = user;
                    break;
            }
        }
    }
}

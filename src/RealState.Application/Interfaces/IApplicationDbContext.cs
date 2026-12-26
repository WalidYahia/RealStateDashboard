using Microsoft.EntityFrameworkCore;
using RealState.Application.Entities;

namespace RealState.Application.Interfaces;

/// <summary>
/// Abstraction the Application layer uses to reach persisted data without depending on EF/Infrastructure types.
/// Implemented by ApplicationDbContext.
/// </summary>
public interface IApplicationDbContext
{
    DbSet<Tenant> Tenants { get; }
    DbSet<Permission> Permissions { get; }
    DbSet<RolePermission> RolePermissions { get; }
    DbSet<Setting> Settings { get; }
    DbSet<ReportTemplate> ReportTemplates { get; }
    DbSet<TxnCategory> TxnCategories { get; }
    DbSet<AuditLog> AuditLogs { get; }
    DbSet<ActivityLog> ActivityLogs { get; }

    // Double-entry general ledger
    DbSet<Account> Accounts { get; }
    DbSet<JournalEntry> JournalEntries { get; }
    DbSet<JournalLine> JournalLines { get; }
    DbSet<AccountOpeningBalance> AccountOpeningBalances { get; }

    // Inventory module
    DbSet<ProductCategory> ProductCategories { get; }
    DbSet<UnitOfMeasure> UnitsOfMeasure { get; }
    DbSet<Warehouse> Warehouses { get; }
    DbSet<Product> Products { get; }
    DbSet<InventoryMovement> InventoryMovements { get; }
    DbSet<ProductOpeningStock> ProductOpeningStocks { get; }
    DbSet<GoodsReceipt> GoodsReceipts { get; }
    DbSet<GoodsReceiptLine> GoodsReceiptLines { get; }
    DbSet<GoodsIssue> GoodsIssues { get; }
    DbSet<GoodsIssueLine> GoodsIssueLines { get; }
    DbSet<StockTransfer> StockTransfers { get; }
    DbSet<StockTransferLine> StockTransferLines { get; }
    DbSet<InventoryAdjustment> InventoryAdjustments { get; }
    DbSet<InventoryAdjustmentLine> InventoryAdjustmentLines { get; }
    DbSet<StockCount> StockCounts { get; }
    DbSet<StockCountLine> StockCountLines { get; }
    DbSet<InventoryPostingProfile> InventoryPostingProfiles { get; }

    DbSet<Country> Countries { get; }
    DbSet<City> Cities { get; }
    DbSet<Currency> Currencies { get; }
    DbSet<Section> Sections { get; }

    DbSet<Project> Projects { get; }
    DbSet<Customer> Customers { get; }
    DbSet<CustomerLog> CustomerLogs { get; }
    DbSet<CampaignLead> CampaignLeads { get; }
    DbSet<Lead> Leads { get; }
    DbSet<Campaign> Campaigns { get; }
    DbSet<CampaignUpdate> CampaignUpdates { get; }
    DbSet<Employee> Employees { get; }
    DbSet<Department> Departments { get; }
    DbSet<DepartmentHead> DepartmentHeads { get; }
    DbSet<Branch> Branches { get; }
    DbSet<JobRole> JobRoles { get; }
    DbSet<AttendanceSetting> AttendanceSettings { get; }
    DbSet<LateDeductionRule> LateDeductionRules { get; }
    DbSet<EmployeeAttachment> EmployeeAttachments { get; }
    DbSet<Vacation> Vacations { get; }
    DbSet<LeaveRequest> LeaveRequests { get; }
    DbSet<Mission> Missions { get; }
    DbSet<HrRequestLog> HrRequestLogs { get; }
    DbSet<Advance> Advances { get; }
    DbSet<AdvanceRepayment> AdvanceRepayments { get; }
    DbSet<Reward> Rewards { get; }
    DbSet<HrVariable> HrVariables { get; }
    DbSet<EmployeeVariable> EmployeeVariables { get; }
    DbSet<SalarySetting> SalarySettings { get; }
    DbSet<AttendanceRecord> AttendanceRecords { get; }
    DbSet<SalarySheet> SalarySheets { get; }
    DbSet<SalarySheetLine> SalarySheetLines { get; }
    DbSet<SalarySheetItem> SalarySheetItems { get; }
    DbSet<SalarySheetPayment> SalarySheetPayments { get; }
    DbSet<WorkTaskLogVoice> WorkTaskLogVoices { get; }
    DbSet<SaleContract> SaleContracts { get; }
    DbSet<Installment> Installments { get; }
    DbSet<Safe> Safes { get; }
    DbSet<SafeTransaction> SafeTransactions { get; }
    DbSet<BalanceAdjustment> BalanceAdjustments { get; }
    DbSet<SafeTransfer> SafeTransfers { get; }
    DbSet<Supplier> Suppliers { get; }
    DbSet<SupplierOrder> SupplierOrders { get; }
    DbSet<SupplierOrderItem> SupplierOrderItems { get; }
    DbSet<SupplierOrderAttachment> SupplierOrderAttachments { get; }
    DbSet<SupplierPayment> SupplierPayments { get; }
    DbSet<Contractor> Contractors { get; }
    DbSet<ContractorClassification> ContractorClassifications { get; }
    DbSet<WorkOrder> WorkOrders { get; }
    DbSet<WorkOrderItem> WorkOrderItems { get; }
    DbSet<WorkOrderLog> WorkOrderLogs { get; }
    DbSet<WorkOrderPayment> WorkOrderPayments { get; }
    DbSet<StageDefinition> StageDefinitions { get; }
    DbSet<ProjectTypeDefinition> ProjectTypes { get; }
    DbSet<ProjectStage> ProjectStages { get; }
    DbSet<StageActivity> StageActivities { get; }
    DbSet<StageExpense> StageExpenses { get; }
    DbSet<ProjectUnit> ProjectUnits { get; }
    DbSet<ProjectAttachment> ProjectAttachments { get; }
    DbSet<ProjectUnitAttachment> ProjectUnitAttachments { get; }
    DbSet<RealEstatePurchase> RealEstatePurchases { get; }
    DbSet<RealEstatePurchaseInstallment> RealEstatePurchaseInstallments { get; }
    DbSet<SalesInvoice> SalesInvoices { get; }
    DbSet<PurchaseInvoice> PurchaseInvoices { get; }
    DbSet<PurchaseInvoiceItem> PurchaseInvoiceItems { get; }
    DbSet<ProductSalesInvoice> ProductSalesInvoices { get; }
    DbSet<ProductSalesInvoiceItem> ProductSalesInvoiceItems { get; }
    DbSet<SalesInvoiceCollection> SalesInvoiceCollections { get; }
    DbSet<CostRevaluation> CostRevaluations { get; }
    DbSet<CostRevaluationLine> CostRevaluationLines { get; }
    DbSet<ProductSalesReturn> ProductSalesReturns { get; }
    DbSet<ProductSalesReturnItem> ProductSalesReturnItems { get; }
    DbSet<PurchaseReturn> PurchaseReturns { get; }
    DbSet<PurchaseReturnItem> PurchaseReturnItems { get; }
    DbSet<UserNavItem> UserNavItems { get; }
    DbSet<Income> Incomes { get; }
    DbSet<Expense> Expenses { get; }
    DbSet<TaskItem> Tasks { get; }
    DbSet<Notification> Notifications { get; }
    DbSet<MobileSession> MobileSessions { get; }
    DbSet<Attachment> Attachments { get; }

    DbSet<WorkTask> WorkTasks { get; }
    DbSet<WorkTaskStatusDef> WorkTaskStatuses { get; }
    DbSet<WorkTaskLog> WorkTaskLogs { get; }
    DbSet<WorkTaskAttachment> WorkTaskAttachments { get; }
    DbSet<FixedAsset> FixedAssets { get; }
    DbSet<FixedAssetCategory> FixedAssetCategories { get; }
    DbSet<FixedAssetDepreciation> FixedAssetDepreciations { get; }
    DbSet<MaterialCustody> MaterialCustodies { get; }
    DbSet<MaterialCustodyAttachment> MaterialCustodyAttachments { get; }
    DbSet<FinancialCustody> FinancialCustodies { get; }
    DbSet<FinancialCustodyMovement> FinancialCustodyMovements { get; }

    // الملاك والاستثمارات
    DbSet<CompanyOwner> CompanyOwners { get; }
    DbSet<CompanyCapitalChange> CompanyCapitalChanges { get; }
    DbSet<OwnerCapitalCommitment> OwnerCapitalCommitments { get; }
    DbSet<OwnerCapitalTransaction> OwnerCapitalTransactions { get; }
    DbSet<OwnershipChange> OwnershipChanges { get; }
    DbSet<OwnershipChangeLine> OwnershipChangeLines { get; }
    DbSet<OwnerCashMovement> OwnerCashMovements { get; }
    DbSet<ExternalPartner> ExternalPartners { get; }
    DbSet<PartnershipAgreement> PartnershipAgreements { get; }
    DbSet<PartnershipMember> PartnershipMembers { get; }
    DbSet<PartnerCashMovement> PartnerCashMovements { get; }
    DbSet<ProfitSharingAgreement> ProfitSharingAgreements { get; }
    DbSet<ProfitSharingMember> ProfitSharingMembers { get; }
    DbSet<ProfitDistribution> ProfitDistributions { get; }
    DbSet<ProfitDistributionLine> ProfitDistributionLines { get; }
    DbSet<ProfitDistributionPayment> ProfitDistributionPayments { get; }
    DbSet<CompanyInvestment> CompanyInvestments { get; }
    DbSet<InvestmentTransaction> InvestmentTransactions { get; }
    DbSet<ExternalOwnerInvestment> ExternalOwnerInvestments { get; }
    DbSet<ExternalInvestmentPartner> ExternalInvestmentPartners { get; }
    DbSet<YearClosing> YearClosings { get; }
    DbSet<OwnerAttachment> OwnerAttachments { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Entities of <typeparamref name="TEntity"/> added to this unit of work but not saved yet.</summary>
    IEnumerable<TEntity> PendingAdds<TEntity>() where TEntity : class;
}

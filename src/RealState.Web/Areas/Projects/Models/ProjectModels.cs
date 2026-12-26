using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;
using RealState.Application.Entities;
using RealState.Application.Enums;

namespace RealState.Web.Areas.Projects.Models;

public class ProjectFormModel
{
    public Guid Id { get; set; }

    [Required(ErrorMessage = "كود المشروع مطلوب")]
    [StringLength(50, ErrorMessage = "الكود طويل جدًا")]
    [Display(Name = "الكود")]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "اسم المشروع مطلوب")]
    [Display(Name = "اسم المشروع")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "نوع المشروع مطلوب")]
    [Display(Name = "النوع")]
    public Guid? ProjectTypeId { get; set; }

    /// <summary>Active project-type definitions (from Settings) shown in the النوع dropdown.</summary>
    public List<SelectListItem> Types { get; set; } = new();

    /// <summary>«شراء و بيع» (سمسرة): the property is bought from a supplier to resell its units.</summary>
    [Display(Name = "شراء و بيع")]
    public bool IsBuySell { get; set; }

    [Display(Name = "الموقع")]
    public string? Location { get; set; }

    [DataType(DataType.Date)][Display(Name = "بداية مخططة")] public DateTime? PlannedStartDate { get; set; }
    [DataType(DataType.Date)][Display(Name = "بداية فعلية")] public DateTime? ActualStartDate { get; set; }
    [DataType(DataType.Date)][Display(Name = "نهاية مخططة")] public DateTime? PlannedEndDate { get; set; }
    [DataType(DataType.Date)][Display(Name = "نهاية فعلية")] public DateTime? ActualEndDate { get; set; }

    [Display(Name = "ملاحظات")]
    public string? Notes { get; set; }

    public bool HasHeroImage { get; set; }
    [Display(Name = "حذف صورة الغلاف الحالية")]
    public bool RemoveHeroImage { get; set; }
}

public class ProjectTypeFormModel
{
    public Guid Id { get; set; }

    [Required(ErrorMessage = "اسم النوع مطلوب")]
    [Display(Name = "اسم النوع")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "السلوك")]
    public ProjectType BaseType { get; set; } = ProjectType.Building;

    [Display(Name = "الترتيب")]
    public int SortOrder { get; set; }

    [Display(Name = "مفعّل")]
    public bool IsActive { get; set; } = true;
}

public class StageDefinitionFormModel
{
    public Guid Id { get; set; }

    [Required(ErrorMessage = "اسم المرحلة مطلوب")]
    [Display(Name = "اسم المرحلة")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "الترتيب")]
    public int SortOrder { get; set; }

    [Display(Name = "مفعّلة")]
    public bool IsActive { get; set; } = true;
}

public class UnitFormModel
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }

    [Required(ErrorMessage = "اسم الوحدة مطلوب")]
    [Display(Name = "اسم الوحدة")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "رقم الوحدة")]
    public string? Number { get; set; }

    [Display(Name = "الحالة")]
    public UnitStatus Status { get; set; } = UnitStatus.NotReady;

    [Range(0, 9999999, ErrorMessage = "قيمة غير صالحة")]
    [Display(Name = "المساحة (م²)")]
    public decimal AreaSqm { get; set; }

    [Range(0, 999999999999, ErrorMessage = "قيمة غير صالحة")]
    [Display(Name = "سعر الوحدة (ج.م)")]
    public decimal Price { get; set; }

    [Range(0, 999999999999, ErrorMessage = "قيمة غير صالحة")]
    [Display(Name = "تكلفة الوحدة (ج.م)")]
    public decimal Cost { get; set; }

    [Display(Name = "وصف الوحدة")]
    public string? Description { get; set; }

    [Display(Name = "ملاحظات")]
    public string? Notes { get; set; }
}

public class StageFormModel
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }

    [Required(ErrorMessage = "المرحلة مطلوبة")]
    [Display(Name = "المرحلة")]
    public string Name { get; set; } = string.Empty;

    [DataType(DataType.Date)][Display(Name = "بداية مخططة")] public DateTime? PlannedStartDate { get; set; }
    [DataType(DataType.Date)][Display(Name = "بداية فعلية")] public DateTime? ActualStartDate { get; set; }
    [DataType(DataType.Date)][Display(Name = "نهاية مخططة")] public DateTime? PlannedEndDate { get; set; }
    [DataType(DataType.Date)][Display(Name = "نهاية فعلية")] public DateTime? ActualEndDate { get; set; }

    [Display(Name = "ملاحظات")]
    public string? Notes { get; set; }

    public List<SelectListItem> Definitions { get; set; } = new();
}

public class ActivityFormModel
{
    public Guid Id { get; set; }
    public Guid StageId { get; set; }

    [Required(ErrorMessage = "النشاط مطلوب")]
    [Display(Name = "النشاط")]
    public string Activity { get; set; } = string.Empty;

    [Required][DataType(DataType.Date)][Display(Name = "التاريخ")]
    public DateTime Date { get; set; } = ClientTime.Today;
}

public class ExpenseFormModel
{
    public Guid Id { get; set; }
    public Guid StageId { get; set; }

    [Required][DataType(DataType.Date)][Display(Name = "التاريخ")]
    public DateTime Date { get; set; } = ClientTime.Today;

    [Display(Name = "الوقت")]
    public TimeSpan Time { get; set; }

    [Range(0, 999999999999, ErrorMessage = "قيمة غير صالحة")]
    [Display(Name = "القيمة (ج.م)")]
    public decimal Value { get; set; }

    [Required(ErrorMessage = "اختر الخزنة")]
    [Display(Name = "الخزنة")]
    public Guid SafeId { get; set; }

    public List<SelectListItem> Safes { get; set; } = new();

    [Display(Name = "ملاحظات")]
    public string? Notes { get; set; }
}

// A manual project-level expense (added from the project المصاريف tab).
public class ProjectExpenseFormModel
{
    public Guid ProjectId { get; set; }

    [DataType(DataType.Date)][Display(Name = "التاريخ")]
    public DateTime Date { get; set; } = ClientTime.Today;

    [Range(0.01, 999999999999, ErrorMessage = "قيمة غير صالحة")]
    [Display(Name = "القيمة (ج.م)")]
    public decimal Value { get; set; }

    [Display(Name = "البيان / الوصف")]
    public string? Description { get; set; }

    [Display(Name = "الخزنة")]
    public Guid? SafeId { get; set; }

    public List<SelectListItem> Safes { get; set; } = new();
}

// One row in the project expenses list.
public class ProjectExpenseRow
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public long Serial { get; set; }   // expense voucher serial, e.g. 20260000001 — or the purchase invoice number
    public DateTime Date { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public RealState.Application.Enums.TxnSource Source { get; set; }
    public bool CanDelete { get; set; }

    /// <summary>Set when the row is a purchase invoice charged to the project (نقدي or آجل), not a cash movement.</summary>
    public Guid? PurchaseInvoiceId { get; set; }
    public RealState.Application.Enums.InvoicePaymentType? PaymentType { get; set; }
    public bool IsPurchaseInvoice => PurchaseInvoiceId.HasValue;

    /// <summary>Set when the row is the project's building purchase («عقد شراء العقار» of a «شراء و بيع» project).</summary>
    public bool IsEstatePurchase { get; set; }
}

// Start/end a stage on a chosen date (logged as a stage activity too).
public class StageStateModel
{
    public Guid StageId { get; set; }
    public bool IsEnd { get; set; }

    [Required][DataType(DataType.Date)][Display(Name = "التاريخ")]
    public DateTime Date { get; set; } = ClientTime.Today;
}

public class ProjectListItem
{
    public Guid Id { get; set; }
    /// <summary>«شراء و بيع» — such a project has units whatever its type.</summary>
    public bool IsBuySell { get; set; }
    public bool HasUnits => Type != ProjectType.Land || IsBuySell;
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public ProjectType Type { get; set; }
    /// <summary>Display name of the chosen project-type definition (falls back to the built-in label).</summary>
    public string TypeName { get; set; } = string.Empty;
    public string? Location { get; set; }
    public bool HasHero { get; set; }
    public DateTime? PlannedEndDate { get; set; }
    public DateTime? ActualEndDate { get; set; }
    public int UnitsTotal { get; set; }
    public int UnitsSold { get; set; }
    public int UnitsAvailable { get; set; }
    public int StagesCount { get; set; }
}

public class ProjectSummaryRow
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public ProjectType Type { get; set; }
    public string TypeName { get; set; } = string.Empty;
    public string? Location { get; set; }
    public int UnitsTotal { get; set; }
    public int UnitsSold { get; set; }
    public int StagesCount { get; set; }
    public decimal TotalExpenses { get; set; }
    public DateTime? PlannedEnd { get; set; }
    public DateTime? ActualEnd { get; set; }
}

public class ProjectsIndexVm
{
    public int TotalProjects { get; set; }
    public int Buildings { get; set; }
    public int Malls { get; set; }
    public int Lands { get; set; }
    public int BuySell { get; set; }
    public int TotalUnits { get; set; }
    public int SoldUnits { get; set; }
    public int AvailableUnits { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public List<ProjectListItem> Projects { get; set; } = new();
}

public class UnitDetailsVm
{
    public ProjectUnit Unit { get; set; } = default!;
    public string ProjectName { get; set; } = string.Empty;
    public string ProjectCode { get; set; } = string.Empty;
    public List<ProjectUnitAttachment> Attachments { get; set; } = new();
}

public class ProjectDetailsVm
{
    /// <summary>«الشركاء»: the partnership in force today (null = no permission; empty rows = none), and each partner's share of the net profit.</summary>
    public RealState.Application.Entities.PartnershipAgreement? Partnership { get; set; }
    public bool ShowPartners { get; set; }
    /// <summary>Net profit from the project-profits report; null when the user may not see that report.</summary>
    public decimal? PartnersNetProfit { get; set; }
    public Dictionary<Guid, string> PartnerNames { get; set; } = new();

    public Project Project { get; set; } = default!;
    /// <summary>Display name of the chosen project-type definition (falls back to the built-in label).</summary>
    public string TypeName { get; set; } = string.Empty;
    public List<ProjectUnit> Units { get; set; } = new();
    public List<ProjectAttachment> Attachments { get; set; } = new();
    public List<ProjectStage> Stages { get; set; } = new();
    public Dictionary<Guid, int> StageActivityCounts { get; set; } = new();
    /// <summary>Each stage's activities (oldest first) — loaded for the detailed project print only.</summary>
    public Dictionary<Guid, List<StageActivity>> StageActivities { get; set; } = new();

    public decimal TotalExpenses { get; set; }
    public DateTime? LastExpenseDate { get; set; }
    public List<ProjectExpenseRow> Expenses { get; set; } = new();
    public ProjectStage? CurrentStage { get; set; }
    /// <summary>Human notes about any stage delayed vs its planned start/end (drives the alert tooltip).</summary>
    public List<string> DelayedStageNotes { get; set; } = new();

    public int UnitsTotal => Units.Count;
    public int UnitsSold => Units.Count(u => u.Status == UnitStatus.Sold);
    public int UnitsAvailable => Units.Count(u => u.Status == UnitStatus.Available);
    public int UnitsNotReady => Units.Count(u => u.Status == UnitStatus.NotReady);
    /// <summary>Buildings and malls have units; a «شراء و بيع» project always does (its units are what it resells).</summary>
    public bool HasUnits => Project.Type is ProjectType.Building or ProjectType.Mall || Project.IsBuySell;
    public bool HasDelay => DelayedStageNotes.Count > 0;

    // ---- «شراء و بيع» (سمسرة): the building purchase (عقد شراء العقار) ----
    public bool IsBuySell => Project.IsBuySell;
    public RealEstatePurchase? Purchase { get; set; }
    public string? PurchaseSupplierName { get; set; }
    /// <summary>The agreed payment plan (due dates) — the supplier is paid from their account, like any purchase invoice.</summary>
    public List<RealEstatePurchaseInstallment> PurchaseSchedule { get; set; } = new();

    /// <summary>«عقود البيع» tab: this project's sale contracts, as on the contracts page (null without the tab permission).</summary>
    public RealState.Web.Areas.Sales.Models.SalesListVm? Contracts { get; set; }
}

/// <summary>«عقد شراء العقار» form: supplier, date, price, and the schedule (hand-entered مقدم / قسط + auto for the rest).</summary>
public class EstatePurchaseFormModel
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public string ProjectName { get; set; } = string.Empty;

    [Display(Name = "المورد (البائع)")]
    public Guid? SupplierId { get; set; }

    [DataType(DataType.Date)][Display(Name = "تاريخ الشراء")]
    public DateTime PurchaseDate { get; set; } = ClientTime.Today;

    [Required(ErrorMessage = "التفاصيل مطلوبة")]
    [StringLength(500, ErrorMessage = "التفاصيل أطول من 500 حرف")]
    [Display(Name = "التفاصيل")]
    public string? Description { get; set; }

    [Range(0.01, 999999999999, ErrorMessage = "أدخل سعرًا أكبر من صفر")]
    [Display(Name = "سعر الشراء الإجمالي (ج.م)")]
    public decimal TotalPrice { get; set; }

    // Hand-entered payments (parallel lists, like the sale contract form).
    public List<InstallmentType?> ManualTypes { get; set; } = new();
    public List<DateTime?> ManualDates { get; set; } = new();
    public List<decimal?> ManualAmounts { get; set; } = new();

    [Range(0, 600, ErrorMessage = "عدد الأقساط بين 0 و600")]
    [Display(Name = "عدد الأقساط")]
    public int InstallmentsCount { get; set; }

    [DataType(DataType.Date)][Display(Name = "تاريخ أول قسط")]
    public DateTime FirstInstallmentDate { get; set; } = ClientTime.Today.AddMonths(1);

    [Display(Name = "كل")]
    public InstallmentStep Step { get; set; } = InstallmentStep.Monthly;

    [Display(Name = "ملاحظات")]
    public string? Notes { get; set; }

    public List<SelectListItem> Suppliers { get; set; } = new();
}

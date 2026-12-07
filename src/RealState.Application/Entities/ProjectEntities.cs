using RealState.Application.Common;
using RealState.Application.Enums;

namespace RealState.Application.Entities;

/// <summary>A reusable stage name (master list, defined under Settings) that projects draw from.</summary>
public class StageDefinition : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A reusable project type (master list, defined under Settings) shown in the project creation form.
/// <see cref="BaseType"/> ties each definition to one of the built-in behavioural buckets (drives whether
/// projects of this type carry sellable units and the projects-dashboard breakdown).</summary>
public class ProjectTypeDefinition : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public ProjectType BaseType { get; set; } = ProjectType.Building;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A stage/phase of a project with planned vs actual dates and its own logs.</summary>
public class ProjectStage : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid ProjectId { get; set; }
    public Project? Project { get; set; }

    public string Name { get; set; } = string.Empty;

    public DateTime? PlannedStartDate { get; set; }
    public DateTime? ActualStartDate { get; set; }
    public DateTime? PlannedEndDate { get; set; }
    public DateTime? ActualEndDate { get; set; }

    public string? Notes { get; set; }

    public ICollection<StageActivity> Activities { get; set; } = new List<StageActivity>();
    public ICollection<StageExpense> Expenses { get; set; } = new List<StageExpense>();
}

/// <summary>A dated activity log entry under a stage.</summary>
public class StageActivity : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid StageId { get; set; }
    public ProjectStage? Stage { get; set; }

    public string Activity { get; set; } = string.Empty;
    public DateTime Date { get; set; }
}

/// <summary>An expense recorded under a stage.</summary>
public class StageExpense : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid StageId { get; set; }
    public ProjectStage? Stage { get; set; }

    public DateTime Date { get; set; }
    public TimeSpan Time { get; set; }
    public decimal Value { get; set; }
    public string? Notes { get; set; }
}

/// <summary>A sellable unit inside a Building/Mall project.</summary>
public class ProjectUnit : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid ProjectId { get; set; }
    public Project? Project { get; set; }

    public string Name { get; set; } = string.Empty;
    public string? Number { get; set; }
    public UnitStatus Status { get; set; } = UnitStatus.NotReady;

    /// <summary>Total area in square meters.</summary>
    public decimal AreaSqm { get; set; }
    /// <summary>Unit price — pre-fills the sale total when this unit is selected.</summary>
    public decimal Price { get; set; }
    /// <summary>Capitalized cost of the unit (real-estate inventory value) — relieved to COGS when sold.</summary>
    public decimal Cost { get; set; }
    public string? Description { get; set; }
    public string? Notes { get; set; }
}

/// <summary>A file attached to a project (image / doc / pdf / excel / text). Stored in the database.</summary>
public class ProjectAttachment : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid ProjectId { get; set; }
    public Project? Project { get; set; }

    public string FileName { get; set; } = string.Empty;
    public string? ContentType { get; set; }
    public long Size { get; set; }
    public byte[] Data { get; set; } = Array.Empty<byte>();
}

/// <summary>A file attached to a single project unit (image / doc / pdf / excel / text). Stored in the database.</summary>
public class ProjectUnitAttachment : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid UnitId { get; set; }
    public ProjectUnit? Unit { get; set; }

    public string FileName { get; set; } = string.Empty;
    public string? ContentType { get; set; }
    public long Size { get; set; }
    public byte[] Data { get; set; } = Array.Empty<byte>();
}

/// <summary>
/// «عقد شراء العقار» of a «شراء و بيع» project (<see cref="Project.IsBuySell"/>): the building bought from a supplier to resell
/// its units. One per project. Posted as Dr المشتريات (the project — a project expense, like a purchase invoice) / Cr the
/// supplier for the full price. <see cref="Installments"/> is the agreed payment plan (due dates); the supplier is paid from
/// their account (سند صرف on the supplier page), like any purchase invoice.
/// </summary>
public class RealEstatePurchase : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }

    public Guid ProjectId { get; set; }
    public Project? Project { get; set; }

    public Guid SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    public DateTime PurchaseDate { get; set; }
    /// <summary>التفاصيل — what was bought (e.g. «عمارة 5 أدوار — شارع …»). Mandatory.</summary>
    public string Description { get; set; } = string.Empty;
    public decimal TotalPrice { get; set; }

    /// <summary>«تلقائي للمتبقي» settings the schedule was generated from (kept to re-open the form).</summary>
    public int InstallmentsCount { get; set; }
    public InstallmentStep Step { get; set; }
    public DateTime? FirstInstallmentDate { get; set; }

    public string? Notes { get; set; }

    public ICollection<RealEstatePurchaseInstallment> Installments { get; set; } = new List<RealEstatePurchaseInstallment>();
}

/// <summary>One scheduled payment (مقدم / قسط) of a <see cref="RealEstatePurchase"/>'s payment plan.</summary>
public class RealEstatePurchaseInstallment : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }

    public Guid PurchaseId { get; set; }
    public RealEstatePurchase? Purchase { get; set; }

    /// <summary>Sequence within its <see cref="Type"/> (مقدم 1..m, قسط 1..n).</summary>
    public int Number { get; set; }
    public InstallmentType Type { get; set; }
    /// <summary>Generated from «تلقائي للمتبقي» rather than entered by hand.</summary>
    public bool IsAuto { get; set; }
    public DateTime DueDate { get; set; }
    public decimal Amount { get; set; }
}

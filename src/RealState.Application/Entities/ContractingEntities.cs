using System.ComponentModel.DataAnnotations.Schema;
using RealState.Application.Common;
using RealState.Application.Enums;

namespace RealState.Application.Entities;

/// <summary>A contractor (مقاول) the company assigns work orders to. Same shape as a supplier, in its own table.</summary>
public class Contractor : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Notes { get; set; }

    /// <summary>The contractor's trade (تصنيف المقاول) — required on the form; existing contractors were put on «مقاول عام».</summary>
    public Guid? ClassificationId { get; set; }
    public ContractorClassification? Classification { get; set; }
}

/// <summary>A contractor trade / classification (تصنيف المقاول): نجار مسلح، نقاشة، مقاول عام …</summary>
public class ContractorClassification : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>Default name seeded for every company.</summary>
    public const string GeneralName = "مقاول عام";
}

/// <summary>
/// A work order (أمر شغل) assigned to a contractor and charged to a project. Holds one or more rows
/// (<see cref="WorkOrderItem"/>); the order's totals are the sums of its rows.
/// Callers must load <see cref="Items"/> (Include) before reading the totals.
/// </summary>
public class WorkOrder : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }

    /// <summary>Year-prefixed serial per tenant, shown as WO-202600001.</summary>
    public int Number { get; set; }
    public DateTime OrderDate { get; set; }

    public Guid ContractorId { get; set; }
    public Contractor? Contractor { get; set; }

    /// <summary>Mandatory project the work order is charged to.</summary>
    public Guid ProjectId { get; set; }
    public Project? Project { get; set; }

    public string? Notes { get; set; }

    public List<WorkOrderItem> Items { get; set; } = new();

    /// <summary>الإجمالي = مجموع إجمالي البنود.</summary>
    [NotMapped] public decimal Total => Items.Sum(i => i.Total);
    /// <summary>المستحق = مجموع (الإجمالي × نسبة التنفيذ).</summary>
    [NotMapped] public decimal Due => Items.Sum(i => i.Due);
    [NotMapped] public decimal Deductions => Items.Sum(i => i.Deductions);
    /// <summary>الإجمالي الفعلي = مجموع الإجمالي الفعلي للبنود.</summary>
    [NotMapped] public decimal ActualTotal => Items.Sum(i => i.ActualTotal);
    /// <summary>All row descriptions joined — for list search / one-line labels.</summary>
    [NotMapped] public string Summary => string.Join(" · ", Items.OrderBy(i => i.SortOrder).Select(i => i.Description));
}

/// <summary>
/// One row of a work order: البيان, الإجمالي and the progress fields (execution %, uplift %, deductions).
/// المستحق = الإجمالي × نسبة التنفيذ. الإجمالي الفعلي = المستحق × (1 − نسبة التعلية) − الخصومات.
/// </summary>
public class WorkOrderItem : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid WorkOrderId { get; set; }
    public WorkOrder? Order { get; set; }

    public int SortOrder { get; set; }
    public string Description { get; set; } = string.Empty;   // البيان
    public decimal Total { get; set; }                        // الإجمالي

    public decimal ExecutionPercent { get; set; }   // نسبة التنفيذ (0–100)
    public decimal UpliftPercent { get; set; }       // نسبة التعلية (0–100)
    public decimal Deductions { get; set; }          // الخصومات

    [NotMapped] public decimal Due => Total * (ExecutionPercent / 100m);
    [NotMapped] public decimal ActualTotal => Due * (1m - UpliftPercent / 100m) - Deductions;
}

/// <summary>An audit entry recording one change to a work order row's progress field (value + when).</summary>
public class WorkOrderLog : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid WorkOrderId { get; set; }
    public WorkOrder? Order { get; set; }

    /// <summary>The row's البيان at the time of the change (a snapshot — rows can be renamed or removed later).</summary>
    public string? ItemDescription { get; set; }

    public WorkOrderField Field { get; set; }
    public decimal Value { get; set; }
    public DateTime At { get; set; }
    public string? ByName { get; set; }
}

/// <summary>A payment made to a contractor against a work order — a safe Expense movement.</summary>
public class WorkOrderPayment : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid ContractorId { get; set; }
    public Contractor? Contractor { get; set; }

    public Guid? WorkOrderId { get; set; }
    public WorkOrder? Order { get; set; }

    public decimal Amount { get; set; }
    public DateTime PaidDate { get; set; }
    public Guid SafeId { get; set; }

    /// <summary>Pay-receipt number — equal to the linked Expense transaction's serial.</summary>
    public long ReceiptNo { get; set; }
    public string? Description { get; set; }
}

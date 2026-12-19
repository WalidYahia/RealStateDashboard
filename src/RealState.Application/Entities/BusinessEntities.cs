using RealState.Application.Common;
using RealState.Application.Enums;

namespace RealState.Application.Entities;

/// <summary>A real-estate project (building, mall or land).</summary>
public class Project : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;

    /// <summary>Sequential human code, e.g. "0001".</summary>
    public string Code { get; set; } = string.Empty;

    public string? Location { get; set; }         // free text, not a map

    /// <summary>Behavioural bucket (عمارة/مول/أرض) — drives units + dashboard. Kept in sync with the
    /// chosen <see cref="ProjectTypeId"/> definition's BaseType.</summary>
    public ProjectType Type { get; set; }
    /// <summary>The settings-defined project type chosen on the form (source of the display name).</summary>
    public Guid? ProjectTypeId { get; set; }
    public ProjectTypeDefinition? ProjectTypeRef { get; set; }

    public string? Notes { get; set; }

    /// <summary>
    /// «شراء و بيع» (سمسرة): the property is bought from a supplier (with a payment plan) to resell its units. Works with any
    /// <see cref="Type"/>; the project gets units and a building purchase (<see cref="RealEstatePurchase"/>) — a supplier
    /// obligation charged to the project as an expense, like a purchase invoice. Units work as in any project.
    /// </summary>
    public bool IsBuySell { get; set; }

    public DateTime? PlannedStartDate { get; set; }
    public DateTime? ActualStartDate { get; set; }
    public DateTime? PlannedEndDate { get; set; }
    public DateTime? ActualEndDate { get; set; }

    /// <summary>Main hero image bytes.</summary>
    public byte[]? HeroImageData { get; set; }
    public string? HeroImageContentType { get; set; }

    // Retained aggregates used by the executive dashboard (progress/target); not edited directly here.
    public int TotalUnits { get; set; }
    public int SoldUnits { get; set; }
    public decimal TargetAmount { get; set; }
    public decimal AchievedAmount { get; set; }
    public decimal ProgressPercent { get; set; }
    public Guid? SectionId { get; set; }

    public ICollection<ProjectStage> Stages { get; set; } = new List<ProjectStage>();
    public ICollection<ProjectUnit> Units { get; set; } = new List<ProjectUnit>();
    public ICollection<ProjectAttachment> Attachments { get; set; } = new List<ProjectAttachment>();
}

public class Customer : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public CustomerSource Source { get; set; }
    public string? Notes { get; set; }

    /// <summary>Channel a lead came through (drives which kind of value <see cref="Source"/>/<see cref="SourceCampaignId"/> holds).</summary>
    public LeadChannel? Channel { get; set; }
    /// <summary>The marketing campaign this lead came from (set only when Channel = Campaign).</summary>
    public Guid? SourceCampaignId { get; set; }

    /// <summary>True while this record is still a lead (potential customer). Cleared on conversion.</summary>
    public bool IsLead { get; set; }

    /// <summary>The tenant's built-in «عميل نقدي» (walk-in cash customer) — seeded per tenant, can't be deleted.</summary>
    public bool IsDefaultCash { get; set; }

    /// <summary>
    /// «عميل ومورد»: the supplier record of the same party — set when the customer is also a supplier. The party keeps one
    /// customer and one supplier record (sales invoices / contracts on the first, purchase invoices on the second, each with
    /// its own ledger account) and the two are shown together: one merged statement and a net balance in the reports.
    /// </summary>
    public Guid? SupplierId { get; set; }
    /// <summary>Optional lead interest (مهتم / غير مهتم).</summary>
    public LeadInterest? Interest { get; set; }

    /// <summary>Assigned salesperson (an Employee of type Salesperson). Required in the UI.</summary>
    public Guid? SalesPersonId { get; set; }
    public Employee? SalesPerson { get; set; }

    public Guid? CityId { get; set; }
    public Guid? CountryId { get; set; }
}

/// <summary>A potential customer captured from a marketing source.</summary>
public class Lead : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Source { get; set; }
    public LeadStatus Status { get; set; } = LeadStatus.New;
    public decimal EstimatedValue { get; set; }
    public Guid? AssignedToUserId { get; set; }
}

public class SalesInvoice : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public Guid? ProjectId { get; set; }
    public Project? Project { get; set; }
    public decimal Amount { get; set; }
    public decimal PaidAmount { get; set; }
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Draft;
    public DateTime InvoiceDate { get; set; }
    public Guid? SalespersonId { get; set; }
    public bool IsReservation { get; set; }
}

public class Income : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public DateTime Date { get; set; }
    public string? Category { get; set; }
}

public class Expense : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public DateTime Date { get; set; }
    public string? Category { get; set; }
}

public class TaskItem : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public Guid? AssignedToUserId { get; set; }
    public DateTime? DueDate { get; set; }
    public TaskState State { get; set; } = TaskState.Pending;
    public DateTime? CompletedAt { get; set; }
}

public class Notification : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Message { get; set; }
    public NotificationLevel Level { get; set; } = NotificationLevel.Info;
    public bool IsRead { get; set; }
    public DateTime Timestamp { get; set; }
    public Guid? UserId { get; set; }
    /// <summary>What it is about, for the mobile app to route a tap (e.g. <c>task.assigned</c>) — see <see cref="NotificationKinds"/>.</summary>
    public string? Kind { get; set; }
    /// <summary>The record it is about (e.g. the task's Id).</summary>
    public Guid? RefId { get; set; }
}

/// <summary>Values of <see cref="Notification.Kind"/> (also sent as <c>type</c> in the push payload).</summary>
public static class NotificationKinds
{
    public const string TaskAssigned = "task.assigned";
    public const string TaskStatusChanged = "task.status_changed";
    public const string TaskLogAdded = "task.log_added";
    public const string TaskUpdated = "task.updated";

    // Employee requests (إجازة / إذن / مأمورية) — the push payload also carries requestKind = vacation | leave | mission.
    public const string HrRequestCreated = "hr_request.created";          // → the approvers
    public const string HrRequestUpdated = "hr_request.updated";          // → the approvers (back to «مقدَّم»)
    public const string HrRequestDeleted = "hr_request.deleted";          // → the approvers / the employee
    public const string HrRequestStatusChanged = "hr_request.status_changed"; // accepted / refused → the employee
}

/// <summary>
/// One signed-in mobile device (جلسة تطبيق الموبايل): holds the hashed refresh token of the login and the device's
/// push (FCM) token. Logout / an admin revoke sets <see cref="RevokedAt"/>; push goes to every live session of a user.
/// </summary>
public class MobileSession : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    /// <summary>A stable id the app generates once per install.</summary>
    public string DeviceId { get; set; } = string.Empty;
    public MobilePlatform Platform { get; set; }
    public string? DeviceName { get; set; }
    public string? AppVersion { get; set; }
    /// <summary>Firebase Cloud Messaging registration token (null until the app sends one / after FCM rejects it).</summary>
    public string? PushToken { get; set; }
    /// <summary>SHA-256 (hex) of the current refresh token — rotated on every refresh.</summary>
    public string RefreshTokenHash { get; set; } = string.Empty;
    public DateTime RefreshExpiresAt { get; set; }
    public DateTime LastSeenAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

/// <summary>A stored file linked to any business entity (contract, invoice, image, PDF).</summary>
public class Attachment : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string? ContentType { get; set; }
    public string StoragePath { get; set; } = string.Empty;
    public long Size { get; set; }
    public string? EntityType { get; set; }
    public Guid? EntityId { get; set; }
}

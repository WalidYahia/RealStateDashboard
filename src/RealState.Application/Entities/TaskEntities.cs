using RealState.Application.Common;
using RealState.Application.Enums;

namespace RealState.Application.Entities;

/// <summary>
/// A work task assigned to an employee. Numbered T-1, T-2, … per tenant. Carries a time-log
/// (auto-appended on every status change) and file attachments.
/// </summary>
public class WorkTask : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }

    /// <summary>Serial within the tenant, shown as T-{Number}.</summary>
    public int Number { get; set; }

    /// <summary>Date the task was assigned.</summary>
    public DateTime AssignedOn { get; set; } = DateTime.Today;

    /// <summary>Department of the assignee (drives the employee picker).</summary>
    public Guid? DepartmentId { get; set; }
    public Department? Department { get; set; }

    /// <summary>Employee the task is assigned to.</summary>
    public Guid AssigneeEmployeeId { get; set; }
    public Employee? Assignee { get; set; }

    /// <summary>User who created/assigned the task (null for the static host). Name is denormalized for display.</summary>
    public Guid? AssignedByUserId { get; set; }
    public string AssignedByName { get; set; } = string.Empty;

    /// <summary>When work should start.</summary>
    public DateTime? StartAt { get; set; }
    /// <summary>Due date.</summary>
    public DateTime? DueAt { get; set; }

    public string Description { get; set; } = string.Empty;
    public TaskSeverity Severity { get; set; } = TaskSeverity.Normal;
    /// <summary>The status's kind (not started / in progress / finished), kept in step with <see cref="StatusId"/>:
    /// open-task counts, overdue and alerts go by it.</summary>
    public WorkTaskStatus Status { get; set; } = WorkTaskStatus.Todo;

    /// <summary>The task's status, one of the tenant's statuses («إعدادات المهام»).</summary>
    public Guid? StatusId { get; set; }
    public WorkTaskStatusDef? StatusRef { get; set; }

    public ICollection<WorkTaskLog> Logs { get; set; } = new List<WorkTaskLog>();
    public ICollection<WorkTaskAttachment> Attachments { get; set; } = new List<WorkTaskAttachment>();
}

/// <summary>A task status the tenant defines in «إعدادات المهام» (name, color, order). <see cref="Kind"/> says what it
/// means for the task: not started, in progress, or finished (a finished task is no longer open or overdue).</summary>
public class WorkTaskStatusDef : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>Badge color (#rrggbb).</summary>
    public string Color { get; set; } = "#64748b";
    public WorkTaskStatus Kind { get; set; } = WorkTaskStatus.Todo;
    public int SortOrder { get; set; }
    /// <summary>New tasks start in this status (one per tenant).</summary>
    public bool IsDefault { get; set; }
    /// <summary>Inactive statuses can't be chosen any more; tasks already in them keep them.</summary>
    public bool IsActive { get; set; } = true;
}

/// <summary>A single time-log entry on a task (status change or a manual note).</summary>
public class WorkTaskLog : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid WorkTaskId { get; set; }
    public WorkTask? Task { get; set; }

    public DateTime At { get; set; } = DateTime.Now;
    public string Text { get; set; } = string.Empty;

    /// <summary>Name of the person who added the log (auto-set from the current user).</summary>
    public string ByName { get; set; } = string.Empty;
    public Guid? ByUserId { get; set; }

    /// <summary>A voice log: the recording's length in seconds (null = a text-only log). The audio is in <see cref="WorkTaskLogVoice"/>.</summary>
    public int? VoiceSeconds { get; set; }
}

/// <summary>The recording of a voice log (kept apart so listing logs doesn't load the audio).</summary>
public class WorkTaskLogVoice : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid LogId { get; set; }
    public Guid WorkTaskId { get; set; }
    public string ContentType { get; set; } = "audio/webm";
    public byte[] Data { get; set; } = Array.Empty<byte>();
}

/// <summary>A file attached to a task (stored in the database).</summary>
public class WorkTaskAttachment : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid WorkTaskId { get; set; }
    public WorkTask? Task { get; set; }

    public string FileName { get; set; } = string.Empty;
    public string? ContentType { get; set; }
    public long Size { get; set; }
    public byte[] Data { get; set; } = Array.Empty<byte>();
}

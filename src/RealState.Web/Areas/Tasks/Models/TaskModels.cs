using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;
using RealState.Application.Enums;

namespace RealState.Web.Areas.Tasks.Models;

/// <summary>An employee option carrying its department, so the picker can cascade from the department.</summary>
public record EmpOption(Guid Id, string Name, Guid? DepartmentId);

public class TaskFormModel
{
    public Guid Id { get; set; }

    [DataType(DataType.Date)][Display(Name = "تاريخ الإسناد")]
    public DateTime AssignedOn { get; set; } = ClientTime.Today;

    [Required(ErrorMessage = "الموظف مطلوب")][Display(Name = "الموظف (المُكلَّف)")]
    public Guid? AssigneeEmployeeId { get; set; }

    [DataType(DataType.Date)][Display(Name = "تاريخ الاستحقاق")]
    public DateTime? DueAt { get; set; }

    [Required(ErrorMessage = "وصف المهمة مطلوب")][Display(Name = "وصف المهمة")]
    public string Description { get; set; } = string.Empty;

    [Display(Name = "الأهمية")]
    public TaskSeverity Severity { get; set; } = TaskSeverity.Normal;

    public List<EmpOption> Employees { get; set; } = new();
}

public class TaskRow
{
    public Guid Id { get; set; }
    public int Number { get; set; }
    public DateTime AssignedOn { get; set; }
    public string AssignedBy { get; set; } = "—";
    public string Assignee { get; set; } = "—";
    public string Department { get; set; } = "—";
    public DateTime? DueAt { get; set; }
    public string Description { get; set; } = string.Empty;
    public TaskSeverity Severity { get; set; }
    public WorkTaskStatus Status { get; set; }
    public string StatusName { get; set; } = string.Empty;
    public string StatusColor { get; set; } = string.Empty;
    public bool HasAttachments { get; set; }
}

public class TaskListVm
{
    public List<TaskRow> Rows { get; set; } = new();
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public Guid? AssigneeId { get; set; }
    public string? AssignedBy { get; set; }
    public Guid? DepartmentId { get; set; }
    public List<Guid> Status { get; set; } = new();   // status ids, multi-choice; empty = any
    public List<SelectListItem> StatusOptions { get; set; } = new();
    public List<TaskSeverity> Severity { get; set; } = new();   // multi-choice; empty = any

    public List<SelectListItem> Employees { get; set; } = new();
    public List<SelectListItem> Departments { get; set; } = new();
    public List<SelectListItem> Assigners { get; set; } = new();
}

public class MyTasksVm
{
    public List<TaskRow> Assigned { get; set; } = new();     // assigned to me
    public List<TaskRow> Delegated { get; set; } = new();    // assigned by me
    public List<TaskRow> SelfAssigned { get; set; } = new(); // assigned by me, to me

    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? AssignedBy { get; set; }   // tab 1 filter: who assigned to me (by name)
    public Guid? AssignedToId { get; set; }   // tab 2 filter: who I assigned to
    public List<Guid> Status { get; set; } = new();   // status ids, multi-choice; empty = any
    public List<SelectListItem> StatusOptions { get; set; } = new();
    public List<TaskSeverity> Severity { get; set; } = new();   // multi-choice; empty = any

    public List<SelectListItem> Assigners { get; set; } = new();
    public List<SelectListItem> Assignees { get; set; } = new();
    public string ActiveTab { get; set; } = "assigned";
}

// ---- Print ----
public record TaskLogLine(DateTime At, string Text, string ByName);

public class TaskPrintRow
{
    public int Number { get; set; }
    public DateTime AssignedOn { get; set; }
    public string AssignedBy { get; set; } = "—";
    public string Assignee { get; set; } = "—";
    public string Department { get; set; } = "—";
    public DateTime? StartAt { get; set; }
    public DateTime? DueAt { get; set; }
    public string Description { get; set; } = string.Empty;
    public TaskSeverity Severity { get; set; }
    public WorkTaskStatus Status { get; set; }
    public string StatusName { get; set; } = string.Empty;
    public List<TaskLogLine> Logs { get; set; } = new();
}

public class TaskPrintVm
{
    public List<TaskPrintRow> Rows { get; set; } = new();
    public bool WithLog { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
}

public class LogFormModel
{
    public Guid TaskId { get; set; }
    /// <summary>Required unless a voice note is recorded.</summary>
    [Display(Name = "البيان")]
    public string? Text { get; set; }
    /// <summary>The voice note's length (the recording itself is posted as the «voice» file).</summary>
    public int? VoiceSeconds { get; set; }
}

/// <summary>«إضافة مرفقات» popup: files for the task + the statement saved as the log entry.</summary>
public class AttachFormModel
{
    public Guid TaskId { get; set; }
    [Required(ErrorMessage = "البيان مطلوب")][Display(Name = "البيان")]
    public string Text { get; set; } = string.Empty;
}

public class StatusFormModel
{
    public Guid TaskId { get; set; }
    [Display(Name = "الحالة")] public Guid? StatusId { get; set; }
    public List<SelectListItem> Options { get; set; } = new();
    [Display(Name = "ملاحظة (اختياري)")] public string? Note { get; set; }
}

/// <summary>«إعدادات المهام»: add / edit a task status.</summary>
public class TaskStatusFormModel
{
    public Guid Id { get; set; }

    [Required(ErrorMessage = "اسم الحالة مطلوب")][StringLength(100)][Display(Name = "اسم الحالة")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "اللون مطلوب")]
    [RegularExpression("^#[0-9a-fA-F]{6}$", ErrorMessage = "اختر لونًا.")]
    [Display(Name = "اللون")]
    public string Color { get; set; } = "#2563eb";

    [Display(Name = "نوع الحالة")]
    public WorkTaskStatus Kind { get; set; } = WorkTaskStatus.InProgress;

    [Display(Name = "الترتيب")]
    public int SortOrder { get; set; }

    [Display(Name = "الحالة الافتراضية للمهام الجديدة")]
    public bool IsDefault { get; set; }

    [Display(Name = "مفعّلة")]
    public bool IsActive { get; set; } = true;
}

public record TaskStatusRow(RealState.Application.Entities.WorkTaskStatusDef Status, int TaskCount);

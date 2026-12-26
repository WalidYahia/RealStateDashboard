using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Tasks;

namespace RealState.Web.Api.Mobile;

public sealed record TaskPersonDto(Guid EmployeeId, string Name, string? Department);
public sealed record TaskByDto(Guid? UserId, string Name);
/// <summary>A log entry; a voice log has VoiceSeconds (its audio: GET /api/mobile/tasks/logs/{Id}/voice).</summary>
public sealed record TaskLogDto(DateTimeOffset At, string Text, string ByName, Guid? Id = null, int? VoiceSeconds = null, string? VoiceType = null);
public sealed record TaskAttachmentDto(Guid Id, string FileName, string? ContentType, long Size);
public sealed record TaskDto(
    Guid Id, string Number, DateOnly AssignedOn, DateOnly? DueAt, DateTimeOffset? StartAt, string Description,
    string Severity, string Status, TaskPersonDto? Assignee, TaskByDto AssignedBy, bool HasAttachments,
    bool CanAct, bool CanEdit, bool CanDelete,
    IReadOnlyList<TaskLogDto>? Logs = null, IReadOnlyList<TaskAttachmentDto>? Attachments = null,
    Guid? StatusId = null, string? StatusName = null, string? StatusColor = null);
/// <summary>A tenant-defined task status («إعدادات المهام»). Kind: todo | inProgress | completed.</summary>
public sealed record TaskStatusDto(Guid Id, string Name, string Color, string Kind, bool IsDefault, bool IsActive, int SortOrder);
public sealed record TaskPage(IReadOnlyList<TaskDto> Items, int Page, int PageSize, int Total);
public sealed record AssigneeDto(Guid Id, string Name, string? Department);

public sealed class TaskInputRequest
{
    [Required] public Guid? AssigneeEmployeeId { get; set; }
    [Required] public DateTime? AssignedOn { get; set; }
    public DateTime? DueAt { get; set; }
    [Required, StringLength(4000)] public string Description { get; set; } = string.Empty;
    /// <summary>"normal" | "urgent".</summary>
    public string? Severity { get; set; }
}

public sealed class TaskStatusRequest
{
    /// <summary>The new status (GET /api/mobile/tasks/statuses).</summary>
    public Guid? StatusId { get; set; }
    /// <summary>Older apps: "todo" | "inProgress" | "completed" — the first status of that kind.</summary>
    public string? Status { get; set; }
    [StringLength(2000)] public string? Note { get; set; }
}

public sealed class TaskLogRequest
{
    [Required, StringLength(2000)] public string Text { get; set; } = string.Empty;
}

/// <summary>
/// Tasks for the mobile app (§9.1). Same rules as the web Tasks pages: everyone sees the tasks they're the assignee or
/// the assigner of (Tasks.ViewAll: every task), the assignee / assigner / Tasks.Edit may change the status and add
/// notes and files, and create / edit / delete need Tasks.Create / Tasks.Edit / Tasks.Delete.
/// </summary>
[Route("api/mobile/tasks")]
public sealed class MobileTasksController : MobileApiController
{
    private const long MaxFileBytes = 15 * 1024 * 1024;

    private readonly IApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly TaskNotifications _notify;

    public MobileTasksController(IApplicationDbContext db, ICurrentUserService currentUser, TaskNotifications notify)
    {
        _db = db;
        _currentUser = currentUser;
        _notify = notify;
    }

    private Guid? Me => _currentUser.UserId;
    private string MyName => User.FindFirst("full_name")?.Value ?? User.Identity?.Name ?? "—";
    private bool CanViewAll => Has(PermissionNames.TasksViewAll);
    private bool CanCreate => Has(PermissionNames.TasksCreate);
    private bool CanEdit => Has(PermissionNames.TasksEdit);
    private bool CanDelete => Has(PermissionNames.TasksDelete);

    private Task<List<Guid>> MyEmployeeIdsAsync(CancellationToken ct) =>
        Me is Guid uid ? _db.Employees.Where(e => e.UserId == uid).Select(e => e.Id).ToListAsync(ct) : Task.FromResult(new List<Guid>());

    /// <summary>GET /api/mobile/tasks/statuses — the tenant's task statuses, in order (inactive ones too: tasks may
    /// still be in them, but they can't be chosen).</summary>
    [HttpGet("statuses")]
    public async Task<IActionResult> Statuses(CancellationToken ct) =>
        Ok((await TaskStatuses.AllAsync(_db, ct)).Select(s =>
            new TaskStatusDto(s.Id, s.Name, s.Color, TaskNotifications.StatusCode(s.Kind), s.IsDefault, s.IsActive, s.SortOrder)).ToList());

    /// <summary>GET /api/mobile/tasks?tab=assigned|delegated|self|all&amp;status=todo,inProgress|{statusId},…&amp;severity=urgent&amp;from&amp;to&amp;page&amp;pageSize</summary>
    [HttpGet]
    public async Task<IActionResult> List(string? tab, string? status, string? severity, DateTime? from, DateTime? to,
        int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var myEmp = await MyEmployeeIdsAsync(ct);
        var uid = Me;

        var q = _db.WorkTasks.AsNoTracking().AsQueryable();
        switch (tab ?? "assigned")
        {
            case "assigned": q = q.Where(t => myEmp.Contains(t.AssigneeEmployeeId) && t.AssignedByUserId != uid); break;
            case "delegated": q = q.Where(t => t.AssignedByUserId == uid && !myEmp.Contains(t.AssigneeEmployeeId)); break;
            case "self": q = q.Where(t => t.AssignedByUserId == uid && myEmp.Contains(t.AssigneeEmployeeId)); break;
            case "all":
                if (!CanViewAll) return Error(403, "forbidden", "ليست لديك صلاحية عرض كل المهام.");
                break;
            default: return Error(400, "invalid_tab", "tab must be assigned, delegated, self or all.");
        }

        // status = kinds (todo / inProgress / completed) and / or status ids. None = open tasks (every status that
        // isn't a finished one), like the web «مهامي».
        var kinds = new List<WorkTaskStatus>();
        var statusIds = new List<Guid>();
        foreach (var part in (status ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Guid.TryParse(part, out var sid)) statusIds.Add(sid);
            else if (ParseStatus(part) is WorkTaskStatus k) kinds.Add(k);
            else return Error(400, "invalid_status", "Unknown status.");
        }
        if (kinds.Count == 0 && statusIds.Count == 0) q = q.Where(t => t.Status != WorkTaskStatus.Completed);
        else q = q.Where(t => kinds.Contains(t.Status) || (t.StatusId != null && statusIds.Contains(t.StatusId.Value)));
        var severities = ParseList(severity, ParseSeverity);
        if (severities is null) return Error(400, "invalid_severity", "Unknown severity.");
        if (severities.Count > 0) q = q.Where(t => severities.Contains(t.Severity));
        if (from.HasValue) q = q.Where(t => t.AssignedOn >= from.Value.Date);
        if (to.HasValue) q = q.Where(t => t.AssignedOn < to.Value.Date.AddDays(1));

        var total = await q.CountAsync(ct);
        var tasks = await q.OrderByDescending(t => t.Number).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var items = await ToDtosAsync(tasks, myEmp, ct);
        return Ok(new TaskPage(items, page, pageSize, total));
    }

    /// <summary>GET /api/mobile/tasks/{id} — with logs (newest first) and attachments.</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var myEmp = await MyEmployeeIdsAsync(ct);
        var t = await _db.WorkTasks.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null || !CanSee(t, myEmp)) return NotFoundError();
        var dto = (await ToDtosAsync(new() { t }, myEmp, ct))[0];
        var logs = await _db.WorkTaskLogs.AsNoTracking().Where(l => l.WorkTaskId == id).OrderByDescending(l => l.At)
            .Select(l => new { l.Id, l.At, l.Text, l.ByName, l.VoiceSeconds }).ToListAsync(ct);
        var voiceTypes = await _db.WorkTaskLogVoices.AsNoTracking().Where(v => v.WorkTaskId == id)
            .Select(v => new { v.LogId, v.ContentType }).ToDictionaryAsync(v => v.LogId, v => v.ContentType, ct);
        var files = await _db.WorkTaskAttachments.AsNoTracking().Where(a => a.WorkTaskId == id).OrderBy(a => a.FileName)
            .Select(a => new TaskAttachmentDto(a.Id, a.FileName, a.ContentType, a.Size)).ToListAsync(ct);
        return Ok(dto with { Logs = logs.Select(l => new TaskLogDto(At(l.At), l.Text, l.ByName, l.Id, l.VoiceSeconds, voiceTypes.GetValueOrDefault(l.Id))).ToList(), Attachments = files });
    }

    /// <summary>POST /api/mobile/tasks — create / assign (Tasks.Create). Pushes to the assignee.</summary>
    [HttpPost]
    public async Task<IActionResult> Create(TaskInputRequest req, CancellationToken ct)
    {
        if (!CanCreate) return Error(403, "forbidden", "ليست لديك صلاحية إسناد المهام.");
        var (error, severity, deptId) = await ValidateAsync(req, ct);
        if (error is not null) return error;

        var assignedOn = req.AssignedOn!.Value.Date;
        long lo = YearSerial.Base(assignedOn.Year, 4), hi = YearSerial.End(assignedOn.Year, 4);
        var number = (int)YearSerial.Next(
            await _db.WorkTasks.Where(x => x.Number > lo && x.Number < hi).MaxAsync(x => (int?)x.Number, ct), assignedOn.Year, 4);
        var startStatus = TaskStatuses.DefaultOf(await TaskStatuses.AllAsync(_db, ct));
        var t = new WorkTask
        {
            StatusId = startStatus.Id,
            Number = number, AssignedOn = assignedOn, DepartmentId = deptId,
            AssigneeEmployeeId = req.AssigneeEmployeeId!.Value, DueAt = req.DueAt?.Date,
            Description = req.Description.Trim(), Severity = severity, Status = startStatus.Kind,
            AssignedByUserId = Me, AssignedByName = MyName
        };
        _db.WorkTasks.Add(t);
        AddLog(t.Id, "تم إنشاء المهمة.");
        await _db.SaveChangesAsync(ct);
        await _notify.AssignedAsync(t, MyName, ct);
        var myEmp = await MyEmployeeIdsAsync(ct);
        return StatusCode(201, (await ToDtosAsync(new() { t }, myEmp, ct))[0]);
    }

    /// <summary>PUT /api/mobile/tasks/{id} — edit (Tasks.Edit). Re-assigning pushes to the new assignee.</summary>
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, TaskInputRequest req, CancellationToken ct)
    {
        if (!CanEdit) return Error(403, "forbidden", "ليست لديك صلاحية تعديل المهام.");
        var t = await _db.WorkTasks.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return NotFoundError();
        var (error, severity, deptId) = await ValidateAsync(req, ct);
        if (error is not null) return error;

        var previousAssignee = t.AssigneeEmployeeId;
        t.AssignedOn = req.AssignedOn!.Value.Date;
        t.DepartmentId = deptId;
        t.AssigneeEmployeeId = req.AssigneeEmployeeId!.Value;
        t.DueAt = req.DueAt?.Date;
        t.Description = req.Description.Trim();
        t.Severity = severity;
        await _db.SaveChangesAsync(ct);
        await _notify.UpdatedAsync(t, previousAssignee, MyName, ct);
        var myEmp = await MyEmployeeIdsAsync(ct);
        return Ok((await ToDtosAsync(new() { t }, myEmp, ct))[0]);
    }

    /// <summary>DELETE /api/mobile/tasks/{id} (Tasks.Delete).</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        if (!CanDelete) return Error(403, "forbidden", "ليست لديك صلاحية حذف المهام.");
        var t = await _db.WorkTasks.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return NotFoundError();
        foreach (var l in await _db.WorkTaskLogs.Where(x => x.WorkTaskId == id).ToListAsync(ct)) _db.WorkTaskLogs.Remove(l);
        foreach (var v in await _db.WorkTaskLogVoices.Where(x => x.WorkTaskId == id).ToListAsync(ct)) _db.WorkTaskLogVoices.Remove(v);
        foreach (var a in await _db.WorkTaskAttachments.Where(x => x.WorkTaskId == id).ToListAsync(ct)) _db.WorkTaskAttachments.Remove(a);
        _db.WorkTasks.Remove(t);
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>POST /api/mobile/tasks/{id}/status — adds a log entry and pushes to the creator and the assignee.</summary>
    [HttpPost("{id:guid}/status")]
    public async Task<IActionResult> SetStatus(Guid id, TaskStatusRequest req, CancellationToken ct)
    {
        var all = await TaskStatuses.AllAsync(_db, ct);
        var next = req.StatusId is Guid sid ? all.FirstOrDefault(s => s.Id == sid)
            : ParseStatus(req.Status) is WorkTaskStatus kind ? TaskStatuses.FirstOfKind(all, kind) : null;
        if (next is null) return Error(400, "invalid_status", "Unknown status.");
        var (t, error) = await LoadForActAsync(id, ct);
        if (error is not null) return error;
        if (!next.IsActive && next.Id != t!.StatusId) return Error(400, "inactive_status", "هذه الحالة متوقفة.");
        if (t!.StatusId != next.Id)
        {
            var oldKind = t.Status;
            var oldName = TaskStatuses.NameOf(t.StatusId, t.Status, all.ToDictionary(s => s.Id));
            t.StatusId = next.Id;
            t.Status = next.Kind;
            var text = $"تغيير الحالة من «{oldName}» إلى «{next.Name}»";
            if (!string.IsNullOrWhiteSpace(req.Note)) text += $" — {req.Note.Trim()}";
            AddLog(t.Id, text);
            await _db.SaveChangesAsync(ct);
            await _notify.StatusChangedAsync(t, oldKind, oldName, next.Name, MyName, ct);
        }
        else if (!string.IsNullOrWhiteSpace(req.Note))
        {
            AddLog(t.Id, req.Note.Trim());
            await _db.SaveChangesAsync(ct);
            await _notify.LogAddedAsync(t, req.Note.Trim(), MyName, ct);
        }
        return NoContent();
    }

    /// <summary>POST /api/mobile/tasks/{id}/logs — adds a note.</summary>
    [HttpPost("{id:guid}/logs")]
    public async Task<IActionResult> AddNote(Guid id, TaskLogRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Text)) return Error(400, "empty_text", "اكتب الملاحظة.");
        var (t, error) = await LoadForActAsync(id, ct);
        if (error is not null) return error;
        AddLog(t!.Id, req.Text.Trim());
        await _db.SaveChangesAsync(ct);
        await _notify.LogAddedAsync(t, req.Text.Trim(), MyName, ct);
        return NoContent();
    }

    /// <summary>POST /api/mobile/tasks/{id}/voice — multipart: voice (the recording, ≤ 5 MB / 5 min: m4a, aac, webm, ogg…),
    /// seconds (its length). Saved as a voice log entry (the recording alone).</summary>
    [HttpPost("{id:guid}/voice")]
    [RequestSizeLimit(RealState.Web.Areas.Tasks.TaskVoice.MaxBytes + 1024 * 1024)]
    public async Task<IActionResult> AddVoice(Guid id, [FromForm] IFormFile? voice, [FromForm] int? seconds, CancellationToken ct)
    {
        if (RealState.Web.Areas.Tasks.TaskVoice.Validate(voice, seconds) is string bad) return Error(400, "invalid_voice", bad);
        var (t, error) = await LoadForActAsync(id, ct);
        if (error is not null) return error;
        var log = await RealState.Web.Areas.Tasks.TaskVoice.AddAsync(_db, t!.Id, voice!, seconds, ClientTime.Now, MyName, Me, ct);
        await _db.SaveChangesAsync(ct);
        await _notify.LogAddedAsync(t, RealState.Web.Areas.Tasks.TaskVoice.Describe(log), MyName, ct);
        return NoContent();
    }

    /// <summary>GET /api/mobile/tasks/logs/{logId}/voice — a voice log's recording.</summary>
    [HttpGet("logs/{logId:guid}/voice")]
    public async Task<IActionResult> Voice(Guid logId, CancellationToken ct)
    {
        var v = await _db.WorkTaskLogVoices.AsNoTracking().FirstOrDefaultAsync(x => x.LogId == logId, ct);
        if (v is null) return NotFoundError();
        var t = await _db.WorkTasks.AsNoTracking().FirstOrDefaultAsync(x => x.Id == v.WorkTaskId, ct);
        if (t is null || !CanSee(t, await MyEmployeeIdsAsync(ct))) return NotFoundError();
        return File(v.Data, v.ContentType, enableRangeProcessing: true);
    }

    /// <summary>POST /api/mobile/tasks/{id}/attachments — multipart: files (1..n, ≤ 15 MB each) + text (saved as a log entry).</summary>
    [HttpPost("{id:guid}/attachments")]
    [RequestSizeLimit(200 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 200 * 1024 * 1024)]
    public async Task<IActionResult> Attach(Guid id, [FromForm] List<IFormFile>? files, [FromForm] string? text, CancellationToken ct)
    {
        var (t, error) = await LoadForActAsync(id, ct);
        if (error is not null) return error;
        var valid = files?.Where(f => f is { Length: > 0 }).ToList() ?? new();
        if (valid.Count == 0) return Error(400, "no_files", "اختر ملفًا واحدًا على الأقل.");
        var tooBig = valid.Where(f => f.Length > MaxFileBytes).Select(f => Path.GetFileName(f.FileName)).ToList();
        if (tooBig.Count > 0) return Error(400, "file_too_large", $"الحد الأقصى لحجم الملف 15 ميجابايت: {string.Join("، ", tooBig)}");

        var names = new List<string>();
        foreach (var file in valid)
        {
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct);
            var name = Path.GetFileName(file.FileName);
            _db.WorkTaskAttachments.Add(new WorkTaskAttachment
            {
                WorkTaskId = t!.Id, FileName = name, ContentType = file.ContentType, Size = file.Length, Data = ms.ToArray()
            });
            names.Add(name);
        }
        var logText = string.IsNullOrWhiteSpace(text) ? $"إضافة مرفقات: {string.Join("، ", names)}" : text.Trim();
        AddLog(t!.Id, logText);
        await _db.SaveChangesAsync(ct);
        await _notify.LogAddedAsync(t, string.IsNullOrWhiteSpace(text) ? logText : $"{logText} (📎 {string.Join("، ", names)})", MyName, ct);
        return NoContent();
    }

    /// <summary>GET /api/mobile/tasks/attachments/{attachmentId} — the file.</summary>
    [HttpGet("attachments/{attachmentId:guid}")]
    public async Task<IActionResult> Download(Guid attachmentId, CancellationToken ct)
    {
        var a = await _db.WorkTaskAttachments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == attachmentId, ct);
        if (a is null) return NotFoundError();
        var t = await _db.WorkTasks.AsNoTracking().FirstOrDefaultAsync(x => x.Id == a.WorkTaskId, ct);
        if (t is null || !CanSee(t, await MyEmployeeIdsAsync(ct))) return NotFoundError();
        return File(a.Data, a.ContentType ?? "application/octet-stream", a.FileName);
    }

    /// <summary>GET /api/mobile/tasks/assignees?search= — active employees for the assignee picker (Tasks.Create).</summary>
    [HttpGet("assignees")]
    public async Task<IActionResult> Assignees(string? search, CancellationToken ct)
    {
        if (!CanCreate && !CanEdit) return Error(403, "forbidden", "ليست لديك صلاحية إسناد المهام.");
        var q = _db.Employees.AsNoTracking().Where(e => e.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(e => e.FullName.Contains(s) || e.Code.Contains(s));
        }
        var rows = await q.OrderBy(e => e.FullName).Take(100)
            .Select(e => new AssigneeDto(e.Id, e.FullName, e.Department != null ? e.Department.Name : null)).ToListAsync(ct);
        return Ok(rows);
    }

    // ---------- helpers ----------

    private bool CanSee(WorkTask t, List<Guid> myEmp) =>
        CanViewAll || t.AssignedByUserId == Me || myEmp.Contains(t.AssigneeEmployeeId);

    private bool CanAct(WorkTask t, List<Guid> myEmp) =>
        CanEdit || t.AssignedByUserId == Me || myEmp.Contains(t.AssigneeEmployeeId);

    private async Task<(WorkTask? Task, IActionResult? Error)> LoadForActAsync(Guid id, CancellationToken ct)
    {
        var myEmp = await MyEmployeeIdsAsync(ct);
        var t = await _db.WorkTasks.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null || !CanSee(t, myEmp)) return (null, NotFoundError());
        if (!CanAct(t, myEmp)) return (null, Error(403, "forbidden", "لا يمكنك تعديل هذه المهمة."));
        return (t, null);
    }

    private async Task<(IActionResult? Error, TaskSeverity Severity, Guid? DepartmentId)> ValidateAsync(TaskInputRequest req, CancellationToken ct)
    {
        if (ParseSeverity(req.Severity ?? "normal") is not TaskSeverity severity)
            return (Error(400, "invalid_severity", "Unknown severity."), default, null);
        if (req.DueAt is DateTime due && due.Date < req.AssignedOn!.Value.Date)
            return (Error(400, "invalid_dates", "تاريخ الاستحقاق يجب أن يكون بعد تاريخ الإسناد."), default, null);
        var emp = await _db.Employees.Where(e => e.Id == req.AssigneeEmployeeId && e.IsActive)
            .Select(e => new { e.DepartmentId }).FirstOrDefaultAsync(ct);
        if (emp is null) return (Error(400, "invalid_assignee", "الموظف غير موجود أو غير نشط."), default, null);
        return (null, severity, emp.DepartmentId);
    }

    private async Task<List<TaskDto>> ToDtosAsync(List<WorkTask> tasks, List<Guid> myEmp, CancellationToken ct)
    {
        var ids = tasks.Select(t => t.Id).ToList();
        var empIds = tasks.Select(t => t.AssigneeEmployeeId).Distinct().ToList();
        var emps = await _db.Employees.AsNoTracking().Where(e => empIds.Contains(e.Id))
            .Select(e => new { e.Id, e.FullName, Dept = e.Department != null ? e.Department.Name : null })
            .ToDictionaryAsync(e => e.Id, ct);
        var withFiles = (await _db.WorkTaskAttachments.AsNoTracking().Where(a => ids.Contains(a.WorkTaskId))
            .Select(a => a.WorkTaskId).Distinct().ToListAsync(ct)).ToHashSet();
        var statuses = await TaskStatuses.MapAsync(_db, ct);
        return tasks.Select(t =>
        {
            var e = emps.GetValueOrDefault(t.AssigneeEmployeeId);
            return new TaskDto(
                t.Id, $"T-{t.Number}", DateOnly.FromDateTime(t.AssignedOn),
                t.DueAt is DateTime due ? DateOnly.FromDateTime(due) : null, At(t.StartAt), t.Description,
                t.Severity == TaskSeverity.Urgent ? "urgent" : "normal", TaskNotifications.StatusCode(t.Status),
                e is null ? null : new TaskPersonDto(e.Id, e.FullName, e.Dept),
                new TaskByDto(t.AssignedByUserId, string.IsNullOrWhiteSpace(t.AssignedByName) ? "—" : t.AssignedByName),
                withFiles.Contains(t.Id), CanAct(t, myEmp), CanEdit, CanDelete,
                StatusId: t.StatusId, StatusName: TaskStatuses.NameOf(t.StatusId, t.Status, statuses),
                StatusColor: TaskStatuses.ColorOf(t.StatusId, t.Status, statuses));
        }).ToList();
    }

    private void AddLog(Guid taskId, string text) =>
        _db.WorkTaskLogs.Add(new WorkTaskLog { WorkTaskId = taskId, At = ClientTime.Now, ByName = MyName, ByUserId = Me, Text = text });

    private IActionResult NotFoundError() => Error(404, "not_found", "المهمة غير موجودة.");

    private static WorkTaskStatus? ParseStatus(string? s) => s?.Trim() switch
    {
        "todo" => WorkTaskStatus.Todo,
        "inProgress" => WorkTaskStatus.InProgress,
        "completed" => WorkTaskStatus.Completed,
        _ => null
    };

    private static TaskSeverity? ParseSeverity(string? s) => s?.Trim() switch
    {
        "normal" => TaskSeverity.Normal,
        "urgent" => TaskSeverity.Urgent,
        _ => null
    };

    /// <summary>Comma-separated values → list (empty when the parameter is missing); null when one value is unknown.</summary>
    private static List<T>? ParseList<T>(string? csv, Func<string, T?> parse) where T : struct
    {
        var list = new List<T>();
        foreach (var part in (csv ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (parse(part) is not T v) return null;
            list.Add(v);
        }
        return list;
    }
}

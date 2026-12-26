using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Tasks.Models;

namespace RealState.Web.Areas.Tasks.Controllers;

[Area("Tasks")]
[Authorize]
public class TasksController : Controller
{
    private readonly IApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly TaskNotifications _notify;
    private const long MaxFileBytes = 15 * 1024 * 1024;

    public TasksController(IApplicationDbContext db, ICurrentUserService currentUser, TaskNotifications notify)
    {
        _db = db;
        _currentUser = currentUser;
        _notify = notify;
    }

    private bool CanViewAll() => User.HasClaim("permission", PermissionNames.TasksViewAll);
    private bool CanCreate() => User.HasClaim("permission", PermissionNames.TasksCreate);
    private bool CanEdit() => User.HasClaim("permission", PermissionNames.TasksEdit);
    private bool CanDelete() => User.HasClaim("permission", PermissionNames.TasksDelete);
    private string CurrentName() => User.FindFirst("full_name")?.Value ?? User.Identity?.Name ?? "—";

    private async Task<List<Guid>> MyEmployeeIdsAsync(CancellationToken ct)
    {
        var uid = _currentUser.UserId;
        if (uid is null) return new List<Guid>();
        return await _db.Employees.Where(e => e.UserId == uid).Select(e => e.Id).ToListAsync(ct);
    }

    // ---------------- List of all tasks ----------------
    [Authorize(Policy = PermissionNames.TasksView)]
    public async Task<IActionResult> Index(DateTime? from, DateTime? to, Guid? assigneeId, string? assignedBy,
        Guid? departmentId, List<Guid>? status, List<TaskSeverity>? severity, CancellationToken ct)
    {
        (from, to) = DateFilterDefaults.TodayIfFresh(Request, from, to);
        var empNames = await _db.Employees.ToDictionaryAsync(e => e.Id, e => e.FullName, ct);
        var depNames = await _db.Departments.ToDictionaryAsync(d => d.Id, d => d.Name, ct);

        var query = await ScopeToVisibleAsync(
            FilterTasks(from, to, assigneeId, assignedBy, departmentId, status, severity), ct);
        var tasks = await query.OrderByDescending(t => t.Number).ToListAsync(ct);
        var statuses = await TaskStatuses.AllAsync(_db, ct);

        var vm = new TaskListVm
        {
            Rows = await BuildRowsAsync(tasks, empNames, depNames, ct),
            StatusOptions = TaskStatuses.Options(statuses),
            From = from, To = to, AssigneeId = assigneeId, AssignedBy = assignedBy, DepartmentId = departmentId,
            Status = status ?? new(), Severity = severity ?? new(),
            Employees = await EmployeeOptionsAsync(ct),
            Departments = await DepartmentOptionsAsync(ct),
            Assigners = await AssignerOptionsAsync(ct)
        };
        ViewData["CanCreate"] = CanCreate();
        ViewData["CanEdit"] = CanEdit();
        ViewData["CanDelete"] = CanDelete();
        return View(vm);
    }

    // Restrict the all-tasks query to tasks the current user may see: everything if they hold
    // Tasks.ViewAll, otherwise only tasks they assigned or that are assigned to them.
    private async Task<IQueryable<WorkTask>> ScopeToVisibleAsync(IQueryable<WorkTask> q, CancellationToken ct)
    {
        if (CanViewAll()) return q;
        var uid = _currentUser.UserId;
        var myEmpIds = await MyEmployeeIdsAsync(ct);
        return q.Where(t => t.AssignedByUserId == uid || myEmpIds.Contains(t.AssigneeEmployeeId));
    }

    // Shared filter for the all-tasks list and its print.
    private IQueryable<WorkTask> FilterTasks(DateTime? from, DateTime? to, Guid? assigneeId, string? assignedBy,
        Guid? departmentId, List<Guid>? status, List<TaskSeverity>? severity)
    {
        var q = _db.WorkTasks.AsNoTracking().AsQueryable();
        if (from.HasValue) q = q.Where(t => t.AssignedOn >= from.Value.Date);
        if (to.HasValue) q = q.Where(t => t.AssignedOn < to.Value.Date.AddDays(1));
        if (assigneeId.HasValue) q = q.Where(t => t.AssigneeEmployeeId == assigneeId.Value);
        if (!string.IsNullOrEmpty(assignedBy)) q = q.Where(t => t.AssignedByName == assignedBy);
        if (departmentId.HasValue) q = q.Where(t => t.DepartmentId == departmentId.Value);
        if (status is { Count: > 0 }) q = q.Where(t => t.StatusId != null && status.Contains(t.StatusId.Value));
        if (severity is { Count: > 0 }) q = q.Where(t => severity.Contains(t.Severity));
        return q;
    }

    // ---------------- Print (list only / with time log) ----------------
    [HttpGet]
    [Authorize(Policy = PermissionNames.TasksView)]
    public async Task<IActionResult> PrintList(DateTime? from, DateTime? to, Guid? assigneeId, string? assignedBy,
        Guid? departmentId, List<Guid>? status, List<TaskSeverity>? severity, bool withLog, CancellationToken ct)
    {
        var empNames = await _db.Employees.ToDictionaryAsync(e => e.Id, e => e.FullName, ct);
        var depNames = await _db.Departments.ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var query = await ScopeToVisibleAsync(
            FilterTasks(from, to, assigneeId, assignedBy, departmentId, status, severity), ct);
        var tasks = await query.OrderBy(t => t.Number).ToListAsync(ct);
        var stMap = await TaskStatuses.MapAsync(_db, ct);

        var logsByTask = new Dictionary<Guid, List<WorkTaskLog>>();
        if (withLog)
        {
            var ids = tasks.Select(t => t.Id).ToList();
            logsByTask = (await _db.WorkTaskLogs.Where(l => ids.Contains(l.WorkTaskId)).OrderBy(l => l.At).ToListAsync(ct))
                .GroupBy(l => l.WorkTaskId).ToDictionary(g => g.Key, g => g.ToList());
        }

        var vm = new TaskPrintVm
        {
            WithLog = withLog, From = from, To = to,
            Rows = tasks.Select(t => new TaskPrintRow
            {
                Number = t.Number, AssignedOn = t.AssignedOn,
                AssignedBy = string.IsNullOrWhiteSpace(t.AssignedByName) ? "—" : t.AssignedByName,
                Assignee = empNames.GetValueOrDefault(t.AssigneeEmployeeId, "—"),
                Department = t.DepartmentId.HasValue ? depNames.GetValueOrDefault(t.DepartmentId.Value, "—") : "—",
                StartAt = t.StartAt, DueAt = t.DueAt, Description = t.Description, Severity = t.Severity, Status = t.Status,
                StatusName = TaskStatuses.NameOf(t.StatusId, t.Status, stMap),
                Logs = logsByTask.GetValueOrDefault(t.Id, new()).Select(l => new TaskLogLine(l.At, RealState.Web.Areas.Tasks.TaskVoice.Describe(l), l.ByName)).ToList()
            }).ToList()
        };
        ViewBag.TenantId = _currentUser.TenantId;
        return View("PrintList", vm);
    }

    [HttpGet]
    public async Task<IActionResult> PrintOne(Guid id, CancellationToken ct)
    {
        var t = await _db.WorkTasks.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return NotFound();
        if (!await CanSeeAsync(t, ct)) return Forbid();
        t.Department = t.DepartmentId.HasValue ? await _db.Departments.FirstOrDefaultAsync(x => x.Id == t.DepartmentId, ct) : null;
        t.Assignee = await _db.Employees.FirstOrDefaultAsync(x => x.Id == t.AssigneeEmployeeId, ct);
        t.Logs = await _db.WorkTaskLogs.Where(l => l.WorkTaskId == id).OrderBy(l => l.At).ToListAsync(ct);
        t.StatusRef = t.StatusId.HasValue ? await _db.WorkTaskStatuses.FirstOrDefaultAsync(x => x.Id == t.StatusId, ct) : null;
        ViewBag.TenantId = _currentUser.TenantId;
        return View("PrintOne", t);
    }

    // ---------------- My tasks (three tabs) ----------------
    public async Task<IActionResult> Mine(DateTime? from, DateTime? to, string? assignedBy, Guid? assignedToId,
        List<Guid>? status, List<TaskSeverity>? severity, string? tab, CancellationToken ct)
    {
        // Fresh open (nothing but the tab in the query — menus, the bell, «مسح الفلاتر»): every date, only open
        // tasks (every status that isn't a finished one), any severity. A submitted filter is respected as-is.
        var statuses = await TaskStatuses.AllAsync(_db, ct);
        if (Request.Query.Keys.All(k => k.Equals("tab", StringComparison.OrdinalIgnoreCase)))
        {
            from = to = null;
            status = TaskStatuses.OpenIds(statuses);
        }
        var empNames = await _db.Employees.ToDictionaryAsync(e => e.Id, e => e.FullName, ct);
        var depNames = await _db.Departments.ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var myEmpIds = await MyEmployeeIdsAsync(ct);
        var uid = _currentUser.UserId;

        // Common filters (date + status + severity) applied to every tab.
        IQueryable<WorkTask> Base(IQueryable<WorkTask> q)
        {
            if (from.HasValue) q = q.Where(t => t.AssignedOn >= from.Value.Date);
            if (to.HasValue) q = q.Where(t => t.AssignedOn < to.Value.Date.AddDays(1));
            if (status is { Count: > 0 }) q = q.Where(t => t.StatusId != null && status.Contains(t.StatusId.Value));
            if (severity is { Count: > 0 }) q = q.Where(t => severity.Contains(t.Severity));
            return q;
        }

        // Tab 1: assigned to me (excluding what I assigned to myself — that's tab 3 only)
        var a = Base(_db.WorkTasks.AsNoTracking()
            .Where(t => myEmpIds.Contains(t.AssigneeEmployeeId) && t.AssignedByUserId != uid));
        if (!string.IsNullOrEmpty(assignedBy)) a = a.Where(t => t.AssignedByName == assignedBy);
        var assigned = await a.OrderByDescending(t => t.Number).ToListAsync(ct);

        // Tab 2: assigned by me (excluding what I assigned to myself — that's tab 3 only)
        var d = Base(_db.WorkTasks.AsNoTracking()
            .Where(t => t.AssignedByUserId == uid && !myEmpIds.Contains(t.AssigneeEmployeeId)));
        if (assignedToId.HasValue) d = d.Where(t => t.AssigneeEmployeeId == assignedToId.Value);
        var delegated = await d.OrderByDescending(t => t.Number).ToListAsync(ct);

        // Tab 3: assigned by me, to myself
        var self = await Base(_db.WorkTasks.AsNoTracking()
            .Where(t => t.AssignedByUserId == uid && myEmpIds.Contains(t.AssigneeEmployeeId)))
            .OrderByDescending(t => t.Number).ToListAsync(ct);

        var vm = new MyTasksVm
        {
            Assigned = await BuildRowsAsync(assigned, empNames, depNames, ct),
            Delegated = await BuildRowsAsync(delegated, empNames, depNames, ct),
            SelfAssigned = await BuildRowsAsync(self, empNames, depNames, ct),
            StatusOptions = TaskStatuses.Options(statuses),
            From = from, To = to, AssignedBy = assignedBy, AssignedToId = assignedToId, Status = status ?? new(), Severity = severity ?? new(),
            Assigners = await AssignerOptionsAsync(ct),
            Assignees = await EmployeeOptionsAsync(ct),
            ActiveTab = tab is "delegated" or "self" ? tab : "assigned"
        };
        ViewData["CanCreate"] = CanCreate();
        return View(vm);
    }

    // ---------------- Details ----------------
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var t = await _db.WorkTasks.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return NotFound();
        if (!await CanSeeAsync(t, ct)) return Forbid();

        t.Department = t.DepartmentId.HasValue ? await _db.Departments.FirstOrDefaultAsync(x => x.Id == t.DepartmentId, ct) : null;
        t.Assignee = await _db.Employees.FirstOrDefaultAsync(x => x.Id == t.AssigneeEmployeeId, ct);
        t.Logs = await _db.WorkTaskLogs.Where(l => l.WorkTaskId == id).OrderByDescending(l => l.At).ToListAsync(ct);
        t.StatusRef = t.StatusId.HasValue ? await _db.WorkTaskStatuses.FirstOrDefaultAsync(x => x.Id == t.StatusId, ct) : null;
        t.Attachments = await _db.WorkTaskAttachments.Where(x => x.WorkTaskId == id).OrderBy(x => x.FileName)
            .Select(x => new WorkTaskAttachment { Id = x.Id, WorkTaskId = x.WorkTaskId, FileName = x.FileName, ContentType = x.ContentType, Size = x.Size })
            .ToListAsync(ct);

        ViewData["CanEdit"] = CanEdit();
        ViewData["CanDelete"] = CanDelete();
        ViewData["CanAct"] = await CanActAsync(t, ct);
        return View(t);
    }

    // ---------------- Create / edit ----------------
    [HttpGet]
    public async Task<IActionResult> Form(Guid? id, CancellationToken ct)
    {
        var isEdit = id.HasValue && id.Value != Guid.Empty;
        if (isEdit ? !CanEdit() : !CanCreate()) return Forbid();

        var model = new TaskFormModel();
        if (isEdit)
        {
            var t = await _db.WorkTasks.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (t is null) return NotFound();
            model.Id = t.Id; model.AssignedOn = t.AssignedOn;
            model.AssigneeEmployeeId = t.AssigneeEmployeeId; model.DueAt = t.DueAt;
            model.Description = t.Description; model.Severity = t.Severity;
        }
        return PartialView("_TaskForm", await FillAsync(model, ct));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Form(TaskFormModel model, List<IFormFile>? files, CancellationToken ct)
    {
        var isEdit = model.Id != Guid.Empty;
        if (isEdit ? !CanEdit() : !CanCreate()) return Forbid();
        if (!ModelState.IsValid) return PartialView("_TaskForm", await FillAsync(model, ct));

        // The task's department follows its assignee (the form no longer asks for it explicitly).
        var deptId = await _db.Employees.Where(e => e.Id == model.AssigneeEmployeeId)
            .Select(e => e.DepartmentId).FirstOrDefaultAsync(ct);

        if (isEdit)
        {
            var t = await _db.WorkTasks.FirstOrDefaultAsync(x => x.Id == model.Id, ct);
            if (t is null) return NotFound();
            var previousAssignee = t.AssigneeEmployeeId;
            t.AssignedOn = model.AssignedOn; t.DepartmentId = deptId;
            t.AssigneeEmployeeId = model.AssigneeEmployeeId!.Value; t.DueAt = model.DueAt;
            t.Description = model.Description; t.Severity = model.Severity;
            await SaveAttachmentsAsync(t.Id, files, ct);
            await _db.SaveChangesAsync(ct);
            // Assigner + assignee are told of the edit; a new assignee is told like for a new task.
            await _notify.UpdatedAsync(t, previousAssignee, CurrentName(), ct);
            TempData["StatusMessage"] = $"تم تحديث المهمة T-{t.Number}.";
        }
        else
        {
            // Year rule: T-{year}{4-digit seq} (20260001 … 20270001) by the assignment date.
            long lo = YearSerial.Base(model.AssignedOn.Year, 4), hi = YearSerial.End(model.AssignedOn.Year, 4);
            var number = (int)YearSerial.Next(
                await _db.WorkTasks.Where(x => x.Number > lo && x.Number < hi).MaxAsync(x => (int?)x.Number, ct), model.AssignedOn.Year, 4);
            var startStatus = TaskStatuses.DefaultOf(await TaskStatuses.AllAsync(_db, ct));
            var t = new WorkTask
            {
                StatusId = startStatus.Id,
                Number = number, AssignedOn = model.AssignedOn, DepartmentId = deptId,
                AssigneeEmployeeId = model.AssigneeEmployeeId!.Value, DueAt = model.DueAt,
                Description = model.Description, Severity = model.Severity, Status = startStatus.Kind,
                AssignedByUserId = _currentUser.UserId, AssignedByName = CurrentName()
            };
            _db.WorkTasks.Add(t);
            _db.WorkTaskLogs.Add(new WorkTaskLog { WorkTaskId = t.Id, At = ClientTime.Now, ByName = CurrentName(), ByUserId = _currentUser.UserId, Text = "تم إنشاء المهمة." });
            await SaveAttachmentsAsync(t.Id, files, ct);
            await _db.SaveChangesAsync(ct);
            await _notify.AssignedAsync(t, CurrentName(), ct);   // in-app + push to the assignee
            TempData["StatusMessage"] = $"تم إسناد المهمة T-{number}.";
        }
        return Json(new { ok = true });
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.TasksDelete)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var t = await _db.WorkTasks.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return NotFound();
        foreach (var l in await _db.WorkTaskLogs.Where(x => x.WorkTaskId == id).ToListAsync(ct)) _db.WorkTaskLogs.Remove(l);
        foreach (var v in await _db.WorkTaskLogVoices.Where(x => x.WorkTaskId == id).ToListAsync(ct)) _db.WorkTaskLogVoices.Remove(v);
        foreach (var a in await _db.WorkTaskAttachments.Where(x => x.WorkTaskId == id).ToListAsync(ct)) _db.WorkTaskAttachments.Remove(a);
        _db.WorkTasks.Remove(t);
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم حذف المهمة T-{t.Number}.";
        return RedirectToAction(nameof(Index));
    }

    // ---------------- Status + logs ----------------
    [HttpGet]
    public async Task<IActionResult> StatusForm(Guid id, CancellationToken ct)
    {
        var t = await _db.WorkTasks.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return NotFound();
        if (!await CanActAsync(t, ct)) return Forbid();
        return PartialView("_StatusForm", await StatusFormAsync(new StatusFormModel { TaskId = t.Id, StatusId = t.StatusId }, ct));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Status(StatusFormModel model, CancellationToken ct)
    {
        var t = await _db.WorkTasks.FirstOrDefaultAsync(x => x.Id == model.TaskId, ct);
        if (t is null) return NotFound();
        if (!await CanActAsync(t, ct)) return Forbid();

        var map = await TaskStatuses.MapAsync(_db, ct);
        if (model.StatusId is not Guid newId || !map.TryGetValue(newId, out var next) || (!next.IsActive && newId != t.StatusId))
        {
            ModelState.AddModelError(nameof(model.StatusId), "اختر الحالة.");
            return PartialView("_StatusForm", await StatusFormAsync(model, ct));
        }
        if (t.StatusId != newId)
        {
            var oldKind = t.Status;
            var oldName = TaskStatuses.NameOf(t.StatusId, t.Status, map);
            t.StatusId = next.Id;
            t.Status = next.Kind;
            // Changing the status auto-adds one log record.
            var text = $"تغيير الحالة من «{oldName}» إلى «{next.Name}»";
            if (!string.IsNullOrWhiteSpace(model.Note)) text += $" — {model.Note.Trim()}";
            AddLog(t.Id, text);
            await _db.SaveChangesAsync(ct);
            await _notify.StatusChangedAsync(t, oldKind, oldName, next.Name, CurrentName(), ct);   // in-app + push to the assigner and assignee
            TempData["StatusMessage"] = $"تم تحديث حالة المهمة T-{t.Number}.";
        }
        return Json(new { ok = true });
    }

    [HttpGet]
    public async Task<IActionResult> LogForm(Guid id, CancellationToken ct)
    {
        var t = await _db.WorkTasks.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return NotFound();
        if (!await CanActAsync(t, ct)) return Forbid();
        return PartialView("_LogForm", new LogFormModel { TaskId = t.Id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(TaskVoice.MaxBytes + 1024 * 1024)]
    public async Task<IActionResult> Log(LogFormModel model, IFormFile? voice, CancellationToken ct)
    {
        var t = await _db.WorkTasks.FirstOrDefaultAsync(x => x.Id == model.TaskId, ct);
        if (t is null) return NotFound();
        if (!await CanActAsync(t, ct)) return Forbid();
        // A text log, or a voice log (the recording alone — any text is ignored).
        var hasVoice = voice is { Length: > 0 };
        if (hasVoice && TaskVoice.Validate(voice, model.VoiceSeconds) is string bad) ModelState.AddModelError("voice", bad);
        if (!hasVoice && string.IsNullOrWhiteSpace(model.Text)) ModelState.AddModelError(nameof(model.Text), "اكتب البيان أو سجّل رسالة صوتية.");
        if (!ModelState.IsValid) return PartialView("_LogForm", model);

        string note;
        if (hasVoice)
        {
            var log = await TaskVoice.AddAsync(_db, t.Id, voice!, model.VoiceSeconds, ClientTime.Now, CurrentName(), _currentUser.UserId, ct);
            note = TaskVoice.Describe(log);
        }
        else { note = model.Text!.Trim(); AddLog(t.Id, note); }
        await _db.SaveChangesAsync(ct);
        await _notify.LogAddedAsync(t, note, CurrentName(), ct);   // in-app + push to the assigner and assignee
        TempData["StatusMessage"] = hasVoice ? "تمت إضافة الرسالة الصوتية." : "تمت إضافة السجل.";
        return Json(new { ok = true });
    }

    /// <summary>A voice log's recording (whoever may see the task).</summary>
    [HttpGet]
    public async Task<IActionResult> LogVoice(Guid id, CancellationToken ct)
    {
        var v = await _db.WorkTaskLogVoices.AsNoTracking().FirstOrDefaultAsync(x => x.LogId == id, ct);
        if (v is null) return NotFound();
        var t = await _db.WorkTasks.FirstOrDefaultAsync(x => x.Id == v.WorkTaskId, ct);
        if (t is null || !await CanSeeAsync(t, ct)) return Forbid();
        return File(v.Data, v.ContentType, enableRangeProcessing: true);
    }

    // ---------------- Attachments ----------------
    // «إضافة مرفقات»: the files join the task's attachments and the statement (البيان) is saved as a normal log
    // entry. Same people who may add logs.
    [HttpGet]
    public async Task<IActionResult> AttachForm(Guid id, CancellationToken ct)
    {
        var t = await _db.WorkTasks.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return NotFound();
        if (!await CanActAsync(t, ct)) return Forbid();
        return PartialView("_AttachForm", new AttachFormModel { TaskId = t.Id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Attach(AttachFormModel model, List<IFormFile>? files, CancellationToken ct)
    {
        var t = await _db.WorkTasks.FirstOrDefaultAsync(x => x.Id == model.TaskId, ct);
        if (t is null) return NotFound();
        if (!await CanActAsync(t, ct)) return Forbid();
        if (files?.Any(f => f is { Length: > 0 }) != true)
            ModelState.AddModelError("files", "اختر ملفًا واحدًا على الأقل.");
        var tooBig = files?.Where(f => f.Length > MaxFileBytes).Select(f => Path.GetFileName(f.FileName)).ToList();
        if (tooBig is { Count: > 0 })
            ModelState.AddModelError("files", $"الحد الأقصى لحجم الملف {MaxFileBytes / (1024 * 1024)} ميجابايت: {string.Join("، ", tooBig)}");
        if (!ModelState.IsValid) return PartialView("_AttachForm", model);

        var names = await SaveAttachmentsAsync(t.Id, files, ct);
        AddLog(t.Id, model.Text.Trim());
        await _db.SaveChangesAsync(ct);
        await _notify.LogAddedAsync(t, $"{model.Text.Trim()} (📎 {string.Join("، ", names)})", CurrentName(), ct);
        TempData["StatusMessage"] = names.Count == 1 ? $"تمت إضافة المرفق «{names[0]}»." : $"تمت إضافة {names.Count} مرفقات.";
        return Json(new { ok = true });
    }

    [HttpGet]
    public async Task<IActionResult> AttachmentDownload(Guid id, CancellationToken ct)
    {
        var a = await _db.WorkTaskAttachments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return NotFound();
        var t = await _db.WorkTasks.FirstOrDefaultAsync(x => x.Id == a.WorkTaskId, ct);
        if (t is null || !await CanSeeAsync(t, ct)) return Forbid();
        return File(a.Data, a.ContentType ?? "application/octet-stream", a.FileName);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AttachmentDelete(Guid id, Guid taskId, CancellationToken ct)
    {
        if (!CanEdit()) return Forbid();
        var a = await _db.WorkTaskAttachments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is not null)
        {
            _db.WorkTaskAttachments.Remove(a);
            // Deleting a file is recorded in the task's log automatically.
            AddLog(a.WorkTaskId, $"حذف المرفق «{a.FileName}»");
            await _db.SaveChangesAsync(ct);
            TempData["StatusMessage"] = $"تم حذف المرفق «{a.FileName}».";
        }
        return RedirectToAction(nameof(Details), new { id = a?.WorkTaskId ?? taskId });
    }

    // ---------------- helpers ----------------
    private static TaskRow Row(WorkTask t, IReadOnlyDictionary<Guid, string> empNames, IReadOnlyDictionary<Guid, string> depNames,
        IReadOnlyDictionary<Guid, WorkTaskStatusDef> statuses) => new()
    {
        StatusName = TaskStatuses.NameOf(t.StatusId, t.Status, statuses),
        StatusColor = TaskStatuses.ColorOf(t.StatusId, t.Status, statuses),
        Id = t.Id, Number = t.Number, AssignedOn = t.AssignedOn,
        AssignedBy = string.IsNullOrWhiteSpace(t.AssignedByName) ? "—" : t.AssignedByName,
        Assignee = empNames.GetValueOrDefault(t.AssigneeEmployeeId, "—"),
        Department = t.DepartmentId.HasValue ? depNames.GetValueOrDefault(t.DepartmentId.Value, "—") : "—",
        DueAt = t.DueAt, Description = t.Description, Severity = t.Severity, Status = t.Status
    };

    // Builds the list rows and flags which tasks carry attachments (one query for the whole page).
    private async Task<List<TaskRow>> BuildRowsAsync(List<WorkTask> tasks,
        IReadOnlyDictionary<Guid, string> empNames, IReadOnlyDictionary<Guid, string> depNames, CancellationToken ct)
    {
        var ids = tasks.Select(t => t.Id).ToList();
        var statuses = await TaskStatuses.MapAsync(_db, ct);
        var withAttachments = (await _db.WorkTaskAttachments
            .Where(a => ids.Contains(a.WorkTaskId)).Select(a => a.WorkTaskId).Distinct().ToListAsync(ct)).ToHashSet();
        return tasks.Select(t =>
        {
            var r = Row(t, empNames, depNames, statuses);
            r.HasAttachments = withAttachments.Contains(t.Id);
            return r;
        }).ToList();
    }

    /// <summary>Can the current user see this task (has all-tasks view, or is its assignee/assigner)?</summary>
    private async Task<bool> CanSeeAsync(WorkTask t, CancellationToken ct)
    {
        if (CanViewAll()) return true;
        if (t.AssignedByUserId == _currentUser.UserId) return true;
        var myEmpIds = await MyEmployeeIdsAsync(ct);
        return myEmpIds.Contains(t.AssigneeEmployeeId);
    }

    /// <summary>Can the current user change status / add logs (assignee, assigner, or an editor)?</summary>
    private async Task<bool> CanActAsync(WorkTask t, CancellationToken ct)
    {
        if (CanEdit()) return true;
        if (t.AssignedByUserId == _currentUser.UserId) return true;
        var myEmpIds = await MyEmployeeIdsAsync(ct);
        return myEmpIds.Contains(t.AssigneeEmployeeId);
    }

    /// <summary>The status popup's choices: active statuses, plus the task's current one if it was stopped.</summary>
    private async Task<StatusFormModel> StatusFormAsync(StatusFormModel m, CancellationToken ct)
    {
        var all = await TaskStatuses.AllAsync(_db, ct);
        m.Options = all.Where(s => s.IsActive || s.Id == m.StatusId)
            .Select(s => new SelectListItem(s.Name, s.Id.ToString(), s.Id == m.StatusId)).ToList();
        return m;
    }

    /// <summary>Adds a log entry by the current user (saved with the caller's SaveChanges).</summary>
    private void AddLog(Guid taskId, string text) =>
        _db.WorkTaskLogs.Add(new WorkTaskLog { WorkTaskId = taskId, At = ClientTime.Now, ByName = CurrentName(), ByUserId = _currentUser.UserId, Text = text });

    /// <summary>Adds the (non-empty, size-limited) files to the task; returns the saved file names.</summary>
    private async Task<List<string>> SaveAttachmentsAsync(Guid taskId, List<IFormFile>? files, CancellationToken ct)
    {
        var names = new List<string>();
        if (files is null) return names;
        foreach (var file in files.Where(f => f is { Length: > 0 } && f.Length <= MaxFileBytes))
        {
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct);
            var name = Path.GetFileName(file.FileName);
            _db.WorkTaskAttachments.Add(new WorkTaskAttachment
            {
                WorkTaskId = taskId, FileName = name,
                ContentType = file.ContentType, Size = file.Length, Data = ms.ToArray()
            });
            names.Add(name);
        }
        return names;
    }

    private async Task<TaskFormModel> FillAsync(TaskFormModel m, CancellationToken ct)
    {
        var emps = await _db.Employees.Where(e => e.IsActive).OrderBy(e => e.FullName)
            .Select(e => new { e.Id, e.FullName, e.DepartmentId }).ToListAsync(ct);
        m.Employees = emps.Select(e => new EmpOption(e.Id, e.FullName, e.DepartmentId)).ToList();
        return m;
    }

    private async Task<List<SelectListItem>> DepartmentOptionsAsync(CancellationToken ct)
    {
        var deps = await _db.Departments.Where(d => d.IsActive).OrderBy(d => d.Name)
            .Select(d => new { d.Id, d.Name }).ToListAsync(ct);
        return deps.Select(d => new SelectListItem { Value = d.Id.ToString(), Text = d.Name }).ToList();
    }

    private async Task<List<SelectListItem>> EmployeeOptionsAsync(CancellationToken ct)
    {
        var emps = await _db.Employees.Where(e => e.IsActive).OrderBy(e => e.FullName)
            .Select(e => new { e.Id, e.FullName }).ToListAsync(ct);
        return emps.Select(e => new SelectListItem { Value = e.Id.ToString(), Text = e.FullName }).ToList();
    }

    // Distinct assigner names (denormalized on each task, so this works for host-created tasks too,
    // whose AssignedByUserId is null). The list filters by name.
    private async Task<List<SelectListItem>> AssignerOptionsAsync(CancellationToken ct)
    {
        var names = await _db.WorkTasks.AsNoTracking()
            .Select(t => t.AssignedByName)
            .Where(n => n != null && n != "")
            .Distinct().ToListAsync(ct);
        return names.OrderBy(n => n)
            .Select(n => new SelectListItem { Value = n, Text = n }).ToList();
    }
}

using Microsoft.EntityFrameworkCore;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Application.Notifications;

namespace RealState.Web.Areas.Tasks;

/// <summary>
/// Task notifications (in-app + mobile push), shared by the web Tasks pages and the mobile API. The person who made
/// the change is never notified of it; an assignee without a login account can't be notified at all.
/// Failures are logged and swallowed — the task change itself is already saved.
/// </summary>
public sealed class TaskNotifications
{
    private readonly IApplicationDbContext _db;
    private readonly IUserNotifier _notifier;
    private readonly ICurrentUserService _currentUser;
    private readonly ILogger<TaskNotifications> _logger;

    public TaskNotifications(IApplicationDbContext db, IUserNotifier notifier, ICurrentUserService currentUser, ILogger<TaskNotifications> logger)
    {
        _db = db;
        _notifier = notifier;
        _currentUser = currentUser;
        _logger = logger;
    }

    /// <summary>A task was created, or re-assigned to another employee → tell the (new) assignee.</summary>
    public async Task AssignedAsync(WorkTask t, string byName, CancellationToken ct)
    {
        var assigneeUser = await UserOfEmployeeAsync(t.AssigneeEmployeeId, ct);
        await SendAsync(new[] { assigneeUser }, new NotificationDraft(
            NotificationKinds.TaskAssigned,
            $"مهمة جديدة T-{t.Number}" + (t.Severity == TaskSeverity.Urgent ? " — عاجلة" : ""),
            $"{byName}: {Short(t.Description)}" + (t.DueAt is DateTime due ? $" · الاستحقاق {due:yyyy/MM/dd}" : ""),
            t.Id,
            t.Severity == TaskSeverity.Urgent ? NotificationLevel.Urgent : NotificationLevel.Info,
            Data(t)), ct);
    }

    /// <summary>A task's status changed → tell its assigner and its assignee.</summary>
    public async Task StatusChangedAsync(WorkTask t, WorkTaskStatus from, string fromName, string toName, string byName, CancellationToken ct)
    {
        var assigneeUser = await UserOfEmployeeAsync(t.AssigneeEmployeeId, ct);
        var data = new Dictionary<string, string>(Data(t)) { ["oldStatus"] = StatusCode(from), ["newStatus"] = StatusCode(t.Status) };
        await SendAsync(new[] { t.AssignedByUserId, assigneeUser }, new NotificationDraft(
            NotificationKinds.TaskStatusChanged,
            $"تحديث حالة المهمة T-{t.Number}",
            $"{byName}: «{fromName}» ← «{toName}» — {Short(t.Description, 60)}",
            t.Id, NotificationLevel.Info, data), ct);
    }

    /// <summary>A note (or files with a statement) was added to a task's log → tell its assigner and its assignee.</summary>
    public async Task LogAddedAsync(WorkTask t, string text, string byName, CancellationToken ct)
    {
        var assigneeUser = await UserOfEmployeeAsync(t.AssigneeEmployeeId, ct);
        await SendAsync(new[] { t.AssignedByUserId, assigneeUser }, new NotificationDraft(
            NotificationKinds.TaskLogAdded,
            $"ملاحظة جديدة على المهمة T-{t.Number}",
            $"{byName}: {Short(text)}",
            t.Id, NotificationLevel.Info, Data(t)), ct);
    }

    /// <summary>
    /// A task's details were edited → tell its assigner and its assignee. A re-assigned task's new assignee gets
    /// <see cref="AssignedAsync"/> instead, so pass <paramref name="previousAssigneeEmployeeId"/> to tell the old one.
    /// </summary>
    public async Task UpdatedAsync(WorkTask t, Guid previousAssigneeEmployeeId, string byName, CancellationToken ct)
    {
        var reassigned = previousAssigneeEmployeeId != t.AssigneeEmployeeId;
        // New assignee: «مهمة جديدة»; everyone else concerned: «تم تعديل المهمة».
        var others = new[] { t.AssignedByUserId, await UserOfEmployeeAsync(previousAssigneeEmployeeId, ct) };
        if (reassigned) await AssignedAsync(t, byName, ct);
        else others = new[] { t.AssignedByUserId, await UserOfEmployeeAsync(t.AssigneeEmployeeId, ct) };
        await SendAsync(others.Distinct(), new NotificationDraft(
            NotificationKinds.TaskUpdated,
            $"تم تعديل المهمة T-{t.Number}",
            $"{byName}: {Short(t.Description)}" + (t.DueAt is DateTime due ? $" · الاستحقاق {due:yyyy/MM/dd}" : ""),
            t.Id,
            t.Severity == TaskSeverity.Urgent ? NotificationLevel.Urgent : NotificationLevel.Info,
            Data(t)), ct);
    }

    private async Task SendAsync(IEnumerable<Guid?> recipients, NotificationDraft draft, CancellationToken ct)
    {
        var me = _currentUser.UserId;
        try
        {
            await _notifier.NotifyAsync(recipients.Where(u => u is not null && u != me), draft, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Could not send the task notification {Kind} for {TaskId}.", draft.Kind, draft.RefId);
        }
    }

    private Task<Guid?> UserOfEmployeeAsync(Guid employeeId, CancellationToken ct) =>
        _db.Employees.Where(e => e.Id == employeeId).Select(e => e.UserId).FirstOrDefaultAsync(ct);

    private static Dictionary<string, string> Data(WorkTask t) => new()
    {
        ["taskId"] = t.Id.ToString(),
        ["taskNumber"] = $"T-{t.Number}",
        ["severity"] = t.Severity == TaskSeverity.Urgent ? "urgent" : "normal",
        ["status"] = StatusCode(t.Status)
    };

    /// <summary>The API's status codes (also used by the mobile Tasks endpoints).</summary>
    public static string StatusCode(WorkTaskStatus s) => s switch
    {
        WorkTaskStatus.InProgress => "inProgress",
        WorkTaskStatus.Completed => "completed",
        _ => "todo"
    };

    private static string Short(string text, int max = 120)
    {
        var s = (text ?? string.Empty).ReplaceLineEndings(" ").Trim();
        return s.Length <= max ? s : s[..max].TrimEnd() + "…";
    }
}

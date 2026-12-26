using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;

namespace RealState.Web.Areas.Tasks;

/// <summary>The tenant's task statuses («إعدادات المهام»): listing, the default for new tasks, and how a task's status
/// is shown. A task keeps <see cref="WorkTask.StatusId"/> and, in step with it, the status's kind in
/// <see cref="WorkTask.Status"/>.</summary>
public static class TaskStatuses
{
    /// <summary>All statuses (active and not), in order. Seeds the defaults for a tenant that has none.</summary>
    public static async Task<List<WorkTaskStatusDef>> AllAsync(IApplicationDbContext db, CancellationToken ct)
    {
        await TaskStatusDefaults.EnsureAsync(db, ct);
        return await db.WorkTaskStatuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Name).ToListAsync(ct);
    }

    public static async Task<Dictionary<Guid, WorkTaskStatusDef>> MapAsync(IApplicationDbContext db, CancellationToken ct) =>
        (await AllAsync(db, ct)).ToDictionary(s => s.Id);

    /// <summary>The status new tasks start in.</summary>
    public static WorkTaskStatusDef DefaultOf(IReadOnlyList<WorkTaskStatusDef> all) =>
        all.FirstOrDefault(s => s.IsDefault && s.IsActive)
        ?? all.FirstOrDefault(s => s.Kind == WorkTaskStatus.Todo && s.IsActive)
        ?? all.First(s => s.IsActive);

    /// <summary>The first active status of a kind (old mobile apps send only the kind).</summary>
    public static WorkTaskStatusDef? FirstOfKind(IReadOnlyList<WorkTaskStatusDef> all, WorkTaskStatus kind) =>
        all.FirstOrDefault(s => s.Kind == kind && s.IsActive) ?? all.FirstOrDefault(s => s.Kind == kind);

    public static string NameOf(Guid? id, WorkTaskStatus kind, IReadOnlyDictionary<Guid, WorkTaskStatusDef> map) =>
        id is Guid g && map.TryGetValue(g, out var s) ? s.Name : kind.Ar();

    public static string ColorOf(Guid? id, WorkTaskStatus kind, IReadOnlyDictionary<Guid, WorkTaskStatusDef> map) =>
        id is Guid g && map.TryGetValue(g, out var s) ? s.Color : kind.Color();

    /// <summary>Filter check-boxes: every status (inactive ones too, tasks may still be in them).</summary>
    public static List<SelectListItem> Options(IEnumerable<WorkTaskStatusDef> all) =>
        all.Select(s => new SelectListItem(s.IsActive ? s.Name : $"{s.Name} (متوقفة)", s.Id.ToString())).ToList();

    /// <summary>Not-finished statuses: the default «my tasks» filter.</summary>
    public static List<Guid> OpenIds(IEnumerable<WorkTaskStatusDef> all) =>
        all.Where(s => s.Kind != WorkTaskStatus.Completed).Select(s => s.Id).ToList();

    public static string KindAr(WorkTaskStatus k) => k switch
    {
        WorkTaskStatus.Todo => "لم تبدأ",
        WorkTaskStatus.InProgress => "جارية",
        WorkTaskStatus.Completed => "منتهية",
        _ => k.ToString()
    };
}

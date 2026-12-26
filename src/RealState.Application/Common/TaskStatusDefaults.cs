using Microsoft.EntityFrameworkCore;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;

namespace RealState.Application.Common;

/// <summary>
/// The task statuses every tenant starts with (also seeded for existing tenants by the TaskStatuses migration, which
/// links each task to the one matching its old built-in status). Tenants then edit them in «إعدادات المهام».
/// </summary>
public static class TaskStatusDefaults
{
    public static readonly (string Name, string Color, WorkTaskStatus Kind, int Sort, bool IsDefault)[] Items =
    {
        ("قيد الانتظار", "#64748b", WorkTaskStatus.Todo, 1, true),
        ("قيد التنفيذ", "#2563eb", WorkTaskStatus.InProgress, 2, false),
        ("معطّلة", "#dc2626", WorkTaskStatus.InProgress, 3, false),
        ("تحتاج مناقشة", "#d97706", WorkTaskStatus.InProgress, 4, false),
        ("مكتملة", "#16a34a", WorkTaskStatus.Completed, 5, false),
    };

    /// <summary>Seeds the default statuses for the current tenant if it has none yet (tenants created after the
    /// migration) and links its tasks that have no status yet.</summary>
    public static async Task EnsureAsync(IApplicationDbContext db, CancellationToken ct = default)
    {
        if (await db.WorkTaskStatuses.AnyAsync(ct)) return;
        var made = new List<WorkTaskStatusDef>();
        foreach (var (name, color, kind, sort, isDefault) in Items)
        {
            var s = new WorkTaskStatusDef { Name = name, Color = color, Kind = kind, SortOrder = sort, IsDefault = isDefault, IsActive = true };
            db.WorkTaskStatuses.Add(s);
            made.Add(s);
        }
        await db.SaveChangesAsync(ct);
        var first = made.GroupBy(s => s.Kind).ToDictionary(g => g.Key, g => g.OrderBy(s => s.SortOrder).First().Id);
        foreach (var t in await db.WorkTasks.Where(t => t.StatusId == null).ToListAsync(ct))
            t.StatusId = first[t.Status];
        await db.SaveChangesAsync(ct);
    }
}

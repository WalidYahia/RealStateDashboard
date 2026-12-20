using Microsoft.EntityFrameworkCore;
using RealState.Application.Entities;
using RealState.Application.Interfaces;

namespace RealState.Web.Areas.Hr.Controllers;

/// <summary>Work locations / branches (المواقع والفروع) — the built-in «الموقع الرئيسي» and the auto code sequence.</summary>
internal static class HrBranches
{
    public const string MainName = "الموقع الرئيسي";

    /// <summary>
    /// The tenant's default branch («الموقع الرئيسي»), created when missing; every employee without a branch is put on it
    /// (the migration did this for existing data — this covers tenants created later).
    /// </summary>
    public static async Task<Branch> EnsureDefaultAsync(IApplicationDbContext db, CancellationToken ct)
    {
        var main = await db.Branches.FirstOrDefaultAsync(b => b.IsDefault, ct);
        var changed = false;
        if (main is null)
        {
            main = new Branch { Number = await NextNumberAsync(db, ct), Name = MainName, IsDefault = true };
            db.Branches.Add(main);
            changed = true;
        }
        foreach (var e in await db.Employees.Where(e => e.BranchId == null).ToListAsync(ct))
        {
            e.BranchId = main.Id;
            changed = true;
        }
        if (changed) await db.SaveChangesAsync(ct);
        return main;
    }

    /// <summary>The next branch number (BR-001, BR-002, …).</summary>
    public static async Task<int> NextNumberAsync(IApplicationDbContext db, CancellationToken ct) =>
        (await db.Branches.MaxAsync(b => (int?)b.Number, ct) ?? 0) + 1;
}

/// <summary>The built-in job role «رئيس قسم» (<see cref="JobRole.IsDepartmentHead"/>): one per tenant, read-only.</summary>
internal static class HrJobRoles
{
    public const string HeadName = "رئيس قسم";

    /// <summary>The tenant's «رئيس قسم» role, created when missing (an existing role with that name is adopted).</summary>
    public static async Task<JobRole> EnsureHeadAsync(IApplicationDbContext db, CancellationToken ct)
    {
        var head = await db.JobRoles.FirstOrDefaultAsync(r => r.IsDepartmentHead, ct);
        if (head is not null) return head;
        head = await db.JobRoles.FirstOrDefaultAsync(r => r.Name == HeadName, ct);
        if (head is null) { head = new JobRole { Name = HeadName }; db.JobRoles.Add(head); }
        head.IsDepartmentHead = true;
        head.IsActive = true;
        await db.SaveChangesAsync(ct);
        return head;
    }
}

/// <summary>«يرأس الأقسام» (<see cref="DepartmentHead"/>): writes / clears an employee's or a department's head links.</summary>
internal static class DepartmentHeadsSync
{
    /// <summary>Makes the employee head exactly these departments (unknown ids are ignored). Saved by the caller.</summary>
    public static async Task SetAsync(IApplicationDbContext db, Guid employeeId, IEnumerable<Guid> departmentIds, CancellationToken ct)
    {
        var wanted = departmentIds.Distinct().ToList();
        if (wanted.Count > 0)
            wanted = await db.Departments.Where(d => wanted.Contains(d.Id)).Select(d => d.Id).ToListAsync(ct);
        var current = await db.DepartmentHeads.Where(h => h.EmployeeId == employeeId).ToListAsync(ct);
        foreach (var h in current.Where(h => !wanted.Contains(h.DepartmentId))) db.DepartmentHeads.Remove(h);
        foreach (var d in wanted.Where(d => current.All(h => h.DepartmentId != d)))
            db.DepartmentHeads.Add(new DepartmentHead { EmployeeId = employeeId, DepartmentId = d });
    }

    /// <summary>Drops the head links of a deleted employee / department. Saved by the caller.</summary>
    public static async Task RemoveAsync(IApplicationDbContext db, Guid? employeeId, Guid? departmentId, CancellationToken ct)
    {
        foreach (var h in await db.DepartmentHeads
                     .Where(h => (employeeId != null && h.EmployeeId == employeeId) || (departmentId != null && h.DepartmentId == departmentId))
                     .ToListAsync(ct))
            db.DepartmentHeads.Remove(h);
    }

    /// <summary>The names of each department's heads (active employees in the «رئيس قسم» role).</summary>
    public static async Task<Dictionary<Guid, List<string>>> HeadNamesAsync(IApplicationDbContext db, CancellationToken ct) =>
        (await db.DepartmentHeads
            .Where(h => h.Employee != null && h.Employee.IsActive && h.Employee.JobRole != null && h.Employee.JobRole.IsDepartmentHead)
            .Select(h => new { h.DepartmentId, h.Employee!.FullName }).ToListAsync(ct))
        .GroupBy(x => x.DepartmentId).ToDictionary(g => g.Key, g => g.Select(x => x.FullName).OrderBy(n => n).ToList());
}

using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Interfaces;

namespace RealState.Web.Models;

/// <summary>
/// An account statement (supplier / contractor / «عميل ومورد») filtered by one project: the project and its totals over all
/// time (not the filtered period). Only movements tied to a project count — its invoices, work orders, returns and the
/// payments made on them; on-account vouchers, the opening balance and adjustments belong to no project.
/// </summary>
/// <param name="Up">What the project's movements add to the balance.</param>
/// <param name="Down">What they take off it.</param>
public sealed record StatementProject(Guid Id, string Name, decimal Up, decimal Down, string UpLabel, string DownLabel)
{
    public decimal Net => Up - Down;

    /// <summary>The project's name, or null when it doesn't exist (the filter is then ignored).</summary>
    public static async Task<string?> NameAsync(IApplicationDbContext db, Guid? projectId, CancellationToken ct) =>
        projectId is Guid id ? await db.Projects.Where(p => p.Id == id).Select(p => p.Name).FirstOrDefaultAsync(ct) : null;

    /// <summary>The filter's options: the projects the account has movements on (and the chosen one).</summary>
    public static async Task<List<SelectListItem>> OptionsAsync(IApplicationDbContext db, IEnumerable<Guid?> used, Guid? chosen, CancellationToken ct)
    {
        var ids = used.Append(chosen).OfType<Guid>().Distinct().ToList();
        return await db.Projects.Where(p => ids.Contains(p.Id)).OrderBy(p => p.Name)
            .Select(p => new SelectListItem { Value = p.Id.ToString(), Text = p.Code + " — " + p.Name }).ToListAsync(ct);
    }
}

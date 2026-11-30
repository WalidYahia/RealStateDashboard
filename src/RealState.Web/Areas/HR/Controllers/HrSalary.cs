using Microsoft.EntityFrameworkCore;
using RealState.Application.Entities;
using RealState.Application.Interfaces;

namespace RealState.Web.Areas.Hr.Controllers;

/// <summary>Salary settings (إعدادات الرواتب) — the tenant's single row and the salary-month period it defines.</summary>
internal static class HrSalary
{
    /// <summary>The tenant's salary settings, created with defaults when missing.</summary>
    public static async Task<SalarySetting> EnsureSettingsAsync(IApplicationDbContext db, CancellationToken ct)
    {
        var s = await db.SalarySettings.FirstOrDefaultAsync(ct);
        if (s is null) { s = new SalarySetting(); db.SalarySettings.Add(s); await db.SaveChangesAsync(ct); }
        return s;
    }

    /// <summary>
    /// The salary month containing <paramref name="day"/>: from the start day of this (or the previous) month to the day
    /// before the next start. E.g. start day 26 and 14/11 → 26/10 … 25/11; start day 1 → the calendar month.
    /// </summary>
    public static (DateTime From, DateTime To) PeriodOf(DateTime day, int startDay)
    {
        startDay = Math.Clamp(startDay, 1, 28);
        var from = new DateTime(day.Year, day.Month, startDay);
        if (day.Date < from) from = from.AddMonths(-1);
        return (from, from.AddMonths(1).AddDays(-1));
    }
}

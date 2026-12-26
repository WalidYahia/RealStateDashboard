using Microsoft.EntityFrameworkCore;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;

namespace RealState.Web.Areas.Hr.Controllers;

/// <summary>
/// كشف الرواتب — builds a salary month's lines for the active employees (and, when re-calculating a sheet,
/// those already on it even if deactivated since):
/// <list type="bullet">
/// <item>الراتب = الراتب الأساسي + الحوافز والعمولات (fixed; working hours / days from attendance are shown for information);</item>
/// <item>متغيرات (+) = addition variables dated in the month + «مع الراتب» rewards not paid yet (dated by the month's end);</item>
/// <item>متغيرات (−) = deduction variables dated in the month;</item>
/// <item>سداد سلفة = «خصم من الراتب» installments of disbursed advances, due by the month's end and not paid yet;</item>
/// <item>الراتب المستحق = الراتب + متغيرات (+) − متغيرات (−) − سداد سلفة.</item>
/// </list>
/// Rewards / installments another sheet already took are skipped; those of <c>sheetId</c> (the sheet being edited) count.
/// </summary>
internal static class HrPayroll
{
    public static readonly string[] ArMonths =
        { "", "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو", "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر" };

    /// <summary>e.g. «فبراير 2026».</summary>
    public static string MonthLabel(int year, int month) => $"{ArMonths[Math.Clamp(month, 1, 12)]} {year}";

    /// <summary>
    /// The days of salary month <paramref name="month"/>/<paramref name="year"/>: the calendar month when the start day is 1,
    /// else from the start day of the previous month to the day before it in this one (start 26 → فبراير = 26/1 … 25/2) —
    /// the same months <see cref="HrSalary.PeriodOf"/> gives for a day.
    /// </summary>
    public static (DateTime From, DateTime To) PeriodOf(int year, int month, int startDay)
    {
        startDay = Math.Clamp(startDay, 1, 28);
        var from = startDay == 1 ? new DateTime(year, month, 1) : new DateTime(year, month, startDay).AddMonths(-1);
        return (from, from.AddMonths(1).AddDays(-1));
    }

    /// <summary>The salary month (year, month) containing <paramref name="day"/>.</summary>
    public static (int Year, int Month) MonthOf(DateTime day, int startDay)
    {
        var to = HrSalary.PeriodOf(day, startDay).To;
        return (to.Year, to.Month);
    }

    /// <summary>The month's lines (not tracked — add them to save). <paramref name="employeeId"/> limits it to one employee.</summary>
    public static async Task<List<SalarySheetLine>> BuildAsync(IApplicationDbContext db, DateTime from, DateTime to, Guid? sheetId,
        Guid? employeeId, CancellationToken ct)
    {
        var end = to.Date.AddDays(1);   // date-time fields: [from, end)
        var empQ = db.Employees.AsNoTracking().Where(e => e.IsActive
            || (sheetId != null && db.SalarySheetLines.Any(l => l.SheetId == sheetId && l.EmployeeId == e.Id)));
        if (employeeId is Guid only) empQ = empQ.Where(e => e.Id == only);
        var employees = await empQ.OrderBy(e => e.Code).ThenBy(e => e.FullName).ToListAsync(ct);
        var ids = employees.Select(e => e.Id).ToList();
        var departments = await db.Departments.AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var branches = await db.Branches.AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.Name, ct);

        // Attendance → worked hours / days per employee (first in, last out of each day).
        var punches = await db.AttendanceRecords.AsNoTracking()
            .Where(a => ids.Contains(a.EmployeeId) && a.Date >= from.Date && a.Date <= to.Date).ToListAsync(ct);
        var worked = AttendanceController.ToDayRows(punches, _ => null)
            .Where(r => r.Worked.HasValue)
            .GroupBy(r => r.EmployeeId)
            .ToDictionary(g => g.Key, g => (Hours: (decimal)g.Sum(r => r.Worked!.Value.TotalHours), Days: g.Count()));

        // Variables dated in the month.
        var varNames = await db.HrVariables.AsNoTracking().ToDictionaryAsync(v => v.Id, v => v.Name, ct);
        var variables = (await db.EmployeeVariables.AsNoTracking()
                .Where(v => ids.Contains(v.EmployeeId) && v.Date >= from.Date && v.Date < end).OrderBy(v => v.Date).ToListAsync(ct))
            .ToLookup(v => v.EmployeeId);

        // «مع الراتب» rewards not paid yet and not taken by another sheet.
        var rewards = (await db.Rewards.AsNoTracking()
                .Where(r => ids.Contains(r.EmployeeId) && r.PayVia == RewardPayVia.Salary && r.Status == PayStatus.NotPaid && r.Date < end
                            && (r.SalarySheetId == null || r.SalarySheetId == sheetId))
                .OrderBy(r => r.Date).ToListAsync(ct))
            .ToLookup(r => r.EmployeeId);

        // «خصم من الراتب» installments of disbursed advances due by the month's end (or already taken by this sheet).
        var repayments = (await (from r in db.AdvanceRepayments.AsNoTracking()
                                 join a in db.Advances.AsNoTracking() on r.AdvanceId equals a.Id
                                 where ids.Contains(a.EmployeeId) && a.RepaymentMethod == AdvanceRepaymentMethod.FromSalary
                                       && a.Status == DisbursementStatus.Disbursed && r.IncomeTxnId == null
                                       && ((r.Status == PayStatus.NotPaid && r.SalarySheetId == null && r.DueDate < end)
                                           || (sheetId != null && r.SalarySheetId == sheetId))
                                 orderby r.DueDate
                                 select new { r.Id, r.Amount, r.DueDate, r.SeqNo, a.Number, a.EmployeeId }).ToListAsync(ct))
            .ToLookup(r => r.EmployeeId);

        var lines = new List<SalarySheetLine>();
        foreach (var e in employees)
        {
            var line = new SalarySheetLine
            {
                EmployeeId = e.Id, EmployeeCode = e.Code, EmployeeName = e.FullName,
                Department = e.DepartmentId is Guid d ? departments.GetValueOrDefault(d) : null,
                Branch = e.BranchId is Guid b ? branches.GetValueOrDefault(b) : null,
                BasicSalary = e.BasicSalary, Incentives = e.IncentivesCommissions, Salary = e.BasicSalary + e.IncentivesCommissions
            };
            if (worked.TryGetValue(e.Id, out var w)) { line.WorkingHours = Math.Round(w.Hours, 2); line.WorkingDays = w.Days; }

            foreach (var v in variables[e.Id])
                line.Items.Add(new SalarySheetItem
                {
                    Kind = v.Effect == HrVariableEffect.Addition ? SalaryItemKind.Addition : SalaryItemKind.Deduction,
                    Date = v.Date, Amount = v.Amount, RefId = v.Id,
                    Label = $"VAR-{v.Number} — {varNames.GetValueOrDefault(v.HrVariableId, "متغير")}" + (string.IsNullOrWhiteSpace(v.Notes) ? "" : $" ({v.Notes})")
                });
            foreach (var r in rewards[e.Id])
                line.Items.Add(new SalarySheetItem
                {
                    Kind = SalaryItemKind.Reward, Date = r.Date, Amount = r.Amount, RefId = r.Id,
                    Label = $"مكافأة RWD-{r.Number:D4}" + (string.IsNullOrWhiteSpace(r.Notes) ? "" : $" ({r.Notes})")
                });
            foreach (var r in repayments[e.Id])
                line.Items.Add(new SalarySheetItem
                {
                    Kind = SalaryItemKind.AdvanceRepayment, Date = r.DueDate, Amount = r.Amount, RefId = r.Id,
                    Label = $"قسط رقم {r.SeqNo} — سلفة ADV-{r.Number:D4}"
                });

            line.Additions = line.Items.Where(i => i.Kind is SalaryItemKind.Addition or SalaryItemKind.Reward).Sum(i => i.Amount);
            line.Deductions = line.Items.Where(i => i.Kind == SalaryItemKind.Deduction).Sum(i => i.Amount);
            line.AdvanceRepayment = line.Items.Where(i => i.Kind == SalaryItemKind.AdvanceRepayment).Sum(i => i.Amount);
            line.NetSalary = line.Salary + line.Additions - line.Deductions - line.AdvanceRepayment;
            lines.Add(line);
        }
        return lines;
    }
}

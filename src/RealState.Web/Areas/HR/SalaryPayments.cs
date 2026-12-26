using Microsoft.EntityFrameworkCore;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;

namespace RealState.Web.Areas.Hr;

/// <summary>
/// A salary sheet is paid by one or more expenses (البند: رواتب). Each expense pays chosen employees — one, several or all
/// that are left — and records each one's share (<see cref="SalarySheetPayment"/>). An employee can be paid again until
/// their «الراتب المستحق» is covered; the sheet is «لم يُصرف» / «صُرف جزئيًا» / «تم الصرف» from those shares.
/// </summary>
public static class SalaryPayments
{
    /// <summary>One employee's position on a sheet.</summary>
    public sealed record LineDue(SalarySheetLine Line, decimal Paid)
    {
        /// <summary>What can be paid: «الراتب المستحق» (nothing when it's zero or negative).</summary>
        public decimal Due => Math.Max(Line.NetSalary, 0);
        public decimal Remaining => Math.Max(Due - Paid, 0);
        public bool IsPaid => Remaining == 0;
        public DisbursementStatus State => Due == 0 || Remaining == 0 ? DisbursementStatus.Disbursed
            : Paid > 0 ? DisbursementStatus.PartiallyDisbursed : DisbursementStatus.NotDisbursed;
    }

    public static async Task<Dictionary<Guid, decimal>> PaidByLineAsync(IApplicationDbContext db, Guid sheetId, CancellationToken ct)
        => (await db.SalarySheetPayments.Where(p => p.SheetId == sheetId).GroupBy(p => p.LineId)
                .Select(g => new { g.Key, Sum = g.Sum(x => x.Amount) }).ToListAsync(ct))
            .ToDictionary(x => x.Key, x => x.Sum);

    public static async Task<List<LineDue>> LinesAsync(IApplicationDbContext db, Guid sheetId, CancellationToken ct)
    {
        var paid = await PaidByLineAsync(db, sheetId, ct);
        var lines = await db.SalarySheetLines.AsNoTracking().Where(l => l.SheetId == sheetId).OrderBy(l => l.EmployeeName).ToListAsync(ct);
        return lines.Select(l => new LineDue(l, paid.GetValueOrDefault(l.Id))).ToList();
    }

    /// <summary>
    /// Brings the sheet's status, paid total and last payment date in line with its saved payment shares, and marks the
    /// «مع الراتب» rewards of each fully paid employee paid (the others not paid). Call after the shares are saved; no SaveChanges.
    /// </summary>
    public static async Task RecomputeAsync(IApplicationDbContext db, SalarySheet sheet, CancellationToken ct)
    {
        var lines = await LinesAsync(db, sheet.Id, ct);
        var payments = await db.SalarySheetPayments.Where(p => p.SheetId == sheet.Id).Select(p => new { p.Amount, p.PaidAt }).ToListAsync(ct);
        sheet.PaidTotal = payments.Sum(p => p.Amount);
        sheet.PaidAt = payments.Count == 0 ? null : payments.Max(p => p.PaidAt);
        sheet.Status = payments.Count == 0 ? DisbursementStatus.NotDisbursed
            : lines.All(l => l.IsPaid) ? DisbursementStatus.Disbursed
            : DisbursementStatus.PartiallyDisbursed;
        if (sheet.Status == DisbursementStatus.NotDisbursed) sheet.PaymentTxnId = null;

        var paidEmployees = lines.Where(l => l.IsPaid && sheet.PaidTotal > 0).Select(l => l.Line.EmployeeId).ToHashSet();
        foreach (var r in await db.Rewards.Where(r => r.SalarySheetId == sheet.Id).ToListAsync(ct))
            r.Status = paidEmployees.Contains(r.EmployeeId) ? PayStatus.Paid : PayStatus.NotPaid;
    }
}

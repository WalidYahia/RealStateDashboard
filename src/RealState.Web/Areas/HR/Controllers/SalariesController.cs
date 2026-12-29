using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Accounting;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Hr.Models;

namespace RealState.Web.Areas.Hr.Controllers;

/// <summary>
/// الرواتب — monthly salary sheets (كشوف الرواتب). A sheet is built for a salary month from the active employees
/// (see <see cref="HrPayroll"/>), saved as «لم يُصرف» and posted as an accrual; it's paid from the Expenses page
/// (البند: رواتب), which turns it «تم الصرف». An unpaid sheet can be re-calculated or deleted; a paid one is locked.
/// Saving deducts the advance installments it includes (marked paid) and takes the «مع الراتب» rewards (paid with it).
/// </summary>
[Area("Hr")]
[Authorize(Policy = PermissionNames.SalariesView)]
public class SalariesController : Controller
{
    private readonly IApplicationDbContext _db;
    private readonly IAccountingService _accounting;
    private readonly ICurrentUserService _currentUser;
    public SalariesController(IApplicationDbContext db, IAccountingService accounting, ICurrentUserService currentUser)
    {
        _db = db; _accounting = accounting; _currentUser = currentUser;
    }

    private bool Can(string permission) => User.HasClaim("permission", permission);

    // ---------- List ----------
    public async Task<IActionResult> Index(int? year, CancellationToken ct) => View(await BuildListAsync(year, ct));

    [HttpGet]
    public async Task<IActionResult> PrintList(int? year, CancellationToken ct)
    {
        ViewBag.TenantId = _currentUser.TenantId;
        return View(await BuildListAsync(year, ct));
    }

    private async Task<SalarySheetListVm> BuildListAsync(int? year, CancellationToken ct)
    {
        var q = _db.SalarySheets.AsQueryable();
        if (year is int y) q = q.Where(s => s.Year == y);
        var sheets = await q.OrderByDescending(s => s.Year).ThenByDescending(s => s.Month)
            .Select(s => new SalarySheetRow
            {
                Id = s.Id, Year = s.Year, Month = s.Month, PeriodFrom = s.PeriodFrom, PeriodTo = s.PeriodTo, Total = s.Total,
                Status = s.Status, PaidAt = s.PaidAt, PaidTotal = s.PaidTotal, Employees = s.Lines.Count()
            }).ToListAsync(ct);
        foreach (var s in sheets) s.Label = HrPayroll.MonthLabel(s.Year, s.Month);
        return new SalarySheetListVm
        {
            Rows = sheets, Year = year,
            Years = await _db.SalarySheets.Select(s => s.Year).Distinct().OrderByDescending(x => x).ToListAsync(ct)
        };
    }

    // ---------- Add (choose the month → the computed sheet → save) ----------
    [HttpGet]
    public async Task<IActionResult> New(string? month, string? group, string? sortBy, string? sortDir, CancellationToken ct)
    {
        if (!Can(PermissionNames.SalariesCreate)) return Forbid();
        var settings = await HrSalary.EnsureSettingsAsync(_db, ct);
        var vm = new SalaryBuildVm { MonthStartDay = settings.MonthStartDay, View = SalaryView.Parse(group, sortBy, sortDir, SalaryView.BuildColumns) };
        if (TryParseMonth(month, out var y, out var m))
        {
            vm.Year = y; vm.Month = m; vm.MonthLabel = HrPayroll.MonthLabel(y, m);
            vm.ExistingSheetId = await _db.SalarySheets.Where(s => s.Year == y && s.Month == m).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
            (vm.PeriodFrom, vm.PeriodTo) = HrPayroll.PeriodOf(y, m, settings.MonthStartDay);
            if (vm.ExistingSheetId is null)
                vm.Lines = vm.View.Arrange(await HrPayroll.BuildAsync(_db, vm.PeriodFrom.Value, vm.PeriodTo.Value, null, null, ct));
        }
        vm.Months = await MonthOptionsAsync(settings.MonthStartDay, vm.Year, vm.Month, ct);
        return View("Build", vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(int year, int month, CancellationToken ct)
    {
        if (!Can(PermissionNames.SalariesCreate)) return Forbid();
        if (month is < 1 or > 12 || year is < 2000 or > 2100) return BadRequest();
        var label = HrPayroll.MonthLabel(year, month);
        if (await _db.SalarySheets.FirstOrDefaultAsync(s => s.Year == year && s.Month == month, ct) is { } existing)
        {
            TempData["ErrorMessage"] = $"يوجد كشف رواتب لشهر {label} بالفعل.";
            return RedirectToAction(nameof(Details), new { id = existing.Id });
        }

        var settings = await HrSalary.EnsureSettingsAsync(_db, ct);
        var (from, to) = HrPayroll.PeriodOf(year, month, settings.MonthStartDay);
        var sheet = new SalarySheet { Year = year, Month = month, PeriodFrom = from, PeriodTo = to };
        var lines = await HrPayroll.BuildAsync(_db, from, to, null, null, ct);
        if (lines.Count == 0)
        {
            TempData["ErrorMessage"] = "لا يوجد موظفون نشطون لإنشاء كشف رواتب.";
            return RedirectToAction(nameof(New), new { month = $"{year:D4}-{month:D2}" });
        }
        _db.SalarySheets.Add(sheet);
        await ApplyLinesAsync(sheet, lines, ct);

        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            TempData["ErrorMessage"] = $"تعذّر الحفظ — قد يكون كشف شهر {label} أُضيف من جلسة أخرى.";
            return RedirectToAction(nameof(Index));
        }
        TempData["StatusMessage"] = $"تم حفظ رواتب شهر {label} ({lines.Count} موظف) بإجمالي {sheet.Total:N2} ج.م — «لم يُصرف». تُصرف من صفحة المصروفات (البند: رواتب).";
        return RedirectToAction(nameof(Details), new { id = sheet.Id });
    }

    // ---------- Re-calculate an unpaid sheet ----------
    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, string? group, string? sortBy, string? sortDir, CancellationToken ct)
    {
        if (!Can(PermissionNames.SalariesEdit)) return Forbid();
        var sheet = await _db.SalarySheets.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (sheet is null) return NotFound();
        if (sheet.Status != DisbursementStatus.NotDisbursed) return Locked(sheet, "تعديل");
        var settings = await HrSalary.EnsureSettingsAsync(_db, ct);
        var (from, to) = HrPayroll.PeriodOf(sheet.Year, sheet.Month, settings.MonthStartDay);
        var view = SalaryView.Parse(group, sortBy, sortDir, SalaryView.BuildColumns);
        var vm = new SalaryBuildVm
        {
            SheetId = sheet.Id, Year = sheet.Year, Month = sheet.Month, MonthLabel = HrPayroll.MonthLabel(sheet.Year, sheet.Month),
            PeriodFrom = from, PeriodTo = to, MonthStartDay = settings.MonthStartDay, View = view,
            Lines = view.Arrange(await HrPayroll.BuildAsync(_db, from, to, sheet.Id, null, ct))
        };
        return View("Build", vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(Guid id, CancellationToken ct)
    {
        if (!Can(PermissionNames.SalariesEdit)) return Forbid();
        var sheet = await _db.SalarySheets.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (sheet is null) return NotFound();
        if (sheet.Status != DisbursementStatus.NotDisbursed) return Locked(sheet, "تعديل");

        var settings = await HrSalary.EnsureSettingsAsync(_db, ct);
        (sheet.PeriodFrom, sheet.PeriodTo) = HrPayroll.PeriodOf(sheet.Year, sheet.Month, settings.MonthStartDay);
        // Built before releasing: what this sheet took still counts for it (see HrPayroll.BuildAsync).
        var lines = await HrPayroll.BuildAsync(_db, sheet.PeriodFrom, sheet.PeriodTo, sheet.Id, null, ct);
        await ReleaseAsync(sheet.Id, ct);
        await RemoveLinesAsync(sheet.Id, ct);
        await ApplyLinesAsync(sheet, lines, ct);
        sheet.UpdatedAt = ClientTime.Now;
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم تعديل (إعادة احتساب) رواتب شهر {HrPayroll.MonthLabel(sheet.Year, sheet.Month)} — الإجمالي {sheet.Total:N2} ج.م.";
        return RedirectToAction(nameof(Details), new { id = sheet.Id });
    }

    // ---------- Delete an unpaid sheet ----------
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        if (!Can(PermissionNames.SalariesDelete)) return Forbid();
        var sheet = await _db.SalarySheets.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (sheet is null) return RedirectToAction(nameof(Index));
        if (sheet.Status != DisbursementStatus.NotDisbursed) return Locked(sheet, "حذف");
        await ReleaseAsync(sheet.Id, ct);
        await RemoveLinesAsync(sheet.Id, ct);
        await _accounting.RemoveObligationAsync(AccountingSources.SalarySheet, sheet.Id, ct);   // the accrual entry
        _db.SalarySheets.Remove(sheet);
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم حذف كشف رواتب شهر {HrPayroll.MonthLabel(sheet.Year, sheet.Month)} وعكس قيد استحقاقه، وأُعيدت أقساط السلف والمكافآت المرتبطة به.";
        return RedirectToAction(nameof(Index));
    }

    // ---------- Details ----------
    public async Task<IActionResult> Details(Guid id, SalaryViewQuery query, CancellationToken ct)
    {
        var vm = await BuildDetailsAsync(id, query, ct);
        return vm is null ? NotFound() : View(vm);
    }

    /// <summary>One employee's details on a saved sheet (popup).</summary>
    [HttpGet]
    public async Task<IActionResult> LineDetails(Guid id, CancellationToken ct)
    {
        var vm = await LineDetailsAsync(id, ct);
        return vm is null ? NotFound() : PartialView("_LineDetails", vm);
    }

    /// <summary>One employee's details while adding / re-calculating a month (popup) — computed as the sheet would be.</summary>
    [HttpGet]
    public async Task<IActionResult> PreviewLine(int year, int month, Guid employeeId, Guid? sheetId, CancellationToken ct)
    {
        if (!Can(PermissionNames.SalariesCreate) && !Can(PermissionNames.SalariesEdit)) return Forbid();
        if (month is < 1 or > 12) return BadRequest();
        var settings = await HrSalary.EnsureSettingsAsync(_db, ct);
        var (from, to) = HrPayroll.PeriodOf(year, month, settings.MonthStartDay);
        var line = (await HrPayroll.BuildAsync(_db, from, to, sheetId, employeeId, ct)).FirstOrDefault();
        if (line is null) return NotFound();
        return PartialView("_LineDetails", new SalaryLineDetailsVm
        {
            Line = line, MonthLabel = HrPayroll.MonthLabel(year, month), PeriodFrom = from, PeriodTo = to
        });
    }

    // ---------- Prints ----------
    /// <summary>طباعة تفصيلية: code, name, department, basic salary, incentives, additions, deductions, advance repayment, net.
    /// Filtered, grouped and sorted as the page it was opened from (<see cref="SalaryView"/>), like all the prints / Excel.</summary>
    [HttpGet]
    public async Task<IActionResult> PrintDetailed(Guid id, SalaryViewQuery query, CancellationToken ct)
    {
        var vm = await BuildDetailsAsync(id, query, ct);
        if (vm is null) return NotFound();
        ViewBag.TenantId = _currentUser.TenantId;
        return View(vm);
    }

    /// <summary>طباعة: code, name, department, net salary (same filters / grouping / sorting).</summary>
    [HttpGet]
    public async Task<IActionResult> Print(Guid id, SalaryViewQuery query, CancellationToken ct)
    {
        var vm = await BuildDetailsAsync(id, query, ct);
        if (vm is null) return NotFound();
        ViewBag.TenantId = _currentUser.TenantId;
        return View(vm);
    }

    /// <summary>Excel of the sheet — the same columns and options as the prints (<paramref name="detailed"/> = تفصيلي).</summary>
    [HttpGet]
    public async Task<IActionResult> Excel(Guid id, bool detailed, SalaryViewQuery query, CancellationToken ct)
    {
        var vm = await BuildDetailsAsync(id, query, ct);
        if (vm is null) return NotFound();

        var headers = detailed
            ? new[] { "#", "الكود", "الاسم", "القسم", "الموقع", "الراتب الأساسي", "الحوافز والعمولات", "إضافات", "استقطاعات", "سداد سلفة", "الراتب المستحق" }
            : new[] { "#", "الكود", "الاسم", "القسم", "الموقع", "الراتب المستحق" };
        object?[] Row(int? n, SalarySheetLine l) => detailed
            ? new object?[] { n, l.EmployeeCode, l.EmployeeName, l.Department ?? SalaryView.NoDepartment, l.Branch ?? SalaryView.NoBranch, l.BasicSalary, l.Incentives, l.Additions, l.Deductions, l.AdvanceRepayment, l.NetSalary }
            : new object?[] { n, l.EmployeeCode, l.EmployeeName, l.Department ?? SalaryView.NoDepartment, l.Branch ?? SalaryView.NoBranch, l.NetSalary };
        object?[] Sum(string label, IReadOnlyCollection<SalarySheetLine> ls) => detailed
            ? new object?[] { null, label, null, null, null, ls.Sum(l => l.BasicSalary), ls.Sum(l => l.Incentives), ls.Sum(l => l.Additions), ls.Sum(l => l.Deductions), ls.Sum(l => l.AdvanceRepayment), ls.Sum(l => l.NetSalary) }
            : new object?[] { null, label, null, null, null, ls.Sum(l => l.NetSalary) };

        var rows = new List<IReadOnlyList<object?>>();
        var emphasized = new List<int>();
        var n = 1;
        if (vm.View.IsGrouped)
            foreach (var g in vm.Groups)
            {
                var ls = g.Lines;
                foreach (var l in ls) rows.Add(Row(n++, l));
                emphasized.Add(rows.Count);
                rows.Add(Sum($"إجمالي {vm.View.GroupWord}: {g.Name} ({ls.Count})", ls));
            }
        else
            foreach (var l in vm.Lines) rows.Add(Row(n++, l));

        var name = $"رواتب {vm.Label}{(detailed ? " تفصيلي" : "")}{(vm.View.FilterLabel is string fl ? " - " + fl.Replace(": ", " ").Replace(" · ", " - ") : "")}";
        foreach (var c in "\\/:*?\"<>|") name = name.Replace(c, '-');   // names typed by the user
        return RealState.Web.Common.Xlsx.File($"{name}.xlsx", $"رواتب {vm.Label}", headers, rows, Sum("الإجمالي", vm.Lines), emphasized);
    }

    /// <summary>One employee's salary slip with its details.</summary>
    [HttpGet]
    public async Task<IActionResult> PrintLine(Guid id, CancellationToken ct)
    {
        var vm = await LineDetailsAsync(id, ct);
        if (vm is null) return NotFound();
        ViewBag.TenantId = _currentUser.TenantId;
        return View(vm);
    }

    // ---------- helpers ----------
    private IActionResult Locked(SalarySheet sheet, string verb)
    {
        TempData["ErrorMessage"] = $"لا يمكن {verb} كشف رواتب شهر {HrPayroll.MonthLabel(sheet.Year, sheet.Month)} — صُرف منه (كليًا أو جزئيًا). احذف مصروفات صرفه من صفحة المصروفات أولًا.";
        HttpContext.Items[RealState.Web.Filters.ActivityLogFilter.SkipItem] = true;   // refused — nothing changed
        return RedirectToAction(nameof(Details), new { id = sheet.Id });
    }

    private static bool TryParseMonth(string? value, out int year, out int month)
    {
        year = month = 0;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var parts = value.Split('-');
        return parts.Length == 2 && int.TryParse(parts[0], out year) && int.TryParse(parts[1], out month)
               && month is >= 1 and <= 12 && year is >= 2000 and <= 2100;
    }

    /// <summary>The last 24 salary months up to the next one (newest first); months with a saved sheet are marked.</summary>
    private async Task<List<SelectListItem>> MonthOptionsAsync(int startDay, int? year, int? month, CancellationToken ct)
    {
        var (cy, cm) = HrPayroll.MonthOf(ClientTime.Today, startDay);
        var taken = (await _db.SalarySheets.Select(s => new { s.Year, s.Month }).ToListAsync(ct)).Select(s => s.Year * 100 + s.Month).ToHashSet();
        var first = new DateTime(cy, cm, 1).AddMonths(1);
        var list = new List<SelectListItem>();
        for (var i = 0; i < 26; i++)
        {
            var d = first.AddMonths(-i);
            var has = taken.Contains(d.Year * 100 + d.Month);
            list.Add(new SelectListItem
            {
                Value = $"{d.Year:D4}-{d.Month:D2}", Text = HrPayroll.MonthLabel(d.Year, d.Month) + (has ? " (محفوظ)" : ""),
                Selected = d.Year == year && d.Month == month
            });
        }
        return list;
    }

    /// <summary>Adds the lines to the sheet, takes their advance installments (paid) and rewards, and posts the accrual.</summary>
    private async Task ApplyLinesAsync(SalarySheet sheet, List<SalarySheetLine> lines, CancellationToken ct)
    {
        foreach (var l in lines)
        {
            l.SheetId = sheet.Id;
            foreach (var i in l.Items) i.LineId = l.Id;
            _db.SalarySheetLines.Add(l);
        }
        sheet.Total = lines.Sum(l => l.NetSalary);

        var paidOn = sheet.PeriodTo.Date > ClientTime.Today ? ClientTime.Today : sheet.PeriodTo.Date;
        var repIds = lines.SelectMany(l => l.Items).Where(i => i.Kind == SalaryItemKind.AdvanceRepayment && i.RefId != null).Select(i => i.RefId!.Value).ToList();
        foreach (var r in await _db.AdvanceRepayments.Where(r => repIds.Contains(r.Id)).ToListAsync(ct))
        {
            r.SalarySheetId = sheet.Id; r.Status = PayStatus.Paid; r.PaidDate = paidOn;
        }
        var rewardIds = lines.SelectMany(l => l.Items).Where(i => i.Kind == SalaryItemKind.Reward && i.RefId != null).Select(i => i.RefId!.Value).ToList();
        foreach (var r in await _db.Rewards.Where(r => rewardIds.Contains(r.Id)).ToListAsync(ct))
            r.SalarySheetId = sheet.Id;

        // Dr الرواتب والمكافآت / Cr سلف الموظفين (withheld installments) / Cr رواتب مستحقة الدفع — dated the month's end (today at most).
        await _accounting.SyncSalarySheetAsync(sheet, lines, paidOn, ct);
    }

    /// <summary>Gives back what the sheet took: its advance installments return to «لم يُسدَّد», its rewards to the pool.</summary>
    private async Task ReleaseAsync(Guid sheetId, CancellationToken ct)
    {
        foreach (var r in await _db.AdvanceRepayments.Where(r => r.SalarySheetId == sheetId).ToListAsync(ct))
        {
            r.SalarySheetId = null; r.Status = PayStatus.NotPaid; r.PaidDate = null;
        }
        foreach (var r in await _db.Rewards.Where(r => r.SalarySheetId == sheetId).ToListAsync(ct))
        {
            r.SalarySheetId = null; r.Status = PayStatus.NotPaid;
        }
    }

    private async Task RemoveLinesAsync(Guid sheetId, CancellationToken ct)
    {
        var lineIds = await _db.SalarySheetLines.Where(l => l.SheetId == sheetId).Select(l => l.Id).ToListAsync(ct);
        _db.SalarySheetItems.RemoveRange(await _db.SalarySheetItems.Where(i => lineIds.Contains(i.LineId)).ToListAsync(ct));
        _db.SalarySheetLines.RemoveRange(await _db.SalarySheetLines.Where(l => l.SheetId == sheetId).ToListAsync(ct));
    }

    private async Task<SalarySheetDetailsVm?> BuildDetailsAsync(Guid id, SalaryViewQuery query, CancellationToken ct)
    {
        var sheet = await _db.SalarySheets.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct);
        if (sheet is null) return null;
        var vm = new SalarySheetDetailsVm
        {
            Sheet = sheet, Label = HrPayroll.MonthLabel(sheet.Year, sheet.Month),
            PaidByLine = await RealState.Web.Areas.Hr.SalaryPayments.PaidByLineAsync(_db, id, ct)
        };
        var all = await _db.SalarySheetLines.AsNoTracking().Where(l => l.SheetId == id).ToListAsync(ct);
        vm.AllCount = all.Count;
        vm.DepartmentOptions = SalaryView.DepartmentOptions(all);
        vm.BranchOptions = SalaryView.BranchOptions(all);
        // A name that isn't on this sheet (an old link) filters nothing.
        vm.View = SalaryView.Parse(query.Group, query.SortBy, query.SortDir, SalaryView.SheetColumns,
            vm.DepartmentOptions.Any(o => o.Value == query.Department) ? query.Department : null,
            vm.BranchOptions.Any(o => o.Value == query.Branch) ? query.Branch : null);
        vm.Lines = vm.View.Arrange(all, vm.PaidByLine);
        // The expenses that paid it (each: how much, how many employees).
        var shares = await _db.SalarySheetPayments.AsNoTracking().Where(p => p.SheetId == id)
            .GroupBy(p => p.TxnId).Select(g => new { TxnId = g.Key, Amount = g.Sum(x => x.Amount), Count = g.Count() }).ToListAsync(ct);
        var txnIds = shares.Select(x => x.TxnId).ToList();
        var txns = await _db.SafeTransactions.AsNoTracking().Where(t => txnIds.Contains(t.Id))
            .Select(t => new { t.Id, t.Serial, t.OccurredAt, t.Description, Safe = _db.Safes.Where(s => s.Id == t.SafeId).Select(s => s.Name).FirstOrDefault() })
            .ToListAsync(ct);
        vm.Payments = txns.Select(t =>
        {
            var sh = shares.First(x => x.TxnId == t.Id);
            return new SalarySheetPaymentRow { TxnId = t.Id, Serial = t.Serial, Date = t.OccurredAt, Safe = t.Safe, Description = t.Description, Amount = sh.Amount, Employees = sh.Count };
        }).OrderBy(p => p.Date).ThenBy(p => p.Serial).ToList();
        return vm;
    }

    private async Task<SalaryLineDetailsVm?> LineDetailsAsync(Guid lineId, CancellationToken ct)
    {
        var line = await _db.SalarySheetLines.AsNoTracking().Include(l => l.Items).FirstOrDefaultAsync(l => l.Id == lineId, ct);
        if (line is null) return null;
        var sheet = await _db.SalarySheets.AsNoTracking().FirstAsync(s => s.Id == line.SheetId, ct);
        line.Items = line.Items.OrderBy(i => i.Kind).ThenBy(i => i.Date).ToList();
        var paid = await _db.SalarySheetPayments.Where(p => p.LineId == line.Id).SumAsync(p => (decimal?)p.Amount, ct) ?? 0;
        var due = new RealState.Web.Areas.Hr.SalaryPayments.LineDue(line, paid);
        return new SalaryLineDetailsVm
        {
            Line = line, MonthLabel = HrPayroll.MonthLabel(sheet.Year, sheet.Month), PeriodFrom = sheet.PeriodFrom, PeriodTo = sheet.PeriodTo,
            IsSaved = true, Status = due.State, Paid = paid, Remaining = due.Remaining
        };
    }
}

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Hr.Models;

namespace RealState.Web.Areas.Hr.Controllers;

/// <summary>
/// الحضور والانصراف — attendance punches (<see cref="AttendanceRecord"/>), entered manually for one or several employees or
/// imported from the attendance sheet (columns / time format from إعدادات الرواتب, rows linked by employee code).
/// The list shows one row per employee-day: first check-in, last check-out and the hours between them.
/// </summary>
[Area("Hr")]
[Authorize(Policy = PermissionNames.HrView)]
public class AttendanceController : Controller
{
    private const long MaxFileBytes = 15 * 1024 * 1024;
    private readonly IApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public AttendanceController(IApplicationDbContext db, ICurrentUserService currentUser) { _db = db; _currentUser = currentUser; }

    private bool CanManage() => User.HasClaim("permission", PermissionNames.HrManage);

    // ---------- List / print / Excel ----------
    public async Task<IActionResult> Index(DateTime? from, DateTime? to, Guid? employeeId, CancellationToken ct)
    {
        ViewData["CanManage"] = CanManage();
        return View(await BuildListAsync(from, to, employeeId, ct));
    }

    /// <summary>طباعة عادية — one line per employee-day, in the order chosen in «الترتيب».</summary>
    [HttpGet]
    public async Task<IActionResult> PrintList(DateTime? from, DateTime? to, Guid? employeeId, string? sortBy, string? sortDir, CancellationToken ct)
    {
        ViewBag.TenantId = _currentUser.TenantId;
        var vm = await BuildListAsync(from, to, employeeId, ct);
        vm.Sort = AttendanceSort.Parse(sortBy, sortDir);
        vm.Rows = vm.Sort.Order(vm.Rows);
        return View(vm);
    }

    /// <summary>
    /// طباعة شهرية — the fingerprint-device layout («Staff's On-Duty/Off-Duty»): a block per employee with the period's days,
    /// ten per row, and each day's in-out times. Every active employee is printed, also one without any punches.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> PrintMonthly(DateTime? from, DateTime? to, Guid? employeeId, string? sortBy, string? sortDir, CancellationToken ct)
    {
        var list = await BuildListAsync(from, to, employeeId, ct);
        var today = ClientTime.Today;
        // An open-ended filter prints the days that have punches; at most a year.
        var end = (list.To ?? (list.Rows.Count > 0 ? list.Rows.Max(r => r.Date) : today)).Date;
        var start = (list.From ?? (list.Rows.Count > 0 ? list.Rows.Min(r => r.Date) : end)).Date;
        if (start > end) start = end;
        if ((end - start).Days >= MaxMonthlyDays) start = end.AddDays(1 - MaxMonthlyDays);

        var days = list.Rows.ToLookup(r => r.EmployeeId);
        var sort = AttendanceSort.Parse(sortBy, sortDir);
        var employees = await _db.Employees.AsNoTracking()
            .Where(e => e.IsActive && (employeeId == null || e.Id == employeeId))
            .Select(e => new AttendanceMonthlyEmployee
            {
                EmployeeId = e.Id, Code = e.Code, Name = e.FullName,
                Department = e.Department != null ? e.Department.Name : null, Branch = e.Branch != null ? e.Branch.Name : null
            }).ToListAsync(ct);
        foreach (var e in employees)
            e.Days = days[e.EmployeeId].Where(r => r.Date >= start && r.Date <= end).ToDictionary(r => r.Date);

        return View(new AttendanceMonthlyVm
        {
            Company = await _db.Tenants.Where(t => t.Id == _currentUser.TenantId).Select(t => t.Name).FirstOrDefaultAsync(ct) ?? "",
            From = start, To = end, Today = today, Sort = sort, Employees = sort.OrderEmployees(employees)
        });
    }

    private const int MaxMonthlyDays = 366;

    [HttpGet]
    public async Task<IActionResult> Excel(DateTime? from, DateTime? to, Guid? employeeId, string? sortBy, string? sortDir, CancellationToken ct)
    {
        var vm = await BuildListAsync(from, to, employeeId, ct);
        var headers = new[] { "التاريخ", "الكود", "الاسم", "القسم", "الموقع", "الحضور", "الانصراف", "إجمالي ساعات العمل" };
        var rows = AttendanceSort.Parse(sortBy, sortDir).Order(vm.Rows).Select(r => (IReadOnlyList<object?>)new object?[]
        {
            AppCulture.Day(r.Date), r.Code, r.Name, r.Department, r.Branch, T(r.In), T(r.Out), H(r.Worked)
        });
        var totals = new object?[] { "الإجمالي", null, null, null, null, null, null, H(vm.TotalWorked) };
        return Common.Xlsx.File($"الحضور والانصراف {ClientTime.Now:yyyy-MM-dd}.xlsx", "الحضور", headers, rows, totals);
    }

    public static string T(TimeSpan? t) => t is TimeSpan v ? v.ToString(@"hh\:mm") : "—";
    /// <summary>Hours as h:mm (e.g. 8:30, 176:15).</summary>
    public static string H(TimeSpan? t) => t is TimeSpan v ? $"{(int)v.TotalHours}:{v.Minutes:D2}" : "—";

    private async Task<AttendanceListVm> BuildListAsync(DateTime? from, DateTime? to, Guid? employeeId, CancellationToken ct)
    {
        var settings = await HrSalary.EnsureSettingsAsync(_db, ct);
        // A fresh open shows the current salary month.
        if (Request.Query.Count == 0) (from, to) = HrSalary.PeriodOf(ClientTime.Today, settings.MonthStartDay);

        var employees = await _db.Employees.AsNoTracking().Where(e => e.IsActive).OrderBy(e => e.FullName)
            .Select(e => new
            {
                e.Id, e.FullName, e.Code,
                Department = e.Department != null ? e.Department.Name : null, Branch = e.Branch != null ? e.Branch.Name : null
            }).ToListAsync(ct);
        var byId = employees.ToDictionary(e => e.Id);

        var q = _db.AttendanceRecords.AsNoTracking().Where(a => _db.Employees.Any(e => e.Id == a.EmployeeId && e.IsActive));
        if (from.HasValue) { var f = from.Value.Date; q = q.Where(a => a.Date >= f); }
        if (to.HasValue) { var t = to.Value.Date; q = q.Where(a => a.Date <= t); }
        if (employeeId.HasValue) q = q.Where(a => a.EmployeeId == employeeId);
        var records = await q.ToListAsync(ct);

        var rows = ToDayRows(records, id => byId.TryGetValue(id, out var e) ? (e.Code, e.FullName) : null)
            .OrderByDescending(r => r.Date).ThenBy(r => r.Name).ToList();
        foreach (var r in rows)
            if (byId.TryGetValue(r.EmployeeId, out var e)) { r.Department = e.Department; r.Branch = e.Branch; }

        return new AttendanceListVm
        {
            Rows = rows, From = from, To = to, EmployeeId = employeeId, MonthStartDay = settings.MonthStartDay,
            EmployeeName = employeeId is Guid id ? byId.GetValueOrDefault(id)?.FullName : null,
            Employees = employees.Select(e => new SelectListItem { Value = e.Id.ToString(), Text = $"{e.FullName} — {e.Code}" }).ToList()
        };
    }

    /// <summary>Punches → one row per employee-day (first check-in, last check-out). Shared with the employee report.</summary>
    internal static IEnumerable<AttendanceDayRow> ToDayRows(IEnumerable<AttendanceRecord> records, Func<Guid, (string Code, string Name)?> employee) =>
        records.GroupBy(a => new { a.EmployeeId, Day = a.Date.Date }).Select(g =>
        {
            var emp = employee(g.Key.EmployeeId);
            var ins = g.Where(a => a.Direction == AttendanceDirection.In).Select(a => a.Time).ToList();
            var outs = g.Where(a => a.Direction == AttendanceDirection.Out).Select(a => a.Time).ToList();
            return new AttendanceDayRow
            {
                Date = g.Key.Day, EmployeeId = g.Key.EmployeeId,
                Code = emp?.Code ?? g.First().EmployeeCode, Name = emp?.Name ?? "—",
                In = ins.Count > 0 ? ins.Min() : null, Out = outs.Count > 0 ? outs.Max() : null,
                Punches = g.Count(), FromSheet = g.Any(a => a.Source == AttendanceSource.Sheet)
            };
        });

    // ---------- Manual entry (one employee) / edit one day ----------
    [HttpGet]
    public async Task<IActionResult> ManualForm(Guid? employeeId, DateTime? date, CancellationToken ct)
    {
        if (!CanManage()) return Forbid();
        var m = new AttendanceManualFormModel { EmployeeId = employeeId };
        if (employeeId is Guid eid && date is DateTime d)
        {
            var day = d.Date;
            var recs = await _db.AttendanceRecords.Where(a => a.EmployeeId == eid && a.Date == day).ToListAsync(ct);
            m.IsEdit = true;
            m.Date = day;
            m.TimeIn = recs.Where(a => a.Direction == AttendanceDirection.In).Select(a => (TimeSpan?)a.Time).Min();
            m.TimeOut = recs.Where(a => a.Direction == AttendanceDirection.Out).Select(a => (TimeSpan?)a.Time).Max();
        }
        return PartialView("_ManualForm", await FillManualAsync(m, ct));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ManualForm(AttendanceManualFormModel model, CancellationToken ct)
    {
        if (!CanManage()) return Forbid();
        if (!model.IsEdit && model.TimeIn is null && model.TimeOut is null)
            ModelState.AddModelError(nameof(model.TimeIn), "أدخل وقت الحضور أو الانصراف.");
        var emp = model.EmployeeId is Guid eid ? await _db.Employees.FirstOrDefaultAsync(e => e.Id == eid && e.IsActive, ct) : null;
        if (model.EmployeeId.HasValue && emp is null) ModelState.AddModelError(nameof(model.EmployeeId), "الموظف غير موجود أو غير نشط.");
        if (!ModelState.IsValid) return PartialView("_ManualForm", await FillManualAsync(model, ct));

        var day = model.Date!.Value.Date;
        var existing = await _db.AttendanceRecords.Where(a => a.EmployeeId == emp!.Id && a.Date == day).ToListAsync(ct);
        // A given time replaces the day's punches of that direction; editing a day also clears an emptied time.
        void Set(AttendanceDirection dir, TimeSpan? time)
        {
            if (time is null && !model.IsEdit) return;
            _db.AttendanceRecords.RemoveRange(existing.Where(a => a.Direction == dir));
            if (time is TimeSpan t)
                _db.AttendanceRecords.Add(new AttendanceRecord
                {
                    EmployeeId = emp!.Id, EmployeeCode = emp.Code, Date = day, Direction = dir,
                    Time = new TimeSpan(t.Hours, t.Minutes, 0), Source = AttendanceSource.Manual
                });
        }
        Set(AttendanceDirection.In, model.TimeIn);
        Set(AttendanceDirection.Out, model.TimeOut);
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = (model.IsEdit ? "تم تحديث حضور" : "تم تسجيل حضور") + $" «{emp!.FullName}» يوم {AppCulture.Day(day)}.";
        return Json(new { ok = true });
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.HrManage)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteDay(Guid employeeId, DateTime date, string? returnUrl, CancellationToken ct)
    {
        var day = date.Date;
        var recs = await _db.AttendanceRecords.Where(a => a.EmployeeId == employeeId && a.Date == day).ToListAsync(ct);
        if (recs.Count > 0)
        {
            _db.AttendanceRecords.RemoveRange(recs);
            await _db.SaveChangesAsync(ct);
            TempData["StatusMessage"] = $"تم حذف حركات يوم {AppCulture.Day(day)} ({recs.Count}).";
        }
        // Back to the same filtered list.
        return Redirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : Url.Action(nameof(Index))!);
    }

    private async Task<AttendanceManualFormModel> FillManualAsync(AttendanceManualFormModel m, CancellationToken ct)
    {
        m.Employees = await _db.Employees.Where(e => e.IsActive || e.Id == m.EmployeeId).OrderBy(e => e.FullName)
            .Select(e => new SelectListItem { Value = e.Id.ToString(), Text = e.FullName + " — " + e.Code }).ToListAsync(ct);
        return m;
    }

    // ---------- Import from the attendance sheet (one employee or everyone in the sheet) ----------
    [HttpGet]
    public async Task<IActionResult> ImportForm(CancellationToken ct)
    {
        if (!CanManage()) return Forbid();
        return PartialView("_ImportForm", new AttendanceImportFormModel
        {
            Settings = await HrSalary.EnsureSettingsAsync(_db, ct),
            Employees = await _db.Employees.Where(e => e.IsActive).OrderBy(e => e.FullName)
                .Select(e => new SelectListItem { Value = e.Id.ToString(), Text = e.FullName + " — " + e.Code }).ToListAsync(ct)
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxFileBytes + 1024 * 1024)]
    public async Task<IActionResult> Import(IFormFile? file, Guid? employeeId, CancellationToken ct)
    {
        if (!CanManage()) return Forbid();
        if (file is { Length: > MaxFileBytes }) return Json(new { ok = false, error = "حجم الملف أكبر من 15 ميجابايت." });
        var settings = await HrSalary.EnsureSettingsAsync(_db, ct);
        var (rows, error) = AttendanceSheet.Read(file, settings);
        if (rows is null) return Json(new { ok = false, error });

        // Employees by code (trimmed, case-insensitive) — optionally only the chosen one.
        var employees = await _db.Employees.Where(e => e.IsActive && (employeeId == null || e.Id == employeeId)).ToListAsync(ct);
        var byCode = employees.GroupBy(e => e.Code.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var valid = rows.Where(r => r.Error is null).ToList();
        var matched = valid.Where(r => byCode.ContainsKey(r.Code.Trim())).ToList();
        var unknown = employeeId is null
            ? valid.Where(r => !byCode.ContainsKey(r.Code.Trim())).Select(r => r.Code.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : new List<string>();
        if (employeeId is not null && matched.Count == 0)
            return Json(new { ok = false, error = "لا توجد صفوف لكود هذا الموظف في الملف." });

        // Skip punches that already exist (re-importing the same sheet is safe).
        var keys = new HashSet<(Guid, DateTime, AttendanceDirection, TimeSpan)>();
        if (matched.Count > 0)
        {
            var ids = matched.Select(r => byCode[r.Code.Trim()].Id).Distinct().ToList();
            DateTime min = matched.Min(r => r.Date!.Value), max = matched.Max(r => r.Date!.Value);
            foreach (var a in await _db.AttendanceRecords.Where(a => ids.Contains(a.EmployeeId) && a.Date >= min && a.Date <= max)
                         .Select(a => new { a.EmployeeId, a.Date, a.Direction, a.Time }).ToListAsync(ct))
                keys.Add((a.EmployeeId, a.Date.Date, a.Direction, a.Time));
        }

        int added = 0, duplicates = 0;
        foreach (var r in matched)
        {
            var emp = byCode[r.Code.Trim()];
            void Add(AttendanceDirection dir, TimeSpan? time)
            {
                if (time is not TimeSpan t) return;
                t = new TimeSpan(t.Hours, t.Minutes, 0);
                if (!keys.Add((emp.Id, r.Date!.Value, dir, t))) { duplicates++; return; }
                _db.AttendanceRecords.Add(new AttendanceRecord
                {
                    EmployeeId = emp.Id, EmployeeCode = emp.Code, Date = r.Date!.Value, Direction = dir, Time = t, Source = AttendanceSource.Sheet
                });
                added++;
            }
            Add(AttendanceDirection.In, r.In);
            Add(AttendanceDirection.Out, r.Out);
        }
        await _db.SaveChangesAsync(ct);

        var parts = new List<string> { $"تم استيراد {added} حركة حضور / انصراف" };
        if (duplicates > 0) parts.Add($"تم تجاهل {duplicates} حركة مسجلة من قبل");
        if (unknown.Count > 0)
            parts.Add($"أكواد غير موجودة أو لموظفين غير نشطين ({unknown.Count}): " + string.Join("، ", unknown.Take(10)) + (unknown.Count > 10 ? " …" : ""));
        var bad = rows.Where(r => r.Error is not null).ToList();
        if (bad.Count > 0)
            parts.Add($"صفوف لم تُقرأ ({bad.Count}): " + string.Join("، ", bad.Take(8).Select(r => $"صف {r.RowNumber} ({r.Error})")) + (bad.Count > 8 ? " …" : ""));
        TempData[added == 0 && (unknown.Count > 0 || bad.Count > 0) ? "ErrorMessage" : "StatusMessage"] = string.Join(" — ", parts) + ".";
        return Json(new { ok = true });
    }
}

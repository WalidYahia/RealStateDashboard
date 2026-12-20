using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Hr.Models;

namespace RealState.Web.Areas.Hr.Controllers;

[Area("Hr")]
[Authorize(Policy = PermissionNames.HrView)]
public class HrController : Controller
{
    private readonly IApplicationDbContext _db;
    public HrController(IApplicationDbContext db) => _db = db;

    private bool CanManage() => User.HasClaim("permission", PermissionNames.HrManage);

    // ---------- Settings landing ----------
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var attendance = await EnsureAttendanceAsync(ct);
        await EnsureLateRulesAsync(ct);
        await HrBranches.EnsureDefaultAsync(_db, ct);
        await HrJobRoles.EnsureHeadAsync(_db, ct);
        var salary = await HrSalary.EnsureSettingsAsync(_db, ct);
        var vm = new HrSettingsVm
        {
            Salary = new SalarySettingsFormModel
            {
                MonthStartDay = salary.MonthStartDay, SheetCodeColumn = salary.SheetCodeColumn,
                SheetCheckInColumn = salary.SheetCheckInColumn, SheetCheckOutColumn = salary.SheetCheckOutColumn,
                SheetDateColumn = salary.SheetDateColumn, SheetTimeFormat = salary.SheetTimeFormat,
                ColumnOptions = AttendanceSheet.ColumnLetters().Select(l => new Microsoft.AspNetCore.Mvc.Rendering.SelectListItem(l, l)).ToList()
            },
            Branches = await _db.Branches.OrderBy(b => b.Number).ToListAsync(ct),
            BranchEmployees = await _db.Employees.Where(e => e.BranchId != null).GroupBy(e => e.BranchId!.Value)
                .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct),
            Departments = await _db.Departments.OrderBy(d => d.Name).ToListAsync(ct),
            DepartmentHeads = await DepartmentHeadsSync.HeadNamesAsync(_db, ct),
            Roles = await _db.JobRoles.OrderByDescending(r => r.IsDepartmentHead).ThenBy(r => r.Name).ToListAsync(ct),
            Attendance = new AttendanceFormModel
            {
                TimeIn = attendance.TimeIn, TimeOut = attendance.TimeOut,
                OvertimeEnabled = attendance.OvertimeEnabled, OvertimeNormalHours = attendance.OvertimeNormalHours
            },
            LateRules = await _db.LateDeductionRules.OrderBy(r => r.Bracket).ToListAsync(ct),
            Variables = await _db.HrVariables.OrderBy(v => v.Effect).ThenBy(v => v.Name).ToListAsync(ct),
            VariableUsage = await _db.EmployeeVariables.GroupBy(v => v.HrVariableId)
                .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct),
        };
        ViewData["CanManage"] = CanManage();
        return View(vm);
    }

    // ---------- Work locations / branches (المواقع والفروع) ----------
    [HttpGet]
    public async Task<IActionResult> BranchForm(Guid? id, CancellationToken ct)
    {
        if (!CanManage()) return Forbid();
        if (id is null) return PartialView("_BranchForm", new BranchFormModel());
        var b = await _db.Branches.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (b is null) return NotFound();
        return PartialView("_BranchForm", new BranchFormModel
        {
            Id = b.Id, Code = b.Code, Name = b.Name, Phone = b.Phone, Latitude = b.Latitude, Longitude = b.Longitude
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> BranchForm(BranchFormModel model, CancellationToken ct)
    {
        if (!CanManage()) return Forbid();
        if (await _db.Branches.AnyAsync(b => b.Id != model.Id && b.Name == model.Name, ct))
            ModelState.AddModelError(nameof(model.Name), "يوجد موقع / فرع بنفس الاسم.");
        // The location is optional, but it's both coordinates or neither.
        if (model.Latitude.HasValue != model.Longitude.HasValue)
            ModelState.AddModelError(nameof(model.Latitude), "أدخل خط العرض وخط الطول معًا، أو اتركهما فارغين.");
        else if (model.Latitude is double lat && model.Longitude is double lon && !RealState.Application.Common.GeoFence.IsValidPoint(lat, lon))
            ModelState.AddModelError(nameof(model.Latitude), "الإحداثيات غير صالحة.");
        if (!ModelState.IsValid) return PartialView("_BranchForm", model);
        Branch? branch;
        if (model.Id == Guid.Empty)
        {
            branch = new Branch { Number = await HrBranches.NextNumberAsync(_db, ct) };
            _db.Branches.Add(branch);
        }
        else
        {
            branch = await _db.Branches.FirstOrDefaultAsync(x => x.Id == model.Id, ct);
            if (branch is null) return NotFound();
        }
        branch.Name = model.Name;
        branch.Phone = model.Phone;
        branch.Latitude = model.Latitude is double la ? Math.Round(la, 7) : null;
        branch.Longitude = model.Longitude is double lo ? Math.Round(lo, 7) : null;
        await _db.SaveChangesAsync(ct);
        // Without a location, geofencing would lock the branch's employees out of mobile attendance — switch it off.
        if (!branch.HasLocation)
        {
            var fenced = await _db.Employees.Where(e => e.BranchId == branch.Id && e.GeoFenceEnabled).ToListAsync(ct);
            foreach (var e in fenced) e.GeoFenceEnabled = false;
            if (fenced.Count > 0)
            {
                await _db.SaveChangesAsync(ct);
                TempData["ErrorMessage"] = $"لا يوجد موقع جغرافي لـ«{branch.Name}»، فتم إيقاف التقييد الجغرافي لـ{fenced.Count} موظف.";
            }
        }
        TempData["StatusMessage"] = $"تم حفظ الموقع / الفرع «{model.Name}».";
        return Json(new { ok = true });
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.HrManage)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> BranchDelete(Guid id, CancellationToken ct)
    {
        var b = await _db.Branches.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (b is null) return Redirect(Url.Action(nameof(Index)) + "#branches");
        if (b.IsDefault)
            TempData["ErrorMessage"] = $"«{b.Name}» هو الموقع الافتراضي — لا يمكن حذفه.";
        else if (await _db.Employees.AnyAsync(e => e.BranchId == id, ct))
            TempData["ErrorMessage"] = "لا يمكن حذف موقع / فرع مرتبط بموظفين — انقلهم إلى موقع آخر أولًا.";
        else
        {
            _db.Branches.Remove(b);
            await _db.SaveChangesAsync(ct);
            TempData["StatusMessage"] = $"تم حذف الموقع / الفرع «{b.Name}».";
        }
        return Redirect(Url.Action(nameof(Index)) + "#branches");
    }

    // ---------- Departments ----------
    [HttpGet]
    public async Task<IActionResult> DepartmentForm(Guid? id, CancellationToken ct)
    {
        if (!CanManage()) return Forbid();
        ViewData["FormAction"] = "DepartmentForm";
        if (id is null) return PartialView("_NameForm", new NameFormModel { });
        var d = await _db.Departments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (d is null) return NotFound();
        return PartialView("_NameForm", new NameFormModel { Id = d.Id, Name = d.Name, IsActive = d.IsActive });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DepartmentForm(NameFormModel model, CancellationToken ct)
    {
        if (!CanManage()) return Forbid();
        ViewData["FormAction"] = "DepartmentForm";
        if (!ModelState.IsValid) return PartialView("_NameForm", model);
        if (model.Id == Guid.Empty) _db.Departments.Add(new Department { Name = model.Name, IsActive = model.IsActive });
        else { var d = await _db.Departments.FirstOrDefaultAsync(x => x.Id == model.Id, ct); if (d is null) return NotFound(); d.Name = model.Name; d.IsActive = model.IsActive; }
        await _db.SaveChangesAsync(ct);
        return Json(new { ok = true });
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.HrManage)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DepartmentDelete(Guid id, CancellationToken ct)
    {
        var d = await _db.Departments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (d is not null && !await _db.Employees.AnyAsync(e => e.DepartmentId == id, ct)) { await DepartmentHeadsSync.RemoveAsync(_db, null, d.Id, ct); _db.Departments.Remove(d); await _db.SaveChangesAsync(ct); }
        else if (d is not null) TempData["ErrorMessage"] = "لا يمكن حذف قسم مرتبط بموظفين.";
        return RedirectToAction(nameof(Index));
    }

    // ---------- Job roles ----------
    [HttpGet]
    public async Task<IActionResult> RoleForm(Guid? id, CancellationToken ct)
    {
        if (!CanManage()) return Forbid();
        ViewData["FormAction"] = "RoleForm";
        if (id is null) return PartialView("_NameForm", new NameFormModel { });
        var r = await _db.JobRoles.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null) return NotFound();
        if (r.IsDepartmentHead) return BadRequest("وظيفة «رئيس قسم» أساسية في النظام ولا يمكن تعديلها.");
        return PartialView("_NameForm", new NameFormModel { Id = r.Id, Name = r.Name, IsActive = r.IsActive, IsSalesperson = r.IsSalesperson });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RoleForm(NameFormModel model, CancellationToken ct)
    {
        if (!CanManage()) return Forbid();
        ViewData["FormAction"] = "RoleForm";
        if (model.Id != Guid.Empty && await _db.JobRoles.AnyAsync(r => r.Id == model.Id && r.IsDepartmentHead, ct))
            ModelState.AddModelError(string.Empty, "وظيفة «رئيس قسم» أساسية في النظام ولا يمكن تعديلها.");
        if (string.Equals(model.Name?.Trim(), HrJobRoles.HeadName, StringComparison.Ordinal))
            ModelState.AddModelError(nameof(model.Name), "«رئيس قسم» وظيفة أساسية موجودة بالفعل — اختر اسمًا آخر.");
        if (!ModelState.IsValid) return PartialView("_NameForm", model);
        if (model.Id == Guid.Empty) _db.JobRoles.Add(new JobRole { Name = model.Name, IsActive = model.IsActive, IsSalesperson = model.IsSalesperson });
        else { var r = await _db.JobRoles.FirstOrDefaultAsync(x => x.Id == model.Id, ct); if (r is null) return NotFound(); r.Name = model.Name; r.IsActive = model.IsActive; r.IsSalesperson = model.IsSalesperson; }
        await _db.SaveChangesAsync(ct);
        return Json(new { ok = true });
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.HrManage)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RoleDelete(Guid id, CancellationToken ct)
    {
        var r = await _db.JobRoles.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is { IsDepartmentHead: true })
        {
            TempData["ErrorMessage"] = "وظيفة «رئيس قسم» أساسية في النظام ولا يمكن حذفها.";
            return RedirectToAction(nameof(Index));
        }
        if (r is not null && !await _db.Employees.AnyAsync(e => e.JobRoleId == id, ct)) { _db.JobRoles.Remove(r); await _db.SaveChangesAsync(ct); }
        else if (r is not null) TempData["ErrorMessage"] = "لا يمكن حذف وظيفة مرتبطة بموظفين.";
        return RedirectToAction(nameof(Index));
    }

    // ---------- Variables (المتغيرات): خصم، جزاء، بونص، مأمورية … with their effect (+ / −) ----------
    [HttpGet]
    public async Task<IActionResult> VariableForm(Guid? id, CancellationToken ct)
    {
        if (!CanManage()) return Forbid();
        if (id is null) return PartialView("_VariableForm", new HrVariableFormModel());
        var v = await _db.HrVariables.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (v is null) return NotFound();
        return PartialView("_VariableForm", new HrVariableFormModel { Id = v.Id, Name = v.Name, Effect = v.Effect, IsActive = v.IsActive, Notes = v.Notes });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> VariableForm(HrVariableFormModel model, CancellationToken ct)
    {
        if (!CanManage()) return Forbid();
        model.Name = (model.Name ?? string.Empty).Trim();
        if (!Enum.IsDefined(model.Effect)) ModelState.AddModelError(nameof(model.Effect), "اختر التأثير.");
        if (await _db.HrVariables.AnyAsync(v => v.Id != model.Id && v.Name == model.Name, ct))
            ModelState.AddModelError(nameof(model.Name), "يوجد متغير بنفس الاسم.");
        if (!ModelState.IsValid) return PartialView("_VariableForm", model);
        if (model.Id == Guid.Empty)
            _db.HrVariables.Add(new HrVariable { Name = model.Name, Effect = model.Effect, IsActive = model.IsActive, Notes = model.Notes });
        else
        {
            var v = await _db.HrVariables.FirstOrDefaultAsync(x => x.Id == model.Id, ct);
            if (v is null) return NotFound();
            // Entries keep the effect they were saved with, so changing it only applies to new entries.
            v.Name = model.Name; v.Effect = model.Effect; v.IsActive = model.IsActive; v.Notes = model.Notes;
        }
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم حفظ المتغير «{model.Name}».";
        return Json(new { ok = true });
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.HrManage)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> VariableDelete(Guid id, CancellationToken ct)
    {
        var v = await _db.HrVariables.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (v is null) return Redirect(Url.Action(nameof(Index)) + "#vars");
        if (await _db.EmployeeVariables.AnyAsync(e => e.HrVariableId == id, ct))
            TempData["ErrorMessage"] = $"لا يمكن حذف «{v.Name}» — مستخدم في متغيرات الموظفين. يمكنك إيقافه بدلًا من ذلك.";
        else
        {
            _db.HrVariables.Remove(v);
            await _db.SaveChangesAsync(ct);
            TempData["StatusMessage"] = $"تم حذف المتغير «{v.Name}».";
        }
        return Redirect(Url.Action(nameof(Index)) + "#vars");
    }

    // ---------- Salary settings (إعدادات الرواتب): month start day + how to read the attendance sheet ----------
    [HttpPost]
    [Authorize(Policy = PermissionNames.HrManage)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSalarySettings([Bind(Prefix = "Salary")] SalarySettingsFormModel model, CancellationToken ct)
    {
        if (!Enum.IsDefined(model.SheetTimeFormat)) ModelState.AddModelError(nameof(model.SheetTimeFormat), "اختر صيغة الوقت.");
        // Sheet columns are Excel letters (A … AZ), each used once.
        string? L(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().ToUpperInvariant();
        model.SheetCodeColumn = L(model.SheetCodeColumn) ?? ""; model.SheetCheckInColumn = L(model.SheetCheckInColumn) ?? "";
        model.SheetCheckOutColumn = L(model.SheetCheckOutColumn) ?? ""; model.SheetDateColumn = L(model.SheetDateColumn);
        var cols = new[] { model.SheetCodeColumn, model.SheetCheckInColumn, model.SheetCheckOutColumn, model.SheetDateColumn }.OfType<string>().ToList();
        if (cols.Any(c => AttendanceSheet.ColumnIndex(c) < 0)) ModelState.AddModelError(string.Empty, "اختر أعمدة الشيت من القائمة (A، B، C …).");
        else if (cols.Distinct().Count() != cols.Count) ModelState.AddModelError(string.Empty, "لا يمكن اختيار نفس العمود لأكثر من حقل.");
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).Distinct());
            return Redirect(Url.Action(nameof(Index)) + "#salary");
        }
        var s = await HrSalary.EnsureSettingsAsync(_db, ct);
        s.MonthStartDay = model.MonthStartDay;
        s.SheetCodeColumn = model.SheetCodeColumn;
        s.SheetCheckInColumn = model.SheetCheckInColumn;
        s.SheetCheckOutColumn = model.SheetCheckOutColumn;
        s.SheetDateColumn = model.SheetDateColumn;
        s.SheetTimeFormat = model.SheetTimeFormat;
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = "تم حفظ إعدادات الرواتب.";
        return Redirect(Url.Action(nameof(Index)) + "#salary");
    }

    // ---------- Attendance settings (hidden from the settings page for now) ----------
    [HttpPost]
    [Authorize(Policy = PermissionNames.HrManage)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveAttendance(AttendanceFormModel model, CancellationToken ct)
    {
        var a = await EnsureAttendanceAsync(ct);
        a.TimeIn = model.TimeIn; a.TimeOut = model.TimeOut;
        a.OvertimeEnabled = model.OvertimeEnabled; a.OvertimeNormalHours = model.OvertimeNormalHours;
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = "تم حفظ إعدادات الحضور.";
        return Redirect(Url.Action(nameof(Index)) + "#att");
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.HrManage)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveLateRules(LateRulesFormModel model, CancellationToken ct)
    {
        await EnsureLateRulesAsync(ct);
        var rules = await _db.LateDeductionRules.ToListAsync(ct);
        foreach (var input in model.Rules ?? new())
        {
            var rule = rules.FirstOrDefault(r => r.Bracket == input.Bracket);
            if (rule is null) continue;
            rule.Fraction = input.Fraction;
            rule.IsActive = input.IsActive;
        }
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = "تم حفظ قواعد الخصم.";
        return Redirect(Url.Action(nameof(Index)) + "#att");
    }

    // ---------- helpers ----------
    private async Task<AttendanceSetting> EnsureAttendanceAsync(CancellationToken ct)
    {
        var a = await _db.AttendanceSettings.FirstOrDefaultAsync(ct);
        if (a is null) { a = new AttendanceSetting(); _db.AttendanceSettings.Add(a); await _db.SaveChangesAsync(ct); }
        return a;
    }

    private async Task EnsureLateRulesAsync(CancellationToken ct)
    {
        var existing = await _db.LateDeductionRules.Select(r => r.Bracket).ToListAsync(ct);
        var added = false;
        foreach (LateBracket b in Enum.GetValues<LateBracket>())
            if (!existing.Contains(b)) { _db.LateDeductionRules.Add(new LateDeductionRule { Bracket = b, Fraction = DeductionFraction.None, IsActive = false }); added = true; }
        if (added) await _db.SaveChangesAsync(ct);
    }
}

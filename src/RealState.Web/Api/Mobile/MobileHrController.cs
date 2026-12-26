using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Hr.Controllers;

namespace RealState.Web.Api.Mobile;

// ---------- DTOs ----------
/// <param name="Effect">"addition" | "deduction".</param>
public sealed record HrVariableDto(Guid Id, string Name, string Effect, bool IsActive, string? Notes, int Usage);
public sealed record HrEmployeeOptionDto(Guid Id, string Name, string Code, string? Department);
public sealed record EmployeeVariableDto(
    Guid Id, string Number, DateTimeOffset Date, Guid EmployeeId, string Employee, string? EmployeeCode,
    Guid HrVariableId, string Variable, string Effect, decimal Amount, string? Notes);
public sealed record EmployeeVariableListDto(
    IReadOnlyList<EmployeeVariableDto> Items, decimal TotalAdditions, decimal TotalDeductions, bool CanManage);
public sealed record EmployeeVariableOptionsDto(IReadOnlyList<HrEmployeeOptionDto> Employees, IReadOnlyList<HrVariableDto> Variables);

public sealed record HrDepartmentDto(Guid Id, string Name, int Employees, IReadOnlyList<string> Heads);
public sealed record HrRoleDto(Guid Id, string Name, bool IsSalesperson, bool IsDepartmentHead, int Employees);
public sealed record HrBranchDto(Guid Id, string Code, string Name, string? Phone, double? Latitude, double? Longitude, bool IsDefault, int Employees);
/// <param name="SheetTimeFormat">"h24" | "h12".</param>
public sealed record HrSalarySettingsDto(int MonthStartDay, string SheetCodeColumn, string SheetCheckInColumn,
    string SheetCheckOutColumn, string? SheetDateColumn, string SheetTimeFormat);
public sealed record HrSettingsDto(
    IReadOnlyList<HrDepartmentDto> Departments, IReadOnlyList<HrRoleDto> Roles, IReadOnlyList<HrBranchDto> Branches,
    IReadOnlyList<HrVariableDto> Variables, HrSalarySettingsDto Salary, IReadOnlyList<string> ColumnOptions, bool CanManage);

public sealed class EmployeeVariableInput
{
    /// <summary>Local date and time of the entry (default now).</summary>
    public DateTime? Date { get; set; }
    [Required(ErrorMessage = "الموظف مطلوب")] public Guid? EmployeeId { get; set; }
    [Required(ErrorMessage = "المتغير مطلوب")] public Guid? HrVariableId { get; set; }
    [Range(0.01, 999999999999, ErrorMessage = "المبلغ مطلوب")] public decimal Amount { get; set; }
    [StringLength(2000)] public string? Notes { get; set; }
}

public sealed class HrNameInput
{
    [Required(ErrorMessage = "الاسم مطلوب"), StringLength(200)] public string Name { get; set; } = string.Empty;
    /// <summary>Job roles only.</summary>
    public bool IsSalesperson { get; set; }
}

public sealed class HrBranchInput
{
    [Required(ErrorMessage = "الاسم مطلوب"), StringLength(200)] public string Name { get; set; } = string.Empty;
    [Phone(ErrorMessage = "رقم غير صالح")] public string? Phone { get; set; }
    [Range(-90, 90, ErrorMessage = "خط العرض بين -90 و 90")] public double? Latitude { get; set; }
    [Range(-180, 180, ErrorMessage = "خط الطول بين -180 و 180")] public double? Longitude { get; set; }
}

public sealed class HrVariableInput
{
    [Required(ErrorMessage = "الاسم مطلوب"), StringLength(150)] public string Name { get; set; } = string.Empty;
    /// <summary>"addition" | "deduction".</summary>
    [Required(ErrorMessage = "اختر التأثير.")] public string Effect { get; set; } = "addition";
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
}

public sealed class HrSalarySettingsInput
{
    [Range(1, 28, ErrorMessage = "يوم بداية الشهر من 1 إلى 28")] public int MonthStartDay { get; set; } = 1;
    [Required(ErrorMessage = "اختر عمود الكود")] public string SheetCodeColumn { get; set; } = "A";
    [Required(ErrorMessage = "اختر عمود الحضور")] public string SheetCheckInColumn { get; set; } = "B";
    [Required(ErrorMessage = "اختر عمود الانصراف")] public string SheetCheckOutColumn { get; set; } = "C";
    public string? SheetDateColumn { get; set; }
    /// <summary>"h24" | "h12".</summary>
    public string SheetTimeFormat { get; set; } = "h24";
}

/// <summary>
/// HR for the mobile app: employee variables (متغيرات الموظفين) and the HR settings page (الأقسام والوظائف، المواقع
/// والفروع، المتغيرات، إعدادات الرواتب). Same rules as the web pages (EmployeeVariablesController / HrController):
/// HR.View to see them, HR.Manage to add / edit / delete.
/// </summary>
[Route("api/mobile/hr")]
public sealed class MobileHrController : MobileApiController
{
    private readonly IApplicationDbContext _db;
    public MobileHrController(IApplicationDbContext db) => _db = db;

    private bool CanView => Has(PermissionNames.HrView);
    private bool CanManage => Has(PermissionNames.HrManage);
    private ObjectResult NoView() => Error(403, "forbidden", "ليس لديك صلاحية عرض الموارد البشرية.");
    private ObjectResult NoManage() => Error(403, "forbidden", "ليس لديك صلاحية إدارة الموارد البشرية.");
    private ObjectResult Invalid(string message) => Error(400, "invalid", message);
    private ObjectResult NotFoundError() => Error(404, "not_found", "العنصر غير موجود.");

    private static string Code(HrVariableEffect e) => e == HrVariableEffect.Deduction ? "deduction" : "addition";
    private static HrVariableEffect? ParseEffect(string? s) => s?.Trim().ToLowerInvariant() switch
    {
        "addition" => HrVariableEffect.Addition,
        "deduction" => HrVariableEffect.Deduction,
        _ => null
    };
    private static string VAR(int number) => "VAR-" + number;

    // =====================================================================
    // Employee variables (متغيرات الموظفين)
    // =====================================================================

    /// <summary>GET /api/mobile/hr/employee-variables?from=&amp;to=&amp;employeeId=&amp;variableId=&amp;effect=&amp;q=</summary>
    [HttpGet("employee-variables")]
    public async Task<IActionResult> EmployeeVariables(DateTime? from, DateTime? to, Guid? employeeId, Guid? variableId,
        string? effect, string? q, CancellationToken ct)
    {
        if (!CanView) return NoView();
        var emps = await _db.Employees.AsNoTracking().Where(e => e.IsActive).Select(e => new { e.Id, e.FullName, e.Code }).ToDictionaryAsync(e => e.Id, ct);
        var varNames = await _db.HrVariables.AsNoTracking().ToDictionaryAsync(v => v.Id, v => v.Name, ct);

        var query = _db.EmployeeVariables.AsNoTracking().AsQueryable();
        if (from.HasValue) query = query.Where(v => v.Date >= from.Value.Date);
        if (to.HasValue) { var end = to.Value.Date.AddDays(1); query = query.Where(v => v.Date < end); }
        if (employeeId.HasValue) query = query.Where(v => v.EmployeeId == employeeId);
        if (variableId.HasValue) query = query.Where(v => v.HrVariableId == variableId);
        if (ParseEffect(effect) is HrVariableEffect eff) query = query.Where(v => v.Effect == eff);

        var rows = (await query.ToListAsync(ct)).Where(v => emps.ContainsKey(v.EmployeeId)).Select(v => new EmployeeVariableDto(
            v.Id, VAR(v.Number), At(v.Date), v.EmployeeId,
            emps.TryGetValue(v.EmployeeId, out var e) ? e.FullName : "—", e?.Code,
            v.HrVariableId, varNames.GetValueOrDefault(v.HrVariableId, "—"), Code(v.Effect), v.Amount, v.Notes));

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            rows = rows.Where(r => r.Employee.Contains(term, StringComparison.OrdinalIgnoreCase)
                                   || r.Variable.Contains(term, StringComparison.OrdinalIgnoreCase)
                                   || (r.Notes ?? "").Contains(term, StringComparison.OrdinalIgnoreCase)
                                   || r.Number.Contains(term, StringComparison.OrdinalIgnoreCase));
        }
        var list = rows.OrderByDescending(r => r.Date).ThenByDescending(r => r.Number).ToList();
        return Ok(new EmployeeVariableListDto(list,
            list.Where(r => r.Effect == "addition").Sum(r => r.Amount),
            list.Where(r => r.Effect == "deduction").Sum(r => r.Amount),
            CanManage));
    }

    /// <summary>
    /// GET /api/mobile/hr/employee-variables/options?keepEmployeeId=&amp;keepVariableId= — active employees and
    /// variables for the form, plus the ones an edited entry already uses.
    /// </summary>
    [HttpGet("employee-variables/options")]
    public async Task<IActionResult> EmployeeVariableOptions(Guid? keepEmployeeId, Guid? keepVariableId, CancellationToken ct)
    {
        if (!CanView) return NoView();
        var employees = await _db.Employees.AsNoTracking().Where(e => e.IsActive || e.Id == keepEmployeeId)
            .OrderBy(e => e.FullName)
            .Select(e => new HrEmployeeOptionDto(e.Id, e.FullName, e.Code, e.Department != null ? e.Department.Name : null))
            .ToListAsync(ct);
        var variables = (await _db.HrVariables.AsNoTracking().Where(v => v.IsActive || v.Id == keepVariableId)
                .OrderBy(v => v.Effect).ThenBy(v => v.Name).ToListAsync(ct))
            .Select(v => new HrVariableDto(v.Id, v.Name, Code(v.Effect), v.IsActive, v.Notes, 0)).ToList();
        return Ok(new EmployeeVariableOptionsDto(employees, variables));
    }

    /// <summary>POST /api/mobile/hr/employee-variables</summary>
    [HttpPost("employee-variables")]
    public Task<IActionResult> CreateEmployeeVariable(EmployeeVariableInput input, CancellationToken ct) => SaveEmployeeVariable(null, input, ct);

    /// <summary>PUT /api/mobile/hr/employee-variables/{id}</summary>
    [HttpPut("employee-variables/{id:guid}")]
    public Task<IActionResult> UpdateEmployeeVariable(Guid id, EmployeeVariableInput input, CancellationToken ct) => SaveEmployeeVariable(id, input, ct);

    private async Task<IActionResult> SaveEmployeeVariable(Guid? id, EmployeeVariableInput input, CancellationToken ct)
    {
        if (!CanManage) return NoManage();
        EmployeeVariable? existing = null;
        if (id is Guid eid0)
        {
            existing = await _db.EmployeeVariables.FirstOrDefaultAsync(x => x.Id == eid0, ct);
            if (existing is null) return NotFoundError();
        }

        var variable = await _db.HrVariables.FirstOrDefaultAsync(v => v.Id == input.HrVariableId, ct);
        // An inactive variable can't be picked for a new entry — an existing entry may keep the one it already has.
        if (variable is null || (!variable.IsActive && existing?.HrVariableId != variable.Id)) return Invalid("المتغير غير متاح.");
        var keepEmp = existing?.EmployeeId;
        if (!await _db.Employees.AnyAsync(e => e.Id == input.EmployeeId && (e.IsActive || e.Id == keepEmp), ct)) return Invalid("الموظف غير موجود.");

        var date = input.Date ?? ClientTime.Now;
        date = DateTime.SpecifyKind(date, DateTimeKind.Unspecified);
        if (existing is not null)
        {
            // Changing the variable re-reads its effect; otherwise the entry keeps the effect it was saved with.
            if (existing.HrVariableId != variable.Id) existing.Effect = variable.Effect;
            existing.Date = date; existing.EmployeeId = input.EmployeeId!.Value; existing.HrVariableId = variable.Id;
            existing.Amount = input.Amount; existing.Notes = input.Notes;
            await _db.SaveChangesAsync(ct);
            return Ok(new { id = existing.Id, number = VAR(existing.Number), message = $"تم تحديث المتغير {VAR(existing.Number)}." });
        }

        // Year rule: VAR-{year}{4-digit seq} by the entry's date.
        long lo = YearSerial.Base(date.Year, 4), hi = YearSerial.End(date.Year, 4);
        var number = (int)YearSerial.Next(
            await _db.EmployeeVariables.Where(v => v.Number > lo && v.Number < hi).MaxAsync(v => (int?)v.Number, ct), date.Year, 4);
        var entry = new EmployeeVariable
        {
            Number = number, Date = date, EmployeeId = input.EmployeeId!.Value, HrVariableId = variable.Id,
            Effect = variable.Effect, Amount = input.Amount, Notes = input.Notes
        };
        _db.EmployeeVariables.Add(entry);
        await _db.SaveChangesAsync(ct);
        return Ok(new { id = entry.Id, number = VAR(number), message = $"تم تسجيل المتغير {VAR(number)} ({variable.Name} {variable.Effect.Sign()})." });
    }

    /// <summary>DELETE /api/mobile/hr/employee-variables/{id}</summary>
    [HttpDelete("employee-variables/{id:guid}")]
    public async Task<IActionResult> DeleteEmployeeVariable(Guid id, CancellationToken ct)
    {
        if (!CanManage) return NoManage();
        var v = await _db.EmployeeVariables.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (v is null) return NotFoundError();
        _db.EmployeeVariables.Remove(v);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = $"تم حذف المتغير {VAR(v.Number)}." });
    }

    // =====================================================================
    // HR settings (إعدادات الموارد البشرية)
    // =====================================================================

    /// <summary>GET /api/mobile/hr/settings — everything on the web settings page.</summary>
    [HttpGet("settings")]
    public async Task<IActionResult> Settings(CancellationToken ct)
    {
        if (!CanView) return NoView();
        await HrBranches.EnsureDefaultAsync(_db, ct);
        await HrJobRoles.EnsureHeadAsync(_db, ct);
        var salary = await HrSalary.EnsureSettingsAsync(_db, ct);

        var byDept = await _db.Employees.Where(e => e.DepartmentId != null).GroupBy(e => e.DepartmentId!.Value)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var byRole = await _db.Employees.Where(e => e.JobRoleId != null).GroupBy(e => e.JobRoleId!.Value)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var byBranch = await _db.Employees.Where(e => e.BranchId != null).GroupBy(e => e.BranchId!.Value)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var usage = await _db.EmployeeVariables.GroupBy(v => v.HrVariableId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var heads = await DepartmentHeadsSync.HeadNamesAsync(_db, ct);
        var departments = (await _db.Departments.AsNoTracking().OrderBy(d => d.Name).ToListAsync(ct))
            .Select(d => new HrDepartmentDto(d.Id, d.Name, byDept.GetValueOrDefault(d.Id), heads.GetValueOrDefault(d.Id) ?? new List<string>())).ToList();
        var roles = (await _db.JobRoles.AsNoTracking().OrderByDescending(r => r.IsDepartmentHead).ThenBy(r => r.Name).ToListAsync(ct))
            .Select(r => new HrRoleDto(r.Id, r.Name, r.IsSalesperson, r.IsDepartmentHead, byRole.GetValueOrDefault(r.Id))).ToList();
        var branches = (await _db.Branches.AsNoTracking().OrderBy(b => b.Number).ToListAsync(ct))
            .Select(b => new HrBranchDto(b.Id, b.Code, b.Name, b.Phone, b.Latitude, b.Longitude, b.IsDefault, byBranch.GetValueOrDefault(b.Id))).ToList();
        var variables = (await _db.HrVariables.AsNoTracking().OrderBy(v => v.Effect).ThenBy(v => v.Name).ToListAsync(ct))
            .Select(v => new HrVariableDto(v.Id, v.Name, Code(v.Effect), v.IsActive, v.Notes, usage.GetValueOrDefault(v.Id))).ToList();

        return Ok(new HrSettingsDto(departments, roles, branches, variables,
            new HrSalarySettingsDto(salary.MonthStartDay, salary.SheetCodeColumn, salary.SheetCheckInColumn, salary.SheetCheckOutColumn,
                salary.SheetDateColumn, salary.SheetTimeFormat == AttendanceTimeFormat.H12 ? "h12" : "h24"),
            AttendanceSheet.ColumnLetters().ToList(), CanManage));
    }

    // ---------- Departments ----------
    [HttpPost("departments")]
    public Task<IActionResult> CreateDepartment(HrNameInput input, CancellationToken ct) => SaveDepartment(null, input, ct);

    [HttpPut("departments/{id:guid}")]
    public Task<IActionResult> UpdateDepartment(Guid id, HrNameInput input, CancellationToken ct) => SaveDepartment(id, input, ct);

    private async Task<IActionResult> SaveDepartment(Guid? id, HrNameInput input, CancellationToken ct)
    {
        if (!CanManage) return NoManage();
        var name = input.Name.Trim();
        if (id is null) _db.Departments.Add(new Department { Name = name, IsActive = true });
        else
        {
            var d = await _db.Departments.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (d is null) return NotFoundError();
            d.Name = name;
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = $"تم حفظ القسم «{name}»." });
    }

    [HttpDelete("departments/{id:guid}")]
    public async Task<IActionResult> DeleteDepartment(Guid id, CancellationToken ct)
    {
        if (!CanManage) return NoManage();
        var d = await _db.Departments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (d is null) return NotFoundError();
        if (await _db.Employees.AnyAsync(e => e.DepartmentId == id, ct)) return Invalid("لا يمكن حذف قسم مرتبط بموظفين.");
        await DepartmentHeadsSync.RemoveAsync(_db, null, d.Id, ct);
        _db.Departments.Remove(d);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = $"تم حذف القسم «{d.Name}»." });
    }

    // ---------- Job roles ----------
    [HttpPost("roles")]
    public Task<IActionResult> CreateRole(HrNameInput input, CancellationToken ct) => SaveRole(null, input, ct);

    [HttpPut("roles/{id:guid}")]
    public Task<IActionResult> UpdateRole(Guid id, HrNameInput input, CancellationToken ct) => SaveRole(id, input, ct);

    private async Task<IActionResult> SaveRole(Guid? id, HrNameInput input, CancellationToken ct)
    {
        if (!CanManage) return NoManage();
        var name = input.Name.Trim();
        if (id is Guid rid && await _db.JobRoles.AnyAsync(r => r.Id == rid && r.IsDepartmentHead, ct))
            return Invalid("وظيفة «رئيس قسم» أساسية في النظام ولا يمكن تعديلها.");
        if (string.Equals(name, HrJobRoles.HeadName, StringComparison.Ordinal))
            return Invalid("«رئيس قسم» وظيفة أساسية موجودة بالفعل — اختر اسمًا آخر.");
        if (id is null) _db.JobRoles.Add(new JobRole { Name = name, IsActive = true, IsSalesperson = input.IsSalesperson });
        else
        {
            var r = await _db.JobRoles.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (r is null) return NotFoundError();
            r.Name = name; r.IsSalesperson = input.IsSalesperson;
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = $"تم حفظ الوظيفة «{name}»." });
    }

    [HttpDelete("roles/{id:guid}")]
    public async Task<IActionResult> DeleteRole(Guid id, CancellationToken ct)
    {
        if (!CanManage) return NoManage();
        var r = await _db.JobRoles.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null) return NotFoundError();
        if (r.IsDepartmentHead) return Invalid("وظيفة «رئيس قسم» أساسية في النظام ولا يمكن حذفها.");
        if (await _db.Employees.AnyAsync(e => e.JobRoleId == id, ct)) return Invalid("لا يمكن حذف وظيفة مرتبطة بموظفين.");
        _db.JobRoles.Remove(r);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = $"تم حذف الوظيفة «{r.Name}»." });
    }

    // ---------- Work locations / branches ----------
    [HttpPost("branches")]
    public Task<IActionResult> CreateBranch(HrBranchInput input, CancellationToken ct) => SaveBranch(null, input, ct);

    [HttpPut("branches/{id:guid}")]
    public Task<IActionResult> UpdateBranch(Guid id, HrBranchInput input, CancellationToken ct) => SaveBranch(id, input, ct);

    private async Task<IActionResult> SaveBranch(Guid? id, HrBranchInput input, CancellationToken ct)
    {
        if (!CanManage) return NoManage();
        var name = input.Name.Trim();
        if (await _db.Branches.AnyAsync(b => b.Id != id && b.Name == name, ct)) return Invalid("يوجد موقع / فرع بنفس الاسم.");
        // The location is optional, but it's both coordinates or neither.
        if (input.Latitude.HasValue != input.Longitude.HasValue)
            return Invalid("أدخل خط العرض وخط الطول معًا، أو اتركهما فارغين.");
        if (input.Latitude is double lat && input.Longitude is double lon && !GeoFence.IsValidPoint(lat, lon))
            return Invalid("الإحداثيات غير صالحة.");

        Branch? branch;
        if (id is null)
        {
            branch = new Branch { Number = await HrBranches.NextNumberAsync(_db, ct) };
            _db.Branches.Add(branch);
        }
        else
        {
            branch = await _db.Branches.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (branch is null) return NotFoundError();
        }
        branch.Name = name;
        branch.Phone = string.IsNullOrWhiteSpace(input.Phone) ? null : input.Phone.Trim();
        branch.Latitude = input.Latitude is double la ? Math.Round(la, 7) : null;
        branch.Longitude = input.Longitude is double lo ? Math.Round(lo, 7) : null;
        await _db.SaveChangesAsync(ct);

        var message = $"تم حفظ الموقع / الفرع «{name}».";
        // Without a location, geofencing would lock the branch's employees out of mobile attendance — switch it off.
        if (!branch.HasLocation)
        {
            var fenced = await _db.Employees.Where(e => e.BranchId == branch.Id && e.GeoFenceEnabled).ToListAsync(ct);
            foreach (var e in fenced) e.GeoFenceEnabled = false;
            if (fenced.Count > 0)
            {
                await _db.SaveChangesAsync(ct);
                message += $" لا يوجد موقع جغرافي لـ«{branch.Name}»، فتم إيقاف التقييد الجغرافي لـ{fenced.Count} موظف.";
            }
        }
        return Ok(new { message });
    }

    [HttpDelete("branches/{id:guid}")]
    public async Task<IActionResult> DeleteBranch(Guid id, CancellationToken ct)
    {
        if (!CanManage) return NoManage();
        var b = await _db.Branches.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (b is null) return NotFoundError();
        if (b.IsDefault) return Invalid($"«{b.Name}» هو الموقع الافتراضي — لا يمكن حذفه.");
        if (await _db.Employees.AnyAsync(e => e.BranchId == id, ct))
            return Invalid("لا يمكن حذف موقع / فرع مرتبط بموظفين — انقلهم إلى موقع آخر أولًا.");
        _db.Branches.Remove(b);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = $"تم حذف الموقع / الفرع «{b.Name}»." });
    }

    // ---------- Variables (المتغيرات) ----------
    [HttpPost("variables")]
    public Task<IActionResult> CreateVariable(HrVariableInput input, CancellationToken ct) => SaveVariable(null, input, ct);

    [HttpPut("variables/{id:guid}")]
    public Task<IActionResult> UpdateVariable(Guid id, HrVariableInput input, CancellationToken ct) => SaveVariable(id, input, ct);

    private async Task<IActionResult> SaveVariable(Guid? id, HrVariableInput input, CancellationToken ct)
    {
        if (!CanManage) return NoManage();
        var name = input.Name.Trim();
        if (ParseEffect(input.Effect) is not HrVariableEffect effect) return Invalid("اختر التأثير.");
        if (await _db.HrVariables.AnyAsync(v => v.Id != id && v.Name == name, ct)) return Invalid("يوجد متغير بنفس الاسم.");
        if (id is null)
            _db.HrVariables.Add(new HrVariable { Name = name, Effect = effect, IsActive = input.IsActive, Notes = input.Notes });
        else
        {
            var v = await _db.HrVariables.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (v is null) return NotFoundError();
            // Entries keep the effect they were saved with, so changing it only applies to new entries.
            v.Name = name; v.Effect = effect; v.IsActive = input.IsActive; v.Notes = input.Notes;
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = $"تم حفظ المتغير «{name}»." });
    }

    [HttpDelete("variables/{id:guid}")]
    public async Task<IActionResult> DeleteVariable(Guid id, CancellationToken ct)
    {
        if (!CanManage) return NoManage();
        var v = await _db.HrVariables.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (v is null) return NotFoundError();
        if (await _db.EmployeeVariables.AnyAsync(e => e.HrVariableId == id, ct))
            return Invalid($"لا يمكن حذف «{v.Name}» — مستخدم في متغيرات الموظفين. يمكنك إيقافه بدلًا من ذلك.");
        _db.HrVariables.Remove(v);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = $"تم حذف المتغير «{v.Name}»." });
    }

    // ---------- Salary settings ----------
    [HttpPut("salary-settings")]
    public async Task<IActionResult> SaveSalarySettings(HrSalarySettingsInput input, CancellationToken ct)
    {
        if (!CanManage) return NoManage();
        var format = input.SheetTimeFormat?.Trim().ToLowerInvariant() switch
        {
            "h12" => AttendanceTimeFormat.H12,
            "h24" => AttendanceTimeFormat.H24,
            _ => (AttendanceTimeFormat?)null
        };
        if (format is null) return Invalid("اختر صيغة الوقت.");
        // Sheet columns are Excel letters (A … AZ), each used once.
        static string? L(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().ToUpperInvariant();
        var code = L(input.SheetCodeColumn) ?? ""; var checkIn = L(input.SheetCheckInColumn) ?? "";
        var checkOut = L(input.SheetCheckOutColumn) ?? ""; var dateCol = L(input.SheetDateColumn);
        var cols = new[] { code, checkIn, checkOut, dateCol }.OfType<string>().ToList();
        if (cols.Any(c => AttendanceSheet.ColumnIndex(c) < 0)) return Invalid("اختر أعمدة الشيت من القائمة (A، B، C …).");
        if (cols.Distinct().Count() != cols.Count) return Invalid("لا يمكن اختيار نفس العمود لأكثر من حقل.");

        var s = await HrSalary.EnsureSettingsAsync(_db, ct);
        s.MonthStartDay = input.MonthStartDay;
        s.SheetCodeColumn = code;
        s.SheetCheckInColumn = checkIn;
        s.SheetCheckOutColumn = checkOut;
        s.SheetDateColumn = dateCol;
        s.SheetTimeFormat = format.Value;
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "تم حفظ إعدادات الرواتب." });
    }
}

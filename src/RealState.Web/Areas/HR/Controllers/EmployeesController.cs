using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Identity;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Hr.Models;

namespace RealState.Web.Areas.Hr.Controllers;

[Area("Hr")]
[Authorize(Policy = PermissionNames.HrView)]
public class EmployeesController : Controller
{
    private readonly IApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ICurrentUserService _currentUser;
    public EmployeesController(IApplicationDbContext db, UserManager<ApplicationUser> userManager, ICurrentUserService currentUser)
    {
        _db = db;
        _userManager = userManager;
        _currentUser = currentUser;
    }

    private bool CanManage() => User.HasClaim("permission", PermissionNames.HrManage);
    private const long MaxFileBytes = 15 * 1024 * 1024;

    private bool CanActivate() => User.HasClaim("permission", PermissionNames.HrEmployeesActivate);

    public async Task<IActionResult> Index(EmployeeListFilter filter, CancellationToken ct)
    {
        var rows = await ListAsync(filter, ct);
        ViewData["CanManage"] = CanManage();
        ViewData["CanActivate"] = CanActivate();
        static SelectListItem Item(Guid id, string name) => new() { Value = id.ToString(), Text = name };
        return View(new EmployeeListVm
        {
            Rows = rows, Filter = filter,
            Branches = (await _db.Branches.OrderBy(b => b.Number).Select(b => new { b.Id, b.Name }).ToListAsync(ct)).Select(x => Item(x.Id, x.Name)).ToList(),
            Departments = (await _db.Departments.OrderBy(d => d.Name).Select(d => new { d.Id, d.Name }).ToListAsync(ct)).Select(x => Item(x.Id, x.Name)).ToList(),
            Roles = (await _db.JobRoles.OrderBy(r => r.Name).Select(r => new { r.Id, r.Name }).ToListAsync(ct)).Select(x => Item(x.Id, x.Name)).ToList()
        });
    }

    /// <summary>The only list that also shows the inactive employees (so they can be activated again).</summary>
    private async Task<List<EmployeeListItem>> ListAsync(EmployeeListFilter f, CancellationToken ct)
    {
        await HrBranches.EnsureDefaultAsync(_db, ct);   // every employee is on a branch
        var branches = await _db.Branches.ToDictionaryAsync(b => b.Id, b => b.Name, ct);
        var deps = await _db.Departments.ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var roles = await _db.JobRoles.ToDictionaryAsync(r => r.Id, r => r.Name, ct);
        var q = _db.Employees.AsNoTracking();
        if (f.Status is "active" or "inactive") { var on = f.Status == "active"; q = q.Where(e => e.IsActive == on); }
        if (f.BranchId is Guid b0) q = q.Where(e => e.BranchId == b0);
        if (f.DepartmentId is Guid d0) q = q.Where(e => e.DepartmentId == d0);
        if (f.JobRoleId is Guid r0) q = q.Where(e => e.JobRoleId == r0);
        return (await q.OrderByDescending(e => e.IsActive).ThenBy(e => e.FullName).ToListAsync(ct)).Select(e => new EmployeeListItem
        {
            Id = e.Id, Code = e.Code, Name = e.FullName, Phone = e.Phone,
            Branch = e.BranchId.HasValue ? branches.GetValueOrDefault(e.BranchId.Value, "—") : "—",
            Department = e.DepartmentId.HasValue ? deps.GetValueOrDefault(e.DepartmentId.Value, "—") : "—",
            Role = e.JobRoleId.HasValue ? roles.GetValueOrDefault(e.JobRoleId.Value, "—") : "—",
            EmploymentType = e.EmploymentType.Ar(),
            BasicSalary = e.BasicSalary,
            NationalId = e.NationalId,
            IsActive = e.IsActive
        }).ToList();
    }

    [HttpGet]
    public async Task<IActionResult> Print(bool withSalary, bool withNationalId, EmployeeListFilter filter, CancellationToken ct)
    {
        var rows = await ListAsync(filter, ct);
        ViewBag.TenantId = _currentUser.TenantId;
        ViewBag.WithSalary = withSalary;
        ViewBag.WithNationalId = withNationalId;
        return View("Print", rows);
    }

    [HttpGet]
    public async Task<IActionResult> Form(Guid? id, CancellationToken ct)
    {
        if (!CanManage()) return Forbid();
        if (id is null) return PartialView("_EmployeeForm", await FillAsync(new EmployeeFormModel(), ct));
        var e = await _db.Employees.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return NotFound();
        var linked = e.UserId is not null ? await _userManager.FindByIdAsync(e.UserId.Value.ToString()) : null;
        var linkedLabel = linked is null ? null
            : string.IsNullOrWhiteSpace(linked.PhoneNumber) || linked.PhoneNumber == linked.UserName
                ? linked.UserName
                : $"{linked.UserName} · {linked.PhoneNumber}";
        return PartialView("_EmployeeForm", await FillAsync(new EmployeeFormModel
        {
            Id = e.Id, Code = e.Code, FullName = e.FullName, Phone = e.Phone, AltPhone = e.AltPhone, BirthDate = e.BirthDate,
            Nationality = e.Nationality, NationalId = e.NationalId, AcademicQualification = e.AcademicQualification,
            CurrentLocation = e.CurrentLocation, Email = e.Email, BranchId = e.BranchId, DepartmentId = e.DepartmentId, JobRoleId = e.JobRoleId,
            HireDate = e.HireDate, EmploymentType = e.EmploymentType, SocialInsurance = e.SocialInsurance,
            MedicalInsurance = e.MedicalInsurance, BasicSalary = e.BasicSalary, IncentivesCommissions = e.IncentivesCommissions,
            HasLogin = linked is not null, LinkedUserLabel = linkedLabel, CreateLogin = false,
            HeadOfDepartmentIds = await _db.DepartmentHeads.Where(h => h.EmployeeId == e.Id).Select(h => h.DepartmentId).ToListAsync(ct)
        }, ct));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Form(EmployeeFormModel model, CancellationToken ct)
    {
        if (!CanManage()) return Forbid();
        if (model.BranchId is Guid bid && !await _db.Branches.AnyAsync(b => b.Id == bid, ct))
            ModelState.AddModelError(nameof(model.BranchId), "الموقع / الفرع المحدد غير موجود.");
        // Employee code: unique per tenant (the query filter scopes to the tenant's live employees). Empty = the Id, set below.
        model.Code = string.IsNullOrWhiteSpace(model.Code) ? null : model.Code.Trim();
        if (model.Code is not null && await _db.Employees.AnyAsync(x => x.Id != model.Id && x.Code == model.Code, ct))
            ModelState.AddModelError(nameof(model.Code), "كود الموظف مستخدم لموظف آخر.");
        if (!ModelState.IsValid) return PartialView("_EmployeeForm", await FillAsync(model, ct));

        // Only employees in a salesperson-flagged role are salespersons (assignable to customers).
        var isSales = model.JobRoleId.HasValue && await _db.JobRoles.AnyAsync(r => r.Id == model.JobRoleId && r.IsSalesperson, ct);
        var isHead = model.JobRoleId.HasValue && await _db.JobRoles.AnyAsync(r => r.Id == model.JobRoleId && r.IsDepartmentHead, ct);
        Employee saved;
        if (model.Id == Guid.Empty)
        {
            var e = saved = Apply(new Employee(), model);
            e.Type = isSales ? EmployeeType.Salesperson : EmployeeType.Other;
            if (model.CreateLogin)
            {
                var (userId, confirm) = await ResolveLoginAsync(model);
                if (confirm is not null) return Json(new { ok = false, confirm, confirmField = "ConfirmLinkUser" });
                e.UserId = userId;
            }
            _db.Employees.Add(e);
        }
        else
        {
            var e = await _db.Employees.FirstOrDefaultAsync(x => x.Id == model.Id, ct);
            if (e is null) return NotFound();
            saved = Apply(e, model);
            e.Type = isSales ? EmployeeType.Salesperson : EmployeeType.Other;
            // Only create/link a login on edit when the employee has none yet and it was requested.
            if (e.UserId is null && model.CreateLogin)
            {
                var (userId, confirm) = await ResolveLoginAsync(model);
                if (confirm is not null) return Json(new { ok = false, confirm, confirmField = "ConfirmLinkUser" });
                e.UserId = userId;
            }
        }
        // «يرأس الأقسام»: kept only for the «رئيس قسم» role; none ticked = his own department.
        var heads = !isHead ? new List<Guid>()
            : model.HeadOfDepartmentIds.Count > 0 ? model.HeadOfDepartmentIds
            : model.DepartmentId is Guid own ? new List<Guid> { own } : new List<Guid>();
        await DepartmentHeadsSync.SetAsync(_db, saved.Id, heads, ct);
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم حفظ الموظف «{model.FullName}».";
        return Json(new { ok = true });
    }

    /// <summary>
    /// Resolves the login account for a new/updated employee. If a user with the same phone (or, failing
    /// that, the same email) already exists, returns a confirmation message so the caller can ask the
    /// operator whether to link it — unless the operator already confirmed (<see cref="EmployeeFormModel.ConfirmLinkUser"/>).
    /// Otherwise creates a new account with a dummy password and no permissions.
    /// Returns (userId, confirm): when confirm is non-null, nothing was created/linked yet.
    /// </summary>
    private async Task<(Guid? userId, string? confirm)> ResolveLoginAsync(EmployeeFormModel model)
    {
        var email = string.IsNullOrWhiteSpace(model.Email) ? null : model.Email.Trim();
        var phone = model.Phone?.Trim();
        var tenant = _currentUser.TenantId;

        // Only ever match a user WITHIN the current tenant — never link an employee to another tenant's account.
        ApplicationUser? existing = null;
        if (!string.IsNullOrWhiteSpace(phone))
            existing = await _userManager.Users.FirstOrDefaultAsync(u => u.TenantId == tenant && u.PhoneNumber == phone);
        if (existing is null && email is not null)
        {
            var normEmail = _userManager.NormalizeEmail(email);
            existing = await _userManager.Users.FirstOrDefaultAsync(u => u.TenantId == tenant && u.NormalizedEmail == normEmail);
        }

        if (existing is not null)
        {
            if (!model.ConfirmLinkUser)
                return (null, $"يوجد مستخدم بالفعل بنفس رقم الهاتف: «{existing.FullName}» ({existing.UserName}). هل تريد ربط هذا الحساب بالموظف؟");
            return (existing.Id, null); // operator confirmed the link
        }

        var handle = email ?? phone;
        if (string.IsNullOrWhiteSpace(handle)) return (null, null);

        var user = new ApplicationUser
        {
            UserName = handle,
            Email = email,
            EmailConfirmed = email is not null,
            PhoneNumber = phone,
            PhoneNumberConfirmed = true,
            FullName = model.FullName,
            TenantId = _currentUser.TenantId,
            IsActive = true,
            CreatedAt = ClientTime.Now
        };
        var result = await _userManager.CreateAsync(user, AppConstants.DefaultEmployeePassword);
        return (result.Succeeded ? user.Id : (Guid?)null, null); // no permission claims are granted
    }

    private static Employee Apply(Employee e, EmployeeFormModel m)
    {
        // The Id is assigned when the entity is constructed, so a new employee gets it as the code here too.
        e.Code = m.Code ?? e.Id.ToString();
        e.FullName = m.FullName; e.Phone = m.Phone; e.AltPhone = m.AltPhone; e.BirthDate = m.BirthDate;
        e.Nationality = m.Nationality; e.NationalId = m.NationalId; e.AcademicQualification = m.AcademicQualification;
        e.CurrentLocation = m.CurrentLocation; e.Email = m.Email; e.BranchId = m.BranchId; e.DepartmentId = m.DepartmentId; e.JobRoleId = m.JobRoleId;
        e.HireDate = m.HireDate; e.EmploymentType = m.EmploymentType; e.SocialInsurance = m.SocialInsurance;
        e.MedicalInsurance = m.MedicalInsurance; e.BasicSalary = m.BasicSalary; e.IncentivesCommissions = m.IncentivesCommissions;
        return e;
    }

    private IActionResult Back(string? returnUrl) => Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction(nameof(Index));

    /// <summary>تفعيل / تعطيل — its own permission, apart from <see cref="PermissionNames.HrManage"/>. See <see cref="Employee.IsActive"/>.</summary>
    [HttpPost]
    [Authorize(Policy = PermissionNames.HrEmployeesActivate)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetActive(Guid id, bool active, string? returnUrl, CancellationToken ct)
    {
        var e = await _db.Employees.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return NotFound();
        e.IsActive = active;
        await _db.SaveChangesAsync(ct);
        var message = active ? $"تم تفعيل الموظف «{e.FullName}»." : $"تم تعطيل الموظف «{e.FullName}» — لن يظهر إلا في قائمة الموظفين وكشوف الرواتب السابقة.";
        if (!active)
        {
            // What he still holds of the company's isn't settled by deactivating him.
            var open = new List<string>();
            if (await _db.Advances.AnyAsync(a => a.EmployeeId == id && a.Status == DisbursementStatus.Disbursed
                    && a.Amount > (_db.AdvanceRepayments.Where(p => p.AdvanceId == a.Id && p.Status == PayStatus.Paid).Sum(p => (decimal?)p.Amount) ?? 0), ct))
                open.Add("سلف لم تُسدَّد بالكامل");
            if (await _db.FinancialCustodies.AnyAsync(c => c.EmployeeId == id && c.Status == FinancialCustodyStatus.Open, ct)) open.Add("عُهد مالية مفتوحة");
            if (await _db.MaterialCustodies.AnyAsync(c => c.EmployeeId == id && c.Status == MaterialCustodyStatus.HandedOver, ct)) open.Add("عُهد عينية لم تُستلم");
            if (open.Count > 0) message += $" ⚠ ما زال عليه: {string.Join("، ", open)}.";
        }
        TempData["StatusMessage"] = message;
        return Back(returnUrl);
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.HrManage)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id, string? returnUrl, CancellationToken ct)
    {
        var e = await _db.Employees.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return NotFound();
        if (await _db.Advances.AnyAsync(a => a.EmployeeId == id, ct) || await _db.Rewards.AnyAsync(r => r.EmployeeId == id, ct)
            || await _db.Vacations.AnyAsync(v => v.EmployeeId == id, ct) || await _db.LeaveRequests.AnyAsync(v => v.EmployeeId == id, ct)
            || await _db.Missions.AnyAsync(m => m.EmployeeId == id, ct)
            || await _db.MaterialCustodies.AnyAsync(c => c.EmployeeId == id, ct) || await _db.FinancialCustodies.AnyAsync(c => c.EmployeeId == id, ct))
        {
            TempData["ErrorMessage"] = "لا يمكن حذف موظف لديه إجازات أو أذونات أو مأموريات أو سلف أو مكافآت أو عُهد — يمكن تعطيله بدلًا من حذفه.";
            return Back(returnUrl);
        }
        var atts = await _db.EmployeeAttachments.Where(a => a.EmployeeId == id).ToListAsync(ct);
        foreach (var a in atts) _db.EmployeeAttachments.Remove(a);
        await DepartmentHeadsSync.RemoveAsync(_db, e.Id, null, ct);
        _db.Employees.Remove(e);
        await _db.SaveChangesAsync(ct);

        // Delete the linked login account too (deleting a user directly does NOT delete its employee).
        if (e.UserId is not null)
        {
            var user = await _userManager.FindByIdAsync(e.UserId.Value.ToString());
            if (user is not null) await _userManager.DeleteAsync(user);
        }

        TempData["StatusMessage"] = $"تم حذف الموظف «{e.FullName}»" + (e.UserId is not null ? " وحسابه المرتبط." : ".");
        return Back(returnUrl);
    }

    // ---------- Details + attachments ----------
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var e = await _db.Employees.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return NotFound();
        e.Branch = e.BranchId.HasValue ? await _db.Branches.FirstOrDefaultAsync(b => b.Id == e.BranchId, ct) : null;
        e.Department = e.DepartmentId.HasValue ? await _db.Departments.FirstOrDefaultAsync(d => d.Id == e.DepartmentId, ct) : null;
        e.JobRole = e.JobRoleId.HasValue ? await _db.JobRoles.FirstOrDefaultAsync(r => r.Id == e.JobRoleId, ct) : null;
        ViewBag.HeadOf = await _db.DepartmentHeads.Where(h => h.EmployeeId == id && h.Department != null).OrderBy(h => h.Department!.Name).Select(h => h.Department!.Name).ToListAsync(ct);
        ViewBag.Attachments = await _db.EmployeeAttachments.Where(a => a.EmployeeId == id).OrderBy(a => a.Kind).ToListAsync(ct);
        ViewBag.LinkedUser = e.UserId is not null ? await _userManager.FindByIdAsync(e.UserId.Value.ToString()) : null;
        // Signed-in mobile devices of the linked account (push goes to these).
        ViewBag.MobileDevices = e.UserId is Guid uid
            ? await _db.MobileSessions.Where(s => s.UserId == uid && s.RevokedAt == null).OrderByDescending(s => s.LastSeenAt).ToListAsync(ct)
            : new List<MobileSession>();
        ViewData["CanManage"] = CanManage();
        ViewData["CanActivate"] = CanActivate();

        // «العُهد» section — each list only for users who may view that custody register.
        if (User.HasClaim("permission", PermissionNames.FinancialCustodyView))
        {
            var custodies = await _db.FinancialCustodies.Where(c => c.EmployeeId == id).OrderByDescending(c => c.Number).ToListAsync(ct);
            var ids = custodies.Select(c => c.Id).ToList();
            var sums = (await _db.FinancialCustodyMovements.Where(m => ids.Contains(m.FinancialCustodyId))
                    .GroupBy(m => new { m.FinancialCustodyId, m.Kind }).Select(g => new { g.Key.FinancialCustodyId, g.Key.Kind, Sum = g.Sum(x => x.Amount) })
                    .ToListAsync(ct))
                .ToLookup(x => x.FinancialCustodyId);
            decimal Sum(Guid cid, CustodyMovementKind k) => sums[cid].Where(x => x.Kind == k).Sum(x => x.Sum);
            ViewBag.FinancialCustodies = custodies.Select(c => new RealState.Web.Areas.Accounting.Models.FinancialCustodyRow
            {
                Id = c.Id, Number = c.Number, Date = c.Date, Employee = e.FullName, Purpose = c.Purpose, Status = c.Status,
                Disbursed = Sum(c.Id, CustodyMovementKind.Disbursement), Spent = Sum(c.Id, CustodyMovementKind.Expense),
                Returned = Sum(c.Id, CustodyMovementKind.Return)
            }).ToList();
        }
        if (User.HasClaim("permission", PermissionNames.MaterialCustodyView))
        {
            ViewBag.MaterialCustodies = (await _db.MaterialCustodies.Where(c => c.EmployeeId == id).OrderByDescending(c => c.Number).ToListAsync(ct))
                .Select(c => new RealState.Web.Areas.Accounting.Models.MaterialCustodyRow
                {
                    Id = c.Id, Number = c.Number, ItemName = c.ItemName, ItemType = c.ItemType, SerialNumber = c.SerialNumber,
                    Quantity = c.Quantity, Value = c.Value, EmployeeId = c.EmployeeId, Employee = e.FullName,
                    HandoverDate = c.HandoverDate, ExpectedReturnDate = c.ExpectedReturnDate, ReturnDate = c.ReturnDate, Status = c.Status
                }).ToList();
        }
        return View(e);
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.HrManage)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AttachmentUpload(Guid employeeId, EmployeeAttachmentKind kind, IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) { TempData["ErrorMessage"] = "اختر ملفًا."; return RedirectToAction(nameof(Details), new { id = employeeId }); }
        if (file.Length > MaxFileBytes) { TempData["ErrorMessage"] = "الملف أكبر من 15 ميجابايت."; return RedirectToAction(nameof(Details), new { id = employeeId }); }
        if (!await _db.Employees.AnyAsync(e => e.Id == employeeId, ct)) return NotFound();
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        _db.EmployeeAttachments.Add(new EmployeeAttachment
        {
            EmployeeId = employeeId, Kind = kind, FileName = Path.GetFileName(file.FileName),
            ContentType = file.ContentType, Size = file.Length, Data = ms.ToArray()
        });
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = "تم رفع المرفق.";
        return RedirectToAction(nameof(Details), new { id = employeeId });
    }

    [HttpGet]
    public async Task<IActionResult> AttachmentDownload(Guid id, CancellationToken ct)
    {
        var a = await _db.EmployeeAttachments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return NotFound();
        return File(a.Data, a.ContentType ?? "application/octet-stream", a.FileName);
    }

    [HttpGet]
    public async Task<IActionResult> AttachmentPreview(Guid id, CancellationToken ct)
    {
        var a = await _db.EmployeeAttachments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return NotFound();
        Response.Headers["Content-Disposition"] = $"inline; filename=\"{a.FileName}\"";
        return File(a.Data, a.ContentType ?? "application/octet-stream");
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.HrManage)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AttachmentDelete(Guid id, Guid employeeId, CancellationToken ct)
    {
        var a = await _db.EmployeeAttachments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is not null) { _db.EmployeeAttachments.Remove(a); await _db.SaveChangesAsync(ct); }
        return RedirectToAction(nameof(Details), new { id = employeeId });
    }

    // ---------- Mobile attendance geofence (التقييد الجغرافي) ----------
    // The allowed check-in / check-out circle is the location of the employee's branch (set on «الموقع / الفرع»)
    // + the radius set here for the employee.

    [HttpPost]
    [Authorize(Policy = PermissionNames.HrManage)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GeoFence(Guid employeeId, bool enabled, int radiusMeters, CancellationToken ct)
    {
        var e = await _db.Employees.FirstOrDefaultAsync(x => x.Id == employeeId, ct);
        if (e is null) return NotFound();
        if (radiusMeters is < 10 or > 50000)
        {
            TempData["ErrorMessage"] = "نصف القطر المسموح بين 10 و 50,000 متر.";
            return RedirectToAction(nameof(Details), new { id = employeeId });
        }
        var branch = e.BranchId.HasValue ? await _db.Branches.FirstOrDefaultAsync(b => b.Id == e.BranchId, ct) : null;
        if (enabled && branch?.HasLocation != true)
        {
            TempData["ErrorMessage"] = $"حدّد الموقع الجغرافي لـ«{branch?.Name ?? "الموقع / الفرع"}» أولًا (الموارد البشرية ← الإعدادات ← المواقع والفروع) قبل تفعيل التقييد الجغرافي.";
            return RedirectToAction(nameof(Details), new { id = employeeId });
        }
        e.GeoFenceEnabled = enabled;
        e.GeoRadiusMeters = radiusMeters;
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = enabled
            ? $"تم حفظ التقييد الجغرافي: الحضور والانصراف من الموبايل في نطاق {radiusMeters:N0} متر من «{branch!.Name}» فقط."
            : "تم إيقاف التقييد الجغرافي: يُقبل الحضور والانصراف من الموبايل من أي مكان (مع تسجيل الموقع).";
        return RedirectToAction(nameof(Details), new { id = employeeId });
    }

    /// <summary>Signs a mobile device out (lost phone …): its refresh token and push token stop working at once.</summary>
    [HttpPost]
    [Authorize(Policy = PermissionNames.HrManage)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RevokeDevice(Guid id, Guid employeeId,
        [FromServices] Microsoft.Extensions.Caching.Memory.IMemoryCache cache, CancellationToken ct)
    {
        var userId = await _db.Employees.Where(e => e.Id == employeeId).Select(e => e.UserId).FirstOrDefaultAsync(ct);
        var s = await _db.MobileSessions.FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct);
        if (s is not null)
        {
            s.RevokedAt = ClientTime.Now;
            s.PushToken = null;
            s.RefreshTokenHash = string.Empty;
            await _db.SaveChangesAsync(ct);
            RealState.Web.Api.Mobile.MobileAuth.Forget(cache, s.Id);
            TempData["StatusMessage"] = $"تم تسجيل خروج الجهاز «{s.DeviceName ?? s.DeviceId}».";
        }
        return RedirectToAction(nameof(Details), new { id = employeeId });
    }

    // ---------- Link / unlink an existing employee with an existing user ----------
    [HttpGet]
    [Authorize(Policy = PermissionNames.HrManage)]
    public async Task<IActionResult> LinkUserForm(Guid id, CancellationToken ct)
    {
        var e = await _db.Employees.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return NotFound();
        return PartialView("_LinkUserForm", new LinkUserFormModel
        {
            EmployeeId = e.Id, EmployeeName = e.FullName, Users = await UnlinkedUserOptionsAsync(ct)
        });
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.HrManage)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LinkUser(LinkUserFormModel model, CancellationToken ct)
    {
        var e = await _db.Employees.FirstOrDefaultAsync(x => x.Id == model.EmployeeId, ct);
        if (e is null) return NotFound();
        if (!ModelState.IsValid)
        {
            model.EmployeeName = e.FullName;
            model.Users = await UnlinkedUserOptionsAsync(ct);
            return PartialView("_LinkUserForm", model);
        }
        if (await _db.Employees.AnyAsync(x => x.Id != e.Id && x.UserId == model.UserId, ct))
            return Json(new { ok = false, error = "هذا المستخدم مرتبط بموظف آخر بالفعل." });

        e.UserId = model.UserId;
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم ربط الموظف «{e.FullName}» بحساب مستخدم.";
        return Json(new { ok = true });
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.HrManage)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Unlink(Guid id, CancellationToken ct)
    {
        var e = await _db.Employees.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return NotFound();
        e.UserId = null;
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = "تم إلغاء ربط الحساب بالموظف (لم يُحذف المستخدم).";
        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task<List<SelectListItem>> UnlinkedUserOptionsAsync(CancellationToken ct)
    {
        var linked = (await _db.Employees.Where(x => x.UserId != null).Select(x => x.UserId).ToListAsync(ct))
            .Select(g => g!.Value).ToList();
        var tenant = _currentUser.TenantId;
        var users = await _userManager.Users
            .Where(u => u.TenantId == tenant && !linked.Contains(u.Id))
            .OrderBy(u => u.FullName).ToListAsync(ct);
        return users.Select(u => new SelectListItem { Value = u.Id.ToString(), Text = $"{u.FullName} ({u.UserName})" }).ToList();
    }

    private async Task<EmployeeFormModel> FillAsync(EmployeeFormModel m, CancellationToken ct)
    {
        // A new employee starts on the default branch («الموقع الرئيسي»).
        var main = await HrBranches.EnsureDefaultAsync(_db, ct);
        if (m.Id == Guid.Empty && m.BranchId is null) m.BranchId = main.Id;
        m.Branches = await _db.Branches.OrderBy(b => b.Number)
            .Select(b => new SelectListItem { Value = b.Id.ToString(), Text = b.Name }).ToListAsync(ct);
        m.Departments = await _db.Departments.Where(d => d.IsActive).OrderBy(d => d.Name)
            .Select(d => new SelectListItem { Value = d.Id.ToString(), Text = d.Name }).ToListAsync(ct);
        m.HeadRoleId = (await HrJobRoles.EnsureHeadAsync(_db, ct)).Id;   // «رئيس قسم» is always offered
        m.Roles = await _db.JobRoles.Where(r => r.IsActive).OrderBy(r => r.Name)
            .Select(r => new SelectListItem { Value = r.Id.ToString(), Text = r.Name }).ToListAsync(ct);
        return m;
    }
}

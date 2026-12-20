using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Activity;
using RealState.Application.Common;
using RealState.Application.Identity;
using RealState.Application.Interfaces;

namespace RealState.Web.Api.Mobile;

public sealed class MobileUserInput
{
    [Required(ErrorMessage = "اسم المستخدم (للعرض) مطلوب"), StringLength(200)] public string DisplayName { get; set; } = string.Empty;
    [Required(ErrorMessage = "رقم الهاتف مطلوب"), Phone(ErrorMessage = "رقم هاتف غير صالح")] public string Phone { get; set; } = string.Empty;
    [EmailAddress(ErrorMessage = "بريد إلكتروني غير صالح")] public string? Email { get; set; }
    /// <summary>New users only.</summary>
    public string? Password { get; set; }
    /// <summary>Edit only.</summary>
    public bool IsActive { get; set; } = true;
    /// <summary>The permission set to grant (null = leave the permissions as they are).</summary>
    public List<string>? Permissions { get; set; }
}

public sealed class MobileResetPasswordInput
{
    [Required(ErrorMessage = "كلمة المرور الجديدة مطلوبة")]
    [StringLength(100, MinimumLength = 8, ErrorMessage = "يجب أن تكون كلمة المرور 8 أحرف على الأقل")]
    public string NewPassword { get; set; } = string.Empty;
}

/// <summary>
/// الإدارة for the mobile app — المستخدمون (Users.View / Create / Edit / Delete / ResetPassword, with the same scoped
/// permission grid as the web: a manager grants only what they hold), المؤسسات (Tenants.Manage, list), إعدادات المؤسسة
/// (Settings.Manage, view) and سجل النشاط (ActivityLog.View).
/// </summary>
[Route("api/mobile/admin")]
public sealed class MobileAdminController : MobileApiController
{
    private const string PermissionClaimType = "permission";
    private readonly UserManager<ApplicationUser> _users;
    private readonly RoleManager<ApplicationRole> _roles;
    private readonly IApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public MobileAdminController(UserManager<ApplicationUser> users, RoleManager<ApplicationRole> roles, IApplicationDbContext db, ICurrentUserService currentUser)
    {
        _users = users; _roles = roles; _db = db; _currentUser = currentUser;
    }

    private bool IsSuper => Has(PermissionNames.TenantsManage);
    private ObjectResult Forbidden(string what) => Error(403, "forbidden", $"ليس لديك صلاحية {what}.");
    private ObjectResult Invalid(string message) => Error(400, "invalid", message);
    private ObjectResult Missing() => Error(404, "not_found", "العنصر غير موجود.");
    private OkObjectResult Done(string message, object? id = null) => Ok(new { id, message });
    private bool CanManage(ApplicationUser u) => IsSuper || u.TenantId == _currentUser.TenantId;

    // =====================================================================
    // Users (المستخدمون)
    // =====================================================================

    [HttpGet("users")]
    public async Task<IActionResult> Users(string? q, CancellationToken ct)
    {
        if (!Has(PermissionNames.UsersView)) return Forbidden("عرض المستخدمين");
        var tenantId = _currentUser.TenantId;
        var users = await _users.Users.Where(u => u.TenantId == tenantId).OrderBy(u => u.UserName).ToListAsync(ct);
        var employees = await _db.Employees.Where(e => e.UserId != null).Select(e => new { e.UserId, e.FullName }).ToListAsync(ct);
        var items = new List<object>();
        foreach (var u in users)
        {
            var super = await _users.IsInRoleAsync(u, AppConstants.SuperAdminRole);
            if (!IsSuper && super) continue;
            if (!string.IsNullOrWhiteSpace(q))
            {
                var t = q.Trim();
                if (!(u.FullName ?? "").Contains(t, StringComparison.OrdinalIgnoreCase) && !(u.PhoneNumber ?? "").Contains(t)
                    && !(u.Email ?? "").Contains(t, StringComparison.OrdinalIgnoreCase)) continue;
            }
            items.Add(new
            {
                id = u.Id, name = u.FullName, userName = u.UserName, phone = u.PhoneNumber, email = u.Email, isActive = u.IsActive,
                isSuperAdmin = super, permissionCount = (await EffectivePermissionsAsync(u)).Count, isMe = u.Id == _currentUser.UserId,
                employee = employees.FirstOrDefault(e => e.UserId == u.Id)?.FullName
            });
        }
        var tenant = await _db.Tenants.Where(t => t.Id == tenantId).Select(t => t.Name).FirstOrDefaultAsync(ct);
        return Ok(new
        {
            tenant, items,
            canCreate = Has(PermissionNames.UsersCreate), canEdit = Has(PermissionNames.UsersEdit),
            canDelete = Has(PermissionNames.UsersDelete), canResetPassword = Has(PermissionNames.UsersResetPassword)
        });
    }

    /// <summary>GET users/permissions — the permissions the signed-in manager may grant, grouped like the web grid.</summary>
    [HttpGet("users/permissions")]
    public async Task<IActionResult> PermissionCatalog(CancellationToken ct)
    {
        if (!Has(PermissionNames.UsersCreate) && !Has(PermissionNames.UsersEdit)) return Forbidden("إدارة صلاحيات المستخدمين");
        var grantable = await GrantablePermissionsAsync();
        return Ok(PermissionNames.Catalog.Where(p => grantable is null || grantable.Contains(p.Name))
            .GroupBy(p => p.Group)
            .Select(g => new { group = g.Key, items = g.Select(p => new { name = p.Name, display = p.Display }).ToList() })
            .ToList());
    }

    [HttpGet("users/{id:guid}")]
    public async Task<IActionResult> UserDetails(Guid id, CancellationToken ct)
    {
        if (!Has(PermissionNames.UsersView)) return Forbidden("عرض المستخدمين");
        var u = await _users.FindByIdAsync(id.ToString());
        if (u is null || !CanManage(u)) return Missing();
        var super = await _users.IsInRoleAsync(u, AppConstants.SuperAdminRole);
        if (!IsSuper && super) return Missing();
        var perms = await EffectivePermissionsAsync(u);
        var display = PermissionNames.Catalog.ToDictionary(p => p.Name);
        var employee = await _db.Employees.Where(e => e.UserId == u.Id).Select(e => e.FullName).FirstOrDefaultAsync(ct);
        var tenant = await _db.Tenants.Where(t => t.Id == u.TenantId).Select(t => t.Name).FirstOrDefaultAsync(ct);
        var isMe = u.Id == _currentUser.UserId;
        return Ok(new
        {
            id = u.Id, name = u.FullName, userName = u.UserName, phone = u.PhoneNumber, email = u.Email, isActive = u.IsActive,
            isSuperAdmin = super, isMe, employee, tenant, createdAt = At(u.CreatedAt),
            permissions = perms.OrderBy(p => p).ToList(),
            permissionGroups = perms.Where(display.ContainsKey).Select(p => display[p]).GroupBy(p => p.Group)
                .Select(g => new { group = g.Key, items = g.Select(p => p.Display).ToList() }).ToList(),
            canEdit = Has(PermissionNames.UsersEdit),
            canDelete = Has(PermissionNames.UsersDelete) && !super && !isMe,
            canToggle = Has(PermissionNames.UsersDelete) && !isMe,
            canResetPassword = Has(PermissionNames.UsersResetPassword) && !isMe && (IsSuper || !super)
        });
    }

    [HttpPost("users")]
    public async Task<IActionResult> CreateUser(MobileUserInput m, CancellationToken ct)
    {
        if (!Has(PermissionNames.UsersCreate)) return Forbidden("إضافة المستخدمين");
        if (string.IsNullOrWhiteSpace(m.Password) || m.Password.Length < 8) return Invalid("يجب أن تكون كلمة المرور 8 أحرف على الأقل");
        var tenantId = _currentUser.TenantId;
        var email = string.IsNullOrWhiteSpace(m.Email) ? null : m.Email.Trim();
        var phone = m.Phone.Trim();
        var normEmail = email is null ? null : _users.NormalizeEmail(email);
        if (email is not null && await _users.Users.AnyAsync(u => u.TenantId == tenantId && u.NormalizedEmail == normEmail, ct))
            return Invalid("البريد الإلكتروني مستخدم بالفعل في هذه المؤسسة.");
        if (await _users.Users.AnyAsync(u => u.TenantId == tenantId && u.PhoneNumber == phone, ct))
            return Invalid("رقم الهاتف مستخدم بالفعل في هذه المؤسسة.");
        var user = new ApplicationUser
        {
            UserName = email ?? phone, Email = email, EmailConfirmed = email is not null, PhoneNumber = phone, PhoneNumberConfirmed = true,
            FullName = m.DisplayName.Trim(), TenantId = tenantId, IsActive = true, CreatedAt = ClientTime.Now
        };
        var result = await _users.CreateAsync(user, m.Password);
        if (!result.Succeeded) return Invalid(string.Join("، ", result.Errors.Select(e => e.Description)));
        await SetUserPermissionsAsync(user, m.Permissions ?? new());
        return Done($"تم إنشاء المستخدم «{user.UserName}».", user.Id);
    }

    [HttpPut("users/{id:guid}")]
    public async Task<IActionResult> UpdateUser(Guid id, MobileUserInput m, CancellationToken ct)
    {
        if (!Has(PermissionNames.UsersEdit)) return Forbidden("تعديل المستخدمين");
        var user = await _users.FindByIdAsync(id.ToString());
        if (user is null || !CanManage(user)) return Missing();
        var super = await _users.IsInRoleAsync(user, AppConstants.SuperAdminRole);
        if (!IsSuper && super) return Missing();
        var email = string.IsNullOrWhiteSpace(m.Email) ? null : m.Email.Trim();
        var phone = m.Phone.Trim();
        var normEmail = email is null ? null : _users.NormalizeEmail(email);
        if (email is not null && await _users.Users.AnyAsync(u => u.Id != user.Id && u.TenantId == user.TenantId && u.NormalizedEmail == normEmail, ct))
            return Invalid("البريد الإلكتروني مستخدم بالفعل في هذه المؤسسة.");
        if (await _users.Users.AnyAsync(u => u.Id != user.Id && u.TenantId == user.TenantId && u.PhoneNumber == phone, ct))
            return Invalid("رقم الهاتف مستخدم بالفعل في هذه المؤسسة.");
        // Your own account can't be disabled from here (it would sign you out everywhere).
        var active = user.Id == _currentUser.UserId ? true : m.IsActive;
        user.FullName = m.DisplayName.Trim(); user.PhoneNumber = phone; user.IsActive = active;
        user.LockoutEnd = active ? null : DateTimeOffset.MaxValue;
        await _users.UpdateAsync(user);
        var desired = email ?? phone;
        if (!string.Equals(user.UserName, desired, StringComparison.OrdinalIgnoreCase)) await _users.SetUserNameAsync(user, desired);
        if (!string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase)) await _users.SetEmailAsync(user, email);
        if (!super && m.Permissions is not null) await SetUserPermissionsAsync(user, m.Permissions);
        await RevokeCacheAsync(user.Id, ct);
        return Done($"تم تحديث المستخدم «{user.UserName}».", user.Id);
    }

    [HttpPost("users/{id:guid}/toggle-active")]
    public async Task<IActionResult> ToggleActive(Guid id, CancellationToken ct)
    {
        if (!Has(PermissionNames.UsersDelete)) return Forbidden("تعطيل المستخدمين");
        var user = await _users.FindByIdAsync(id.ToString());
        if (user is null || !CanManage(user)) return Missing();
        if (user.Id == _currentUser.UserId) return Invalid("لا يمكنك تعطيل حسابك الحالي.");
        if (!IsSuper && await _users.IsInRoleAsync(user, AppConstants.SuperAdminRole)) return Missing();
        user.IsActive = !user.IsActive;
        user.LockoutEnd = user.IsActive ? null : DateTimeOffset.MaxValue;
        await _users.UpdateAsync(user);
        await RevokeCacheAsync(user.Id, ct);
        return Done(user.IsActive ? "تم تفعيل الحساب." : "تم تعطيل الحساب.", user.Id);
    }

    [HttpPost("users/{id:guid}/reset-password")]
    public async Task<IActionResult> ResetPassword(Guid id, MobileResetPasswordInput m, CancellationToken ct)
    {
        if (!Has(PermissionNames.UsersResetPassword)) return Forbidden("تعيين كلمات المرور");
        var user = await _users.FindByIdAsync(id.ToString());
        if (user is null || !CanManage(user)) return Missing();
        if (user.Id == _currentUser.UserId) return Invalid("غيّر كلمة مرورك من «حسابي» (تحتاج كلمة المرور الحالية).");
        if (!IsSuper && await _users.IsInRoleAsync(user, AppConstants.SuperAdminRole)) return Invalid("لا يمكن تغيير كلمة مرور مدير عام.");
        var token = await _users.GeneratePasswordResetTokenAsync(user);
        var result = await _users.ResetPasswordAsync(user, token, m.NewPassword);
        if (!result.Succeeded) return Invalid(string.Join("، ", result.Errors.Select(e => e.Description)));
        return Done($"تم إعادة تعيين كلمة مرور «{user.UserName}».", user.Id);
    }

    /// <summary>DELETE users/{id} — permanent, like the web page: linked records are unlinked, its mobile sessions and log go.</summary>
    [HttpDelete("users/{id:guid}")]
    public async Task<IActionResult> DeleteUser(Guid id, CancellationToken ct)
    {
        if (!Has(PermissionNames.UsersDelete)) return Forbidden("حذف المستخدمين");
        var user = await _users.FindByIdAsync(id.ToString());
        if (user is null || !CanManage(user)) return Missing();
        if (await _users.IsInRoleAsync(user, AppConstants.SuperAdminRole)) return Invalid("لا يمكن حذف حساب مدير عام.");
        if (_currentUser.UserId == user.Id) return Invalid("لا يمكنك حذف حسابك الحالي.");
        var uid = user.Id;
        foreach (var e in await _db.Employees.IgnoreQueryFilters().Where(e => e.UserId == uid).ToListAsync(ct)) e.UserId = null;
        foreach (var t in await _db.WorkTasks.IgnoreQueryFilters().Where(t => t.AssignedByUserId == uid).ToListAsync(ct)) t.AssignedByUserId = null;
        foreach (var l in await _db.WorkTaskLogs.IgnoreQueryFilters().Where(l => l.ByUserId == uid).ToListAsync(ct)) l.ByUserId = null;
        foreach (var n in await _db.Notifications.IgnoreQueryFilters().Where(n => n.UserId == uid).ToListAsync(ct)) n.UserId = null;
        var sessions = await _db.MobileSessions.IgnoreQueryFilters().Where(s => s.UserId == uid).ToListAsync(ct);
        _db.MobileSessions.RemoveRange(sessions);
        _db.ActivityLogs.RemoveRange(await _db.ActivityLogs.IgnoreQueryFilters().Where(a => a.UserId == uid).ToListAsync(ct));
        await _db.SaveChangesAsync(ct);
        var cache = HttpContext.RequestServices.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>();
        foreach (var s in sessions) MobileAuth.Forget(cache, s.Id);
        var result = await _users.DeleteAsync(user);
        if (!result.Succeeded) return Invalid("تعذّر حذف المستخدم: " + string.Join("، ", result.Errors.Select(e => e.Description)));
        return Done($"تم حذف المستخدم «{user.UserName}» نهائيًا.");
    }

    /// <summary>A changed / disabled user's signed-in devices pick the change up at once (the principal is cached briefly).</summary>
    private async Task RevokeCacheAsync(Guid userId, CancellationToken ct)
    {
        var cache = HttpContext.RequestServices.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>();
        var ids = await _db.MobileSessions.IgnoreQueryFilters().Where(s => s.UserId == userId).Select(s => s.Id).ToListAsync(ct);
        foreach (var s in ids) MobileAuth.Forget(cache, s);
    }

    // ---------- permissions (same rules as UsersController) ----------

    private async Task SetUserPermissionsAsync(ApplicationUser user, IEnumerable<string> wanted)
    {
        var grantable = await GrantablePermissionsAsync();
        var wantedSet = wanted.Intersect(PermissionNames.All).ToHashSet();
        if (grantable != null) wantedSet.IntersectWith(grantable);
        var current = (await _users.GetClaimsAsync(user)).Where(c => c.Type == PermissionClaimType).ToList();
        var currentVals = current.Select(c => c.Value).ToHashSet();
        var toRemove = current.Where(c => (grantable == null || grantable.Contains(c.Value)) && !wantedSet.Contains(c.Value)).ToList();
        var toAdd = wantedSet.Where(v => !currentVals.Contains(v)).Select(v => new Claim(PermissionClaimType, v)).ToList();
        if (toRemove.Count > 0) await _users.RemoveClaimsAsync(user, toRemove);
        if (toAdd.Count > 0) await _users.AddClaimsAsync(user, toAdd);
        if (grantable == null)
        {
            var roles = await _users.GetRolesAsync(user);
            if (roles.Count > 0) await _users.RemoveFromRolesAsync(user, roles);
        }
    }

    private async Task<HashSet<string>?> GrantablePermissionsAsync()
    {
        if (IsSuper) return null;
        var me = _currentUser.UserId is Guid uid ? await _users.FindByIdAsync(uid.ToString()) : null;
        return me is null ? new HashSet<string>() : await EffectivePermissionsAsync(me);
    }

    private async Task<HashSet<string>> EffectivePermissionsAsync(ApplicationUser user)
    {
        var result = new HashSet<string>((await _users.GetClaimsAsync(user)).Where(c => c.Type == PermissionClaimType).Select(c => c.Value));
        var roleNames = await _users.GetRolesAsync(user);
        if (roleNames.Count > 0)
        {
            var roleIds = new List<Guid>();
            foreach (var rn in roleNames)
                if (await _roles.FindByNameAsync(rn) is { } role) roleIds.Add(role.Id);
            var rolePerms = await (from rp in _db.RolePermissions
                                   join p in _db.Permissions on rp.PermissionId equals p.Id
                                   where roleIds.Contains(rp.RoleId)
                                   select p.Name).ToListAsync();
            foreach (var p in rolePerms) result.Add(p);
        }
        return result;
    }

    // =====================================================================
    // Tenants (المؤسسات) — Tenants.Manage, list only
    // =====================================================================

    [HttpGet("tenants")]
    public async Task<IActionResult> Tenants(CancellationToken ct)
    {
        if (!IsSuper) return Forbidden("إدارة المؤسسات");
        var counts = await _users.Users.GroupBy(u => u.TenantId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var list = await _db.Tenants.Where(t => !t.IsDeleted).OrderBy(t => t.Name)
            .Select(t => new { t.Id, t.Name, t.IsActive, HasLogo = t.LogoData != null, t.CreatedAt }).ToListAsync(ct);
        return Ok(list.Select(t => new
        {
            id = t.Id, name = t.Name, isActive = t.IsActive, hasLogo = t.HasLogo, createdAt = At(t.CreatedAt),
            users = counts.GetValueOrDefault(t.Id), isCurrent = t.Id == _currentUser.TenantId
        }).ToList());
    }

    // =====================================================================
    // Branding (إعدادات المؤسسة) — Settings.Manage, view
    // =====================================================================

    [HttpGet("branding")]
    public async Task<IActionResult> Branding(CancellationToken ct)
    {
        if (!Has(PermissionNames.SettingsManage)) return Forbidden("إعدادات المؤسسة");
        var t = await _db.Tenants.Where(x => x.Id == _currentUser.TenantId)
            .Select(x => new { x.Id, x.Name, x.IsActive, HasLogo = x.LogoData != null, x.CreatedAt, x.UpdatedAt }).FirstOrDefaultAsync(ct);
        if (t is null) return Missing();
        var users = await _users.Users.CountAsync(u => u.TenantId == t.Id, ct);
        var employees = await _db.Employees.CountAsync(ct);
        return Ok(new
        {
            id = t.Id, name = t.Name, isActive = t.IsActive, hasLogo = t.HasLogo, createdAt = At(t.CreatedAt), updatedAt = At(t.UpdatedAt),
            users, employees
        });
    }

    // =====================================================================
    // Activity log (سجل النشاط) — ActivityLog.View
    // =====================================================================

    [HttpGet("activity")]
    public async Task<IActionResult> Activity(DateTime? from, DateTime? to, Guid? userId, string? actionType, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        if (!Has(PermissionNames.ActivityLogView)) return Forbidden("عرض سجل النشاط");
        pageSize = Math.Clamp(pageSize, 10, 200); page = Math.Max(1, page);
        var q = _db.ActivityLogs.AsQueryable();
        var (fromAt, toAt) = ClientTime.DayRange(from, to);
        if (fromAt.HasValue) q = q.Where(l => l.Timestamp >= fromAt.Value);
        if (toAt.HasValue) q = q.Where(l => l.Timestamp < toAt.Value);
        if (userId is Guid uid && uid != Guid.Empty) q = q.Where(l => l.UserId == uid);
        if (!string.IsNullOrWhiteSpace(actionType)) q = q.Where(l => l.ActionType == actionType);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(l => l.Timestamp).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var users = page == 1
            ? (await _db.ActivityLogs.Where(l => l.UserId != null).Select(l => new { l.UserId, l.UserName }).Distinct().ToListAsync(ct))
                .GroupBy(u => u.UserId).Select(g => g.First()).OrderBy(u => u.UserName)
                .Select(u => new MobileOption(u.UserId!.ToString()!, u.UserName)).ToList()
            : null;
        return Ok(new
        {
            total, page, pageSize,
            items = rows.Select(l => new
            {
                id = l.Id, at = At(l.Timestamp), user = l.UserName, actionType = l.ActionType, actionLabel = ActivityActionType.Ar(l.ActionType),
                description = l.Description ?? ActivityActionType.Describe(l.ActionType, l.Controller), ip = l.IpAddress
            }).ToList(),
            users,
            actionTypes = ActivityActionType.All.Select(t => new MobileOption(t, ActivityActionType.Ar(t))).ToList()
        });
    }
}

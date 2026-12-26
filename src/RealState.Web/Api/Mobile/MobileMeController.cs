using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Infrastructure.Persistence;

namespace RealState.Web.Api.Mobile;

public sealed class PushTokenRequest
{
    /// <summary>The new FCM token, or null / empty to stop pushes to this device.</summary>
    [StringLength(1024)] public string? PushToken { get; set; }
    [StringLength(50)] public string? AppVersion { get; set; }
}

public sealed record MeResponse(MeUser User, MeTenant Tenant, MeEmployee? Employee, IReadOnlyList<string> Permissions);
public sealed record MeUser(Guid Id, string FullName, string? UserName, string? Phone, string? Email);
/// <param name="LogoVersion">Changes when the logo changes (null = no logo). Fetch it from <c>GET /api/mobile/me/tenant-logo</c>.</param>
public sealed record MeTenant(Guid Id, string Name, string? LogoVersion);
public sealed record MeEmployee(
    Guid Id, string Code, string FullName, string? Department, string? JobRole, string? Branch,
    bool GeoFenceEnabled, IReadOnlyList<MeGeoZone> GeoZones);
/// <param name="Usage">"both" | "checkIn" | "checkOut".</param>
public sealed record MeGeoZone(Guid Id, string Name, double Latitude, double Longitude, int RadiusMeters, string Usage);

/// <summary>The signed-in user: profile, linked employee (with the attendance geo zones), permissions, device.</summary>
[Route("api/mobile/me")]
public sealed class MobileMeController : MobileApiController
{
    private readonly ApplicationDbContext _db;
    public MobileMeController(ApplicationDbContext db) => _db = db;

    /// <summary>GET /api/mobile/me</summary>
    [HttpGet]
    public async Task<ActionResult<MeResponse>> Get(CancellationToken ct)
    {
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var user = await _db.Users.AsNoTracking().FirstAsync(u => u.Id == userId, ct);
        var tenant = await _db.Tenants.AsNoTracking().Where(t => t.Id == user.TenantId).Select(t => new MeTenant(t.Id, t.Name,
                t.LogoData != null ? (t.UpdatedAt ?? t.CreatedAt).Ticks.ToString() : null)).FirstAsync(ct);

        var e = await _db.Employees.AsNoTracking()
            .Include(x => x.Department).Include(x => x.JobRole).Include(x => x.Branch)
            .FirstOrDefaultAsync(x => x.UserId == userId && x.IsActive, ct);
        MeEmployee? employee = null;
        if (e is not null)
        {
            // The allowed circle: the branch location (set on «الموقع / الفرع») + the employee's radius.
            employee = new MeEmployee(e.Id, e.Code, e.FullName, e.Department?.Name, e.JobRole?.Name, e.Branch?.Name,
                e.GeoFenceEnabled, MobileAttendanceController.Zones(e));
        }

        var permissions = User.FindAll("permission").Select(c => c.Value).Distinct().OrderBy(p => p).ToList();
        return new MeResponse(new MeUser(user.Id, user.FullName, user.UserName, user.PhoneNumber, user.Email), tenant, employee, permissions);
    }

    /// <summary>GET /api/mobile/me/tenant-logo — the company logo shown in the web app's header (404 when none).</summary>
    [HttpGet("tenant-logo")]
    public async Task<IActionResult> TenantLogo(CancellationToken ct)
    {
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var logo = await _db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Join(_db.Tenants.AsNoTracking(), u => u.TenantId, t => t.Id, (u, t) => new { t.LogoData, t.LogoContentType })
            .FirstOrDefaultAsync(ct);
        if (logo?.LogoData is not { Length: > 0 }) return Error(404, "no_logo", "لا يوجد شعار.");
        Response.Headers.CacheControl = "private, max-age=86400";
        return File(logo.LogoData, logo.LogoContentType ?? "image/png");
    }

    /// <summary>PUT /api/mobile/me/push-token — register / refresh / clear this device's FCM token.</summary>
    [HttpPut("push-token")]
    public async Task<IActionResult> PushToken(PushTokenRequest req, CancellationToken ct)
    {
        if (SessionId is not Guid sid) return Error(401, "no_session", "Session not found.");
        var token = string.IsNullOrWhiteSpace(req.PushToken) ? null : req.PushToken.Trim();

        // The app registers its token right after sign-in, often while a parallel request refreshes the tokens and
        // rewrites the same session row — on a row-version conflict, reload and apply once more.
        for (var attempt = 1; ; attempt++)
        {
            var session = await _db.MobileSessions.FirstOrDefaultAsync(s => s.Id == sid, ct);
            if (session is null) return Error(401, "no_session", "Session not found.");
            if (token is not null) await MobileAuthController.ReleaseTokenElsewhereAsync(_db, sid, token, ct);
            session.PushToken = token;
            if (!string.IsNullOrWhiteSpace(req.AppVersion)) session.AppVersion = req.AppVersion;
            session.LastSeenAt = ClientTime.Now;
            try
            {
                await _db.SaveChangesAsync(ct);
                return NoContent();
            }
            catch (DbUpdateConcurrencyException) when (attempt < 3)
            {
                _db.ChangeTracker.Clear();
            }
        }
    }
}

using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Enums;
using RealState.Application.Interfaces;

namespace RealState.Web.Api.Mobile;

/// <param name="Type">"sick" | "normal" | "emergency".</param>
public sealed record VacationDto(Guid Id, string Type, string TypeName, DateOnly FromDate, DateOnly ToDate, int Days, DateOnly ApplyDate);

/// <summary>The signed-in employee's vacations (§9.3).</summary>
[Route("api/mobile/vacations")]
public sealed class MobileVacationsController : MobileApiController
{
    private readonly IApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public MobileVacationsController(IApplicationDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    /// <summary>GET /api/mobile/vacations?from=2026-01-01&amp;to=2026-12-31 — vacations overlapping the range, newest first.</summary>
    [HttpGet]
    public async Task<IActionResult> List(DateTime? from, DateTime? to, CancellationToken ct)
    {
        if (_currentUser.UserId is not Guid uid) return Error(401, "no_session", "Session not found.");
        var employeeId = await _db.Employees.Where(e => e.UserId == uid && e.IsActive).Select(e => (Guid?)e.Id).FirstOrDefaultAsync(ct);
        if (employeeId is null) return Error(403, "no_employee", "حسابك غير مرتبط بسجل موظف نشط.");

        var year = ClientTime.Today.Year;
        var start = (from ?? new DateTime(year, 1, 1)).Date;
        var end = (to ?? new DateTime(year, 12, 31)).Date;
        if (start > end) return Error(400, "invalid_range", "تاريخ البداية بعد تاريخ النهاية.");

        var rows = await _db.Vacations.AsNoTracking()
            .Where(v => v.EmployeeId == employeeId && v.FromDate <= end && v.ToDate >= start)
            .OrderByDescending(v => v.FromDate).ToListAsync(ct);
        return Ok(rows.Select(v => new VacationDto(
            v.Id, Code(v.Type), v.Type.Ar(), DateOnly.FromDateTime(v.FromDate), DateOnly.FromDateTime(v.ToDate),
            v.Days, DateOnly.FromDateTime(v.ApplyDate))).ToList());
    }

    private static string Code(VacationType t) => t switch
    {
        VacationType.Sick => "sick",
        VacationType.Emergency => "emergency",
        _ => "normal"
    };
}

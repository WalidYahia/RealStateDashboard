using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;

namespace RealState.Web.Api.Mobile;

public sealed record PunchDto(string Direction, DateTimeOffset Time, string Source, string? ZoneName, double? DistanceMeters);
public sealed record AttendanceTodayDto(
    DateOnly Date, string ShiftStart, string ShiftEnd, IReadOnlyList<PunchDto> Punches, string NextAction,
    bool GeoFenceEnabled, IReadOnlyList<MeGeoZone> GeoZones, int CheckInsToday, int CheckOutsToday, int MaxPerDay);
public sealed record AttendanceDayDto(
    DateOnly Date, DateTimeOffset? FirstIn, DateTimeOffset? LastOut, double? WorkedHours, int LateMinutes, IReadOnlyList<PunchDto> Punches);

public sealed class PunchRequest
{
    [Required, Range(-90, 90)] public double? Latitude { get; set; }
    [Required, Range(-180, 180)] public double? Longitude { get; set; }
    [Required, Range(0, 100_000)] public double? AccuracyMeters { get; set; }
    public bool IsMocked { get; set; }
    /// <summary>When the phone took the fix. Informational: the server records its own clock.</summary>
    public DateTimeOffset? CapturedAt { get; set; }
    /// <summary>The user confirmed a second check-in / check-out on the same day (after a <c>confirm_repeat</c> answer).</summary>
    public bool ConfirmRepeat { get; set; }
}

/// <summary>
/// Mobile check-in / check-out (§9.2). The circle is the employee's branch location + their allowed radius
/// (<see cref="GeoFence"/>); the server's clock is the punch time. Punches are saved as attendance records
/// (Source = Mobile), so they show on the web attendance pages and the salary sheets like any other punch.
/// </summary>
[Route("api/mobile/attendance")]
public sealed class MobileAttendanceController : MobileApiController
{
    /// <summary>A fix less accurate than this is refused (the app aims for 50 m).</summary>
    public const double MaxAccuracyMeters = 100;
    /// <summary>Check-ins (and, separately, check-outs) allowed a day. The second one needs the user's confirmation.</summary>
    public const int MaxPunchesPerDay = 2;

    private readonly IApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public MobileAttendanceController(IApplicationDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    /// <summary>GET /api/mobile/attendance/today</summary>
    [HttpGet("today")]
    public async Task<IActionResult> Today(CancellationToken ct)
    {
        var e = await MyEmployeeAsync(ct);
        if (e is null) return NoEmployee();
        var settings = await SettingsAsync(ct);
        var today = ClientTime.Today;
        var punches = await PunchesAsync(e.Id, today, today, ct);
        var last = punches.LastOrDefault();
        return Ok(new AttendanceTodayDto(
            DateOnly.FromDateTime(today), Hm(settings.TimeIn), Hm(settings.TimeOut),
            punches.Select(p => ToDto(p, e.Branch)).ToList(),
            last?.Direction == AttendanceDirection.In ? "checkOut" : "checkIn",
            e.GeoFenceEnabled, Zones(e),
            punches.Count(p => p.Direction == AttendanceDirection.In),
            punches.Count(p => p.Direction == AttendanceDirection.Out),
            MaxPunchesPerDay));
    }

    /// <summary>POST /api/mobile/attendance/check-in</summary>
    [HttpPost("check-in")]
    public Task<IActionResult> CheckIn(PunchRequest req, CancellationToken ct) => PunchAsync(AttendanceDirection.In, req, ct);

    /// <summary>POST /api/mobile/attendance/check-out</summary>
    [HttpPost("check-out")]
    public Task<IActionResult> CheckOut(PunchRequest req, CancellationToken ct) => PunchAsync(AttendanceDirection.Out, req, ct);

    /// <summary>GET /api/mobile/attendance?from=2026-12-01&amp;to=2026-12-31 — one row per day with punches.</summary>
    [HttpGet]
    public async Task<IActionResult> History(DateTime? from, DateTime? to, CancellationToken ct)
    {
        var e = await MyEmployeeAsync(ct);
        if (e is null) return NoEmployee();
        var end = (to ?? ClientTime.Today).Date;
        var start = (from ?? new DateTime(end.Year, end.Month, 1)).Date;
        if (start > end) return Error(400, "invalid_range", "تاريخ البداية بعد تاريخ النهاية.");
        if ((end - start).TotalDays > 366) return Error(400, "range_too_long", "أقصى مدة سنة واحدة.");

        var settings = await SettingsAsync(ct);
        var punches = await PunchesAsync(e.Id, start, end, ct);
        var days = punches.GroupBy(p => p.Date.Date).OrderByDescending(g => g.Key).Select(g =>
        {
            var ins = g.Where(p => p.Direction == AttendanceDirection.In).Select(p => p.Time).ToList();
            var outs = g.Where(p => p.Direction == AttendanceDirection.Out).Select(p => p.Time).ToList();
            TimeSpan? firstIn = ins.Count > 0 ? ins.Min() : null, lastOut = outs.Count > 0 ? outs.Max() : null;
            double? worked = firstIn is TimeSpan i && lastOut is TimeSpan o && o > i ? Math.Round((o - i).TotalHours, 2) : null;
            var late = firstIn is TimeSpan fi && fi > settings.TimeIn ? (int)(fi - settings.TimeIn).TotalMinutes : 0;
            return new AttendanceDayDto(DateOnly.FromDateTime(g.Key),
                firstIn is TimeSpan a ? At(g.Key + a) : null, lastOut is TimeSpan b ? At(g.Key + b) : null,
                worked, late, g.Select(p => ToDto(p, e.Branch)).ToList());
        }).ToList();
        return Ok(days);
    }

    private async Task<IActionResult> PunchAsync(AttendanceDirection direction, PunchRequest req, CancellationToken ct)
    {
        var e = await MyEmployeeAsync(ct);
        if (e is null) return NoEmployee();
        double lat = req.Latitude!.Value, lon = req.Longitude!.Value, accuracy = req.AccuracyMeters!.Value;

        if (!GeoFence.IsValidPoint(lat, lon)) return Error(400, "invalid_location", "الموقع غير صالح.");
        if (req.IsMocked) return Error(403, "mock_location", "تم اكتشاف موقع غير حقيقي. أوقف تطبيقات تزييف الموقع وحاول مرة أخرى.");
        if (accuracy > MaxAccuracyMeters)
            return Error(400, "low_accuracy", $"دقة الموقع ضعيفة ({accuracy:N0} م). انتقل إلى مكان مفتوح وحاول مرة أخرى.");

        var now = ClientTime.Now;
        var today = now.Date;
        var todays = await PunchesAsync(e.Id, today, today, ct);
        var last = todays.LastOrDefault();
        var label = direction == AttendanceDirection.In ? "الحضور" : "الانصراف";

        // At most MaxPunchesPerDay check-ins and as many check-outs a day; the repeat needs the user's confirmation.
        var sameDirection = todays.Count(p => p.Direction == direction);
        if (sameDirection >= MaxPunchesPerDay)
            return Error(409, "daily_limit", $"لا يمكن تسجيل {label} أكثر من مرتين في اليوم.");
        if (direction == AttendanceDirection.In && last?.Direction == AttendanceDirection.In)
            return Error(409, "already_checked_in", "سجّلت الحضور بالفعل. سجّل الانصراف أولًا.");
        if (direction == AttendanceDirection.Out && last?.Direction != AttendanceDirection.In)
            return Error(409, "not_checked_in", "لم تسجّل الحضور اليوم بعد.");
        if (sameDirection > 0 && !req.ConfirmRepeat)
            return Error(409, "confirm_repeat",
                $"سجّلت {label} اليوم بالفعل. هل تريد تسجيل {label} مرة أخرى؟ (الحد الأقصى مرتان في اليوم)");

        var fence = GeoFence.Evaluate(e, e.Branch, lat, lon);
        if (!fence.Allowed)
        {
            if (fence.DistanceMeters is null)
                return Error(403, "geofence_no_zones", "لم يُحدَّد موقع الفرع بعد. تواصل مع الموارد البشرية.");
            return StatusCode(403, new
            {
                code = "outside_geofence",
                error = $"أنت خارج النطاق المسموح: على بعد {fence.DistanceMeters:N0} م من «{e.Branch!.Name}» (المسموح {e.GeoRadiusMeters:N0} م).",
                nearestZone = new { id = e.Branch.Id, name = e.Branch.Name },
                distanceMeters = Math.Round(fence.DistanceMeters.Value)
            });
        }

        var record = new AttendanceRecord
        {
            EmployeeId = e.Id, EmployeeCode = e.Code, Date = today, Direction = direction,
            Time = new TimeSpan(now.Hour, now.Minute, now.Second), Source = AttendanceSource.Mobile,
            Latitude = Math.Round(lat, 7), Longitude = Math.Round(lon, 7), AccuracyMeters = Math.Round(accuracy, 1),
            GeoBranchId = fence.DistanceMeters is null ? null : e.BranchId,
            DistanceMeters = fence.DistanceMeters is double d ? Math.Round(d, 1) : null
        };
        _db.AttendanceRecords.Add(record);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, ToDto(record, e.Branch));
    }

    // ---------- helpers ----------

    private async Task<Employee?> MyEmployeeAsync(CancellationToken ct)
    {
        if (_currentUser.UserId is not Guid uid) return null;
        return await _db.Employees.AsNoTracking().Include(x => x.Branch).FirstOrDefaultAsync(x => x.UserId == uid && x.IsActive, ct);
    }

    private async Task<AttendanceSetting> SettingsAsync(CancellationToken ct) =>
        await _db.AttendanceSettings.AsNoTracking().FirstOrDefaultAsync(ct) ?? new AttendanceSetting();

    private Task<List<AttendanceRecord>> PunchesAsync(Guid employeeId, DateTime from, DateTime to, CancellationToken ct) =>
        _db.AttendanceRecords.AsNoTracking()
            .Where(a => a.EmployeeId == employeeId && a.Date >= from.Date && a.Date < to.Date.AddDays(1))
            .OrderBy(a => a.Date).ThenBy(a => a.Time).ToListAsync(ct);

    /// <summary>The allowed circle in the /me shape: the branch location + the employee's radius.</summary>
    internal static List<MeGeoZone> Zones(Employee e) => e.Branch is { Latitude: double lat, Longitude: double lon }
        ? new List<MeGeoZone> { new(e.Branch.Id, e.Branch.Name, lat, lon, e.GeoRadiusMeters, "both") }
        : new List<MeGeoZone>();

    private PunchDto ToDto(AttendanceRecord p, Branch? branch) => new(
        p.Direction == AttendanceDirection.Out ? "out" : "in",
        At(p.Date.Date + p.Time),
        p.Source switch { AttendanceSource.Mobile => "mobile", AttendanceSource.Sheet => "sheet", _ => "manual" },
        p.GeoBranchId is Guid bid && branch?.Id == bid ? branch.Name : null,
        p.DistanceMeters);

    private static string Hm(TimeSpan t) => $"{t.Hours:D2}:{t.Minutes:D2}";

    private IActionResult NoEmployee() => Error(403, "no_employee", "حسابك غير مرتبط بسجل موظف نشط.");
}

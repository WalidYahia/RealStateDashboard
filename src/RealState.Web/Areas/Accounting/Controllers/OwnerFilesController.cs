using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Accounting;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Accounting.Models;
using RealState.Web.Models;

namespace RealState.Web.Areas.Accounting.Controllers;

/// <summary>Files attached to owners, partnerships and investments: each follows its record's view / edit permission.</summary>
[Authorize]
public class OwnerFilesController : OwnersControllerBase
{
    private const long MaxFileBytes = 15 * 1024 * 1024;
    public OwnerFilesController(IApplicationDbContext db, IOwnerAccounting own, ISafeBalanceGuard guard, ICurrentUserService me) : base(db, own, guard, me) { }

    private static (string View, string Edit, string Controller) Rules(OwnerRecordType t) => t switch
    {
        OwnerRecordType.Owner => (PermissionNames.OwnersView, PermissionNames.OwnersEdit, "Owners"),
        OwnerRecordType.Partnership => (PermissionNames.PartnershipsView, PermissionNames.PartnershipsEdit, "Partnerships"),
        OwnerRecordType.Investment => (PermissionNames.InvestmentsView, PermissionNames.InvestmentsEdit, "CompanyInvestments"),
        _ => (PermissionNames.ExternalInvestmentsView, PermissionNames.ExternalInvestmentsEdit, "ExternalOwnerInvestments")
    };

    private IActionResult Back(OwnerRecordType type, Guid id) => Redirect(Url.Action("Details", Rules(type).Controller, new { id }) + "#files");

    [HttpPost, ValidateAntiForgeryToken]
    [RequestSizeLimit(80 * 1024 * 1024)]
    public async Task<IActionResult> Upload(OwnerRecordType type, Guid id, List<IFormFile>? files, CancellationToken ct)
    {
        var rules = Rules(type);
        if (!Can(rules.View) || !Can(rules.Edit)) return Forbid();
        var exists = type switch
        {
            OwnerRecordType.Owner => await Db.CompanyOwners.AnyAsync(x => x.Id == id, ct),
            OwnerRecordType.Partnership => await Db.PartnershipAgreements.AnyAsync(x => x.Id == id, ct),
            OwnerRecordType.Investment => await Db.CompanyInvestments.AnyAsync(x => x.Id == id, ct),
            _ => await Db.ExternalOwnerInvestments.AnyAsync(x => x.Id == id, ct)
        };
        if (!exists) return NotFound();
        var picked = files?.Where(f => f is { Length: > 0 }).ToList() ?? new();
        if (picked.Count == 0 || picked.Any(f => f.Length > MaxFileBytes))
        {
            TempData["ErrorMessage"] = picked.Count == 0 ? "اختر ملفًا." : "الحد الأقصى لحجم الملف 15 ميجابايت.";
            HttpContext.Items[Filters.ActivityLogFilter.SkipItem] = true;
            return Back(type, id);
        }
        foreach (var f in picked)
        {
            using var ms = new MemoryStream();
            await f.CopyToAsync(ms, ct);
            Db.OwnerAttachments.Add(new OwnerAttachment { RecordType = type, RecordId = id, FileName = Path.GetFileName(f.FileName), ContentType = f.ContentType, Size = f.Length, Data = ms.ToArray() });
        }
        await Db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم رفع {picked.Count} مرفق.";
        return Back(type, id);
    }

    [HttpGet]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var a = await Db.OwnerAttachments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return NotFound();
        if (!Can(Rules(a.RecordType).View)) return Forbid();
        return File(a.Data, a.ContentType ?? "application/octet-stream", a.FileName);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var a = await Db.OwnerAttachments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return NotFound();
        if (!Can(Rules(a.RecordType).View) || !Can(Rules(a.RecordType).Edit)) return Forbid();
        Db.OwnerAttachments.Remove(a);
        await Db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = "تم حذف المرفق.";
        return Back(a.RecordType, a.RecordId);
    }
}

/// <summary>The ❓ help of every page of the module: one partial per page under Views/OwnersHelp.</summary>
[Area("Accounting"), Authorize]
public class OwnersHelpController : Controller
{
    private static readonly HashSet<string> Topics = new()
    {
        "owners", "owner-card", "capital", "ownership", "owner-cash", "external-partners", "partnerships", "partnership", "profit-sharing",
        "distributions", "distribution", "year-close", "investments", "investment", "external-investments", "external-investment", "reports", "balance-sheet"
    };

    [HttpGet]
    public IActionResult Show(string topic) => Topics.Contains(topic) ? PartialView($"~/Areas/Accounting/Views/OwnersHelp/{topic}.cshtml") : NotFound();
}

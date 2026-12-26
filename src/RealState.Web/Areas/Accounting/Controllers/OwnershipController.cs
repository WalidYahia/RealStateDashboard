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

/// <summary>نسب الملكية: each change is the full split (100%) from its date on; earlier ones stay as history.</summary>
[Authorize(Policy = PermissionNames.OwnershipView)]
public class OwnershipController : OwnersControllerBase
{
    public OwnershipController(IApplicationDbContext db, IOwnerAccounting own, ISafeBalanceGuard guard, ICurrentUserService me) : base(db, own, guard, me) { }

    [HttpGet]
    public async Task<IActionResult> Index(DateTime? asOf, string? export, CancellationToken ct)
    {
        var day = ClientTime.Day(asOf) ?? ClientTime.Today;
        var names = await PartyNamesAsync(ct);
        var lines = await Own.OwnershipOnAsync(day, ct);
        var changes = await Db.OwnershipChanges.Include(c => c.Lines).OrderByDescending(c => c.EffectiveDate).ThenByDescending(c => c.Number).ToListAsync(ct);
        var current = lines.Count > 0 ? changes.First(c => c.Id == lines[0].OwnershipChangeId) : null;

        var page = new OwnPage { Title = "نسب الملكية", Help = "ownership", PrintNote = $"في {AppCulture.Day(day)}" };
        if (Can(PermissionNames.OwnershipCreate)) page.Actions.Add(Modal("➕ تغيير النسب", Url.Action("Form"), "تغيير نسب الملكية", primary: true, xl: true));
        page.Filter = FilterBarVm.For(Url.Action("Index")).Date("asOf", "النسب في تاريخ", F(day));
        page.Sections.Add(new OwnSection
        {
            Key = "now", Title = $"النسب السارية في {AppCulture.Day(day)}", Note = current is null ? null : $"سارية من {AppCulture.Day(current.EffectiveDate)}{(current.Reference is null ? "" : $" — {current.Reference}")}",
            Table = new OwnTable
            {
                Headers = new[] { "المالك", "النسبة %" }, Empty = "لا توجد نسب مسجَّلة في هذا التاريخ.",
                Rows = lines.Select(l => new OwnRow { Cells = new object?[] { names(PartnerType.Owner, l.OwnerId, null), l.Percentage } }).ToList(),
                Totals = new object?[] { "الإجمالي", lines.Sum(l => l.Percentage) }
            }
        });
        page.Sections.Add(new OwnSection
        {
            Key = "history", Title = "تاريخ التغييرات",
            Table = new OwnTable
            {
                Headers = new[] { "سارية من", "النسب", "المرجع", "ملاحظات", "الحالة" },
                Rows = changes.Select(c => new OwnRow { Faded = c.Status == OwnerDocStatus.Cancelled, Cells = new object?[] { AppCulture.Day(c.EffectiveDate), string.Join("، ", c.Lines.OrderByDescending(l => l.Percentage).Select(l => $"{names(PartnerType.Owner, l.OwnerId, null)}: {Pct(l.Percentage)}")), c.Reference, c.Status == OwnerDocStatus.Cancelled ? $"أُلغي: {c.CancelReason}" : c.Notes, c.Status == OwnerDocStatus.Posted ? new OwnBadge("معتمد", "state-on") : State(c.Status) } }
                    .Add(Can(PermissionNames.OwnershipCancel) && c.Status == OwnerDocStatus.Posted, Modal("↺ إلغاء", Url.Action("Cancel", new { id = c.Id }), "إلغاء تغيير النسب", danger: true))).ToList()
            }
        });
        return Show(page, export);
    }

    private async Task<IActionResult> FormViewAsync(OwnershipForm m, CancellationToken ct)
    {
        ViewBag.Parties = (await OwnerOptionsAsync(ct, activeOnly: true)).Select(o => new SelectListItem(o.Text, "o:" + o.Value)).ToList();
        return PartialView("_OwnershipForm", m);
    }

    [HttpGet, Authorize(Policy = PermissionNames.OwnershipCreate)]
    public async Task<IActionResult> Form(CancellationToken ct)
    {
        var now = (await Own.OwnershipOnAsync(ClientTime.Today, ct)).ToDictionary(l => l.OwnerId, l => l.Percentage);
        return await FormViewAsync(new OwnershipForm
        {
            EffectiveDate = ClientTime.Today,
            Lines = (await OwnerOptionsAsync(ct, activeOnly: true)).Select(o => new OwnLine { Party = "o:" + o.Value, Value = now.TryGetValue(Guid.Parse(o.Value), out var p) ? p : null }).ToList()
        }, ct);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.OwnershipCreate)]
    public async Task<IActionResult> Form(OwnershipForm m, CancellationToken ct)
    {
        CheckDate(m.EffectiveDate, nameof(m.EffectiveDate));
        var lines = await CheckLinesAsync(m.Lines, l => l.Value, percent: true, ct);
        if (lines.Any(l => ParseParty(l.Party)?.OwnerId is null)) ModelState.AddModelError("", "اختر مالكًا في كل سطر.");
        DateTime day = m.EffectiveDate.Date, next = day.AddDays(1);
        if (await Db.OwnershipChanges.AnyAsync(c => c.Status == OwnerDocStatus.Posted && c.EffectiveDate >= day && c.EffectiveDate < next, ct))
            ModelState.AddModelError(nameof(m.EffectiveDate), "يوجد تغيير نسب في نفس اليوم — ألغِه أولًا أو اختر تاريخًا آخر.");
        if (!ModelState.IsValid) return await FormViewAsync(m, ct);
        Db.OwnershipChanges.Add(new OwnershipChange
        {
            Number = await NextAsync(Db.OwnershipChanges.Select(x => x.Number), day.Year, ct), EffectiveDate = day, Reference = m.Reference?.Trim(), Notes = m.Notes?.Trim(),
            Lines = lines.Select(l => new OwnershipChangeLine { OwnerId = ParseParty(l.Party)!.Value.OwnerId!.Value, Percentage = l.Value!.Value }).ToList()
        });
        return await SaveAsync(ct) ?? Done($"تم تسجيل نسب الملكية السارية من {AppCulture.Day(day)}.");
    }

    [HttpGet, Authorize(Policy = PermissionNames.OwnershipCancel)]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct)
    {
        var c = await Db.OwnershipChanges.FirstOrDefaultAsync(x => x.Id == id, ct);
        return c is null ? NotFound() : CancelView(new OwnCancelForm { Id = id, On = ClientTime.Now, HasEntry = false, PostUrl = Url.Action("Cancel")!, What = $"نسب الملكية السارية من {AppCulture.Day(c.EffectiveDate)} — بعد الإلغاء تعود النسب السابقة لها. التوزيعات المعتمدة لا تتغير." });
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.OwnershipCancel)]
    public async Task<IActionResult> Cancel(OwnCancelForm m, CancellationToken ct)
    {
        var c = await Db.OwnershipChanges.FirstOrDefaultAsync(x => x.Id == m.Id, ct);
        if (c is null) return NotFound();
        if (c.Status == OwnerDocStatus.Cancelled) return Fail("هذا التغيير ملغى بالفعل.");
        if (!ModelState.IsValid) { m.PostUrl = Url.Action("Cancel")!; m.HasEntry = false; return CancelView(m); }
        c.Status = OwnerDocStatus.Cancelled; c.CancelReason = m.Reason.Trim();
        return await SaveAsync(ct) ?? Done($"تم إلغاء نسب الملكية السارية من {AppCulture.Day(c.EffectiveDate)}.");
    }
}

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

/// <summary>الملاك: the owners' records and each owner's card.</summary>
[Authorize(Policy = PermissionNames.OwnersView)]
public class OwnersController : OwnersControllerBase
{
    public OwnersController(IApplicationDbContext db, IOwnerAccounting own, ISafeBalanceGuard guard, ICurrentUserService me) : base(db, own, guard, me) { }

    [HttpGet]
    public async Task<IActionResult> Index(string? q, string? state, string? export, CancellationToken ct)
    {
        q = q?.Trim();
        var owners = await Db.CompanyOwners
            .Where(o => string.IsNullOrEmpty(q) || o.Name.Contains(q) || (o.Phone != null && o.Phone.Contains(q)) || (o.NationalId != null && o.NationalId.Contains(q)))
            .Where(o => state == null || state == "" || o.IsActive == (state == "on")).OrderBy(o => o.Name).ToListAsync(ct);
        bool canCap = Can(PermissionNames.CapitalView), canPct = Can(PermissionNames.OwnershipView), canCash = Can(PermissionNames.OwnerCashView);
        var pct = canPct ? (await Own.OwnershipOnAsync(ClientTime.Today, ct)).ToDictionary(l => l.OwnerId, l => l.Percentage) : new();
        var capital = canCap ? await Own.CreditBalancesAsync(OwnerAccounting.CapitalKind, ct) : new();
        var current = canCash ? await Own.CreditBalancesAsync(OwnerAccounting.CurrentKind, ct) : new();

        var page = new OwnPage { Title = "الملاك", Help = "owners" };
        if (Can(PermissionNames.OwnersCreate)) page.Actions.Add(Modal("➕ مالك جديد", Url.Action("Form"), "مالك جديد", primary: true));
        page.Kpis.Add(new("عدد الملاك", owners.Count.ToString(), $"{owners.Count(o => o.IsActive)} نشط", Unit: null));
        if (canCap) page.Kpis.Add(new("رأس المال المدفوع", N(capital.Values.Sum()), "على حسابات الملاك", "k-sales"));
        if (canCash) page.Kpis.Add(new("صافي جاري الملاك", N(current.Values.Sum()), "موجب = مستحق للملاك", "k-collect"));
        page.Filter = FilterBarVm.For(Url.Action("Index")).Text("q", "بحث (الاسم / الهاتف / الرقم القومي)", q)
            .Select("state", "الحالة", new[] { new SelectListItem("نشط", "on"), new SelectListItem("موقوف", "off") }, state, searchable: false);

        var headers = new List<string> { "الاسم", "الهاتف" };
        if (canPct) headers.Add("نسبة الملكية %");
        if (canCap) headers.Add("رأس المال المدفوع");
        if (canCash) headers.Add("رصيد الجاري");
        headers.Add("الحالة");
        page.Sections.Add(new OwnSection
        {
            Title = "قائمة الملاك",
            Table = new OwnTable
            {
                Headers = headers.ToArray(), Empty = "لا يوجد ملاك — أضف أول مالك من «➕ مالك جديد».",
                Rows = owners.Select(o =>
                {
                    var cells = new List<object?> { new OwnLink(o.Name, Url.Action("Details", new { id = o.Id })!), o.Phone };
                    if (canPct) cells.Add(pct.TryGetValue(o.Id, out var p) ? p : null);
                    if (canCap) cells.Add(capital.GetValueOrDefault(o.Id));
                    if (canCash) cells.Add(current.GetValueOrDefault(o.Id));
                    cells.Add(Active(o.IsActive));
                    return new OwnRow { Cells = cells.ToArray(), Faded = !o.IsActive }
                        .Add(true, Link("📇 البطاقة", Url.Action("Details", new { id = o.Id })))
                        .Add(Can(PermissionNames.OwnersEdit), Modal("✏️ تعديل", Url.Action("Form", new { id = o.Id }), $"تعديل {o.Name}"))
                        .Add(Can(PermissionNames.OwnersDelete), Post("🗑 حذف", Url.Action("Delete", new { id = o.Id }), $"حذف المالك «{o.Name}»؟ (مسموح فقط لمالك بلا أي حركات)", danger: true));
                }).ToList()
            }
        });
        return Show(page, export);
    }

    [HttpGet]
    public async Task<IActionResult> Details(Guid id, string? export, CancellationToken ct)
    {
        var o = await Db.CompanyOwners.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (o is null) return NotFound();
        var page = new OwnPage { Title = $"بطاقة المالك — {o.Name}", Subtitle = o.Phone, Badge = Active(o.IsActive), Help = "owner-card", Tabs = true };
        page.Actions.Add(Link("رجوع للملاك", Url.Action("Index")));
        if (Can(PermissionNames.OwnersEdit)) page.Actions.Add(Modal("✏️ تعديل", Url.Action("Form", new { id }), $"تعديل {o.Name}"));
        if (Can(PermissionNames.OwnersReportsView)) page.Actions.Add(Link("📄 كشف الحساب", Url.Action("Show", "OwnerReports", new { id = "statement", ownerId = id })));

        var employee = o.EmployeeId is Guid eid ? await Db.Employees.Where(e => e.Id == eid).Select(e => e.FullName).FirstOrDefaultAsync(ct) : null;
        page.Sections.Add(new OwnSection
        {
            Key = "data", Title = "البيانات",
            Facts = { ("الاسم", o.Name), ("الهاتف", o.Phone), ("الرقم القومي", o.NationalId), ("البريد الإلكتروني", o.Email), ("الموظف المرتبط", employee), ("ملاحظات", o.Notes) }
        });
        if (Can(PermissionNames.CapitalView))
        {
            var committed = await CapitalMath.CommittedAsync(Db, ct);
            var paid = (await Own.CreditBalancesAsync(OwnerAccounting.CapitalKind, ct)).GetValueOrDefault(id);
            page.Kpis.Add(new("رأس المال المتفق عليه", N(committed.GetValueOrDefault(id)), null, "k-tasks"));
            page.Kpis.Add(new("رأس المال المدفوع", N(paid), $"المتبقي {N(Math.Max(0, committed.GetValueOrDefault(id) - paid))}", "k-sales"));
            var txns = await Db.OwnerCapitalTransactions.Where(t => t.OwnerId == id).OrderByDescending(t => t.Date).ToListAsync(ct);
            page.Sections.Add(new OwnSection
            {
                Key = "capital", Title = "رأس المال",
                Table = new OwnTable
                {
                    Headers = new[] { "الرقم", "التاريخ", "النوع", "المبلغ", "ملاحظات", "الحالة" },
                    Rows = txns.Select(t => new OwnRow { Faded = t.Status == OwnerDocStatus.Cancelled, Cells = new object?[] { $"CAP-{t.Number}", t.Date, t.Type.Ar(), t.Type == CapitalTxnType.Refund ? -t.Amount : t.Amount, t.Notes, State(t.Status) } }).ToList()
                }
            });
        }
        if (Can(PermissionNames.OwnershipView))
        {
            var lines = await Db.OwnershipChangeLines.Include(l => l.Change).Where(l => l.OwnerId == id && l.Change!.Status == OwnerDocStatus.Posted)
                .OrderByDescending(l => l.Change!.EffectiveDate).ToListAsync(ct);
            var now = (await Own.OwnershipOnAsync(ClientTime.Today, ct)).FirstOrDefault(l => l.OwnerId == id)?.Percentage ?? 0;
            page.Kpis.Add(new("نسبة الملكية الحالية", Pct(now), null, "k-reserve", null));
            page.Sections.Add(new OwnSection
            {
                Key = "ownership", Title = "نسب الملكية",
                Table = new OwnTable { Headers = new[] { "سارية من", "النسبة %", "المرجع" }, Rows = lines.Select(l => new OwnRow { Cells = new object?[] { AppCulture.Day(l.Change!.EffectiveDate), l.Percentage, l.Change.Reference } }).ToList() }
            });
        }
        if (Can(PermissionNames.OwnerCashView))
        {
            decimal cur = (await Own.CreditBalancesAsync(OwnerAccounting.CurrentKind, ct)).GetValueOrDefault(id),
                adv = -(await Own.CreditBalancesAsync(OwnerAccounting.AdvanceKind, ct)).GetValueOrDefault(id),
                loan = (await Own.CreditBalancesAsync(OwnerAccounting.LoanKind, ct)).GetValueOrDefault(id);
            page.Kpis.Add(new("رصيد الجاري", N(cur), $"سلف عليه {N(adv)} · قروض له {N(loan)}", "k-collect"));
            var moves = await Db.OwnerCashMovements.Where(t => t.OwnerId == id).OrderByDescending(t => t.Date).ToListAsync(ct);
            page.Sections.Add(new OwnSection
            {
                Key = "cash", Title = "السحوبات والإيداعات",
                Table = new OwnTable
                {
                    Headers = new[] { "الرقم", "التاريخ", "النوع", "المبلغ", "ملاحظات", "الحالة" },
                    Rows = moves.Select(t => new OwnRow { Faded = t.Status == OwnerDocStatus.Cancelled, Cells = new object?[] { $"OWD-{t.Number}", t.Date, t.Kind.Ar(), t.Amount, t.Notes, State(t.Status) } }).ToList()
                }
            });
        }
        if (Can(PermissionNames.ProfitDistributionView))
        {
            var lines = await Db.ProfitDistributionLines.Include(l => l.Distribution)
                .Where(l => l.OwnerId == id && l.Distribution!.Status != DistributionStatus.Draft && l.Distribution.Status != DistributionStatus.Cancelled)
                .OrderByDescending(l => l.Distribution!.Date).ToListAsync(ct);
            page.Kpis.Add(new("توزيعات لم تُصرف", N(lines.Sum(l => l.Amount - l.PaidAmount)), $"إجمالي التوزيعات {N(lines.Sum(l => l.Amount))}", "k-alerts"));
            page.Sections.Add(new OwnSection
            {
                Key = "dividends", Title = "توزيعات الأرباح",
                Table = new OwnTable
                {
                    Headers = new[] { "التوزيع", "التاريخ", "النسبة %", "المستحق", "المصروف", "المتبقي" },
                    Rows = lines.Select(l => new OwnRow { Cells = new object?[] { new OwnLink($"DIV-{l.Distribution!.Number}", Url.Action("Details", "ProfitDistributions", new { id = l.DistributionId })!), l.Distribution.Date, l.Percentage, l.Amount, l.PaidAmount, l.Amount - l.PaidAmount } }).ToList(),
                    Totals = new object?[] { "الإجمالي", null, null, lines.Sum(l => l.Amount), lines.Sum(l => l.PaidAmount), lines.Sum(l => l.Amount - l.PaidAmount) }
                }
            });
        }
        if (Can(PermissionNames.PartnershipsView))
        {
            var members = await Db.PartnershipMembers.Include(m => m.Agreement).Where(m => m.OwnerId == id).OrderByDescending(m => m.Agreement!.EffectiveFrom).ToListAsync(ct);
            page.Sections.Add(new OwnSection
            {
                Key = "partnerships", Title = "الشراكات",
                Table = new OwnTable
                {
                    Headers = new[] { "الاتفاقية", "الاسم", "سارية من", "نسبة الشراكة %", "نسبة الربح %", "الحالة" },
                    Rows = members.Select(m => new OwnRow { Faded = m.Agreement!.Status != PartnershipStatus.Active, Cells = new object?[] { new OwnLink($"PTN-{m.Agreement.Number}", Url.Action("Details", "Partnerships", new { id = m.AgreementId })!), m.Agreement.Name, AppCulture.Day(m.Agreement.EffectiveFrom), m.PartnershipPct, m.ProfitPct, m.Agreement.Status.Ar() } }).ToList()
                }
            });
        }
        if (Can(PermissionNames.ExternalInvestmentsView))
        {
            var ext = await Db.ExternalOwnerInvestments.Where(x => x.OwnerId == id).OrderByDescending(x => x.Number).ToListAsync(ct);
            page.Sections.Add(new OwnSection
            {
                Key = "external", Title = "استثمارات خارجية", Note = "معلومات فقط — لا تدخل في حسابات الشركة.",
                Table = new OwnTable
                {
                    Headers = new[] { "الرقم", "الاستثمار", "الجهة", "المبلغ", "الحالة" },
                    Rows = ext.Select(x => new OwnRow { Cells = new object?[] { new OwnLink($"EXT-{x.Number}", Url.Action("Details", "ExternalOwnerInvestments", new { id = x.Id })!), x.Name, x.ExternalEntity, x.InitialAmount, x.Status.Ar() } }).ToList()
                }
            });
        }
        page.Sections.Add(await AttachmentsAsync(OwnerRecordType.Owner, id, Can(PermissionNames.OwnersEdit), ct));
        return Show(page, export);
    }

    [HttpGet]
    public async Task<IActionResult> Form(Guid? id, CancellationToken ct)
    {
        if (!Can(id is null ? PermissionNames.OwnersCreate : PermissionNames.OwnersEdit)) return Forbid();
        var m = new OwnerForm();
        if (id is Guid oid)
        {
            var o = await Db.CompanyOwners.FirstOrDefaultAsync(x => x.Id == oid, ct);
            if (o is null) return NotFound();
            m = new OwnerForm { Id = o.Id, Name = o.Name, Phone = o.Phone, NationalId = o.NationalId, Email = o.Email, EmployeeId = o.EmployeeId, IsActive = o.IsActive, Notes = o.Notes };
        }
        return await FormViewAsync(m, ct);
    }

    private async Task<IActionResult> FormViewAsync(OwnerForm m, CancellationToken ct)
    {
        m.Employees = await Db.Employees.Where(e => e.IsActive || e.Id == m.EmployeeId).OrderBy(e => e.FullName).Select(e => new SelectListItem(e.FullName, e.Id.ToString())).ToListAsync(ct);
        return PartialView("_OwnerForm", m);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Form(OwnerForm m, CancellationToken ct)
    {
        var isNew = m.Id == Guid.Empty;
        if (!Can(isNew ? PermissionNames.OwnersCreate : PermissionNames.OwnersEdit)) return Forbid();
        m.Name = (m.Name ?? "").Trim();
        if (await Db.CompanyOwners.AnyAsync(o => o.Name == m.Name && o.Id != m.Id, ct)) ModelState.AddModelError(nameof(m.Name), "يوجد مالك بنفس الاسم.");
        if (m.EmployeeId is Guid e && !await Db.Employees.AnyAsync(x => x.Id == e, ct)) ModelState.AddModelError(nameof(m.EmployeeId), "الموظف غير موجود.");
        if (!ModelState.IsValid) return await FormViewAsync(m, ct);
        CompanyOwner? owner;
        if (isNew) Db.CompanyOwners.Add(owner = new CompanyOwner());
        else
        {
            owner = await Db.CompanyOwners.FirstOrDefaultAsync(x => x.Id == m.Id, ct);
            if (owner is null) return NotFound();
            await RenameAccountsAsync(owner.Id, owner.Name, m.Name, ct);
        }
        owner.Name = m.Name; owner.Phone = m.Phone?.Trim(); owner.NationalId = m.NationalId?.Trim(); owner.Email = m.Email?.Trim();
        owner.EmployeeId = m.EmployeeId; owner.IsActive = isNew || m.IsActive; owner.Notes = m.Notes?.Trim();
        return await SaveAsync(ct) ?? Done(isNew ? $"تمت إضافة المالك «{owner.Name}»." : $"تم تعديل بيانات المالك «{owner.Name}».");
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.OwnersDelete)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var o = await Db.CompanyOwners.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (o is null) return NotFound();
        var used = await Db.OwnerCapitalCommitments.AnyAsync(x => x.OwnerId == id, ct) || await Db.OwnerCapitalTransactions.AnyAsync(x => x.OwnerId == id, ct)
            || await Db.OwnershipChangeLines.AnyAsync(x => x.OwnerId == id, ct) || await Db.OwnerCashMovements.AnyAsync(x => x.OwnerId == id, ct)
            || await Db.PartnershipMembers.AnyAsync(x => x.OwnerId == id, ct) || await Db.ProfitSharingMembers.AnyAsync(x => x.OwnerId == id, ct)
            || await Db.ProfitDistributionLines.AnyAsync(x => x.OwnerId == id, ct);
        if (used) return Refuse($"لا يمكن حذف «{o.Name}» لأن له حركات أو نسبًا مسجَّلة — أوقفه من «تعديل» بدلًا من حذفه.");
        // The confidential records aren't named to someone who may not see them.
        if (await Db.ExternalOwnerInvestments.AnyAsync(x => x.OwnerId == id, ct)) return Refuse($"لا يمكن حذف «{o.Name}» لأن له سجلات مرتبطة — أوقفه من «تعديل» بدلًا من حذفه.");
        Db.OwnerAttachments.RemoveRange(await Db.OwnerAttachments.Where(a => a.RecordType == OwnerRecordType.Owner && a.RecordId == id).ToListAsync(ct));
        Db.CompanyOwners.Remove(o);
        await Db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم حذف المالك «{o.Name}».";
        return RedirectToAction(nameof(Index));
    }
}

/// <summary>Agreed capital per owner, shared by the owner card, the capital page and the reports.</summary>
internal static class CapitalMath
{
    public static async Task<Dictionary<Guid, decimal>> CommittedAsync(IApplicationDbContext db, CancellationToken ct) =>
        (await db.OwnerCapitalCommitments.Where(l => l.Change!.Status == OwnerDocStatus.Posted)
            .Select(l => new { l.OwnerId, l.Amount, l.Change!.Type }).ToListAsync(ct))
        .GroupBy(l => l.OwnerId).ToDictionary(g => g.Key, g => g.Sum(l => l.Type == CapitalChangeType.Decrease ? -l.Amount : l.Amount));
}

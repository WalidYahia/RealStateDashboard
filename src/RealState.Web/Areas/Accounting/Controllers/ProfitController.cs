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

/// <summary>اتفاقيات توزيع الأرباح: rules that say who shares a profit; a distribution picks one (or the default).</summary>
[Authorize(Policy = PermissionNames.ProfitSharingView)]
public class ProfitSharingController : OwnersControllerBase
{
    public ProfitSharingController(IApplicationDbContext db, IOwnerAccounting own, ISafeBalanceGuard guard, ICurrentUserService me) : base(db, own, guard, me) { }

    [HttpGet]
    public async Task<IActionResult> Index(OwnerScope? scope, string? export, CancellationToken ct)
    {
        var list = await Db.ProfitSharingAgreements.Include(a => a.Members).Where(a => scope == null || a.Scope == scope).OrderByDescending(a => a.EffectiveFrom).ToListAsync(ct);
        var names = await PartyNamesAsync(ct);
        var projects = await Db.Projects.Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var investments = await Db.CompanyInvestments.Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var page = new OwnPage { Title = "اتفاقيات توزيع الأرباح", Help = "profit-sharing" };
        if (Can(PermissionNames.ProfitSharingCreate)) page.Actions.Add(Modal("➕ قاعدة توزيع", Url.Action("Form"), "قاعدة توزيع أرباح جديدة", primary: true, xl: true));
        page.Notices.Add(("بدون قاعدة: أرباح الشركة تُوزَّع حسب نسب الملكية، وأرباح المشروع أو الاستثمار حسب اتفاقية شراكته.", false));
        page.Filter = FilterBarVm.For(Url.Action("Index")).Select("scope", "تخص", new[] { OwnerScope.Company, OwnerScope.Project, OwnerScope.Investment }.Select(x => new SelectListItem(x.Ar(), x.ToString())), scope, searchable: false);
        page.Sections.Add(new OwnSection
        {
            Title = "القواعد",
            Table = new OwnTable
            {
                Headers = new[] { "الاسم", "تخص", "أساس التوزيع", "النسب", "سارية من", "حتى", "الحالة" }, Empty = "لا توجد قواعد — القاعدة الافتراضية مطبَّقة.",
                Rows = list.Select(a => new OwnRow
                {
                    Faded = !a.IsActive,
                    Cells = new object?[] { a.Name, a.ProjectId is Guid p ? $"مشروع: {projects.GetValueOrDefault(p, "—")}" : a.InvestmentId is Guid i ? $"استثمار: {investments.GetValueOrDefault(i, "—")}" : a.Scope.Ar(), a.Basis.Ar(),
                        a.Basis == ProfitBasis.Custom ? string.Join("، ", a.Members.OrderByDescending(x => x.Percentage).Select(x => $"{names(x.PartnerType, x.OwnerId, x.ExternalPartnerId)}: {Pct(x.Percentage)}")) : null,
                        AppCulture.Day(a.EffectiveFrom), a.EffectiveTo is DateTime e ? AppCulture.Day(e) : null, a.IsActive ? new OwnBadge("نشطة", "state-on") : new OwnBadge("موقوفة", "state-off") }
                }
                .Add(Can(PermissionNames.ProfitSharingEdit), Modal("✏️ تعديل", Url.Action("Form", new { id = a.Id }), $"تعديل {a.Name}", xl: true))
                .Add(Can(PermissionNames.ProfitSharingEdit), Post("🗑 حذف", Url.Action("Delete", new { id = a.Id }), $"حذف القاعدة «{a.Name}»؟", danger: true))).ToList()
            }
        });
        return Show(page, export);
    }

    private async Task<IActionResult> FormViewAsync(ProfitSharingForm m, CancellationToken ct)
    {
        m.Parties = await PartyOptionsAsync(m.Lines, ct); m.Projects = await ProjectOptionsAsync(ct); m.Investments = await InvestmentOptionsAsync(ct);
        return PartialView("_ProfitSharingForm", m);
    }

    [HttpGet]
    public async Task<IActionResult> Form(Guid? id, CancellationToken ct)
    {
        if (!Can(id is null ? PermissionNames.ProfitSharingCreate : PermissionNames.ProfitSharingEdit)) return Forbid();
        if (id is null) return await FormViewAsync(new ProfitSharingForm { EffectiveFrom = ClientTime.Today, Lines = { new OwnLine(), new OwnLine() } }, ct);
        var a = await Db.ProfitSharingAgreements.Include(x => x.Members).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return NotFound();
        return await FormViewAsync(new ProfitSharingForm
        {
            Id = a.Id, Name = a.Name, Scope = a.Scope, ProjectId = a.ProjectId, InvestmentId = a.InvestmentId, Basis = a.Basis, EffectiveFrom = a.EffectiveFrom, EffectiveTo = a.EffectiveTo, Reference = a.Reference, Notes = a.Notes, IsActive = a.IsActive,
            Lines = a.Members.OrderByDescending(x => x.Percentage).Select(x => new OwnLine { Party = PartyKey(x.PartnerType, x.OwnerId, x.ExternalPartnerId), Value = x.Percentage }).ToList()
        }, ct);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Form(ProfitSharingForm m, CancellationToken ct)
    {
        var isNew = m.Id == Guid.Empty;
        if (!Can(isNew ? PermissionNames.ProfitSharingCreate : PermissionNames.ProfitSharingEdit)) return Forbid();
        if (m.Scope == OwnerScope.Other || !Enum.IsDefined(m.Scope) || !Enum.IsDefined(m.Basis)) return BadRequest();
        if (m.Scope != OwnerScope.Project) m.ProjectId = null;
        if (m.Scope != OwnerScope.Investment) m.InvestmentId = null;
        if (m.Scope == OwnerScope.Project && !await Db.Projects.AnyAsync(p => p.Id == m.ProjectId, ct)) ModelState.AddModelError(nameof(m.ProjectId), "اختر المشروع.");
        if (m.Scope == OwnerScope.Investment && !await Db.CompanyInvestments.AnyAsync(p => p.Id == m.InvestmentId, ct)) ModelState.AddModelError(nameof(m.InvestmentId), "اختر الاستثمار.");
        if (m.Scope == OwnerScope.Company && m.Basis == ProfitBasis.Partnership) ModelState.AddModelError(nameof(m.Basis), "أرباح الشركة لا تتبع اتفاقية شراكة — اختر نسب الملكية أو نسبًا مخصصة.");
        if (m.EffectiveFrom.Year is < 2000 or > 2100) ModelState.AddModelError(nameof(m.EffectiveFrom), "أدخل تاريخًا صحيحًا.");
        if (m.EffectiveTo is DateTime end && (end.Date < m.EffectiveFrom.Date || end.Year > 2100)) ModelState.AddModelError(nameof(m.EffectiveTo), "تاريخ النهاية قبل البداية أو غير صحيح.");
        var lines = m.Basis == ProfitBasis.Custom ? await CheckLinesAsync(m.Lines, l => l.Value, percent: true, ct) : new List<OwnLine>();
        if (!ModelState.IsValid) return await FormViewAsync(m, ct);
        ProfitSharingAgreement? a;
        if (isNew) Db.ProfitSharingAgreements.Add(a = new ProfitSharingAgreement());
        else
        {
            a = await Db.ProfitSharingAgreements.Include(x => x.Members).FirstOrDefaultAsync(x => x.Id == m.Id, ct);
            if (a is null) return NotFound();
            Db.ProfitSharingMembers.RemoveRange(a.Members);
        }
        a.Name = m.Name.Trim(); a.Scope = m.Scope; a.ProjectId = m.ProjectId; a.InvestmentId = m.InvestmentId; a.Basis = m.Basis; a.EffectiveFrom = m.EffectiveFrom.Date; a.EffectiveTo = m.EffectiveTo?.Date;
        a.Reference = m.Reference?.Trim(); a.Notes = m.Notes?.Trim(); a.IsActive = isNew || m.IsActive;
        foreach (var l in lines)
        {
            var (type, owner, partner) = ParseParty(l.Party)!.Value;
            Db.ProfitSharingMembers.Add(new ProfitSharingMember { AgreementId = a.Id, PartnerType = type, OwnerId = owner, ExternalPartnerId = partner, Percentage = l.Value!.Value });
        }
        return await SaveAsync(ct) ?? Done(isNew ? $"تمت إضافة قاعدة توزيع الأرباح «{a.Name}»." : $"تم تعديل قاعدة توزيع الأرباح «{a.Name}» (التوزيعات المعتمدة لا تتأثر).");
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.ProfitSharingEdit)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var a = await Db.ProfitSharingAgreements.Include(x => x.Members).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return NotFound();
        if (await Db.ProfitDistributions.AnyAsync(d => d.SharingAgreementId == id, ct)) return Refuse($"لا يمكن حذف «{a.Name}» لأن توزيعات استخدمتها — أوقفها من «تعديل».");
        Db.ProfitSharingMembers.RemoveRange(a.Members);
        Db.ProfitSharingAgreements.Remove(a);
        await Db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم حذف قاعدة توزيع الأرباح «{a.Name}».";
        return RedirectToAction(nameof(Index));
    }
}

/// <summary>توزيعات الأرباح: draft → approved (entry) → paid. Percentages are frozen on the lines at approval.</summary>
[Authorize(Policy = PermissionNames.ProfitDistributionView)]
public class ProfitDistributionsController : OwnersControllerBase
{
    public ProfitDistributionsController(IApplicationDbContext db, IOwnerAccounting own, ISafeBalanceGuard guard, ICurrentUserService me) : base(db, own, guard, me) { }

    private static OwnBadge Badge(DistributionStatus s) => new(s.Ar(), s.BadgeClass());

    private async Task<Func<ProfitDistribution, string>> TargetsAsync(CancellationToken ct)
    {
        var projects = await Db.Projects.Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var investments = await Db.CompanyInvestments.Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        return d => d.ProjectId is Guid p ? $"مشروع: {projects.GetValueOrDefault(p, "—")}" : d.InvestmentId is Guid i ? $"استثمار: {investments.GetValueOrDefault(i, "—")}" : "الشركة";
    }

    /// <summary>What may be distributed now: retained earnings for the company, else the scope's profit not distributed yet.</summary>
    private async Task<decimal> AvailableAsync(OwnerScope scope, Guid? projectId, Guid? investmentId, CancellationToken ct) => scope == OwnerScope.Company
        ? await Own.CreditBalanceAsync(LedgerAccounts.RetainedEarnings, ct)
        : await ScopeProfit.NetAsync(Db, scope, projectId, investmentId, ct) - await ScopeProfit.DistributedAsync(Db, scope, projectId, investmentId, ct);

    [HttpGet]
    public async Task<IActionResult> Index(int? year, DistributionStatus? status, string? export, CancellationToken ct)
    {
        var list = await Db.ProfitDistributions.Include(d => d.Lines).Where(d => (year == null || d.Year == year) && (status == null || d.Status == status)).OrderByDescending(d => d.Number).ToListAsync(ct);
        var target = await TargetsAsync(ct);
        var retained = await Own.CreditBalanceAsync(LedgerAccounts.RetainedEarnings, ct);
        var approved = list.Where(d => d.Status is DistributionStatus.Approved or DistributionStatus.PartiallyPaid or DistributionStatus.Paid).ToList();
        decimal due = approved.SelectMany(d => d.Lines).Where(l => l.PartnerType != PartnerType.Company).Sum(l => l.Amount), paid = approved.SelectMany(d => d.Lines).Sum(l => l.PaidAmount);
        var page = new OwnPage { Title = "توزيعات الأرباح", Help = "distributions" };
        if (Can(PermissionNames.ProfitDistributionCreate)) page.Actions.Add(Modal("➕ توزيع أرباح", Url.Action("Form"), "مسودة توزيع أرباح", primary: true));
        if (Can(PermissionNames.YearClosePost)) page.Actions.Add(Link("📅 إقفال السنة", Url.Action("Index", "YearClose")));
        page.Kpis.Add(new("الأرباح المحتجزة المتاحة", N(retained), "بعد إقفال السنوات وخصم التوزيعات", "k-sales"));
        page.Kpis.Add(new("توزيعات معتمدة", N(due), $"{approved.Count} توزيع"));
        page.Kpis.Add(new("لم تُصرف بعد", N(due - paid), $"صُرف {N(paid)}", "k-alerts"));
        var years = await Db.ProfitDistributions.Select(d => d.Year).Distinct().OrderByDescending(y => y).ToListAsync(ct);
        page.Filter = FilterBarVm.For(Url.Action("Index")).Select("year", "عن سنة", years.Select(y => new SelectListItem(y.ToString(), y.ToString())), year, searchable: false)
            .Select("status", "الحالة", Enum.GetValues<DistributionStatus>().Select(x => new SelectListItem(x.Ar(), x.ToString())), status, searchable: false);
        page.Sections.Add(new OwnSection
        {
            Title = "التوزيعات",
            Table = new OwnTable
            {
                Headers = new[] { "الرقم", "التاريخ", "عن سنة", "أرباح", "المبلغ", "المصروف", "الحالة" }, Empty = "لا توجد توزيعات.",
                Rows = list.Select(d => new OwnRow { Faded = d.Status == DistributionStatus.Cancelled, Cells = new object?[] { new OwnLink($"DIV-{d.Number}", Url.Action("Details", new { id = d.Id })!), d.Date, d.Year.ToString(), target(d), d.Amount, d.Lines.Sum(l => l.PaidAmount), Badge(d.Status) } }
                    .Add(true, Link("📇 التفاصيل", Url.Action("Details", new { id = d.Id })))).ToList(),
                Totals = new object?[] { "إجمالي المعتمد", null, null, null, approved.Sum(d => d.Amount), paid, null }
            }
        });
        return Show(page, export);
    }

    [HttpGet]
    public async Task<IActionResult> Details(Guid id, string? export, CancellationToken ct)
    {
        var d = await Db.ProfitDistributions.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (d is null) return NotFound();
        var names = await PartyNamesAsync(ct);
        var lineIds = d.Lines.Select(l => l.Id).ToList();
        var payments = await Db.ProfitDistributionPayments.Where(p => lineIds.Contains(p.LineId)).OrderByDescending(p => p.Date).ToListAsync(ct);
        var rule = d.SharingAgreementId is Guid rid ? await Db.ProfitSharingAgreements.Where(r => r.Id == rid).Select(r => r.Name).FirstOrDefaultAsync(ct) : null;
        string Who(ProfitDistributionLine l) => names(l.PartnerType, l.OwnerId, l.ExternalPartnerId);

        var page = new OwnPage { Title = $"توزيع أرباح DIV-{d.Number}", Subtitle = $"{(await TargetsAsync(ct))(d)} · عن سنة {d.Year}", Badge = Badge(d.Status), Help = "distribution" };
        page.Actions.Add(Link("رجوع للتوزيعات", Url.Action("Index")));
        if (d.Status == DistributionStatus.Draft)
        {
            if (Can(PermissionNames.ProfitDistributionApprove)) page.Actions.Add(Modal("✅ اعتماد", Url.Action("Approve", new { id }), $"اعتماد DIV-{d.Number}"));
            if (Can(PermissionNames.ProfitDistributionCreate))
            {
                page.Actions.Add(Modal("✏️ تعديل", Url.Action("Form", new { id }), $"تعديل DIV-{d.Number}"));
                page.Actions.Add(Post("🗑 حذف المسودة", Url.Action("Delete", new { id }), $"حذف المسودة DIV-{d.Number}؟", danger: true));
            }
            page.Notices.Add(("مسودة: لم يُسجَّل أي قيد بعد، ولا يُستحق شيء لأحد قبل الاعتماد.", false));
        }
        else if (d.Status != DistributionStatus.Cancelled && Can(PermissionNames.ProfitDistributionCancel))
            page.Actions.Add(Modal("↺ إلغاء التوزيع", Url.Action("Cancel", new { id }), $"إلغاء DIV-{d.Number}", danger: true));
        page.Kpis.Add(new("المبلغ الموزَّع", N(d.Amount), $"المقترح وقت الإعداد {N(d.SuggestedAmount)}"));
        page.Kpis.Add(new("المصروف", N(d.Lines.Sum(l => l.PaidAmount)), null, "k-collect"));
        page.Kpis.Add(new("المتبقي للصرف", N(d.Lines.Where(l => l.PartnerType != PartnerType.Company).Sum(l => l.Amount - l.PaidAmount)), null, "k-alerts"));
        var payable = d.Status is DistributionStatus.Approved or DistributionStatus.PartiallyPaid;
        page.Sections.Add(new OwnSection
        {
            Key = "lines", Title = "الأنصبة", Note = d.Lines.Any(l => l.PartnerType == PartnerType.Company) ? "نصيب الشركة يبقى في الأرباح المحتجزة ولا يُصرف." : null,
            Table = new OwnTable
            {
                Headers = new[] { "المستفيد", "الصفة", "النسبة %", "المستحق", "المصروف", "المتبقي" },
                Rows = d.Lines.OrderByDescending(l => l.Percentage).Select(l => new OwnRow { Cells = new object?[] { Who(l), l.PartnerType.Ar(), l.Percentage, l.Amount, l.PartnerType == PartnerType.Company ? null : l.PaidAmount, l.PartnerType == PartnerType.Company ? null : l.Amount - l.PaidAmount } }
                    .Add(payable && l.PartnerType != PartnerType.Company && l.PaidAmount < l.Amount && Can(PermissionNames.ProfitDistributionPay), Modal("💵 صرف", Url.Action("Pay", new { id = l.Id }), $"صرف نصيب {Who(l)}"))).ToList(),
                Totals = new object?[] { "الإجمالي", null, d.Lines.Sum(l => l.Percentage), d.Lines.Sum(l => l.Amount), d.Lines.Sum(l => l.PaidAmount), d.Lines.Where(l => l.PartnerType != PartnerType.Company).Sum(l => l.Amount - l.PaidAmount) }
            }
        });
        page.Sections.Add(new OwnSection
        {
            Key = "payments", Title = "عمليات الصرف",
            Table = new OwnTable
            {
                Headers = new[] { "الرقم", "التاريخ", "المستفيد", "المبلغ", "ملاحظات", "الحالة" }, Empty = "لم يُصرف شيء بعد.",
                Rows = payments.Select(p => new OwnRow { Faded = p.Status == OwnerDocStatus.Cancelled, Cells = new object?[] { $"DVP-{p.Number}", p.Date, Who(d.Lines.First(l => l.Id == p.LineId)), p.Amount, p.Status == OwnerDocStatus.Cancelled ? $"أُلغي: {p.CancelReason}" : p.Notes, State(p.Status) } }
                    .Add(p.SafeTransactionId != null, Link("🖨 السند", Url.Action("PrintOne", "Expenses", new { id = p.SafeTransactionId }), true))
                    .Add(Can(PermissionNames.ProfitDistributionCancel) && p.Status == OwnerDocStatus.Posted, Modal("↺ إلغاء", Url.Action("PayCancel", new { id = p.Id }), $"إلغاء DVP-{p.Number}", danger: true))).ToList()
            }
        });
        page.Sections.Add(new OwnSection
        {
            Key = "data", Title = "بيانات التوزيع",
            Facts = { ("تاريخ التوزيع", d.Date), ("قاعدة التوزيع", rule ?? (d.Scope == OwnerScope.Company ? "نسب الملكية (الافتراضية)" : "اتفاقية الشراكة (الافتراضية)")), ("أساس المبلغ / ملاحظات", d.Notes),
                ("اعتمده", d.ApprovedAt is DateTime at ? $"{d.ApprovedBy} — {AppCulture.When(at)}" : null), ("سبب الإلغاء", d.CancelReason) }
        });
        return Show(page, export);
    }

    // ---------- Draft ----------
    private async Task<IActionResult> FormViewAsync(DistributionForm m, CancellationToken ct)
    {
        m.Projects = await ProjectOptionsAsync(ct); m.Investments = await InvestmentOptionsAsync(ct);
        m.Rules = await Db.ProfitSharingAgreements.Where(r => r.IsActive || r.Id == m.SharingAgreementId).OrderBy(r => r.Name).Select(r => new SelectListItem(r.Name, r.Id.ToString())).ToListAsync(ct);
        ViewBag.Retained = await Own.CreditBalanceAsync(LedgerAccounts.RetainedEarnings, ct);
        return PartialView("_DistributionForm", m);
    }

    /// <summary>The suggested amount for the picked scope (the form's «المتاح» line).</summary>
    [HttpGet, Authorize(Policy = PermissionNames.ProfitDistributionCreate)]
    public async Task<IActionResult> Available(OwnerScope scope, Guid? projectId, Guid? investmentId, CancellationToken ct)
        => Json(new { amount = scope == OwnerScope.Project && projectId is null || scope == OwnerScope.Investment && investmentId is null ? (decimal?)null
            : await AvailableAsync(scope, scope == OwnerScope.Project ? projectId : null, scope == OwnerScope.Investment ? investmentId : null, ct) });

    [HttpGet, Authorize(Policy = PermissionNames.ProfitDistributionCreate)]
    public async Task<IActionResult> Form(Guid? id, CancellationToken ct)
    {
        if (id is null) return await FormViewAsync(new DistributionForm { Date = ClientTime.Now, Year = ClientTime.Today.Year - 1 }, ct);
        var d = await Db.ProfitDistributions.FirstOrDefaultAsync(x => x.Id == id && x.Status == DistributionStatus.Draft, ct);
        return d is null ? NotFound() : await FormViewAsync(new DistributionForm { Id = d.Id, Scope = d.Scope, ProjectId = d.ProjectId, InvestmentId = d.InvestmentId, Year = d.Year, Date = d.Date, SharingAgreementId = d.SharingAgreementId, Amount = d.Amount, Notes = d.Notes }, ct);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.ProfitDistributionCreate)]
    public async Task<IActionResult> Form(DistributionForm m, CancellationToken ct)
    {
        if (m.Scope == OwnerScope.Other || !Enum.IsDefined(m.Scope)) return BadRequest();
        m.Amount = Math.Round(m.Amount, 2);
        if (m.Scope != OwnerScope.Project) m.ProjectId = null;
        if (m.Scope != OwnerScope.Investment) m.InvestmentId = null;
        CheckDate(m.Date, nameof(m.Date));
        if (m.Scope == OwnerScope.Project && !await Db.Projects.AnyAsync(p => p.Id == m.ProjectId, ct)) ModelState.AddModelError(nameof(m.ProjectId), "اختر المشروع.");
        if (m.Scope == OwnerScope.Investment && !await Db.CompanyInvestments.AnyAsync(p => p.Id == m.InvestmentId, ct)) ModelState.AddModelError(nameof(m.InvestmentId), "اختر الاستثمار.");
        var rule = await RuleAsync(m.SharingAgreementId, m.Scope, m.ProjectId, m.InvestmentId, m.Date, ct);
        List<ProfitShare> shares = new();
        if (ModelState.IsValid)
            try { shares = await Own.SharesAsync(m.Scope, m.ProjectId, m.InvestmentId, rule, m.Date, ct); }
            catch (InvalidOperationException ex) { ModelState.AddModelError("", ex.Message); }
        if (!ModelState.IsValid) return await FormViewAsync(m, ct);

        ProfitDistribution? d;
        if (m.Id == Guid.Empty) Db.ProfitDistributions.Add(d = new ProfitDistribution { Number = await NextAsync(Db.ProfitDistributions.Select(x => x.Number), m.Date.Year, ct) });
        else
        {
            d = await Db.ProfitDistributions.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == m.Id, ct);
            if (d is null) return NotFound();
            if (d.Status != DistributionStatus.Draft) return Fail("لا يُعدَّل توزيع بعد اعتماده.");
            Db.ProfitDistributionLines.RemoveRange(d.Lines);
        }
        d.Scope = m.Scope; d.ProjectId = m.ProjectId; d.InvestmentId = m.InvestmentId; d.Year = m.Year; d.Date = m.Date; d.SharingAgreementId = m.SharingAgreementId; d.Amount = m.Amount; d.Notes = m.Notes?.Trim();
        d.SuggestedAmount = await AvailableAsync(m.Scope, m.ProjectId, m.InvestmentId, ct);
        foreach (var l in Split(shares, m.Amount)) { l.DistributionId = d.Id; Db.ProfitDistributionLines.Add(l); }
        if (await SaveAsync(ct) is { } failed) return failed;
        TempData["StatusMessage"] = $"تم حفظ مسودة توزيع الأرباح DIV-{d.Number} بمبلغ {N(d.Amount)} ج.م.";
        return Json(new { ok = true, redirect = Url.Action("Details", new { id = d.Id }) });
    }

    /// <summary>The picked rule, checked against the scope and date (null = the default rule).</summary>
    private async Task<ProfitSharingAgreement?> RuleAsync(Guid? id, OwnerScope scope, Guid? projectId, Guid? investmentId, DateTime date, CancellationToken ct)
    {
        if (id is null) return null;
        var r = await Db.ProfitSharingAgreements.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null || r.Scope != scope || r.ProjectId != projectId || r.InvestmentId != investmentId) ModelState.AddModelError(nameof(DistributionForm.SharingAgreementId), "قاعدة التوزيع لا تخص هذا النطاق (الشركة / المشروع / الاستثمار).");
        else if (!r.IsActive || r.EffectiveFrom.Date > date.Date || r.EffectiveTo?.Date < date.Date) ModelState.AddModelError(nameof(DistributionForm.SharingAgreementId), "قاعدة التوزيع غير سارية في تاريخ التوزيع.");
        return r;
    }

    /// <summary>Shares in piasters that total the amount exactly and are never negative: each takes the rounded running total less what went before it.</summary>
    private static List<ProfitDistributionLine> Split(List<ProfitShare> shares, decimal amount)
    {
        decimal pct = 0, given = 0;
        var lines = new List<ProfitDistributionLine>();
        foreach (var s in shares)
        {
            pct += s.Percentage;
            var upTo = lines.Count == shares.Count - 1 ? amount : Math.Round(amount * pct / 100m, 2, MidpointRounding.AwayFromZero);
            lines.Add(new ProfitDistributionLine { PartnerType = s.Type, OwnerId = s.OwnerId, ExternalPartnerId = s.ExternalPartnerId, Percentage = s.Percentage, Amount = upTo - given });
            given = upTo;
        }
        return lines;
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.ProfitDistributionCreate)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var d = await Db.ProfitDistributions.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (d is null) return NotFound();
        if (d.Status != DistributionStatus.Draft) return Refuse("لا يُحذف توزيع بعد اعتماده — استخدم «إلغاء التوزيع».", "Details", new { id });
        Db.ProfitDistributionLines.RemoveRange(d.Lines);
        Db.ProfitDistributions.Remove(d);
        await Db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم حذف مسودة التوزيع DIV-{d.Number}.";
        return RedirectToAction(nameof(Index));
    }

    // ---------- Approve ----------
    [HttpGet, Authorize(Policy = PermissionNames.ProfitDistributionApprove)]
    public async Task<IActionResult> Approve(Guid id, CancellationToken ct)
    {
        var d = await Db.ProfitDistributions.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.Status == DistributionStatus.Draft, ct);
        if (d is null) return NotFound();
        var names = await PartyNamesAsync(ct);
        ViewBag.Names = names;
        ViewBag.Available = await AvailableAsync(d.Scope, d.ProjectId, d.InvestmentId, ct);
        return PartialView("_ApproveForm", d);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.ProfitDistributionApprove)]
    public async Task<IActionResult> Approve(Guid id, bool confirmed, CancellationToken ct)
    {
        var d = await Db.ProfitDistributions.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (d is null) return NotFound();
        if (d.Status != DistributionStatus.Draft) return Fail("هذا التوزيع معتمد أو ملغى بالفعل.");
        // The percentages must still be the ones in force on the distribution date.
        var rule = await RuleAsync(d.SharingAgreementId, d.Scope, d.ProjectId, d.InvestmentId, d.Date, ct);
        if (!ModelState.IsValid) return Fail(ModelState.Values.SelectMany(v => v.Errors).First().ErrorMessage);
        List<ProfitDistributionLine> now;
        try { now = Split(await Own.SharesAsync(d.Scope, d.ProjectId, d.InvestmentId, rule, d.Date, ct), d.Amount); }
        catch (InvalidOperationException ex) { return Fail(ex.Message); }
        string Key(ProfitDistributionLine l) => $"{PartyKey(l.PartnerType, l.OwnerId, l.ExternalPartnerId)}|{l.Percentage:0.####}";
        if (!now.Select(Key).OrderBy(x => x).SequenceEqual(d.Lines.Select(Key).OrderBy(x => x)))
            return Fail("تغيّرت النسب منذ إعداد المسودة — افتح «تعديل» واحفظ لتحديث الأنصبة، ثم اعتمد.");

        var posted = d.Lines.Where(l => l.PartnerType != PartnerType.Company && l.Amount > 0).ToList();
        var total = posted.Sum(l => l.Amount);
        if (total == 0) return Fail("لا يوجد نصيب مستحق لغير الشركة في هذا التوزيع.");
        if (!confirmed)
        {
            decimal available = await AvailableAsync(d.Scope, d.ProjectId, d.InvestmentId, ct), retained = await Own.CreditBalanceAsync(LedgerAccounts.RetainedEarnings, ct);
            var warnings = new List<string>();
            if (d.Amount > available) warnings.Add($"المبلغ ({N(d.Amount)} ج.م) أكبر من المتاح للتوزيع ({N(available)} ج.م).");
            if (total > retained) warnings.Add($"رصيد «الأرباح المحتجزة» {N(retained)} ج.م وسيصبح مدينًا بعد القيد — الأصح إقفال السنة المالية أولًا.");
            if (warnings.Count > 0) return Json(new { ok = false, confirm = string.Join("<br>", warnings) + "<br>هل تريد الاعتماد رغم ذلك؟", confirmField = "confirmed" });
        }
        var ownerIds = posted.Where(l => l.OwnerId != null).Select(l => l.OwnerId!.Value).ToList();
        var partnerIds = posted.Where(l => l.ExternalPartnerId != null).Select(l => l.ExternalPartnerId!.Value).ToList();
        var owners = await Db.CompanyOwners.Where(o => ownerIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, ct);
        var partners = await Db.ExternalPartners.Where(p => partnerIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var desc = $"توزيع أرباح DIV-{d.Number} — {(await TargetsAsync(ct))(d)} — عن سنة {d.Year}";
        var lines = new List<LedgerLine> { new(LedgerAccounts.RetainedEarnings, total, 0, desc, ProjectId: d.ProjectId) };
        lines.AddRange(posted.Select(l => (l.PartnerType == PartnerType.Owner ? Own.OwnerDividend(owners[l.OwnerId!.Value]) : Own.PartnerDividend(partners[l.ExternalPartnerId!.Value])) with { Credit = l.Amount, Memo = desc, ProjectId = d.ProjectId }));
        d.JournalEntryId = (await Engine.PostAsync(d.Date, desc, AccountingSources.ProfitDistribution, d.Id, lines, ct)).Id;
        d.Status = DistributionStatus.Approved; d.ApprovedAt = ClientTime.Now; d.ApprovedBy = User.Identity?.Name;
        return await SaveAsync(ct) ?? Done($"تم اعتماد توزيع الأرباح DIV-{d.Number} بمبلغ {N(d.Amount)} ج.م.");
    }

    private IAccountingEngine Engine => HttpContext.RequestServices.GetRequiredService<IAccountingEngine>();

    // ---------- Cancel ----------
    [HttpGet, Authorize(Policy = PermissionNames.ProfitDistributionCancel)]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct)
    {
        var d = await Db.ProfitDistributions.FirstOrDefaultAsync(x => x.Id == id, ct);
        return d is null ? NotFound() : CancelView(new OwnCancelForm { Id = id, On = ClientTime.Now, PostUrl = Url.Action("Cancel")!, What = $"DIV-{d.Number} — {N(d.Amount)} ج.م" });
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.ProfitDistributionCancel)]
    public async Task<IActionResult> Cancel(OwnCancelForm m, CancellationToken ct)
    {
        var d = await Db.ProfitDistributions.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == m.Id, ct);
        if (d is null) return NotFound();
        m.PostUrl = Url.Action("Cancel")!; m.What = $"DIV-{d.Number} — {N(d.Amount)} ج.م";
        if (d.Status is DistributionStatus.Draft or DistributionStatus.Cancelled) return Fail("هذا التوزيع مسودة أو ملغى بالفعل.");
        if (d.Lines.Any(l => l.PaidAmount > 0)) return Fail("صُرف جزء من هذا التوزيع — ألغِ عمليات الصرف أولًا ثم ألغِ التوزيع.");
        CheckDate(m.On, nameof(m.On));
        if (m.On.Date < d.Date.Date) ModelState.AddModelError(nameof(m.On), "تاريخ الإلغاء لا يسبق تاريخ التوزيع.");
        if (!ModelState.IsValid) return CancelView(m);
        var on = m.On < d.Date ? d.Date : m.On;
        d.CancelEntryId = (await Own.ReverseEntryAsync(d.JournalEntryId!.Value, on, m.Reason.Trim(), AccountingSources.ProfitDistribution, d.Id, ct)).Id;
        d.Status = DistributionStatus.Cancelled; d.CancelledOn = on; d.CancelReason = m.Reason.Trim();
        return await SaveAsync(ct) ?? Done($"تم إلغاء توزيع الأرباح DIV-{d.Number} بقيد عكسي.");
    }

    // ---------- Pay ----------
    private async Task<IActionResult> PayViewAsync(OwnMoneyForm m, ProfitDistributionLine l, CancellationToken ct)
    {
        m.PostUrl = Url.Action("Pay")!;
        m.Info = $"DIV-{l.Distribution!.Number} — {(await PartyNamesAsync(ct))(l.PartnerType, l.OwnerId, l.ExternalPartnerId)} · المستحق {N(l.Amount)} · المصروف {N(l.PaidAmount)} · المتبقي {N(l.Amount - l.PaidAmount)} ج.م. القيد: من ح/ توزيعات أرباح مستحقة إلى ح/ الخزنة.";
        return await MoneyFormAsync(m, ct);
    }

    [HttpGet, Authorize(Policy = PermissionNames.ProfitDistributionPay)]
    public async Task<IActionResult> Pay(Guid id, CancellationToken ct)
    {
        var l = await Db.ProfitDistributionLines.Include(x => x.Distribution).FirstOrDefaultAsync(x => x.Id == id, ct);
        return l is null ? NotFound() : await PayViewAsync(new OwnMoneyForm { ParentId = id, Date = ClientTime.Now, Amount = l.Amount - l.PaidAmount }, l, ct);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.ProfitDistributionPay)]
    public async Task<IActionResult> Pay(OwnMoneyForm m, CancellationToken ct)
    {
        var l = await Db.ProfitDistributionLines.Include(x => x.Distribution).FirstOrDefaultAsync(x => x.Id == m.ParentId, ct);
        if (l is null) return NotFound();
        var d = l.Distribution!;
        if (d.Status is not (DistributionStatus.Approved or DistributionStatus.PartiallyPaid) || l.PartnerType == PartnerType.Company) return Fail("لا يُصرف إلا من توزيع معتمد لم يكتمل صرفه.");
        await CheckMoneyAsync(m, true, m.Amount, ct);
        if (m.Amount > l.Amount - l.PaidAmount) ModelState.AddModelError(nameof(m.Amount), $"المبلغ أكبر من المتبقي ({N(l.Amount - l.PaidAmount)}).");
        if (m.Date.Date < d.Date.Date) ModelState.AddModelError(nameof(m.Date), "تاريخ الصرف لا يسبق تاريخ التوزيع.");
        if (!ModelState.IsValid) return await PayViewAsync(m, l, ct);
        LedgerLine account; string name;
        if (l.PartnerType == PartnerType.Owner) { var o = await Db.CompanyOwners.FirstAsync(x => x.Id == l.OwnerId, ct); account = Own.OwnerDividend(o); name = o.Name; }
        else { var p = await Db.ExternalPartners.FirstAsync(x => x.Id == l.ExternalPartnerId, ct); account = Own.PartnerDividend(p); name = p.Name; }
        var doc = new ProfitDistributionPayment { Number = await NextAsync(Db.ProfitDistributionPayments.Select(x => x.Number), m.Date.Year, ct), Date = m.Date, Amount = m.Amount, LineId = l.Id, SafeId = m.SafeId, Notes = m.Notes?.Trim() };
        Db.ProfitDistributionPayments.Add(doc);
        await Own.PostCashAsync(doc, TxnType.Expense, TxnSource.DividendPayment, m.Amount, $"صرف توزيعات أرباح — {name} — DIV-{d.Number} (DVP-{doc.Number})", new[] { account with { Debit = m.Amount } }, d.ProjectId, ct);
        l.PaidAmount += m.Amount;
        await RefreshStatusAsync(d, ct);
        return await SaveAsync(ct) ?? Done($"تم صرف {N(m.Amount)} ج.م من توزيعات الأرباح إلى «{name}» (DVP-{doc.Number}).");
    }

    /// <summary>Approved / partially paid / paid, from the lines as they are now (tracked changes included).</summary>
    private async Task RefreshStatusAsync(ProfitDistribution d, CancellationToken ct)
    {
        var lines = (await Db.ProfitDistributionLines.Where(l => l.DistributionId == d.Id).ToListAsync(ct)).Where(l => l.PartnerType != PartnerType.Company).ToList();
        d.Status = lines.All(l => l.PaidAmount >= l.Amount) ? DistributionStatus.Paid : lines.Any(l => l.PaidAmount > 0) ? DistributionStatus.PartiallyPaid : DistributionStatus.Approved;
    }

    [HttpGet, Authorize(Policy = PermissionNames.ProfitDistributionCancel)]
    public async Task<IActionResult> PayCancel(Guid id, CancellationToken ct)
    {
        var p = await Db.ProfitDistributionPayments.FirstOrDefaultAsync(x => x.Id == id, ct);
        return p is null ? NotFound() : CancelView(new OwnCancelForm { Id = id, On = ClientTime.Now, PostUrl = Url.Action("PayCancel")!, What = $"DVP-{p.Number} — {N(p.Amount)} ج.م" });
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.ProfitDistributionCancel)]
    public async Task<IActionResult> PayCancel(OwnCancelForm m, CancellationToken ct)
    {
        var p = await Db.ProfitDistributionPayments.Include(x => x.Line).ThenInclude(l => l!.Distribution).FirstOrDefaultAsync(x => x.Id == m.Id, ct);
        if (p is null) return NotFound();
        m.PostUrl = Url.Action("PayCancel")!; m.What = $"DVP-{p.Number} — {N(p.Amount)} ج.م";
        if (p.Status == OwnerDocStatus.Posted && ModelState.IsValid && m.On.Date >= p.Date.Date && m.On.Date <= ClientTime.Today)
        {
            p.Line!.PaidAmount -= p.Amount;
            await RefreshStatusAsync(p.Line.Distribution!, ct);
        }
        return await CancelDocAsync(p, m, $"تم إلغاء صرف التوزيعات DVP-{p.Number} بقيد عكسي.", ct);
    }
}

/// <summary>إقفال السنة المالية: moves a finished calendar year's result to retained earnings; reopening reverses it.</summary>
[Authorize(Policy = PermissionNames.YearClosePost)]
public class YearCloseController : OwnersControllerBase
{
    public YearCloseController(IApplicationDbContext db, IOwnerAccounting own, ISafeBalanceGuard guard, ICurrentUserService me) : base(db, own, guard, me) { }

    [HttpGet]
    public async Task<IActionResult> Index(string? export, CancellationToken ct)
    {
        var years = await Own.YearsAsync(ct);
        var closings = await Db.YearClosings.OrderByDescending(c => c.CreatedAt).ToListAsync(ct);
        var page = new OwnPage { Title = "إقفال السنة المالية", Subtitle = "السنة المالية = السنة الميلادية (1 يناير — 31 ديسمبر)", Help = "year-close" };
        page.Kpis.Add(new("رصيد الأرباح المحتجزة", N(await Own.CreditBalanceAsync(LedgerAccounts.RetainedEarnings, ct)), "المتاح لتوزيع أرباح الشركة", "k-sales"));
        page.Sections.Add(new OwnSection
        {
            Key = "years", Title = "السنوات",
            Table = new OwnTable
            {
                Headers = new[] { "السنة", "الإيرادات", "المصروفات", "صافي الربح / الخسارة", "لم يُقفل بعد", "الحالة" }, Empty = "لا توجد قيود.",
                Rows = years.Select(y =>
                {
                    var closed = closings.Any(c => c.Year == y.Year && c.Status == OwnerDocStatus.Posted);
                    var over = y.Year < ClientTime.Today.Year;
                    var open = y.HasOpen;
                    var badge = !over ? new OwnBadge("السنة الجارية", "badge-role") : !closed ? new OwnBadge("غير مقفلة", "state-warn") : open ? new OwnBadge("تحتاج إقفالًا تكميليًا", "state-warn") : new OwnBadge("مقفلة", "state-on");
                    return new OwnRow { Cells = new object?[] { y.Year.ToString(), y.Revenue, y.Expense, y.NetProfit, y.Remaining, badge } }
                        .Add(over && (open || !closed) && (y.Revenue != 0 || y.Expense != 0), Post(closed ? "🔒 إقفال تكميلي" : "🔒 إقفال", Url.Action("Close", new { year = y.Year }), $"إقفال سنة {y.Year}: ترحيل {N(y.Remaining)} ج.م إلى الأرباح المحتجزة بقيد تاريخه 31/12/{y.Year}؟"))
                        .Add(closed, Modal("🔓 إعادة فتح", Url.Action("Reopen", new { year = y.Year }), $"إعادة فتح سنة {y.Year}", danger: true));
                }).ToList()
            }
        });
        page.Sections.Add(new OwnSection
        {
            Key = "log", Title = "سجل الإقفال",
            Table = new OwnTable
            {
                Headers = new[] { "السنة", "المرحَّل للأرباح المحتجزة", "نُفّذ في", "بواسطة", "ملاحظات", "الحالة" }, Empty = "لم تُقفل أي سنة بعد.",
                Rows = closings.Select(c => new OwnRow { Faded = c.Status == OwnerDocStatus.Cancelled, Cells = new object?[] { c.Year.ToString(), c.NetProfit, c.CreatedAt, c.CreatedBy, c.CancelReason, c.Status == OwnerDocStatus.Posted ? new OwnBadge("ساري", "state-on") : new OwnBadge("أُعيد فتحها", "state-off") } }).ToList()
            }
        });
        return Show(page, export);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Close(int year, CancellationToken ct)
    {
        if (year >= ClientTime.Today.Year || year < 2000) return Refuse("لا تُقفل السنة إلا بعد انتهائها.");
        try
        {
            var c = await Own.CloseYearAsync(year, ct);
            await Db.SaveChangesAsync(ct);
            TempData["StatusMessage"] = $"تم إقفال سنة {year}: {(c.NetProfit >= 0 ? "ربح" : "خسارة")} {N(Math.Abs(c.NetProfit))} ج.م رُحِّل إلى الأرباح المحتجزة.";
        }
        catch (InvalidOperationException ex) { return Refuse(ex.Message); }
        catch (DbUpdateException) { return Refuse("تعذّر الإقفال لأن بيانات تغيّرت في نفس اللحظة. أعد المحاولة."); }
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public IActionResult Reopen(int year) => CancelView(new OwnCancelForm { On = ClientTime.Now, HasEntry = false, PostUrl = Url.Action("Reopen", new { year })!, What = $"إعادة فتح سنة {year}: يُسجَّل قيد عكسي بتاريخ 31/12/{year} يعيد أرصدة الإيرادات والمصروفات ويخصم صافيها من الأرباح المحتجزة." });

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Reopen(int year, OwnCancelForm m, CancellationToken ct)
    {
        if (!ModelState.IsValid) { m.PostUrl = Url.Action("Reopen", new { year })!; m.HasEntry = false; return CancelView(m); }
        var closings = await Db.YearClosings.Where(c => c.Year == year && c.Status == OwnerDocStatus.Posted).ToListAsync(ct);
        if (closings.Count == 0) return Fail("هذه السنة غير مقفلة.");
        var balance = await Own.CreditBalanceAsync(LedgerAccounts.RetainedEarnings, ct);
        if (closings.Sum(c => c.NetProfit) > 0 && balance < closings.Sum(c => c.NetProfit))
            return Fail("وُزِّع جزء من أرباح هذه السنة، فإعادة الفتح ستجعل الأرباح المحتجزة سالبة. ألغِ التوزيع أولًا.");
        foreach (var c in closings) await Own.ReopenYearAsync(c, m.Reason.Trim(), ct);
        return await SaveAsync(ct) ?? Done($"أُعيد فتح سنة {year} بقيد عكسي.");
    }
}

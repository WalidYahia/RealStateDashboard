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

/// <summary>الشركاء الخارجيون: partners of projects / investments who aren't owners.</summary>
[Authorize(Policy = PermissionNames.PartnershipsView)]
public class ExternalPartnersController : OwnersControllerBase
{
    public ExternalPartnersController(IApplicationDbContext db, IOwnerAccounting own, ISafeBalanceGuard guard, ICurrentUserService me) : base(db, own, guard, me) { }

    [HttpGet]
    public async Task<IActionResult> Index(string? q, string? export, CancellationToken ct)
    {
        q = q?.Trim();
        var list = await Db.ExternalPartners.Where(p => string.IsNullOrEmpty(q) || p.Name.Contains(q) || (p.Phone != null && p.Phone.Contains(q))).OrderBy(p => p.Name).ToListAsync(ct);
        var current = await Own.CreditBalancesAsync(OwnerAccounting.PartnerCurrentKind, ct);
        var dividends = await Own.CreditBalancesAsync(OwnerAccounting.PartnerDividendKind, ct);
        var deals = (await Db.PartnershipMembers.Where(m => m.ExternalPartnerId != null && m.Agreement!.Status == PartnershipStatus.Active)
            .GroupBy(m => m.ExternalPartnerId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct)).ToDictionary(x => x.Key, x => x.Count);
        var page = new OwnPage { Title = "الشركاء الخارجيون", Help = "external-partners" };
        if (Can(PermissionNames.PartnershipsCreate)) page.Actions.Add(Modal("➕ شريك جديد", Url.Action("Form"), "شريك خارجي جديد", primary: true));
        page.Filter = FilterBarVm.For(Url.Action("Index")).Text("q", "بحث (الاسم / الهاتف)", q);
        page.Sections.Add(new OwnSection
        {
            Title = "قائمة الشركاء",
            Table = new OwnTable
            {
                Headers = new[] { "الاسم", "الهاتف", "اتفاقيات سارية", "رصيد الجاري (له)", "توزيعات لم تُصرف", "الحالة" }, Empty = "لا يوجد شركاء خارجيون.",
                Rows = list.Select(p => new OwnRow { Faded = !p.IsActive, Cells = new object?[] { p.Name, p.Phone, deals.GetValueOrDefault(p.Id), current.GetValueOrDefault(p.Id), dividends.GetValueOrDefault(p.Id), Active(p.IsActive) } }
                    .Add(Can(PermissionNames.OwnersReportsView), Link("📄 كشف الحساب", Url.Action("Show", "OwnerReports", new { id = "partner-statement", partnerId = p.Id })))
                    .Add(Can(PermissionNames.PartnershipsEdit), Modal("✏️ تعديل", Url.Action("Form", new { id = p.Id }), $"تعديل {p.Name}"))
                    .Add(Can(PermissionNames.PartnershipsCancel), Post("🗑 حذف", Url.Action("Delete", new { id = p.Id }), $"حذف الشريك «{p.Name}»؟ (مسموح فقط لشريك بلا اتفاقيات أو حركات)", danger: true))).ToList(),
                Totals = new object?[] { "الإجمالي", null, null, list.Sum(p => current.GetValueOrDefault(p.Id)), list.Sum(p => dividends.GetValueOrDefault(p.Id)), null }
            }
        });
        return Show(page, export);
    }

    [HttpGet]
    public async Task<IActionResult> Form(Guid? id, CancellationToken ct)
    {
        if (!Can(id is null ? PermissionNames.PartnershipsCreate : PermissionNames.PartnershipsEdit)) return Forbid();
        if (id is null) return PartialView("_ExternalPartnerForm", new ExternalPartnerForm());
        var p = await Db.ExternalPartners.FirstOrDefaultAsync(x => x.Id == id, ct);
        return p is null ? NotFound() : PartialView("_ExternalPartnerForm", new ExternalPartnerForm { Id = p.Id, Name = p.Name, Phone = p.Phone, IsActive = p.IsActive, Notes = p.Notes });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Form(ExternalPartnerForm m, CancellationToken ct)
    {
        var isNew = m.Id == Guid.Empty;
        if (!Can(isNew ? PermissionNames.PartnershipsCreate : PermissionNames.PartnershipsEdit)) return Forbid();
        m.Name = (m.Name ?? "").Trim();
        if (await Db.ExternalPartners.AnyAsync(p => p.Name == m.Name && p.Id != m.Id, ct)) ModelState.AddModelError(nameof(m.Name), "يوجد شريك بنفس الاسم.");
        if (!ModelState.IsValid) return PartialView("_ExternalPartnerForm", m);
        ExternalPartner? partner;
        if (isNew) Db.ExternalPartners.Add(partner = new ExternalPartner());
        else
        {
            partner = await Db.ExternalPartners.FirstOrDefaultAsync(x => x.Id == m.Id, ct);
            if (partner is null) return NotFound();
            await RenameAccountsAsync(partner.Id, partner.Name, m.Name, ct);
        }
        partner.Name = m.Name; partner.Phone = m.Phone?.Trim(); partner.IsActive = isNew || m.IsActive; partner.Notes = m.Notes?.Trim();
        return await SaveAsync(ct) ?? Done(isNew ? $"تمت إضافة الشريك «{partner.Name}»." : $"تم تعديل بيانات الشريك «{partner.Name}».");
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.PartnershipsCancel)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var p = await Db.ExternalPartners.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return NotFound();
        if (await Db.PartnershipMembers.AnyAsync(x => x.ExternalPartnerId == id, ct) || await Db.PartnerCashMovements.AnyAsync(x => x.ExternalPartnerId == id, ct)
            || await Db.ProfitSharingMembers.AnyAsync(x => x.ExternalPartnerId == id, ct) || await Db.ProfitDistributionLines.AnyAsync(x => x.ExternalPartnerId == id, ct))
            return Refuse($"لا يمكن حذف «{p.Name}» لأن له اتفاقيات أو حركات — أوقفه من «تعديل» بدلًا من حذفه.");
        Db.ExternalPartners.Remove(p);
        await Db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم حذف الشريك «{p.Name}».";
        return RedirectToAction(nameof(Index));
    }
}

/// <summary>What a scope (project / investment) earned and how much of it was already distributed.</summary>
internal static class ScopeProfit
{
    public static async Task<decimal> NetAsync(IApplicationDbContext db, OwnerScope scope, Guid? projectId, Guid? investmentId, CancellationToken ct) => scope switch
    {
        OwnerScope.Project when projectId is Guid p => (await Reports.Controllers.ProjectProfitsController.BuildAsync(db, p, ct)).TotNetProfit,
        OwnerScope.Investment when investmentId is Guid i => await db.InvestmentTransactions.Where(t => t.InvestmentId == i && t.Status == OwnerDocStatus.Posted).SumAsync(t => t.ResultChange, ct),
        _ => 0m
    };

    public static async Task<decimal> DistributedAsync(IApplicationDbContext db, OwnerScope scope, Guid? projectId, Guid? investmentId, CancellationToken ct) =>
        await db.ProfitDistributions.Where(d => d.Scope == scope && d.ProjectId == projectId && d.InvestmentId == investmentId
            && d.Status != DistributionStatus.Draft && d.Status != DistributionStatus.Cancelled).SumAsync(d => d.Amount, ct);
}

/// <summary>اتفاقيات الشراكة: who shares a project / investment and by how much. A change is a new version; the old one stays.</summary>
[Authorize(Policy = PermissionNames.PartnershipsView)]
public class PartnershipsController : OwnersControllerBase
{
    public PartnershipsController(IApplicationDbContext db, IOwnerAccounting own, ISafeBalanceGuard guard, ICurrentUserService me) : base(db, own, guard, me) { }

    private static OwnBadge Badge(PartnershipStatus s) => new(s.Ar(), s == PartnershipStatus.Active ? "state-on" : s == PartnershipStatus.Ended ? "state-off" : "badge-role");

    private async Task<Func<PartnershipAgreement, string>> TargetsAsync(CancellationToken ct)
    {
        var projects = await Db.Projects.Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var investments = await Db.CompanyInvestments.Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        return a => a.ProjectId is Guid p ? $"مشروع: {projects.GetValueOrDefault(p, "—")}" : a.InvestmentId is Guid i ? $"استثمار: {investments.GetValueOrDefault(i, "—")}" : a.Scope.Ar();
    }

    [HttpGet]
    public async Task<IActionResult> Index(string? q, Guid? projectId, PartnershipStatus? status, string? export, CancellationToken ct)
    {
        q = q?.Trim();
        var list = await Db.PartnershipAgreements.Include(a => a.Members)
            .Where(a => (string.IsNullOrEmpty(q) || a.Name.Contains(q)) && (projectId == null || a.ProjectId == projectId) && (status == null ? a.Status != PartnershipStatus.Replaced : a.Status == status))
            .OrderByDescending(a => a.Number).ThenByDescending(a => a.Version).ToListAsync(ct);
        var names = await PartyNamesAsync(ct);
        var target = await TargetsAsync(ct);
        var page = new OwnPage { Title = "اتفاقيات الشراكة", Help = "partnerships" };
        if (Can(PermissionNames.PartnershipsCreate)) page.Actions.Add(Modal("➕ اتفاقية شراكة", Url.Action("Form"), "اتفاقية شراكة جديدة", primary: true, xl: true));
        page.Actions.Add(Link("👥 الشركاء الخارجيون", Url.Action("Index", "ExternalPartners")));
        page.Filter = FilterBarVm.For(Url.Action("Index")).Text("q", "بحث بالاسم", q).Select("projectId", "المشروع", await ProjectOptionsAsync(ct), projectId)
            .Select("status", "الحالة", Enum.GetValues<PartnershipStatus>().Select(x => new SelectListItem(x.Ar(), x.ToString())), status, allText: "السارية والمنتهية", searchable: false);
        page.Sections.Add(new OwnSection
        {
            Title = "الاتفاقيات",
            Table = new OwnTable
            {
                Headers = new[] { "الرقم", "الاسم", "تخص", "سارية من", "حتى", "الشركاء ونسبهم", "الحالة" }, Empty = "لا توجد اتفاقيات شراكة.",
                Rows = list.Select(a => new OwnRow { Faded = a.Status != PartnershipStatus.Active, Cells = new object?[] { new OwnLink($"PTN-{a.Number}/{a.Version}", Url.Action("Details", new { id = a.Id })!), a.Name, target(a), AppCulture.Day(a.EffectiveFrom), a.EffectiveTo is DateTime e ? AppCulture.Day(e) : null, string.Join("، ", a.Members.OrderByDescending(m => m.PartnershipPct).Select(m => $"{names(m.PartnerType, m.OwnerId, m.ExternalPartnerId)}: {Pct(m.PartnershipPct)}")), Badge(a.Status) } }
                    .Add(true, Link("📇 التفاصيل", Url.Action("Details", new { id = a.Id })))).ToList()
            }
        });
        return Show(page, export);
    }

    [HttpGet]
    public async Task<IActionResult> Details(Guid id, string? export, CancellationToken ct)
    {
        var a = await Db.PartnershipAgreements.Include(x => x.Members).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return NotFound();
        var names = await PartyNamesAsync(ct);
        var versions = await Db.PartnershipAgreements.Where(x => x.Number == a.Number).OrderByDescending(x => x.Version).ToListAsync(ct);
        var versionIds = versions.Select(v => v.Id).ToList();
        var cash = await Db.PartnerCashMovements.Include(c => c.Partner).Where(c => versionIds.Contains(c.AgreementId)).OrderByDescending(c => c.Date).ToListAsync(ct);
        var live = cash.Where(c => c.Status == OwnerDocStatus.Posted).ToList();
        var canProfit = a.Scope switch { OwnerScope.Project => Can(PermissionNames.ReportsProjectProfits), OwnerScope.Investment => Can(PermissionNames.InvestmentsView), _ => false };
        var net = canProfit ? await ScopeProfit.NetAsync(Db, a.Scope, a.ProjectId, a.InvestmentId, ct) : 0;

        var page = new OwnPage { Title = $"اتفاقية شراكة PTN-{a.Number}/{a.Version}", Subtitle = $"{a.Name} · {(await TargetsAsync(ct))(a)}", Badge = Badge(a.Status), Help = "partnership", Tabs = true };
        page.Actions.Add(Link("رجوع للاتفاقيات", Url.Action("Index")));
        var hasExternal = a.Members.Any(m => m.PartnerType == PartnerType.External);
        if (Can(PermissionNames.PartnershipsCreate) && hasExternal && a.Status != PartnershipStatus.Replaced) page.Actions.Add(Modal("💵 حركة شريك خارجي", Url.Action("CashForm", new { id }), "حركة نقدية لشريك خارجي"));
        if (Can(PermissionNames.PartnershipsEdit) && a.Status == PartnershipStatus.Active)
        {
            page.Actions.Add(Modal("📝 نسخة جديدة (تعديل النسب)", Url.Action("Form", new { previousId = id }), $"نسخة جديدة من PTN-{a.Number}", xl: true));
            page.Actions.Add(Modal("⏹ إنهاء الاتفاقية", Url.Action("End", new { id }), "إنهاء الاتفاقية", danger: true));
        }
        if (canProfit)
        {
            page.Kpis.Add(new(net >= 0 ? "صافي الربح" : "صافي الخسارة", N(net), a.Scope == OwnerScope.Project ? "من تقرير أرباح المشاريع" : "نتيجة الاستثمار", "k-sales"));
            page.Kpis.Add(new("سبق توزيعه", N(await ScopeProfit.DistributedAsync(Db, a.Scope, a.ProjectId, a.InvestmentId, ct)), "توزيعات معتمدة", "k-collect"));
        }
        page.Kpis.Add(new("مساهمات الشركاء الخارجيين", N(live.Where(c => c.Kind == PartnerCashKind.Contribution).Sum(c => c.Amount)), $"تسويات مدفوعة {N(live.Where(c => c.Kind == PartnerCashKind.Settlement).Sum(c => c.Amount))}", "k-tasks"));

        var headers = new List<string> { "الطرف", "الصفة", "نسبة الشراكة %", "نسبة الربح %", "نسبة الخسارة %", "الالتزام المالي", "المدفوع" };
        if (canProfit) headers.Add(net >= 0 ? "نصيبه من الربح" : "نصيبه من الخسارة");
        page.Sections.Add(new OwnSection
        {
            Key = "members", Title = "الشركاء",
            Note = "«المدفوع» لحركات الشركاء الخارجيين فقط؛ أموال الملاك في صفحات رأس المال والسحوبات." + (canProfit ? " النصيب من الربح أو الخسارة إرشادي — لا يُستحق إلا بتوزيع معتمد." : ""),
            Table = new OwnTable
            {
                Headers = headers.ToArray(),
                Rows = a.Members.OrderByDescending(m => m.PartnershipPct).Select(m =>
                {
                    var cells = new List<object?> { names(m.PartnerType, m.OwnerId, m.ExternalPartnerId), m.PartnerType.Ar(), m.PartnershipPct, m.ProfitPct, m.LossPct, m.CapitalCommitment,
                        m.PartnerType == PartnerType.External ? live.Where(c => c.ExternalPartnerId == m.ExternalPartnerId && c.Kind == PartnerCashKind.Contribution).Sum(c => c.Amount) : null };
                    if (canProfit) cells.Add(Math.Round(net * (net >= 0 ? m.ProfitPct : m.LossPct) / 100m, 2));
                    return new OwnRow { Cells = cells.ToArray() };
                }).ToList()
            }
        });
        page.Sections.Add(new OwnSection
        {
            Key = "cash", Title = "حركات الشركاء الخارجيين",
            Table = new OwnTable
            {
                Headers = new[] { "الرقم", "التاريخ", "الشريك", "النوع", "وارد", "منصرف", "ملاحظات", "الحالة" },
                Rows = cash.Select(c => new OwnRow { Faded = c.Status == OwnerDocStatus.Cancelled, Cells = new object?[] { $"PTC-{c.Number}", c.Date, c.Partner?.Name, c.Kind.Ar(), c.Kind == PartnerCashKind.Contribution ? c.Amount : null, c.Kind == PartnerCashKind.Settlement ? c.Amount : null, c.Status == OwnerDocStatus.Cancelled ? $"أُلغيت: {c.CancelReason}" : c.Notes, State(c.Status) } }
                    .Add(c.SafeTransactionId != null, Link("🖨 السند", Url.Action("PrintOne", c.Kind == PartnerCashKind.Settlement ? "Expenses" : "Incomes", new { id = c.SafeTransactionId }), true))
                    .Add(Can(PermissionNames.PartnershipsCancel) && c.Status == OwnerDocStatus.Posted, Modal("↺ إلغاء", Url.Action("CashCancel", new { id = c.Id }), $"إلغاء PTC-{c.Number}", danger: true))).ToList(),
                Totals = new object?[] { "إجمالي الساري", null, null, null, live.Where(c => c.Kind == PartnerCashKind.Contribution).Sum(c => c.Amount), live.Where(c => c.Kind == PartnerCashKind.Settlement).Sum(c => c.Amount), null, null }
            }
        });
        page.Sections.Add(new OwnSection
        {
            Key = "data", Title = "بيانات الاتفاقية والنسخ",
            Facts = { ("تاريخ الاتفاقية", AppCulture.Day(a.AgreementDate)), ("سارية من", AppCulture.Day(a.EffectiveFrom)), ("حتى", a.EffectiveTo is DateTime e ? AppCulture.Day(e) : "مفتوحة"), ("المرجع", a.Reference), ("ملاحظات", a.Notes) },
            Table = new OwnTable
            {
                Headers = new[] { "النسخة", "سارية من", "حتى", "الحالة" },
                Rows = versions.Select(v => new OwnRow { Strong = v.Id == id, Cells = new object?[] { new OwnLink($"PTN-{v.Number}/{v.Version}", Url.Action("Details", new { id = v.Id })!), AppCulture.Day(v.EffectiveFrom), v.EffectiveTo is DateTime to ? AppCulture.Day(to) : "مفتوحة", Badge(v.Status) } }).ToList()
            }
        });
        page.Sections.Add(await AttachmentsAsync(OwnerRecordType.Partnership, id, Can(PermissionNames.PartnershipsEdit), ct));
        return Show(page, export);
    }

    private async Task<IActionResult> FormViewAsync(PartnershipForm m, CancellationToken ct)
    {
        m.Parties = await PartyOptionsAsync(m.Lines, ct); m.Projects = await ProjectOptionsAsync(ct); m.Investments = await InvestmentOptionsAsync(ct);
        return PartialView("_PartnershipForm", m);
    }

    [HttpGet]
    public async Task<IActionResult> Form(Guid? previousId, CancellationToken ct)
    {
        if (!Can(previousId is null ? PermissionNames.PartnershipsCreate : PermissionNames.PartnershipsEdit)) return Forbid();
        var m = new PartnershipForm { AgreementDate = ClientTime.Today, EffectiveFrom = ClientTime.Today, Lines = { new OwnLine { Party = "c" }, new OwnLine() } };
        if (previousId is Guid pid)
        {
            var a = await Db.PartnershipAgreements.Include(x => x.Members).FirstOrDefaultAsync(x => x.Id == pid && x.Status == PartnershipStatus.Active, ct);
            if (a is null) return NotFound();
            m = new PartnershipForm
            {
                PreviousId = pid, Name = a.Name, Scope = a.Scope, ProjectId = a.ProjectId, InvestmentId = a.InvestmentId, AgreementDate = ClientTime.Today, EffectiveFrom = ClientTime.Today, Reference = a.Reference,
                Lines = a.Members.OrderByDescending(x => x.PartnershipPct).Select(x => new OwnLine { Party = PartyKey(x.PartnerType, x.OwnerId, x.ExternalPartnerId), Value = x.PartnershipPct, Profit = x.ProfitPct, Loss = x.LossPct, Capital = x.CapitalCommitment }).ToList()
            };
        }
        return await FormViewAsync(m, ct);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Form(PartnershipForm m, CancellationToken ct)
    {
        var isNew = m.PreviousId == Guid.Empty;
        if (!Can(isNew ? PermissionNames.PartnershipsCreate : PermissionNames.PartnershipsEdit)) return Forbid();
        PartnershipAgreement? previous = null;
        if (!isNew)
        {
            previous = await Db.PartnershipAgreements.FirstOrDefaultAsync(x => x.Id == m.PreviousId, ct);
            if (previous is null) return NotFound();
            if (previous.Status != PartnershipStatus.Active) return Fail("توجد نسخة أحدث من هذه الاتفاقية أو أُنهيت.");
            m.Scope = previous.Scope; m.ProjectId = previous.ProjectId; m.InvestmentId = previous.InvestmentId;   // a version never changes its subject
            if (m.EffectiveFrom.Date <= previous.EffectiveFrom.Date) ModelState.AddModelError(nameof(m.EffectiveFrom), $"يجب أن تبدأ النسخة الجديدة بعد {AppCulture.Day(previous.EffectiveFrom)}.");
        }
        if (m.Scope == OwnerScope.Company || !Enum.IsDefined(m.Scope)) return BadRequest();
        if (m.Scope != OwnerScope.Project) m.ProjectId = null;
        if (m.Scope != OwnerScope.Investment) m.InvestmentId = null;
        if (m.Scope == OwnerScope.Project && !await Db.Projects.AnyAsync(p => p.Id == m.ProjectId, ct)) ModelState.AddModelError(nameof(m.ProjectId), "اختر المشروع.");
        if (m.Scope == OwnerScope.Investment && !await Db.CompanyInvestments.AnyAsync(p => p.Id == m.InvestmentId, ct)) ModelState.AddModelError(nameof(m.InvestmentId), "اختر الاستثمار.");
        if (m.EffectiveFrom.Year is < 2000 or > 2100 || m.AgreementDate.Year is < 2000 or > 2100) ModelState.AddModelError("", "أدخل تواريخ صحيحة.");
        if (m.EffectiveTo is DateTime end && (end.Date < m.EffectiveFrom.Date || end.Year > 2100)) ModelState.AddModelError(nameof(m.EffectiveTo), "تاريخ النهاية قبل البداية أو غير صحيح.");
        var lines = await CheckLinesAsync(m.Lines, l => l.Value, percent: true, ct);
        foreach (var (label, pick) in new (string, Func<OwnLine, decimal?>)[] { ("الربح", l => l.Profit), ("الخسارة", l => l.Loss) })
        {
            // Left empty on every line: same as the partnership %. Filled on some: they must make 100% by themselves.
            if (lines.Any(l => pick(l) is > 999999m)) { ModelState.AddModelError("", $"نسبة {label} غير صحيحة."); continue; }
            if (lines.Any(l => pick(l) is decimal v && decimal.Round(v, 4) != v)) ModelState.AddModelError("", "النسبة تقبل 4 أرقام عشرية بحد أقصى.");
            if (lines.Any(l => pick(l) is not null) && lines.Sum(l => pick(l) ?? 0) != 100m)
                ModelState.AddModelError("", $"مجموع نسب {label} يجب أن يساوي 100% (أو اتركها كلها فارغة لتساوي نسب الشراكة).");
        }
        if (lines.Any(l => l.Profit < 0 || l.Loss < 0 || l.Capital is < 0 or > 999999999999m)) ModelState.AddModelError("", "لا يُسمح بقيم سالبة أو أكبر من المسموح.");
        if (isNew && m.Scope != OwnerScope.Other && ModelState.IsValid)
        {
            DateTime from = m.EffectiveFrom.Date, to = m.EffectiveTo?.Date ?? DateTime.MaxValue.Date;
            if (await Db.PartnershipAgreements.AnyAsync(x => x.Scope == m.Scope && x.ProjectId == m.ProjectId && x.InvestmentId == m.InvestmentId && x.EffectiveFrom <= to && (x.EffectiveTo == null || x.EffectiveTo >= from), ct))
                ModelState.AddModelError("", "توجد اتفاقية أخرى لنفس المشروع / الاستثمار في هذه الفترة — افتحها وأصدر منها «نسخة جديدة» بدلًا من اتفاقية ثانية.");
        }
        if (!ModelState.IsValid) return await FormViewAsync(m, ct);
        bool noProfit = lines.All(l => l.Profit is null), noLoss = lines.All(l => l.Loss is null);
        var a = new PartnershipAgreement
        {
            Number = previous?.Number ?? await NextAsync(Db.PartnershipAgreements.Select(x => x.Number), m.AgreementDate.Year, ct), Version = (previous?.Version ?? 0) + 1, PreviousVersionId = previous?.Id,
            Name = m.Name.Trim(), Scope = m.Scope, ProjectId = m.ProjectId, InvestmentId = m.InvestmentId, AgreementDate = m.AgreementDate.Date, EffectiveFrom = m.EffectiveFrom.Date, EffectiveTo = m.EffectiveTo?.Date,
            Reference = m.Reference?.Trim(), Notes = m.Notes?.Trim(),
            Members = lines.Select(l =>
            {
                var (type, owner, partner) = ParseParty(l.Party)!.Value;
                return new PartnershipMember { PartnerType = type, OwnerId = owner, ExternalPartnerId = partner, PartnershipPct = l.Value!.Value, ProfitPct = noProfit ? l.Value.Value : l.Profit ?? 0, LossPct = noLoss ? l.Value.Value : l.Loss ?? 0, CapitalCommitment = Math.Round(l.Capital ?? 0, 2) };
            }).ToList()
        };
        Db.PartnershipAgreements.Add(a);
        if (previous is not null)
        {
            previous.Status = PartnershipStatus.Replaced;
            var last = a.EffectiveFrom.AddDays(-1);
            if (previous.EffectiveTo is null || previous.EffectiveTo > last) previous.EffectiveTo = last;
        }
        if (await SaveAsync(ct) is { } failed) return failed;
        TempData["StatusMessage"] = previous is null ? $"تم تسجيل اتفاقية الشراكة PTN-{a.Number} «{a.Name}»." : $"تم إصدار نسخة جديدة من اتفاقية الشراكة PTN-{a.Number} سارية من {AppCulture.Day(a.EffectiveFrom)}.";
        return Json(new { ok = true, redirect = Url.Action("Details", new { id = a.Id }) });
    }

    [HttpGet, Authorize(Policy = PermissionNames.PartnershipsEdit)]
    public async Task<IActionResult> End(Guid id, CancellationToken ct)
    {
        var a = await Db.PartnershipAgreements.FirstOrDefaultAsync(x => x.Id == id, ct);
        return a is null ? NotFound() : PartialView("_EndForm", new OwnCancelForm { Id = id, On = ClientTime.Today, PostUrl = Url.Action("End")!, What = $"PTN-{a.Number} — {a.Name}" });
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.PartnershipsEdit)]
    public async Task<IActionResult> End(OwnCancelForm m, CancellationToken ct)
    {
        var a = await Db.PartnershipAgreements.FirstOrDefaultAsync(x => x.Id == m.Id, ct);
        if (a is null) return NotFound();
        if (a.Status != PartnershipStatus.Active) return Fail("هذه الاتفاقية ليست سارية.");
        CheckDate(m.On, nameof(m.On));
        if (m.On.Date < a.EffectiveFrom.Date) ModelState.AddModelError(nameof(m.On), "تاريخ الإنهاء قبل بداية الاتفاقية.");
        if (!ModelState.IsValid) { m.PostUrl = Url.Action("End")!; m.What = $"PTN-{a.Number} — {a.Name}"; return PartialView("_EndForm", m); }
        a.Status = PartnershipStatus.Ended; a.EffectiveTo = m.On.Date;
        a.Notes = string.IsNullOrWhiteSpace(a.Notes) ? $"سبب الإنهاء: {m.Reason.Trim()}" : $"{a.Notes} — سبب الإنهاء: {m.Reason.Trim()}";
        return await SaveAsync(ct) ?? Done($"تم إنهاء اتفاقية الشراكة PTN-{a.Number} في {AppCulture.Day(m.On)}.");
    }

    // ---------- حركات الشركاء الخارجيين ----------
    private static readonly List<MoneyType> CashTypes = new()
    {
        new("0", PartnerCashKind.Contribution.Ar(), "safe", "الشريك دفع نصيبه في الشراكة. القيد: من ح/ الخزنة إلى ح/ جاري الشريك."),
        new("1", PartnerCashKind.Settlement.Ar(), "safe", "الشركة ردّت للشريك من مساهمته. القيد: من ح/ جاري الشريك إلى ح/ الخزنة. (أرباحه تُصرف من «توزيعات الأرباح»)."),
    };

    private async Task<IActionResult> CashViewAsync(OwnMoneyForm m, CancellationToken ct)
    {
        var ids = await Db.PartnershipMembers.Where(x => x.AgreementId == m.ParentId && x.ExternalPartnerId != null).Select(x => x.ExternalPartnerId!.Value).ToListAsync(ct);
        m.PostUrl = Url.Action("CashForm")!; m.PartyLabel = "الشريك الخارجي"; m.Types = CashTypes;
        m.Parties = await Db.ExternalPartners.Where(p => ids.Contains(p.Id)).OrderBy(p => p.Name).Select(p => new SelectListItem(p.Name, p.Id.ToString())).ToListAsync(ct);
        return await MoneyFormAsync(m, ct);
    }

    [HttpGet, Authorize(Policy = PermissionNames.PartnershipsCreate)]
    public Task<IActionResult> CashForm(Guid id, CancellationToken ct) => CashViewAsync(new OwnMoneyForm { ParentId = id, Date = ClientTime.Now }, ct);

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.PartnershipsCreate)]
    public async Task<IActionResult> CashForm(OwnMoneyForm m, CancellationToken ct)
    {
        if (!Enum.IsDefined(typeof(PartnerCashKind), m.Type)) return BadRequest();
        var kind = (PartnerCashKind)m.Type;
        var a = await Db.PartnershipAgreements.Include(x => x.Members).FirstOrDefaultAsync(x => x.Id == m.ParentId, ct);
        if (a is null) return NotFound();
        var partner = a.Members.Any(x => x.ExternalPartnerId == m.PartyId && m.PartyId != null) ? await Db.ExternalPartners.FirstOrDefaultAsync(p => p.Id == m.PartyId, ct) : null;
        if (partner is null) ModelState.AddModelError(nameof(m.PartyId), "اختر شريكًا خارجيًا من شركاء الاتفاقية.");
        await CheckMoneyAsync(m, true, kind == PartnerCashKind.Settlement ? m.Amount : 0, ct);
        if (!ModelState.IsValid) return await CashViewAsync(m, ct);
        if (kind == PartnerCashKind.Settlement && !m.Confirmed)
        {
            var balance = (await Own.CreditBalancesAsync(OwnerAccounting.PartnerCurrentKind, ct)).GetValueOrDefault(partner!.Id);
            if (m.Amount > balance) return Json(new { ok = false, confirm = $"رصيد جاري الشريك {N(balance)} ج.م والمبلغ {N(m.Amount)} ج.م — سيصبح الشريك مدينًا للشركة. هل تريد المتابعة؟", confirmField = nameof(m.Confirmed) });
        }
        var doc = new PartnerCashMovement
        {
            Number = await NextAsync(Db.PartnerCashMovements.Select(x => x.Number), m.Date.Year, ct), Date = m.Date, Amount = m.Amount, AgreementId = a.Id, ExternalPartnerId = partner!.Id, Kind = kind, SafeId = m.SafeId, Notes = m.Notes?.Trim()
        };
        Db.PartnerCashMovements.Add(doc);
        var incoming = kind == PartnerCashKind.Contribution;
        var account = Own.PartnerCurrent(partner);
        await Own.PostCashAsync(doc, incoming ? TxnType.Income : TxnType.Expense, TxnSource.PartnerCash, m.Amount, $"{kind.Ar()} — {partner.Name} — PTN-{a.Number} (PTC-{doc.Number})",
            new[] { incoming ? account with { Credit = m.Amount } : account with { Debit = m.Amount } }, a.ProjectId, ct);
        return await SaveAsync(ct) ?? Done($"تم تسجيل {kind.Ar()} «{partner.Name}» بمبلغ {N(m.Amount)} ج.م (PTC-{doc.Number}).");
    }

    private static string What(PartnerCashMovement x) => $"PTC-{x.Number} — {x.Kind.Ar()} — {x.Partner?.Name} — {N(x.Amount)} ج.م";

    [HttpGet, Authorize(Policy = PermissionNames.PartnershipsCancel)]
    public async Task<IActionResult> CashCancel(Guid id, CancellationToken ct)
    {
        var x = await Db.PartnerCashMovements.Include(d => d.Partner).FirstOrDefaultAsync(d => d.Id == id, ct);
        return x is null ? NotFound() : CancelView(new OwnCancelForm { Id = id, On = ClientTime.Now, PostUrl = Url.Action("CashCancel")!, What = What(x) });
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.PartnershipsCancel)]
    public async Task<IActionResult> CashCancel(OwnCancelForm m, CancellationToken ct)
    {
        var x = await Db.PartnerCashMovements.Include(d => d.Partner).FirstOrDefaultAsync(d => d.Id == m.Id, ct);
        if (x is null) return NotFound();
        m.PostUrl = Url.Action("CashCancel")!; m.What = What(x);
        return await CancelDocAsync(x, m, $"تم إلغاء الحركة PTC-{x.Number} بقيد عكسي.", ct);
    }
}

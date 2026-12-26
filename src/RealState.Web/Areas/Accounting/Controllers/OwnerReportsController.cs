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

/// <summary>تقارير الملاك والاستثمارات. A report needs OwnersReports.View; the external-investments one also needs its own.</summary>
[Authorize(Policy = PermissionNames.OwnersReportsView)]
public class OwnerReportsController : OwnersControllerBase
{
    public OwnerReportsController(IApplicationDbContext db, IOwnerAccounting own, ISafeBalanceGuard guard, ICurrentUserService me) : base(db, own, guard, me) { }

    private static readonly (string Id, string Title, string About)[] Reports =
    {
        ("statement", "كشف حساب مالك", "كل حركات مالك على رأس المال والجاري والسلف والقروض والتوزيعات، برصيد جارٍ"),
        ("capital", "تقرير رأس المال", "المتفق عليه والمدفوع والمتبقي لكل مالك في تاريخ معيّن"),
        ("ownership", "تقرير نسب الملكية", "النسب في تاريخ معيّن وتاريخ تغيّرها"),
        ("owner-cash", "تقرير سحوبات وإيداعات الملاك", "إجمالي كل نوع لكل مالك خلال فترة"),
        ("dividends", "تقرير توزيعات الأرباح", "المستحق والمصروف والمتبقي لكل مستفيد"),
        ("partnerships", "تقرير الشراكات", "شركاء كل مشروع / استثمار ونصيبهم الإرشادي من الربح"),
        ("partner-statement", "كشف حساب شريك خارجي", "مساهمات الشريك وتسوياته وتوزيعاته، برصيد جارٍ"),
        ("investments", "تقرير استثمارات الشركة", "المستثمَر والقيمة الدفترية والعائد لكل استثمار"),
        ("external", "تقرير استثمارات الملاك الخارجية", "سجل معلوماتي — يتطلب صلاحيته الخاصة"),
    };

    [HttpGet]
    public IActionResult Index(string? export)
    {
        var page = new OwnPage { Title = "تقارير الملاك", Help = "reports" };
        page.Sections.Add(new OwnSection
        {
            Title = "التقارير",
            Table = new OwnTable
            {
                Headers = new[] { "التقرير", "ماذا يعرض" },
                Rows = Reports.Where(r => r.Id != "external" || Can(PermissionNames.ExternalInvestmentsView))
                    .Select(r => new OwnRow { Cells = new object?[] { new OwnLink(r.Title, Url.Action("Show", new { id = r.Id })!), r.About } }).ToList()
            }
        });
        return Show(page, export);
    }

    [HttpGet, ActionName("Show")]
    public async Task<IActionResult> Report(string id, DateTime? from, DateTime? to, DateTime? asOf, Guid? ownerId, Guid? partnerId, string? export, CancellationToken ct)
    {
        if (id == "external" && !Can(PermissionNames.ExternalInvestmentsView)) return Forbid();
        var report = Reports.FirstOrDefault(r => r.Id == id);
        if (report.Id is null) return NotFound();
        var page = new OwnPage { Title = report.Title, Subtitle = report.About, Help = "reports", PrintNote = from is null && to is null ? null : $"من {(from is DateTime d1 ? AppCulture.Day(d1) : "البداية")} إلى {(to is DateTime d2 ? AppCulture.Day(d2) : "اليوم")}" };
        page.Actions.Add(Link("رجوع للتقارير", Url.Action("Index")));
        var filter = FilterBarVm.For(Url.Action("Show", new { id }));
        page.Filter = filter;
        var (f, t) = ClientTime.DayRange(from, to);
        var day = ClientTime.Day(asOf) ?? ClientTime.Today;
        var names = await PartyNamesAsync(ct);
        OwnTable? table = null;

        switch (id)
        {
            case "statement":
                filter.DateRange(F(from), F(to)).Select("ownerId", "المالك", await OwnerOptionsAsync(ct), ownerId, allText: "— اختر المالك —");
                table = await StatementAsync(ownerId, new() { [OwnerAccounting.CapitalKind] = "رأس المال", [OwnerAccounting.CurrentKind] = "الجاري", [OwnerAccounting.AdvanceKind] = "سلف", [OwnerAccounting.LoanKind] = "قروض", [OwnerAccounting.OwnerDividendKind] = "توزيعات" }, f, t, page, ct);
                break;
            case "partner-statement":
                filter.DateRange(F(from), F(to)).Select("partnerId", "الشريك", (await Db.ExternalPartners.OrderBy(p => p.Name).Select(p => new { p.Id, p.Name }).ToListAsync(ct)).Select(p => new SelectListItem(p.Name, p.Id.ToString())), partnerId, allText: "— اختر الشريك —");
                table = await StatementAsync(partnerId, new() { [OwnerAccounting.PartnerCurrentKind] = "الجاري", [OwnerAccounting.PartnerDividendKind] = "توزيعات" }, f, t, page, ct);
                break;
            case "capital":
            {
                filter.Date("asOf", "حتى تاريخ", F(day));
                page.PrintNote = $"حتى {AppCulture.Day(day)}";
                var end = day.AddDays(1);
                var committed = (await Db.OwnerCapitalCommitments.Where(l => l.Change!.Status == OwnerDocStatus.Posted && l.Change.Date < end).Select(l => new { l.OwnerId, l.Amount, l.Change!.Type }).ToListAsync(ct))
                    .GroupBy(l => l.OwnerId).ToDictionary(g => g.Key, g => g.Sum(l => l.Type == CapitalChangeType.Decrease ? -l.Amount : l.Amount));
                var paid = await BalancesAsync(OwnerAccounting.CapitalKind, end, ct);
                var ids = committed.Keys.Union(paid.Keys).OrderBy(x => names(PartnerType.Owner, x, null)).ToList();
                decimal C(Guid x) => committed.GetValueOrDefault(x); decimal P(Guid x) => paid.GetValueOrDefault(x);
                table = new OwnTable
                {
                    Headers = new[] { "المالك", "المتفق عليه", "المدفوع", "المتبقي", "نسبة السداد %" },
                    Rows = ids.Select(x => new OwnRow { Cells = new object?[] { names(PartnerType.Owner, x, null), C(x), P(x), C(x) - P(x), C(x) > 0 ? Math.Round(P(x) / C(x) * 100, 2) : null } }).ToList(),
                    Totals = new object?[] { "الإجمالي", ids.Sum(C), ids.Sum(P), ids.Sum(x => C(x) - P(x)), null }
                };
                break;
            }
            case "ownership":
            {
                filter.Date("asOf", "النسب في تاريخ", F(day));
                page.PrintNote = $"في {AppCulture.Day(day)}";
                var lines = await Own.OwnershipOnAsync(day, ct);
                var changes = await Db.OwnershipChanges.Include(c => c.Lines).Where(c => c.Status == OwnerDocStatus.Posted).OrderByDescending(c => c.EffectiveDate).ToListAsync(ct);
                table = new OwnTable { Headers = new[] { "المالك", "النسبة %" }, Rows = lines.Select(l => new OwnRow { Cells = new object?[] { names(PartnerType.Owner, l.OwnerId, null), l.Percentage } }).ToList(), Totals = new object?[] { "الإجمالي", lines.Sum(l => l.Percentage) } };
                page.Sections.Add(new OwnSection { Key = "now", Title = $"النسب في {AppCulture.Day(day)}", Table = table });
                page.Sections.Add(new OwnSection
                {
                    Key = "history", Title = "تاريخ التغيّرات",
                    Table = new OwnTable { Headers = new[] { "سارية من", "المالك", "النسبة %", "المرجع" }, Rows = changes.SelectMany(c => c.Lines.OrderByDescending(l => l.Percentage).Select(l => new OwnRow { Cells = new object?[] { AppCulture.Day(c.EffectiveDate), names(PartnerType.Owner, l.OwnerId, null), l.Percentage, c.Reference } })).ToList() }
                });
                return Show(page, export);
            }
            case "owner-cash":
            {
                filter.DateRange(F(from), F(to)).Select("ownerId", "المالك", await OwnerOptionsAsync(ct), ownerId);
                var rows = (await Db.OwnerCashMovements.Where(x => x.Status == OwnerDocStatus.Posted && (f == null || x.Date >= f) && (t == null || x.Date < t) && (ownerId == null || x.OwnerId == ownerId))
                    .GroupBy(x => new { x.OwnerId, x.Kind }).Select(g => new { g.Key.OwnerId, g.Key.Kind, Sum = g.Sum(x => x.Amount) }).ToListAsync(ct));
                var kinds = Enum.GetValues<OwnerCashKind>();
                table = new OwnTable
                {
                    Headers = kinds.Select(k => k.Ar()).Prepend("المالك").ToArray(),
                    Rows = rows.GroupBy(r => r.OwnerId).OrderBy(g => names(PartnerType.Owner, g.Key, null)).Select(g => new OwnRow { Cells = kinds.Select(k => (object?)g.Where(r => r.Kind == k).Sum(r => r.Sum)).Prepend(names(PartnerType.Owner, g.Key, null)).ToArray() }).ToList(),
                    Totals = kinds.Select(k => (object?)rows.Where(r => r.Kind == k).Sum(r => r.Sum)).Prepend("الإجمالي").ToArray()
                };
                break;
            }
            case "dividends":
            {
                filter.DateRange(F(from), F(to), "تاريخ التوزيع").Select("ownerId", "المالك", await OwnerOptionsAsync(ct), ownerId);
                var lines = await Db.ProfitDistributionLines.Include(l => l.Distribution).Where(l => l.PartnerType != PartnerType.Company && l.Distribution!.Status != DistributionStatus.Draft && l.Distribution.Status != DistributionStatus.Cancelled
                    && (f == null || l.Distribution.Date >= f) && (t == null || l.Distribution.Date < t) && (ownerId == null || l.OwnerId == ownerId)).OrderByDescending(l => l.Distribution!.Date).ToListAsync(ct);
                table = new OwnTable
                {
                    Headers = new[] { "التوزيع", "التاريخ", "عن سنة", "المستفيد", "الصفة", "النسبة %", "المستحق", "المصروف", "المتبقي" },
                    Rows = lines.Select(l => new OwnRow { Cells = new object?[] { $"DIV-{l.Distribution!.Number}", l.Distribution.Date, l.Distribution.Year.ToString(), names(l.PartnerType, l.OwnerId, l.ExternalPartnerId), l.PartnerType.Ar(), l.Percentage, l.Amount, l.PaidAmount, l.Amount - l.PaidAmount } }).ToList(),
                    Totals = new object?[] { "الإجمالي", null, null, null, null, null, lines.Sum(l => l.Amount), lines.Sum(l => l.PaidAmount), lines.Sum(l => l.Amount - l.PaidAmount) }
                };
                break;
            }
            case "partnerships":
            {
                filter.Date("asOf", "الاتفاقيات السارية في", F(day));
                var end = day.AddDays(1);
                var deals = await Db.PartnershipAgreements.Include(a => a.Members).Where(a => a.EffectiveFrom < end && (a.EffectiveTo == null || a.EffectiveTo >= day)).OrderBy(a => a.Number).ToListAsync(ct);
                bool showProject = Can(PermissionNames.ReportsProjectProfits), showInvestment = Can(PermissionNames.InvestmentsView);
                var projects = await Db.Projects.Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
                var investments = await Db.CompanyInvestments.Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
                var rows = new List<OwnRow>();
                foreach (var a in deals)
                {
                    decimal? net = a.Scope == OwnerScope.Project && showProject || a.Scope == OwnerScope.Investment && showInvestment ? await ScopeProfit.NetAsync(Db, a.Scope, a.ProjectId, a.InvestmentId, ct) : null;
                    var target = a.ProjectId is Guid p ? projects.GetValueOrDefault(p, "—") : a.InvestmentId is Guid i ? investments.GetValueOrDefault(i, "—") : "أخرى";
                    rows.AddRange(a.Members.OrderByDescending(m => m.PartnershipPct).Select(m => new OwnRow { Cells = new object?[] { $"PTN-{a.Number}/{a.Version}", target, names(m.PartnerType, m.OwnerId, m.ExternalPartnerId), m.PartnershipPct, m.ProfitPct, m.CapitalCommitment, net is decimal n ? Math.Round(n * (n >= 0 ? m.ProfitPct : m.LossPct) / 100, 2) : null } }));
                }
                table = new OwnTable { Headers = new[] { "الاتفاقية", "المشروع / الاستثمار", "الطرف", "نسبة الشراكة %", "نسبة الربح %", "الالتزام المالي", "نصيبه الإرشادي من النتيجة" }, Rows = rows };
                break;
            }
            case "investments":
            {
                filter.Date("asOf", "حتى تاريخ", F(day));
                page.PrintNote = $"حتى {AppCulture.Day(day)}";
                var end = day.AddDays(1);
                // As of the date: a movement counts until the day it was cancelled.
                var txns = await Db.InvestmentTransactions.Include(x => x.Investment).Where(x => x.Date < end && (x.CancelledOn == null || x.CancelledOn >= end)).ToListAsync(ct);
                var rows = txns.GroupBy(x => x.InvestmentId).Select(g => (g.First().Investment, Put: g.Where(x => x.Type is InvestmentTxnType.Initial or InvestmentTxnType.Additional or InvestmentTxnType.DirectCost).Sum(x => x.Amount),
                    Carrying: g.Sum(x => x.CarryingChange), Income: g.Where(x => x.Type == InvestmentTxnType.Income).Sum(x => x.Amount), Expense: g.Where(x => x.Type == InvestmentTxnType.Expense).Sum(x => x.Amount), Result: g.Sum(x => x.ResultChange))).OrderBy(x => x.Investment!.Number).ToList();
                table = new OwnTable
                {
                    Headers = new[] { "الاستثمار", "الاسم", "التصنيف", "المستثمَر", "القيمة الدفترية", "الإيرادات", "المصروفات", "صافي العائد", "العائد %" },
                    Rows = rows.Select(x => new OwnRow { Cells = new object?[] { $"CIV-{x.Investment!.Number}", x.Investment.Name, x.Investment.Classification.Ar(), x.Put, x.Carrying, x.Income, x.Expense, x.Result, x.Put > 0 ? Math.Round(x.Result / x.Put * 100, 2) : null } }).ToList(),
                    Totals = new object?[] { "الإجمالي", null, null, rows.Sum(x => x.Put), rows.Sum(x => x.Carrying), rows.Sum(x => x.Income), rows.Sum(x => x.Expense), rows.Sum(x => x.Result), null }
                };
                break;
            }
            case "external":
            {
                filter.Select("ownerId", "المالك", await OwnerOptionsAsync(ct), ownerId);
                var list = await Db.ExternalOwnerInvestments.Include(x => x.Owner).Where(x => ownerId == null || x.OwnerId == ownerId).OrderBy(x => x.Owner!.Name).ThenBy(x => x.Number).ToListAsync(ct);
                table = new OwnTable
                {
                    Headers = new[] { "المالك", "الاستثمار", "النوع", "الجهة", "المبلغ", "نسبة المشاركة %", "الحالة" },
                    Rows = list.Select(x => new OwnRow { Cells = new object?[] { x.Owner?.Name, x.Name, x.Type, x.ExternalEntity, x.InitialAmount, x.ParticipationPct, x.Status.Ar() } }).ToList(),
                    Totals = new object?[] { "الإجمالي", null, null, null, list.Sum(x => x.InitialAmount), null, null }
                };
                break;
            }
        }
        if (table is not null) page.Sections.Add(new OwnSection { Key = "report", Title = page.Title, Table = table });
        return Show(page, export);
    }

    private async Task<Dictionary<Guid, decimal>> BalancesAsync(string kind, DateTime before, CancellationToken ct) =>
        await (from l in Db.JournalLines
               join e in Db.JournalEntries on l.JournalEntryId equals e.Id
               join a in Db.Accounts on l.AccountId equals a.Id
               where a.SubKind == kind && a.SubRefId != null && e.Date < before
               group l by a.SubRefId!.Value into g
               select new { g.Key, Sum = g.Sum(x => x.Credit - x.Debit) }).ToDictionaryAsync(x => x.Key, x => x.Sum, ct);

    /// <summary>The ledger lines on a party's accounts with a running balance (credit = due to them), plus a balance per account.</summary>
    private async Task<OwnTable> StatementAsync(Guid? partyId, Dictionary<string, string> kinds, DateTime? f, DateTime? t, OwnPage page, CancellationToken ct)
    {
        var headers = new[] { "التاريخ", "الحساب", "البيان", "مدين (عليه)", "دائن (له)", "الرصيد" };
        if (partyId is null) return new OwnTable { Headers = headers, Empty = "اختر الاسم من الفلتر لعرض الكشف." };
        var keys = kinds.Keys.ToList();
        var all = await (from l in Db.JournalLines
                         join e in Db.JournalEntries on l.JournalEntryId equals e.Id
                         join a in Db.Accounts on l.AccountId equals a.Id
                         where a.SubRefId == partyId && a.SubKind != null && keys.Contains(a.SubKind) && (t == null || e.Date < t)
                         orderby e.Date, e.Number
                         select new { e.Date, e.Description, a.SubKind, l.Debit, l.Credit }).ToListAsync(ct);
        foreach (var k in keys)
            page.Kpis.Add(new(kinds[k], N(all.Where(x => x.SubKind == k).Sum(x => x.Credit - x.Debit)), "رصيد نهاية الفترة"));
        var balance = all.Where(x => f != null && x.Date < f).Sum(x => x.Credit - x.Debit);
        var rows = new List<OwnRow>();
        if (f is not null) rows.Add(new OwnRow { Strong = true, Cells = new object?[] { null, null, "رصيد أول الفترة", null, null, balance } });
        var period = all.Where(x => f == null || x.Date >= f).ToList();
        foreach (var x in period)
        {
            balance += x.Credit - x.Debit;
            rows.Add(new OwnRow { Cells = new object?[] { x.Date, kinds[x.SubKind!], x.Description, x.Debit, x.Credit, balance } });
        }
        return new OwnTable { Headers = headers, Rows = rows, Totals = new object?[] { "الإجمالي", null, null, period.Sum(x => x.Debit), period.Sum(x => x.Credit), balance }, Empty = "لا توجد حركات." };
    }
}

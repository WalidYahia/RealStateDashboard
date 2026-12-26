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

/// <summary>استثمارات الشركة: money the company put outside its normal activity, valued at cost.</summary>
[Authorize(Policy = PermissionNames.InvestmentsView)]
public class CompanyInvestmentsController : OwnersControllerBase
{
    public CompanyInvestmentsController(IApplicationDbContext db, IOwnerAccounting own, ISafeBalanceGuard guard, ICurrentUserService me) : base(db, own, guard, me) { }

    private static OwnBadge Badge(InvestmentStatus s) => new(s.Ar(), s == InvestmentStatus.Active ? "state-on" : s == InvestmentStatus.Ended ? "state-off" : "badge-role");
    private Task<decimal> CarryingAsync(Guid id, CancellationToken ct) => Db.InvestmentTransactions.Where(t => t.InvestmentId == id && t.Status == OwnerDocStatus.Posted).SumAsync(t => t.CarryingChange, ct);
    private static bool IsIn(InvestmentTxnType t) => t is InvestmentTxnType.Income or InvestmentTxnType.Refund or InvestmentTxnType.Disposal;

    [HttpGet]
    public async Task<IActionResult> Index(string? q, InvestmentClass? cls, InvestmentStatus? status, string? export, CancellationToken ct)
    {
        q = q?.Trim();
        var list = await Db.CompanyInvestments.Where(i => (string.IsNullOrEmpty(q) || i.Name.Contains(q)) && (cls == null || i.Classification == cls) && (status == null || i.Status == status)).OrderByDescending(i => i.Number).ToListAsync(ct);
        var sums = (await Db.InvestmentTransactions.Where(t => t.Status == OwnerDocStatus.Posted).GroupBy(t => t.InvestmentId)
            .Select(g => new { g.Key, Carrying = g.Sum(x => x.CarryingChange), Result = g.Sum(x => x.ResultChange),
                Put = g.Sum(x => x.Type == InvestmentTxnType.Initial || x.Type == InvestmentTxnType.Additional || x.Type == InvestmentTxnType.DirectCost ? x.Amount : 0m) }).ToListAsync(ct)).ToDictionary(x => x.Key);
        decimal Put(Guid id) => sums.TryGetValue(id, out var s) ? s.Put : 0; decimal Carrying(Guid id) => sums.TryGetValue(id, out var s) ? s.Carrying : 0; decimal Result(Guid id) => sums.TryGetValue(id, out var s) ? s.Result : 0;
        var page = new OwnPage { Title = "استثمارات الشركة", Help = "investments" };
        if (Can(PermissionNames.InvestmentsCreate)) page.Actions.Add(Modal("➕ استثمار جديد", Url.Action("Form"), "استثمار جديد", primary: true));
        page.Kpis.Add(new("إجمالي المستثمَر", N(list.Sum(i => Put(i.Id))), $"{list.Count} استثمار"));
        page.Kpis.Add(new("القيمة الدفترية الحالية", N(list.Sum(i => Carrying(i.Id))), "بالتكلفة", "k-sales"));
        page.Kpis.Add(new("صافي العائد المحقق", N(list.Sum(i => Result(i.Id))), "إيرادات − مصروفات ± بيع", "k-collect"));
        page.Filter = FilterBarVm.For(Url.Action("Index")).Text("q", "بحث بالاسم", q)
            .Select("cls", "التصنيف", Enum.GetValues<InvestmentClass>().Select(x => new SelectListItem(x.Ar(), x.ToString())), cls, searchable: false)
            .Select("status", "الحالة", Enum.GetValues<InvestmentStatus>().Select(x => new SelectListItem(x.Ar(), x.ToString())), status, searchable: false);
        page.Sections.Add(new OwnSection
        {
            Title = "سجل الاستثمارات",
            Table = new OwnTable
            {
                Headers = new[] { "الرقم", "الاسم", "التصنيف", "تاريخ البدء", "المستثمَر", "القيمة الدفترية", "صافي العائد", "الحالة" }, Empty = "لا توجد استثمارات.",
                Rows = list.Select(i => new OwnRow { Faded = i.Status == InvestmentStatus.Ended, Cells = new object?[] { new OwnLink($"CIV-{i.Number}", Url.Action("Details", new { id = i.Id })!), i.Name, i.Classification.Ar(), AppCulture.Day(i.StartDate), Put(i.Id), Carrying(i.Id), Result(i.Id), Badge(i.Status) } }
                    .Add(true, Link("📇 التفاصيل", Url.Action("Details", new { id = i.Id })))
                    .Add(Can(PermissionNames.InvestmentsEdit), Modal("✏️ تعديل", Url.Action("Form", new { id = i.Id }), $"تعديل {i.Name}"))).ToList(),
                Totals = new object?[] { "الإجمالي", null, null, null, list.Sum(i => Put(i.Id)), list.Sum(i => Carrying(i.Id)), list.Sum(i => Result(i.Id)), null }
            }
        });
        return Show(page, export);
    }

    [HttpGet]
    public async Task<IActionResult> Details(Guid id, string? export, CancellationToken ct)
    {
        var i = await Db.CompanyInvestments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i is null) return NotFound();
        var txns = await Db.InvestmentTransactions.Where(t => t.InvestmentId == id).OrderByDescending(t => t.Date).ThenByDescending(t => t.Number).ToListAsync(ct);
        var live = txns.Where(t => t.Status == OwnerDocStatus.Posted).ToList();
        var put = live.Where(t => t.Type is InvestmentTxnType.Initial or InvestmentTxnType.Additional or InvestmentTxnType.DirectCost).Sum(t => t.Amount);
        var result = live.Sum(t => t.ResultChange);
        var page = new OwnPage { Title = $"استثمار CIV-{i.Number}", Subtitle = $"{i.Name} · {i.Classification.Ar()}", Badge = Badge(i.Status), Help = "investment", Tabs = true };
        page.Actions.Add(Link("رجوع للاستثمارات", Url.Action("Index")));
        if (Can(PermissionNames.InvestmentsCreate) && i.Status != InvestmentStatus.Ended) page.Actions.Add(Modal("➕ حركة", Url.Action("Move", new { id }), $"حركة على {i.Name}", primary: true));
        if (Can(PermissionNames.InvestmentsEdit)) page.Actions.Add(Modal("✏️ تعديل", Url.Action("Form", new { id }), $"تعديل {i.Name}"));
        if (Can(PermissionNames.InvestmentsCancel) && txns.Count == 0) page.Actions.Add(Post("🗑 حذف", Url.Action("Delete", new { id }), $"حذف الاستثمار «{i.Name}»؟", danger: true));
        page.Kpis.Add(new("المستثمَر", N(put), "مساهمات + تكاليف مباشرة"));
        page.Kpis.Add(new("القيمة الدفترية", N(live.Sum(t => t.CarryingChange)), "رصيد حساب الاستثمار", "k-sales"));
        page.Kpis.Add(new("إيرادات − مصروفات", N(live.Where(t => t.Type is InvestmentTxnType.Income or InvestmentTxnType.Expense).Sum(t => t.ResultChange)), null, "k-tasks"));
        page.Kpis.Add(new("صافي العائد", N(result), put > 0 ? $"{Math.Round(result / put * 100, 2):0.##}% من المستثمَر" : null, "k-collect"));
        page.Sections.Add(new OwnSection
        {
            Key = "moves", Title = "الحركات",
            Table = new OwnTable
            {
                Headers = new[] { "الرقم", "التاريخ", "النوع", "المبلغ", "أثر على القيمة", "ربح / خسارة", "ملاحظات", "الحالة" }, Empty = "لا توجد حركات — ابدأ بـ«مساهمة أولية».",
                Rows = txns.Select(t => new OwnRow { Faded = t.Status == OwnerDocStatus.Cancelled, Cells = new object?[] { $"IVT-{t.Number}", t.Date, t.Type.Ar(), t.Amount, t.CarryingChange, t.ResultChange, t.Status == OwnerDocStatus.Cancelled ? $"أُلغيت: {t.CancelReason}" : t.Notes, State(t.Status) } }
                    .Add(t.SafeTransactionId != null, Link("🖨 السند", Url.Action("PrintOne", IsIn(t.Type) ? "Incomes" : "Expenses", new { id = t.SafeTransactionId }), true))
                    .Add(Can(PermissionNames.InvestmentsCancel) && t.Status == OwnerDocStatus.Posted, Modal("↺ إلغاء", Url.Action("MoveCancel", new { id = t.Id }), $"إلغاء IVT-{t.Number}", danger: true))).ToList(),
                Totals = new object?[] { "إجمالي الساري", null, null, null, live.Sum(t => t.CarryingChange), result, null, null }
            }
        });
        var project = i.ProjectId is Guid pid ? await Db.Projects.Where(p => p.Id == pid).Select(p => p.Name).FirstOrDefaultAsync(ct) : null;
        page.Sections.Add(new OwnSection
        {
            Key = "data", Title = "البيانات",
            Facts = { ("التصنيف", i.Classification.Ar()), ("تاريخ البدء", AppCulture.Day(i.StartDate)), ("مشروع مرتبط", project), ("العائد المتوقع", i.ExpectedReturn), ("ملاحظات", i.Notes) }
        });
        if (Can(PermissionNames.PartnershipsView))
        {
            var deals = await Db.PartnershipAgreements.Where(a => a.InvestmentId == id).OrderByDescending(a => a.Number).ThenByDescending(a => a.Version).ToListAsync(ct);
            page.Sections.Add(new OwnSection
            {
                Key = "partners", Title = "الشراكة",
                Table = new OwnTable { Headers = new[] { "الاتفاقية", "الاسم", "سارية من", "الحالة" }, Empty = "لا توجد اتفاقية شراكة على هذا الاستثمار.",
                    Rows = deals.Select(a => new OwnRow { Faded = a.Status != PartnershipStatus.Active, Cells = new object?[] { new OwnLink($"PTN-{a.Number}/{a.Version}", Url.Action("Details", "Partnerships", new { id = a.Id })!), a.Name, AppCulture.Day(a.EffectiveFrom), a.Status.Ar() } }).ToList() }
            });
        }
        page.Sections.Add(await AttachmentsAsync(OwnerRecordType.Investment, id, Can(PermissionNames.InvestmentsEdit), ct));
        return Show(page, export);
    }

    private async Task<IActionResult> FormViewAsync(CompanyInvestmentForm m, CancellationToken ct)
    {
        m.Projects = await ProjectOptionsAsync(ct);
        m.ClassLocked = m.Id != Guid.Empty && await Db.InvestmentTransactions.AnyAsync(t => t.InvestmentId == m.Id, ct);
        return PartialView("_InvestmentForm", m);
    }

    [HttpGet]
    public async Task<IActionResult> Form(Guid? id, CancellationToken ct)
    {
        if (!Can(id is null ? PermissionNames.InvestmentsCreate : PermissionNames.InvestmentsEdit)) return Forbid();
        if (id is null) return await FormViewAsync(new CompanyInvestmentForm { StartDate = ClientTime.Today }, ct);
        var i = await Db.CompanyInvestments.FirstOrDefaultAsync(x => x.Id == id, ct);
        return i is null ? NotFound() : await FormViewAsync(new CompanyInvestmentForm { Id = i.Id, Name = i.Name, Classification = i.Classification, ProjectId = i.ProjectId, StartDate = i.StartDate, ExpectedReturn = i.ExpectedReturn, Status = i.Status, Notes = i.Notes }, ct);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Form(CompanyInvestmentForm m, CancellationToken ct)
    {
        var isNew = m.Id == Guid.Empty;
        if (!Can(isNew ? PermissionNames.InvestmentsCreate : PermissionNames.InvestmentsEdit)) return Forbid();
        if (!Enum.IsDefined(m.Classification) || !Enum.IsDefined(m.Status)) return BadRequest();
        if (m.ProjectId is Guid p && !await Db.Projects.AnyAsync(x => x.Id == p, ct)) ModelState.AddModelError(nameof(m.ProjectId), "المشروع غير موجود.");
        if (m.StartDate.Year is < 2000 or > 2100) ModelState.AddModelError(nameof(m.StartDate), "أدخل تاريخًا صحيحًا.");
        if (!isNew && m.Status == InvestmentStatus.Ended && await CarryingAsync(m.Id, ct) != 0) ModelState.AddModelError(nameof(m.Status), "لا يُنهى استثمار له قيمة دفترية — سجّل بيعه / استبعاده أولًا.");
        if (!ModelState.IsValid) return await FormViewAsync(m, ct);
        CompanyInvestment? i;
        if (isNew) Db.CompanyInvestments.Add(i = new CompanyInvestment { Number = await NextAsync(Db.CompanyInvestments.Select(x => x.Number), m.StartDate.Year, ct), Classification = m.Classification });
        else
        {
            i = await Db.CompanyInvestments.FirstOrDefaultAsync(x => x.Id == m.Id, ct);
            if (i is null) return NotFound();
            // The control account follows the class, so it's fixed once anything was posted.
            if (!await Db.InvestmentTransactions.AnyAsync(t => t.InvestmentId == i.Id, ct)) i.Classification = m.Classification;
            await RenameAccountsAsync(i.Id, i.Name, m.Name.Trim(), ct);
        }
        i.Name = m.Name.Trim(); i.ProjectId = m.ProjectId; i.StartDate = m.StartDate.Date; i.ExpectedReturn = m.ExpectedReturn?.Trim(); i.Status = m.Status; i.Notes = m.Notes?.Trim();
        if (await SaveAsync(ct) is { } failed) return failed;
        TempData["StatusMessage"] = isNew ? $"تمت إضافة الاستثمار CIV-{i.Number} «{i.Name}»." : $"تم تعديل الاستثمار CIV-{i.Number} «{i.Name}».";
        return isNew ? Json(new { ok = true, redirect = Url.Action("Details", new { id = i.Id }) }) : Json(new { ok = true });
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.InvestmentsCancel)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var i = await Db.CompanyInvestments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i is null) return NotFound();
        if (await Db.InvestmentTransactions.AnyAsync(t => t.InvestmentId == id, ct) || await Db.PartnershipAgreements.AnyAsync(a => a.InvestmentId == id, ct)
            || await Db.ProfitSharingAgreements.AnyAsync(a => a.InvestmentId == id, ct) || await Db.ProfitDistributions.AnyAsync(a => a.InvestmentId == id, ct))
            return Refuse($"لا يمكن حذف «{i.Name}» لأن له حركات أو اتفاقيات.", "Details", new { id });
        Db.OwnerAttachments.RemoveRange(await Db.OwnerAttachments.Where(a => a.RecordType == OwnerRecordType.Investment && a.RecordId == id).ToListAsync(ct));
        Db.CompanyInvestments.Remove(i);
        await Db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم حذف الاستثمار «{i.Name}».";
        return RedirectToAction(nameof(Index));
    }

    // ---------- Movements ----------
    private static readonly List<MoneyType> Types = new()
    {
        new("0", InvestmentTxnType.Initial.Ar(), "safe", "أول مبلغ دُفع في الاستثمار. القيد: من ح/ الاستثمار إلى ح/ الخزنة."),
        new("1", InvestmentTxnType.Additional.Ar(), "safe", "مبلغ إضافي يزيد قيمة الاستثمار. القيد: من ح/ الاستثمار إلى ح/ الخزنة."),
        new("2", InvestmentTxnType.DirectCost.Ar(), "safe", "تكلفة لازمة لاقتنائه (رسوم، عمولة…) تُضاف لقيمته. القيد: من ح/ الاستثمار إلى ح/ الخزنة."),
        new("3", InvestmentTxnType.Income.Ar(), "safe", "عائد مقبوض (إيجار، أرباح أسهم…). القيد: من ح/ الخزنة إلى ح/ إيرادات الاستثمارات."),
        new("4", InvestmentTxnType.Expense.Ar(), "safe", "مصروف دوري لا يزيد قيمته. القيد: من ح/ مصروفات الاستثمارات إلى ح/ الخزنة."),
        new("5", InvestmentTxnType.Refund.Ar(), "safe", "استرداد جزء من أصل المبلغ بلا ربح. القيد: من ح/ الخزنة إلى ح/ الاستثمار."),
        new("6", InvestmentTxnType.Disposal.Ar(), "safe proceeds", "بيع كلي أو جزئي: المتحصلات تدخل الخزنة، وتكلفة الجزء المباع تخرج من الاستثمار، والفرق ربح أو خسارة."),
        new("7", InvestmentTxnType.AdjustUp.Ar(), "", "زيادة القيمة الدفترية بلا نقد (بقرار محاسبي). القيد: من ح/ الاستثمار إلى ح/ أرباح بيع وتسوية الاستثمارات."),
        new("8", InvestmentTxnType.AdjustDown.Ar(), "", "تخفيض القيمة الدفترية بلا نقد (هبوط في القيمة). القيد: من ح/ خسائر بيع وتسوية الاستثمارات إلى ح/ الاستثمار."),
    };

    private async Task<IActionResult> MoveViewAsync(OwnMoneyForm m, CompanyInvestment i, CancellationToken ct)
    {
        var started = await Db.InvestmentTransactions.AnyAsync(t => t.InvestmentId == i.Id && t.Type == InvestmentTxnType.Initial && t.Status == OwnerDocStatus.Posted, ct);
        m.PostUrl = Url.Action("Move")!;
        m.Types = started ? Types.Where(t => t.Value != "0").ToList() : Types;
        m.Info = $"CIV-{i.Number} — {i.Name} · القيمة الدفترية {N(await CarryingAsync(i.Id, ct))} ج.م";
        return await MoneyFormAsync(m, ct);
    }

    [HttpGet, Authorize(Policy = PermissionNames.InvestmentsCreate)]
    public async Task<IActionResult> Move(Guid id, CancellationToken ct)
    {
        var i = await Db.CompanyInvestments.FirstOrDefaultAsync(x => x.Id == id, ct);
        return i is null ? NotFound() : await MoveViewAsync(new OwnMoneyForm { ParentId = id, Date = ClientTime.Now }, i, ct);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.InvestmentsCreate)]
    public async Task<IActionResult> Move(OwnMoneyForm m, CancellationToken ct)
    {
        if (!Enum.IsDefined(typeof(InvestmentTxnType), m.Type)) return BadRequest();
        var type = (InvestmentTxnType)m.Type;
        var i = await Db.CompanyInvestments.FirstOrDefaultAsync(x => x.Id == m.ParentId, ct);
        if (i is null) return NotFound();
        if (i.Status == InvestmentStatus.Ended) return Fail("هذا الاستثمار منتهٍ.");
        var carrying = await CarryingAsync(i.Id, ct);
        var disposal = type == InvestmentTxnType.Disposal;
        var usesSafe = type is not (InvestmentTxnType.AdjustUp or InvestmentTxnType.AdjustDown) && !(disposal && m.Amount == 0);
        await CheckMoneyAsync(m, usesSafe, usesSafe && !IsIn(type) ? m.Amount : 0, ct, amountRequired: !disposal);
        if (type == InvestmentTxnType.Initial && await Db.InvestmentTransactions.AnyAsync(t => t.InvestmentId == i.Id && t.Type == type && t.Status == OwnerDocStatus.Posted, ct))
            ModelState.AddModelError(nameof(m.Type), "المساهمة الأولية مسجَّلة — استخدم «مساهمة إضافية».");
        if (type is InvestmentTxnType.Refund or InvestmentTxnType.AdjustDown && m.Amount > carrying) ModelState.AddModelError(nameof(m.Amount), $"المبلغ أكبر من القيمة الدفترية ({N(carrying)}).");
        var cost = disposal ? Math.Round(Math.Min(m.CostAmount ?? carrying, 999999999999m), 2) : 0;
        if (disposal && (cost <= 0 || cost > carrying)) ModelState.AddModelError(nameof(m.CostAmount), $"أدخل تكلفة أكبر من صفر ولا تتعدى القيمة الدفترية ({N(carrying)}).");
        if (!ModelState.IsValid) return await MoveViewAsync(m, i, ct);

        var a = m.Amount;
        var (carry, result) = type switch
        {
            InvestmentTxnType.Initial or InvestmentTxnType.Additional or InvestmentTxnType.DirectCost => (a, 0m),
            InvestmentTxnType.Income => (0m, a), InvestmentTxnType.Expense => (0m, -a), InvestmentTxnType.Refund => (-a, 0m),
            InvestmentTxnType.Disposal => (-cost, a - cost), InvestmentTxnType.AdjustUp => (a, a), _ => (-a, -a)
        };
        var doc = new InvestmentTransaction
        {
            Number = await NextAsync(Db.InvestmentTransactions.Select(x => x.Number), m.Date.Year, ct), Date = m.Date, Amount = a, InvestmentId = i.Id, Type = type, CarryingChange = carry, ResultChange = result, SafeId = m.SafeId, Notes = m.Notes?.Trim()
        };
        Db.InvestmentTransactions.Add(doc);
        var lines = new List<LedgerLine>();
        if (carry != 0) lines.Add(Own.InvestmentAccount(i) with { Debit = Math.Max(carry, 0), Credit = Math.Max(-carry, 0) });
        if (result != 0)
        {
            var account = type switch
            {
                InvestmentTxnType.Income => LedgerAccounts.InvestmentIncome, InvestmentTxnType.Expense => LedgerAccounts.InvestmentExpense,
                _ => result > 0 ? LedgerAccounts.InvestmentGain : LedgerAccounts.InvestmentLoss
            };
            lines.Add(new LedgerLine(account, Math.Max(-result, 0), Math.Max(result, 0)));
        }
        var desc = $"{type.Ar()} — {i.Name} — CIV-{i.Number} (IVT-{doc.Number})";
        if (usesSafe) await Own.PostCashAsync(doc, IsIn(type) ? TxnType.Income : TxnType.Expense, TxnSource.Investment, a, desc, lines, ct: ct);
        else await Own.PostEntryAsync(doc, AccountingSources.Investment, desc, lines, ct);
        if (disposal && cost == carrying) i.Status = InvestmentStatus.Ended;
        else if (i.Status == InvestmentStatus.Planned) i.Status = InvestmentStatus.Active;
        return await SaveAsync(ct) ?? Done($"تم تسجيل {type.Ar()} على الاستثمار «{i.Name}» بمبلغ {N(a)} ج.م (IVT-{doc.Number}).");
    }

    private static string What(InvestmentTransaction x) => $"IVT-{x.Number} — {x.Type.Ar()} — {x.Investment?.Name} — {N(x.Amount)} ج.م";

    [HttpGet, Authorize(Policy = PermissionNames.InvestmentsCancel)]
    public async Task<IActionResult> MoveCancel(Guid id, CancellationToken ct)
    {
        var x = await Db.InvestmentTransactions.Include(t => t.Investment).FirstOrDefaultAsync(t => t.Id == id, ct);
        return x is null ? NotFound() : CancelView(new OwnCancelForm { Id = id, On = ClientTime.Now, PostUrl = Url.Action("MoveCancel")!, What = What(x) });
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.InvestmentsCancel)]
    public async Task<IActionResult> MoveCancel(OwnCancelForm m, CancellationToken ct)
    {
        var x = await Db.InvestmentTransactions.Include(t => t.Investment).FirstOrDefaultAsync(t => t.Id == m.Id, ct);
        if (x is null) return NotFound();
        m.PostUrl = Url.Action("MoveCancel")!; m.What = What(x);
        if (x.CarryingChange > 0 && await CarryingAsync(x.InvestmentId, ct) < x.CarryingChange) return Fail("لا يمكن الإلغاء: القيمة الدفترية الحالية أقل من هذا المبلغ (بيع أو استرداد لاحق). ألغِ الحركة اللاحقة أولًا.");
        // Value comes back to an ended investment (a sale, refund or write-down undone): it's active again.
        if (x.CarryingChange < 0 && x.Status == OwnerDocStatus.Posted && x.Investment!.Status == InvestmentStatus.Ended) x.Investment.Status = InvestmentStatus.Active;
        return await CancelDocAsync(x, m, $"تم إلغاء حركة الاستثمار IVT-{x.Number} بقيد عكسي.", ct);
    }
}

/// <summary>
/// استثمارات الملاك الخارجية: information only — nothing here posts, and only its own permission shows it. The activity log
/// never names the investment or the owner.
/// </summary>
[Authorize(Policy = PermissionNames.ExternalInvestmentsView)]
public class ExternalOwnerInvestmentsController : OwnersControllerBase
{
    public ExternalOwnerInvestmentsController(IApplicationDbContext db, IOwnerAccounting own, ISafeBalanceGuard guard, ICurrentUserService me) : base(db, own, guard, me) { }

    [HttpGet]
    public async Task<IActionResult> Index(Guid? ownerId, InvestmentStatus? status, string? export, CancellationToken ct)
    {
        var list = await Db.ExternalOwnerInvestments.Include(x => x.Owner).Where(x => (ownerId == null || x.OwnerId == ownerId) && (status == null || x.Status == status)).OrderByDescending(x => x.Number).ToListAsync(ct);
        var page = new OwnPage { Title = "استثمارات الملاك الخارجية", Help = "external-investments" };
        if (Can(PermissionNames.ExternalInvestmentsCreate)) page.Actions.Add(Modal("➕ استثمار خارجي", Url.Action("Form"), "استثمار خارجي لمالك", primary: true, xl: true));
        page.Notices.Add(("سجل معلوماتي سرّي: لا يُنشئ قيودًا ولا يدخل في أرصدة الشركة، ولا يراه إلا من له صلاحيته.", false));
        page.Filter = FilterBarVm.For(Url.Action("Index")).Select("ownerId", "المالك", await OwnerOptionsAsync(ct), ownerId)
            .Select("status", "الحالة", Enum.GetValues<InvestmentStatus>().Select(x => new SelectListItem(x.Ar(), x.ToString())), status, searchable: false);
        page.Sections.Add(new OwnSection
        {
            Title = "السجل",
            Table = new OwnTable
            {
                Headers = new[] { "الرقم", "المالك", "الاستثمار", "النوع", "الجهة", "التاريخ", "المبلغ", "نسبة المشاركة %", "الحالة" }, Empty = "لا توجد استثمارات خارجية.",
                Rows = list.Select(x => new OwnRow { Faded = x.Status == InvestmentStatus.Ended, Cells = new object?[] { new OwnLink($"EXT-{x.Number}", Url.Action("Details", new { id = x.Id })!), x.Owner?.Name, x.Name, x.Type, x.ExternalEntity, x.Date is DateTime d ? AppCulture.Day(d) : null, x.InitialAmount, x.ParticipationPct, x.Status.Ar() } }
                    .Add(Can(PermissionNames.ExternalInvestmentsEdit), Modal("✏️ تعديل", Url.Action("Form", new { id = x.Id }), "تعديل استثمار خارجي", xl: true))
                    .Add(Can(PermissionNames.ExternalInvestmentsDelete), Post("🗑 حذف", Url.Action("Delete", new { id = x.Id }), $"حذف السجل EXT-{x.Number}؟", danger: true))).ToList(),
                Totals = new object?[] { "الإجمالي", null, null, null, null, null, list.Sum(x => x.InitialAmount), null, null }
            }
        });
        return Show(page, export);
    }

    [HttpGet]
    public async Task<IActionResult> Details(Guid id, string? export, CancellationToken ct)
    {
        var x = await Db.ExternalOwnerInvestments.Include(i => i.Owner).Include(i => i.Partners).FirstOrDefaultAsync(i => i.Id == id, ct);
        if (x is null) return NotFound();
        var page = new OwnPage { Title = $"استثمار خارجي EXT-{x.Number}", Subtitle = $"{x.Name} · {x.Owner?.Name}", Badge = new(x.Status.Ar(), x.Status == InvestmentStatus.Active ? "state-on" : "badge-role"), Help = "external-investment", Tabs = true };
        page.Actions.Add(Link("رجوع للسجل", Url.Action("Index")));
        if (Can(PermissionNames.ExternalInvestmentsEdit)) page.Actions.Add(Modal("✏️ تعديل", Url.Action("Form", new { id }), "تعديل استثمار خارجي", xl: true));
        page.Sections.Add(new OwnSection
        {
            Key = "data", Title = "البيانات",
            Facts = { ("المالك", x.Owner?.Name), ("النوع", x.Type), ("الجهة / الشركة", x.ExternalEntity), ("التاريخ", x.Date is DateTime d ? AppCulture.Day(d) : null), ("المبلغ المستثمَر", x.InitialAmount), ("نسبة المشاركة", x.ParticipationPct is decimal p ? Pct(p) : null), ("العائد المتوقع", x.ExpectedReturn), ("ملاحظات", x.Notes) }
        });
        page.Sections.Add(new OwnSection
        {
            Key = "partners", Title = "شركاء المالك في الاستثمار",
            Table = new OwnTable { Headers = new[] { "الشريك", "النسبة %", "ملاحظات" }, Empty = "لا يوجد شركاء مسجَّلون.", Rows = x.Partners.Select(s => new OwnRow { Cells = new object?[] { s.PartnerName, s.Percentage, s.Notes } }).ToList() }
        });
        page.Sections.Add(await AttachmentsAsync(OwnerRecordType.ExternalInvestment, id, Can(PermissionNames.ExternalInvestmentsEdit), ct));
        return Show(page, export);
    }

    private async Task<IActionResult> FormViewAsync(ExternalInvestmentForm m, CancellationToken ct) { m.Owners = await OwnerOptionsAsync(ct); return PartialView("_ExternalInvestmentForm", m); }

    [HttpGet]
    public async Task<IActionResult> Form(Guid? id, CancellationToken ct)
    {
        if (!Can(id is null ? PermissionNames.ExternalInvestmentsCreate : PermissionNames.ExternalInvestmentsEdit)) return Forbid();
        if (id is null) return await FormViewAsync(new ExternalInvestmentForm(), ct);
        var x = await Db.ExternalOwnerInvestments.Include(i => i.Partners).FirstOrDefaultAsync(i => i.Id == id, ct);
        return x is null ? NotFound() : await FormViewAsync(new ExternalInvestmentForm
        {
            Id = x.Id, OwnerId = x.OwnerId, Name = x.Name, Type = x.Type, ExternalEntity = x.ExternalEntity, Date = x.Date, InitialAmount = x.InitialAmount, ParticipationPct = x.ParticipationPct, ExpectedReturn = x.ExpectedReturn, Status = x.Status, Notes = x.Notes,
            Lines = x.Partners.Select(s => new OwnLine { Name = s.PartnerName, Value = s.Percentage, Notes = s.Notes }).ToList()
        }, ct);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Form(ExternalInvestmentForm m, CancellationToken ct)
    {
        var isNew = m.Id == Guid.Empty;
        if (!Can(isNew ? PermissionNames.ExternalInvestmentsCreate : PermissionNames.ExternalInvestmentsEdit)) return Forbid();
        if (!Enum.IsDefined(m.Status)) return BadRequest();
        if (m.OwnerId is Guid oid && !await Db.CompanyOwners.AnyAsync(o => o.Id == oid, ct)) ModelState.AddModelError(nameof(m.OwnerId), "المالك غير موجود.");
        var partners = m.Lines.Where(l => !string.IsNullOrWhiteSpace(l.Name)).ToList();
        if (partners.Any(l => l.Value is < 0 or > 100)) ModelState.AddModelError("", "نسبة الشريك من 0 إلى 100.");
        if (partners.Sum(l => l.Value ?? 0) + (m.ParticipationPct ?? 0) > 100) ModelState.AddModelError("", "مجموع نسب المالك وشركائه أكبر من 100%.");
        if (!ModelState.IsValid) return await FormViewAsync(m, ct);
        ExternalOwnerInvestment? x;
        if (isNew) Db.ExternalOwnerInvestments.Add(x = new ExternalOwnerInvestment { Number = await NextAsync(Db.ExternalOwnerInvestments.Select(i => i.Number), ClientTime.Today.Year, ct) });
        else
        {
            x = await Db.ExternalOwnerInvestments.Include(i => i.Partners).FirstOrDefaultAsync(i => i.Id == m.Id, ct);
            if (x is null) return NotFound();
            Db.ExternalInvestmentPartners.RemoveRange(x.Partners);
        }
        x.OwnerId = m.OwnerId!.Value; x.Name = m.Name.Trim(); x.Type = m.Type?.Trim(); x.ExternalEntity = m.ExternalEntity?.Trim(); x.Date = m.Date?.Date; x.InitialAmount = Math.Round(m.InitialAmount, 2);
        x.ParticipationPct = m.ParticipationPct; x.ExpectedReturn = m.ExpectedReturn?.Trim(); x.Status = m.Status; x.Notes = m.Notes?.Trim();
        foreach (var l in partners) Db.ExternalInvestmentPartners.Add(new ExternalInvestmentPartner { InvestmentId = x.Id, PartnerName = l.Name!.Trim(), Percentage = l.Value, Notes = l.Notes?.Trim() });
        return await SaveAsync(ct) ?? Done(isNew ? $"تمت إضافة سجل استثمار خارجي (EXT-{x.Number})." : $"تم تعديل سجل استثمار خارجي (EXT-{x.Number}).");
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.ExternalInvestmentsDelete)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var x = await Db.ExternalOwnerInvestments.Include(i => i.Partners).FirstOrDefaultAsync(i => i.Id == id, ct);
        if (x is null) return NotFound();
        Db.OwnerAttachments.RemoveRange(await Db.OwnerAttachments.Where(a => a.RecordType == OwnerRecordType.ExternalInvestment && a.RecordId == id).ToListAsync(ct));
        Db.ExternalInvestmentPartners.RemoveRange(x.Partners);
        Db.ExternalOwnerInvestments.Remove(x);
        await Db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم حذف سجل استثمار خارجي (EXT-{x.Number}).";
        return RedirectToAction(nameof(Index));
    }
}

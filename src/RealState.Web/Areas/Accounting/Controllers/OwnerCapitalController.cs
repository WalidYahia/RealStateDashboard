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

/// <summary>رأس المال: the agreed capital (a commitment, no entry) and what each owner actually paid in or took back.</summary>
[Authorize(Policy = PermissionNames.CapitalView)]
public class OwnerCapitalController : OwnersControllerBase
{
    public OwnerCapitalController(IApplicationDbContext db, IOwnerAccounting own, ISafeBalanceGuard guard, ICurrentUserService me) : base(db, own, guard, me) { }

    [HttpGet]
    public async Task<IActionResult> Index(DateTime? from, DateTime? to, Guid? ownerId, CapitalTxnType? type, string? export, CancellationToken ct)
    {
        var (f, t) = ClientTime.DayRange(from, to);
        var txns = await Db.OwnerCapitalTransactions.Include(x => x.Owner)
            .Where(x => (f == null || x.Date >= f) && (t == null || x.Date < t) && (ownerId == null || x.OwnerId == ownerId) && (type == null || x.Type == type))
            .OrderByDescending(x => x.Date).ThenByDescending(x => x.Number).ToListAsync(ct);
        var changes = await Db.CompanyCapitalChanges.Include(c => c.Lines).OrderByDescending(c => c.Date).ThenByDescending(c => c.Number).ToListAsync(ct);
        var committed = await CapitalMath.CommittedAsync(Db, ct);
        var paid = await Own.CreditBalancesAsync(OwnerAccounting.CapitalKind, ct);
        var unallocated = await Own.CreditBalanceAsync(LedgerAccounts.UnallocatedCapital, ct);
        var owners = await Db.CompanyOwners.OrderBy(o => o.Name).ToListAsync(ct);
        bool create = Can(PermissionNames.CapitalCreate), cancel = Can(PermissionNames.CapitalCancel);

        var page = new OwnPage { Title = "رأس المال", Help = "capital", Tabs = true };
        if (create)
        {
            page.Actions.Add(Modal("➕ مساهمة / رد رأس مال", Url.Action("Form"), "حركة رأس مال", primary: true));
            page.Actions.Add(Modal("📜 تغيير رأس المال المتفق عليه", Url.Action("ChangeForm"), "تغيير رأس المال المتفق عليه", xl: true));
        }
        decimal agreed = committed.Values.Sum(), paidIn = paid.Values.Sum() + unallocated;
        page.Kpis.Add(new("رأس المال المتفق عليه", N(agreed)));
        page.Kpis.Add(new("رأس المال المدفوع", N(paidIn), "رصيد حساب رأس المال", "k-sales"));
        page.Kpis.Add(new("المتبقي على الملاك", N(owners.Sum(o => Math.Max(0, committed.GetValueOrDefault(o.Id) - paid.GetValueOrDefault(o.Id)))), "المتفق عليه − المدفوع", "k-alerts"));
        if (unallocated != 0)
            page.Notices.Add(($"يوجد رأس مال مسجَّل قبل ربطه بالملاك قيمته {N(unallocated)} ج.م — وزّعه عليهم من «➕ مساهمة / رد رأس مال» ثم النوع «تخصيص رأس مال غير موزَّع».", true));
        page.Filter = FilterBarVm.For(Url.Action("Index")).DateRange(F(from), F(to), "تاريخ الحركة")
            .Select("ownerId", "المالك", await OwnerOptionsAsync(ct), ownerId)
            .Select("type", "النوع", Enum.GetValues<CapitalTxnType>().Select(x => new SelectListItem(x.Ar(), x.ToString())), type, searchable: false);

        page.Sections.Add(new OwnSection
        {
            Key = "owners", Title = "موقف كل مالك",
            Table = new OwnTable
            {
                Headers = new[] { "المالك", "المتفق عليه", "المدفوع", "المتبقي" },
                Rows = owners.Where(o => o.IsActive || committed.ContainsKey(o.Id) || paid.ContainsKey(o.Id)).Select(o =>
                {
                    decimal c = committed.GetValueOrDefault(o.Id), p = paid.GetValueOrDefault(o.Id);
                    return new OwnRow { Cells = new object?[] { o.Name, c, p, c - p } };
                }).ToList(),
                Totals = new object?[] { "الإجمالي", agreed, paid.Values.Sum(), agreed - paid.Values.Sum() }
            }
        });
        page.Sections.Add(new OwnSection
        {
            Key = "moves", Title = "الحركات",
            Table = new OwnTable
            {
                Headers = new[] { "الرقم", "التاريخ", "المالك", "النوع", "المبلغ", "ملاحظات", "الحالة" },
                Rows = txns.Select(x => new OwnRow { Faded = x.Status == OwnerDocStatus.Cancelled, Cells = new object?[] { $"CAP-{x.Number}", x.Date, x.Owner?.Name, x.Type.Ar(), x.Type == CapitalTxnType.Refund ? -x.Amount : x.Amount, x.Status == OwnerDocStatus.Cancelled ? $"أُلغيت: {x.CancelReason}" : x.Notes, State(x.Status) } }
                    .Add(x.SafeTransactionId != null, Link("🖨 السند", Url.Action("PrintOne", x.Type == CapitalTxnType.Refund ? "Expenses" : "Incomes", new { id = x.SafeTransactionId }), true))
                    .Add(cancel && x.Status == OwnerDocStatus.Posted, Modal("↺ إلغاء", Url.Action("Cancel", new { id = x.Id }), $"إلغاء CAP-{x.Number}", danger: true))).ToList(),
                Totals = new object?[] { "صافي الساري", null, null, null, txns.Where(x => x.Status == OwnerDocStatus.Posted).Sum(x => x.Type == CapitalTxnType.Refund ? -x.Amount : x.Amount), null, null }
            }
        });
        var names = owners.ToDictionary(o => o.Id, o => o.Name);
        page.Sections.Add(new OwnSection
        {
            Key = "changes", Title = "تاريخ رأس المال المتفق عليه", Note = "التزام فقط — لا يُنشئ قيدًا؛ القيد يُسجَّل عند السداد الفعلي.",
            Table = new OwnTable
            {
                Headers = new[] { "الرقم", "التاريخ", "النوع", "المبلغ", "التوزيع على الملاك", "المرجع", "الحالة" },
                Rows = changes.Select(c => new OwnRow { Faded = c.Status == OwnerDocStatus.Cancelled, Cells = new object?[] { c.Number.ToString(), AppCulture.Day(c.Date), c.Type.Ar(), c.Type == CapitalChangeType.Decrease ? -c.Amount : c.Amount, string.Join("، ", c.Lines.Select(l => $"{names.GetValueOrDefault(l.OwnerId, "—")}: {N(l.Amount)}")), c.Reference, c.Status == OwnerDocStatus.Posted ? new OwnBadge("ساري", "state-on") : State(c.Status) } }
                    .Add(cancel && c.Status == OwnerDocStatus.Posted, Modal("↺ إلغاء", Url.Action("ChangeCancel", new { id = c.Id }), "إلغاء تغيير رأس المال", danger: true))).ToList()
            }
        });
        return Show(page, export);
    }

    // ---------- المساهمات ----------
    private static readonly List<MoneyType> Types = new()
    {
        new("0", CapitalTxnType.Cash.Ar(), "safe", "المالك دفع نقدًا لخزنة الشركة. القيد: من ح/ الخزنة إلى ح/ رأس مال المالك."),
        new("1", CapitalTxnType.InKind.Ar(), "asset", "المالك قدّم أصلًا بدل النقد. سجّل الأصل أولًا في «الأصول الثابتة» كأصل مملوك مسبقًا (رصيد افتتاحي)، ثم اختره هنا. القيد: من ح/ رصيد افتتاحي إلى ح/ رأس مال المالك."),
        new("2", CapitalTxnType.Refund.Ar(), "safe", "الشركة أعادت للمالك جزءًا من رأس ماله. القيد: من ح/ رأس مال المالك إلى ح/ الخزنة."),
        new("3", CapitalTxnType.Opening.Ar(), "", "رأس مال دفعه المالك قبل بدء العمل على البرنامج. القيد: من ح/ رصيد افتتاحي إلى ح/ رأس مال المالك."),
        new("4", CapitalTxnType.Allocate.Ar(), "", "نقل جزء من رأس المال المسجَّل سابقًا بدون مالك إلى حساب مالك محدد، بلا أثر على الخزنة."),
    };

    private async Task<IActionResult> FormViewAsync(OwnMoneyForm m, CancellationToken ct)
    {
        m.PostUrl = Url.Action("Form")!;
        m.Types = await Own.CreditBalanceAsync(LedgerAccounts.UnallocatedCapital, ct) > 0 ? Types : Types.Where(t => t.Value != "4").ToList();
        m.Parties = await OwnerOptionsAsync(ct, activeOnly: true);
        var taken = await Db.OwnerCapitalTransactions.Where(x => x.FixedAssetId != null && x.Status == OwnerDocStatus.Posted).Select(x => x.FixedAssetId).ToListAsync(ct);
        m.Assets = (await Db.FixedAssets.Where(a => a.AcquisitionMethod == AssetAcquisitionMethod.OpeningBalance && a.DisposalDate == null && !taken.Contains(a.Id)).OrderByDescending(a => a.Number).ToListAsync(ct))
            .Select(a => new SelectListItem($"FA-{a.Number} — {a.Name} (القيمة {N(a.TotalCost - a.OpeningAccumulatedDepreciation)})", a.Id.ToString())).ToList();
        return await MoneyFormAsync(m, ct);
    }

    [HttpGet, Authorize(Policy = PermissionNames.CapitalCreate)]
    public Task<IActionResult> Form(CancellationToken ct) => FormViewAsync(new OwnMoneyForm { Date = ClientTime.Now }, ct);

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.CapitalCreate)]
    public async Task<IActionResult> Form(OwnMoneyForm m, CancellationToken ct)
    {
        if (!Enum.IsDefined(typeof(CapitalTxnType), m.Type)) return BadRequest();
        var type = (CapitalTxnType)m.Type;
        var cash = type is CapitalTxnType.Cash or CapitalTxnType.Refund;
        var owner = await Db.CompanyOwners.FirstOrDefaultAsync(o => o.Id == m.PartyId && o.IsActive, ct);
        if (owner is null) ModelState.AddModelError(nameof(m.PartyId), "اختر المالك.");
        await CheckMoneyAsync(m, cash, type == CapitalTxnType.Refund ? m.Amount : 0, ct);
        var paid = owner is null ? 0 : (await Own.CreditBalancesAsync(OwnerAccounting.CapitalKind, ct)).GetValueOrDefault(owner.Id);
        if (type == CapitalTxnType.Refund && m.Amount > paid) ModelState.AddModelError(nameof(m.Amount), $"المبلغ أكبر من رأس مال المالك المدفوع ({N(paid)}).");
        if (type == CapitalTxnType.Allocate && m.Amount > await Own.CreditBalanceAsync(LedgerAccounts.UnallocatedCapital, ct)) ModelState.AddModelError(nameof(m.Amount), "المبلغ أكبر من رأس المال غير الموزَّع.");
        if (type == CapitalTxnType.InKind)
        {
            var asset = await Db.FixedAssets.FirstOrDefaultAsync(a => a.Id == m.FixedAssetId && a.AcquisitionMethod == AssetAcquisitionMethod.OpeningBalance && a.DisposalDate == null, ct);
            if (asset is null || await Db.OwnerCapitalTransactions.AnyAsync(x => x.FixedAssetId == m.FixedAssetId && x.Status == OwnerDocStatus.Posted, ct))
                ModelState.AddModelError(nameof(m.FixedAssetId), "اختر أصلًا ثابتًا مُرحَّلًا برصيد افتتاحي ولم يُسجَّل كمساهمة من قبل.");
            else if (m.Amount > asset.TotalCost - asset.OpeningAccumulatedDepreciation)
                ModelState.AddModelError(nameof(m.Amount), $"القيمة أكبر من قيمة الأصل المسجَّلة ({N(asset.TotalCost - asset.OpeningAccumulatedDepreciation)}).");
        }
        else m.FixedAssetId = null;
        if (!ModelState.IsValid) return await FormViewAsync(m, ct);

        if (type != CapitalTxnType.Refund && !m.Confirmed)
        {
            var committed = (await CapitalMath.CommittedAsync(Db, ct)).GetValueOrDefault(owner!.Id);
            if (paid + m.Amount > committed)
                return Json(new { ok = false, confirm = $"المدفوع سيصبح {N(paid + m.Amount)} ج.م وهو أكبر من رأس المال المتفق عليه لهذا المالك ({N(committed)} ج.م). هل تريد المتابعة؟", confirmField = nameof(m.Confirmed) });
        }
        var doc = new OwnerCapitalTransaction
        {
            Number = await NextAsync(Db.OwnerCapitalTransactions.Select(x => x.Number), m.Date.Year, ct), Date = m.Date, Amount = m.Amount, OwnerId = owner!.Id,
            Type = type, SafeId = m.SafeId, FixedAssetId = m.FixedAssetId, Notes = m.Notes?.Trim()
        };
        Db.OwnerCapitalTransactions.Add(doc);
        var desc = $"{type.Ar()} — {owner.Name} (CAP-{doc.Number})";
        var capital = Own.Capital(owner);
        if (type == CapitalTxnType.Cash) await Own.PostCashAsync(doc, TxnType.Income, TxnSource.OwnerCapital, m.Amount, desc, new[] { capital with { Credit = m.Amount } }, ct: ct);
        else if (type == CapitalTxnType.Refund) await Own.PostCashAsync(doc, TxnType.Expense, TxnSource.OwnerCapital, m.Amount, desc, new[] { capital with { Debit = m.Amount } }, ct: ct);
        else await Own.PostEntryAsync(doc, AccountingSources.OwnerCapital, desc, new[]
        {
            new LedgerLine(type == CapitalTxnType.Allocate ? LedgerAccounts.UnallocatedCapital : LedgerAccounts.OpeningBalanceEquity, m.Amount, 0), capital with { Credit = m.Amount }
        }, ct);
        return await SaveAsync(ct) ?? Done($"تم تسجيل {type.Ar()} للمالك «{owner.Name}» بمبلغ {N(m.Amount)} ج.م (CAP-{doc.Number}).");
    }

    [HttpGet, Authorize(Policy = PermissionNames.CapitalCancel)]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct)
    {
        var x = await Db.OwnerCapitalTransactions.Include(d => d.Owner).FirstOrDefaultAsync(d => d.Id == id, ct);
        return x is null ? NotFound() : CancelView(new OwnCancelForm { Id = id, On = ClientTime.Now, PostUrl = Url.Action("Cancel")!, What = What(x) });
    }
    private static string What(OwnerCapitalTransaction x) => $"CAP-{x.Number} — {x.Type.Ar()} — {x.Owner?.Name} — {N(x.Amount)} ج.م";

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.CapitalCancel)]
    public async Task<IActionResult> Cancel(OwnCancelForm m, CancellationToken ct)
    {
        var x = await Db.OwnerCapitalTransactions.Include(d => d.Owner).FirstOrDefaultAsync(d => d.Id == m.Id, ct);
        if (x is null) return NotFound();
        m.PostUrl = Url.Action("Cancel")!; m.What = What(x);
        if (x.Type != CapitalTxnType.Refund && (await Own.CreditBalancesAsync(OwnerAccounting.CapitalKind, ct)).GetValueOrDefault(x.OwnerId) < x.Amount)
            return Fail("لا يمكن الإلغاء: جزء من هذه المساهمة رُدّ للمالك بالفعل. ألغِ رد رأس المال أولًا.");
        return await CancelDocAsync(x, m, $"تم إلغاء حركة رأس المال CAP-{x.Number} بقيد عكسي.", ct);
    }

    // ---------- رأس المال المتفق عليه ----------
    private async Task<IActionResult> ChangeViewAsync(CapitalChangeForm m, CancellationToken ct)
    {
        m.CurrentCapital = (await CapitalMath.CommittedAsync(Db, ct)).Values.Sum();
        ViewBag.Parties = (await OwnerOptionsAsync(ct, activeOnly: true)).Select(o => new SelectListItem(o.Text, "o:" + o.Value)).ToList();
        return PartialView("_CapitalChangeForm", m);
    }

    [HttpGet, Authorize(Policy = PermissionNames.CapitalCreate)]
    public async Task<IActionResult> ChangeForm(CancellationToken ct)
    {
        var any = await Db.CompanyCapitalChanges.AnyAsync(c => c.Status == OwnerDocStatus.Posted, ct);
        return await ChangeViewAsync(new CapitalChangeForm
        {
            Date = ClientTime.Today, Type = any ? CapitalChangeType.Increase : CapitalChangeType.Founding,
            Lines = (await OwnerOptionsAsync(ct, activeOnly: true)).Select(o => new OwnLine { Party = "o:" + o.Value }).ToList()
        }, ct);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.CapitalCreate)]
    public async Task<IActionResult> ChangeForm(CapitalChangeForm m, CancellationToken ct)
    {
        if (!Enum.IsDefined(m.Type)) return BadRequest();
        CheckDate(m.Date, nameof(m.Date));
        var lines = await CheckLinesAsync(m.Lines, l => l.Value, percent: false, ct);
        var parsed = lines.Select(l => (Owner: ParseParty(l.Party)?.OwnerId, Amount: Math.Round(l.Value ?? 0, 2))).ToList();
        if (parsed.Any(p => p.Owner is null)) ModelState.AddModelError("", "اختر مالكًا في كل سطر.");
        if (m.Type == CapitalChangeType.Founding && await Db.CompanyCapitalChanges.AnyAsync(c => c.Type == CapitalChangeType.Founding && c.Status == OwnerDocStatus.Posted, ct))
            ModelState.AddModelError(nameof(m.Type), "رأس مال التأسيس مسجَّل من قبل — اختر «زيادة» أو «تخفيض».");
        if (m.Type == CapitalChangeType.Decrease && ModelState.IsValid)
        {
            var committed = await CapitalMath.CommittedAsync(Db, ct);
            if (parsed.Any(p => p.Amount > committed.GetValueOrDefault(p.Owner!.Value))) ModelState.AddModelError("", "التخفيض أكبر من رأس المال المتفق عليه لأحد الملاك.");
        }
        if (!ModelState.IsValid) return await ChangeViewAsync(m, ct);
        var doc = new CompanyCapitalChange
        {
            Number = await NextAsync(Db.CompanyCapitalChanges.Select(x => x.Number), m.Date.Year, ct), Date = m.Date.Date, Type = m.Type, Amount = parsed.Sum(p => p.Amount),
            Reference = m.Reference?.Trim(), Notes = m.Notes?.Trim(), Lines = parsed.Select(p => new OwnerCapitalCommitment { OwnerId = p.Owner!.Value, Amount = p.Amount }).ToList()
        };
        Db.CompanyCapitalChanges.Add(doc);
        return await SaveAsync(ct) ?? Done($"تم تسجيل {m.Type.Ar()} رأس المال المتفق عليه بمبلغ {N(doc.Amount)} ج.م.");
    }

    [HttpGet, Authorize(Policy = PermissionNames.CapitalCancel)]
    public async Task<IActionResult> ChangeCancel(Guid id, CancellationToken ct)
    {
        var c = await Db.CompanyCapitalChanges.FirstOrDefaultAsync(x => x.Id == id, ct);
        return c is null ? NotFound() : CancelView(new OwnCancelForm { Id = id, On = ClientTime.Now, HasEntry = false, PostUrl = Url.Action("ChangeCancel")!, What = $"{c.Type.Ar()} رأس المال بمبلغ {N(c.Amount)} ج.م — {AppCulture.Day(c.Date)}" });
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.CapitalCancel)]
    public async Task<IActionResult> ChangeCancel(OwnCancelForm m, CancellationToken ct)
    {
        var c = await Db.CompanyCapitalChanges.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == m.Id, ct);
        if (c is null) return NotFound();
        if (c.Status == OwnerDocStatus.Cancelled) return Fail("هذا التغيير ملغى بالفعل.");
        if (!ModelState.IsValid) { m.PostUrl = Url.Action("ChangeCancel")!; m.HasEntry = false; return CancelView(m); }
        if (c.Type != CapitalChangeType.Decrease)
        {
            var committed = await CapitalMath.CommittedAsync(Db, ct);
            if (c.Lines.Any(l => committed.GetValueOrDefault(l.OwnerId) < l.Amount)) return Fail("لا يمكن الإلغاء: يوجد تخفيض لاحق يعتمد على هذا المبلغ. ألغِ التخفيض أولًا.");
        }
        c.Status = OwnerDocStatus.Cancelled; c.CancelReason = m.Reason.Trim();
        return await SaveAsync(ct) ?? Done($"تم إلغاء {c.Type.Ar()} رأس المال بمبلغ {N(c.Amount)} ج.م.");
    }
}

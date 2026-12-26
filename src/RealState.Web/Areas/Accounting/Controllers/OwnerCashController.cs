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

/// <summary>سحوبات وإيداعات الملاك: current account, advances and loans — each on its own account, never capital or expense.</summary>
[Authorize(Policy = PermissionNames.OwnerCashView)]
public class OwnerCashController : OwnersControllerBase
{
    public OwnerCashController(IApplicationDbContext db, IOwnerAccounting own, ISafeBalanceGuard guard, ICurrentUserService me) : base(db, own, guard, me) { }

    /// <summary>Money leaves the company.</summary>
    private static bool IsOut(OwnerCashKind k) => k is OwnerCashKind.Withdrawal or OwnerCashKind.Advance or OwnerCashKind.LoanRepay;

    [HttpGet]
    public async Task<IActionResult> Index(DateTime? from, DateTime? to, Guid? ownerId, OwnerCashKind? kind, string? export, CancellationToken ct)
    {
        var (f, t) = ClientTime.DayRange(from, to);
        var rows = await Db.OwnerCashMovements.Include(x => x.Owner)
            .Where(x => (f == null || x.Date >= f) && (t == null || x.Date < t) && (ownerId == null || x.OwnerId == ownerId) && (kind == null || x.Kind == kind))
            .OrderByDescending(x => x.Date).ThenByDescending(x => x.Number).ToListAsync(ct);
        var current = await Own.CreditBalancesAsync(OwnerAccounting.CurrentKind, ct);
        var advances = await Own.CreditBalancesAsync(OwnerAccounting.AdvanceKind, ct);
        var loans = await Own.CreditBalancesAsync(OwnerAccounting.LoanKind, ct);
        var owners = await Db.CompanyOwners.OrderBy(o => o.Name).ToListAsync(ct);

        var page = new OwnPage { Title = "سحوبات وإيداعات الملاك", Help = "owner-cash", Tabs = true };
        if (Can(PermissionNames.OwnerCashCreate)) page.Actions.Add(Modal("➕ سحب / إيداع", Url.Action("Form"), "حركة مالك", primary: true));
        page.Kpis.Add(new("صافي جاري الملاك", N(current.Values.Sum()), "موجب = مستحق للملاك", "k-collect"));
        page.Kpis.Add(new("سلف على الملاك", N(-advances.Values.Sum()), "مستحقة للشركة", "k-alerts"));
        page.Kpis.Add(new("قروض من الملاك", N(loans.Values.Sum()), "مستحقة على الشركة", "k-reserve"));
        page.Filter = FilterBarVm.For(Url.Action("Index")).DateRange(F(from), F(to), "تاريخ الحركة")
            .Select("ownerId", "المالك", await OwnerOptionsAsync(ct), ownerId)
            .Select("kind", "النوع", Enum.GetValues<OwnerCashKind>().Select(x => new SelectListItem(x.Ar(), x.ToString())), kind, searchable: false);
        var live = rows.Where(x => x.Status == OwnerDocStatus.Posted).ToList();
        page.Sections.Add(new OwnSection
        {
            Key = "moves", Title = "الحركات",
            Table = new OwnTable
            {
                Headers = new[] { "الرقم", "التاريخ", "المالك", "النوع", "وارد للشركة", "منصرف للمالك", "ملاحظات", "الحالة" },
                Rows = rows.Select(x => new OwnRow { Faded = x.Status == OwnerDocStatus.Cancelled, Cells = new object?[] { $"OWD-{x.Number}", x.Date, x.Owner?.Name, x.Kind.Ar(), IsOut(x.Kind) ? null : x.Amount, IsOut(x.Kind) ? x.Amount : null, x.Status == OwnerDocStatus.Cancelled ? $"أُلغيت: {x.CancelReason}" : x.Notes, State(x.Status) } }
                    .Add(x.SafeTransactionId != null, Link("🖨 السند", Url.Action("PrintOne", IsOut(x.Kind) ? "Expenses" : "Incomes", new { id = x.SafeTransactionId }), true))
                    .Add(Can(PermissionNames.OwnerCashCancel) && x.Status == OwnerDocStatus.Posted, Modal("↺ إلغاء", Url.Action("Cancel", new { id = x.Id }), $"إلغاء OWD-{x.Number}", danger: true))).ToList(),
                Totals = new object?[] { "إجمالي الساري", null, null, null, live.Where(x => !IsOut(x.Kind)).Sum(x => x.Amount), live.Where(x => IsOut(x.Kind)).Sum(x => x.Amount), null, null }
            }
        });
        page.Sections.Add(new OwnSection
        {
            Key = "balances", Title = "أرصدة الملاك الحالية",
            Table = new OwnTable
            {
                Headers = new[] { "المالك", "الجاري (له)", "سلف (عليه)", "قروض (له)" },
                Rows = owners.Select(o => new OwnRow { Cells = new object?[] { o.Name, current.GetValueOrDefault(o.Id), -advances.GetValueOrDefault(o.Id), loans.GetValueOrDefault(o.Id) } }).ToList(),
                Totals = new object?[] { "الإجمالي", current.Values.Sum(), -advances.Values.Sum(), loans.Values.Sum() }
            }
        });
        return Show(page, export);
    }

    private static readonly List<MoneyType> Types = new()
    {
        new("0", OwnerCashKind.Withdrawal.Ar(), "safe", "المالك أخذ نقدًا على حسابه الجاري. القيد: من ح/ جاري المالك إلى ح/ الخزنة. ليس مصروفًا ولا رد رأس مال."),
        new("1", OwnerCashKind.Deposit.Ar(), "safe", "المالك وضع نقدًا في الشركة على حسابه الجاري (يمكنه سحبه). القيد: من ح/ الخزنة إلى ح/ جاري المالك."),
        new("2", OwnerCashKind.Advance.Ar(), "safe", "مبلغ يلتزم المالك بردّه للشركة. القيد: من ح/ سلف على الملاك إلى ح/ الخزنة."),
        new("3", OwnerCashKind.AdvanceRepay.Ar(), "safe", "المالك ردّ سلفة أو جزءًا منها. القيد: من ح/ الخزنة إلى ح/ سلف على الملاك."),
        new("4", OwnerCashKind.Loan.Ar(), "safe", "المالك أقرض الشركة مبلغًا ستردّه. القيد: من ح/ الخزنة إلى ح/ قروض الملاك."),
        new("5", OwnerCashKind.LoanRepay.Ar(), "safe", "الشركة ردّت للمالك قرضه أو جزءًا منه. القيد: من ح/ قروض الملاك إلى ح/ الخزنة."),
    };

    private async Task<IActionResult> FormViewAsync(OwnMoneyForm m, CancellationToken ct)
    {
        m.PostUrl = Url.Action("Form")!; m.Types = Types; m.Parties = await OwnerOptionsAsync(ct, activeOnly: true);
        return await MoneyFormAsync(m, ct);
    }

    [HttpGet, Authorize(Policy = PermissionNames.OwnerCashCreate)]
    public Task<IActionResult> Form(CancellationToken ct) => FormViewAsync(new OwnMoneyForm { Date = ClientTime.Now }, ct);

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.OwnerCashCreate)]
    public async Task<IActionResult> Form(OwnMoneyForm m, CancellationToken ct)
    {
        if (!Enum.IsDefined(typeof(OwnerCashKind), m.Type)) return BadRequest();
        var kind = (OwnerCashKind)m.Type;
        var owner = await Db.CompanyOwners.FirstOrDefaultAsync(o => o.Id == m.PartyId && o.IsActive, ct);
        if (owner is null) ModelState.AddModelError(nameof(m.PartyId), "اختر المالك.");
        await CheckMoneyAsync(m, true, IsOut(kind) ? m.Amount : 0, ct);
        if (owner is not null && kind is OwnerCashKind.AdvanceRepay or OwnerCashKind.LoanRepay)
        {
            var due = await DueAsync(kind == OwnerCashKind.AdvanceRepay, owner!.Id, ct);
            if (m.Amount > due) ModelState.AddModelError(nameof(m.Amount), $"المبلغ أكبر من الرصيد المتبقي ({N(due)}).");
        }
        if (!ModelState.IsValid) return await FormViewAsync(m, ct);
        if (kind == OwnerCashKind.Withdrawal && !m.Confirmed)
        {
            var balance = (await Own.CreditBalancesAsync(OwnerAccounting.CurrentKind, ct)).GetValueOrDefault(owner!.Id);
            if (m.Amount > balance)
                return Json(new { ok = false, confirm = $"رصيد جاري المالك {N(balance)} ج.م والسحب {N(m.Amount)} ج.م — سيصبح المالك مدينًا للشركة بمبلغ {N(m.Amount - balance)} ج.م. هل تريد المتابعة؟", confirmField = nameof(m.Confirmed) });
        }
        var doc = new OwnerCashMovement
        {
            Number = await NextAsync(Db.OwnerCashMovements.Select(x => x.Number), m.Date.Year, ct), Date = m.Date, Amount = m.Amount, OwnerId = owner!.Id, Kind = kind, SafeId = m.SafeId, Notes = m.Notes?.Trim()
        };
        Db.OwnerCashMovements.Add(doc);
        var account = kind switch
        {
            OwnerCashKind.Withdrawal or OwnerCashKind.Deposit => Own.Current(owner),
            OwnerCashKind.Advance or OwnerCashKind.AdvanceRepay => Own.Advance(owner),
            _ => Own.Loan(owner)
        };
        var outgoing = IsOut(kind);
        await Own.PostCashAsync(doc, outgoing ? TxnType.Expense : TxnType.Income, TxnSource.OwnerCash, m.Amount, $"{kind.Ar()} — {owner.Name} (OWD-{doc.Number})",
            new[] { outgoing ? account with { Debit = m.Amount } : account with { Credit = m.Amount } }, ct: ct);
        return await SaveAsync(ct) ?? Done($"تم تسجيل {kind.Ar()} — «{owner.Name}» بمبلغ {N(m.Amount)} ج.م (OWD-{doc.Number}).");
    }

    /// <summary>What is still owed: the owner's advances or the company's loans from them.</summary>
    private async Task<decimal> DueAsync(bool advance, Guid ownerId, CancellationToken ct) => advance
        ? -(await Own.CreditBalancesAsync(OwnerAccounting.AdvanceKind, ct)).GetValueOrDefault(ownerId)
        : (await Own.CreditBalancesAsync(OwnerAccounting.LoanKind, ct)).GetValueOrDefault(ownerId);

    private static string What(OwnerCashMovement x) => $"OWD-{x.Number} — {x.Kind.Ar()} — {x.Owner?.Name} — {N(x.Amount)} ج.م";

    [HttpGet, Authorize(Policy = PermissionNames.OwnerCashCancel)]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct)
    {
        var x = await Db.OwnerCashMovements.Include(d => d.Owner).FirstOrDefaultAsync(d => d.Id == id, ct);
        return x is null ? NotFound() : CancelView(new OwnCancelForm { Id = id, On = ClientTime.Now, PostUrl = Url.Action("Cancel")!, What = What(x) });
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PermissionNames.OwnerCashCancel)]
    public async Task<IActionResult> Cancel(OwnCancelForm m, CancellationToken ct)
    {
        var x = await Db.OwnerCashMovements.Include(d => d.Owner).FirstOrDefaultAsync(d => d.Id == m.Id, ct);
        if (x is null) return NotFound();
        m.PostUrl = Url.Action("Cancel")!; m.What = What(x);
        if (x.Kind is OwnerCashKind.Advance or OwnerCashKind.Loan && await DueAsync(x.Kind == OwnerCashKind.Advance, x.OwnerId, ct) < x.Amount)
            return Fail("لا يمكن الإلغاء: سُدِّد جزء من هذا المبلغ. ألغِ السداد أولًا.");
        return await CancelDocAsync(x, m, $"تم إلغاء الحركة OWD-{x.Number} بقيد عكسي.", ct);
    }
}

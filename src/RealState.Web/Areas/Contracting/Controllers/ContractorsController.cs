using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Accounting;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Contracting.Models;
using RealState.Web.Models;

namespace RealState.Web.Areas.Contracting.Controllers;

[Area("Contracting")]
[Authorize(Policy = PermissionNames.ContractingView)]
public class ContractorsController : Controller
{
    private readonly IApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly IAccountingService _accounting;
    private readonly ISafeBalanceGuard _guard;

    public ContractorsController(IApplicationDbContext db, ICurrentUserService currentUser, IAccountingService accounting, ISafeBalanceGuard guard)
    {
        _db = db;
        _currentUser = currentUser;
        _accounting = accounting;
        _guard = guard;
    }

    private bool Can(string permission) => User.HasClaim("permission", permission);

    public async Task<IActionResult> Index(Guid? classificationId, CancellationToken ct)
    {
        await ContractorClassifications.EnsureDefaultAsync(_db, ct);
        var q = _db.Contractors.Include(c => c.Classification).AsQueryable();
        if (classificationId is Guid cls) q = q.Where(c => c.ClassificationId == cls);
        return View(new ContractorListVm
        {
            Contractors = await q.OrderBy(c => c.Name).ToListAsync(ct),
            ClassificationId = classificationId,
            Classifications = await ContractorClassifications.OptionsAsync(_db, classificationId, ct)
        });
    }

    [HttpGet]
    public async Task<IActionResult> Form(Guid? id, CancellationToken ct)
    {
        if (!Can(id is null ? PermissionNames.ContractingCreate : PermissionNames.ContractingEdit)) return Forbid();
        var general = await ContractorClassifications.EnsureDefaultAsync(_db, ct);
        if (id is null)
        {
            var m = new ContractorFormModel { ClassificationId = general.Id };
            m.Classifications = await ContractorClassifications.OptionsAsync(_db, m.ClassificationId, ct);
            return PartialView("_ContractorForm", m);
        }
        var c = await _db.Contractors.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return NotFound();
        return PartialView("_ContractorForm", new ContractorFormModel
        {
            Id = c.Id, Name = c.Name, Phone = c.Phone ?? "", Email = c.Email, Notes = c.Notes, ClassificationId = c.ClassificationId,
            Classifications = await ContractorClassifications.OptionsAsync(_db, c.ClassificationId, ct)
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Form(ContractorFormModel model, CancellationToken ct)
    {
        if (!Can(model.Id == Guid.Empty ? PermissionNames.ContractingCreate : PermissionNames.ContractingEdit)) return Forbid();
        if (await _db.Contractors.AnyAsync(c => c.Id != model.Id && c.Phone == model.Phone, ct))
            ModelState.AddModelError(nameof(model.Phone), "رقم الهاتف مستخدم بالفعل.");
        if (model.ClassificationId is Guid cls && !await _db.ContractorClassifications.AnyAsync(c => c.Id == cls, ct))
            ModelState.AddModelError(nameof(model.ClassificationId), "اختر تصنيفًا صالحًا.");
        if (!ModelState.IsValid)
        {
            model.Classifications = await ContractorClassifications.OptionsAsync(_db, model.ClassificationId, ct);
            return PartialView("_ContractorForm", model);
        }

        if (model.Id == Guid.Empty)
            _db.Contractors.Add(new Contractor
            {
                Name = model.Name, Phone = model.Phone, Email = model.Email, Notes = model.Notes, ClassificationId = model.ClassificationId
            });
        else
        {
            var c = await _db.Contractors.FirstOrDefaultAsync(x => x.Id == model.Id, ct);
            if (c is null) return NotFound();
            c.Name = model.Name; c.Phone = model.Phone; c.Email = model.Email; c.Notes = model.Notes;
            c.ClassificationId = model.ClassificationId;
        }
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم حفظ المقاول «{model.Name}».";
        return Json(new { ok = true });
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.ContractingDelete)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var c = await _db.Contractors.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return NotFound();
        if (await _db.WorkOrders.AnyAsync(o => o.ContractorId == id, ct) ||
            await _db.WorkOrderPayments.AnyAsync(p => p.ContractorId == id, ct) ||
            await _db.SafeTransactions.AnyAsync(t => t.Source == TxnSource.ContractorAccount && t.ContractorId == id, ct) ||
            await _db.BalanceAdjustments.AnyAsync(a => a.ContractorId == id, ct))
        {
            TempData["ErrorMessage"] = "لا يمكن حذف مقاول لديه أوامر شغل أو مدفوعات أو سندات أو تسويات على حسابه.";
            return RedirectToAction(nameof(Index));
        }
        // Its opening balance is a posted journal entry on its account — clear it first (الأرصدة الافتتاحية).
        if (await _db.AccountOpeningBalances.AnyAsync(b => b.Account!.SubKind == "Contractor" && b.Account.SubRefId == id && b.Amount > 0, ct))
        {
            TempData["ErrorMessage"] = $"لا يمكن حذف المقاول «{c.Name}» لأن له رصيدًا افتتاحيًا — ألغِه أولًا من صفحة الأرصدة الافتتاحية (المقاولون).";
            return RedirectToAction(nameof(Index));
        }
        _db.Contractors.Remove(c);
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم حذف المقاول «{c.Name}».";
        return RedirectToAction(nameof(Index));
    }

    // ---------- Account statement (كشف حساب مقاول) ----------
    public async Task<IActionResult> Details(Guid id, DateTime? from, DateTime? to, Guid? projectId, CancellationToken ct)
    {
        var contractor = await _db.Contractors.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (contractor is null) return NotFound();
        (from, to) = DateFilterDefaults.TodayIfFresh(Request, from, to);
        ViewData["CanPay"] = Can(PermissionNames.ContractingPay);
        // The whole account's balance (not the filtered period) — «سداد» only opens when something is owed to the contractor.
        ViewData["AccountBalance"] = await BalanceAsync(contractor, ct);
        return View(await BuildStatementAsync(contractor, from, to, projectId, ct));
    }

    [HttpGet]
    public async Task<IActionResult> PrintList(CancellationToken ct)
    {
        ViewBag.TenantId = _currentUser.TenantId;
        return View("PrintList", await _db.Contractors.OrderBy(c => c.Name).ToListAsync(ct));
    }

    [HttpGet]
    public async Task<IActionResult> PrintStatement(Guid id, DateTime? from, DateTime? to, Guid? projectId, CancellationToken ct)
    {
        var contractor = await _db.Contractors.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (contractor is null) return NotFound();
        ViewBag.TenantId = _currentUser.TenantId;
        return View("PrintStatement", await BuildStatementAsync(contractor, from, to, projectId, ct));
    }

    [HttpGet]
    public async Task<IActionResult> StatementCsv(Guid id, DateTime? from, DateTime? to, Guid? projectId, CancellationToken ct)
    {
        var contractor = await _db.Contractors.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (contractor is null) return NotFound();
        var vm = await BuildStatementAsync(contractor, from, to, projectId, ct);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string P(decimal v) => v.ToString("0.##", inv) + "%";
        var headers = new[] { "م", "المشروع", "التاريخ", "البيان", "الإجمالي", "نسبة التنفيذ", "المستحق", "التعلية", "الخصومات", "المستحق بعد التعلية", "الدفعة", "الرصيد", "ملاحظات" };
        var i = 0;
        var data = vm.Rows.Select(r =>
        {
            var isOrder = r.Kind == ContractorLedgerKind.Order;
            i++;
            return (IReadOnlyList<object?>)new object?[]
            {
                i,
                isOrder ? r.Project : "",
                r.Date.ToString("yyyy-MM-dd", inv),
                r.Statement,
                isOrder ? (object?)r.Total : "",
                isOrder ? P(r.ExecutionPercent) : "",
                isOrder ? (object?)r.Due : "",
                isOrder ? P(r.UpliftPercent) : "",
                isOrder ? (object?)r.Deductions : "",
                isOrder || r.ActualTotal > 0 ? (object?)r.ActualTotal : "",
                r.Payment > 0 ? (object?)r.Payment : "",
                r.Balance,
                r.Notes ?? ""
            };
        });
        var totals = new object?[] { "الإجمالي", null, null, null, null, null, null, null, null, vm.TableObligations, vm.TablePaid, vm.ClosingBalance, null };
        return RealState.Web.Common.Xlsx.File($"كشف حساب {contractor.Name}{(vm.Project is null ? "" : $" - مشروع {vm.Project.Name}")} {ClientTime.Now:yyyy-MM-dd}.xlsx", "كشف حساب مقاول", headers, data, totals);
    }

    // ---------- Pay from the statement: a سند صرف on the contractor's account ----------
    // Payments settle the account balance, not a particular work order (like a supplier's payments).
    [HttpGet]
    public async Task<IActionResult> PayForm(Guid id, CancellationToken ct)
    {
        if (!Can(PermissionNames.ContractingPay)) return Forbid();
        var contractor = await _db.Contractors.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (contractor is null) return NotFound();
        var model = new AccountVoucherFormModel { PartyId = id, IsSupplier = true, IsContractor = true };
        await FillVoucherAsync(model, contractor, ct);
        if (model.Balance <= 0) return PartialView("_NothingToPay", model);
        return PartialView("_AccountVoucherForm", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Pay(AccountVoucherFormModel model, CancellationToken ct)
    {
        if (!Can(PermissionNames.ContractingPay)) return Forbid();
        var contractor = await _db.Contractors.FirstOrDefaultAsync(c => c.Id == model.PartyId, ct);
        if (contractor is null) return NotFound();
        model.IsSupplier = true; model.IsContractor = true;
        if (await BalanceAsync(contractor, ct) <= 0)
            return Json(new { ok = false, error = "رصيد المقاول صفر — لا يوجد مستحق للسداد." });
        if (model.SafeId is null || !await _db.Safes.AnyAsync(s => s.Id == model.SafeId && s.IsActive, ct))
            ModelState.AddModelError(nameof(model.SafeId), "اختر خزنة صالحة.");
        else if (model.Amount > 0 && await _guard.CheckWithdrawalAsync(model.SafeId.Value, model.Amount, ct) is string overdraw)
            ModelState.AddModelError(nameof(model.Amount), overdraw);   // «سحب على المكشوف»
        if (model.Amount <= 0) ModelState.AddModelError(nameof(model.Amount), "أدخل مبلغًا أكبر من صفر.");
        if (model.OccurredAt.Date > ClientTime.Today) ModelState.AddModelError(nameof(model.OccurredAt), "لا يمكن السداد بتاريخ مستقبلي.");
        if (!ModelState.IsValid)
        {
            await FillVoucherAsync(model, contractor, ct);
            return PartialView("_AccountVoucherForm", model);
        }

        // Dr المقاولون (the contractor's subsidiary) / Cr الخزنة — the same voucher as «المصروفات» on a contractor's account.
        var desc = string.IsNullOrWhiteSpace(model.Description) ? $"دفعة للمقاول «{contractor.Name}»" : model.Description.Trim();
        var txn = await _accounting.AddTransactionAsync(model.SafeId!.Value, TxnType.Expense, TxnSource.ContractorAccount,
            model.Amount, model.OccurredAt, desc, contractorId: contractor.Id, ct: ct);
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم سداد {model.Amount:N2} ج.م للمقاول «{contractor.Name}» على الحساب (سند صرف رقم {txn.Serial}).";
        return Json(new { ok = true, openTab = Url.Action(nameof(VoucherReceipt), new { id = txn.Id }) });
    }

    /// <summary>A voucher on the contractor's account (سند صرف / سند قبض) — printable by whoever sees the statement.</summary>
    [HttpGet]
    public async Task<IActionResult> VoucherReceipt(Guid id, CancellationToken ct)
    {
        var txn = await _db.SafeTransactions.FirstOrDefaultAsync(t => t.Id == id && t.Source == TxnSource.ContractorAccount && t.ContractorId != null, ct);
        if (txn is null) return NotFound();
        ViewBag.PartyLabel = "المقاول";
        ViewBag.Party = await _db.Contractors.Where(c => c.Id == txn.ContractorId).Select(c => c.Name).FirstOrDefaultAsync(ct);
        ViewBag.About = txn.Type == TxnType.Expense ? "سداد على الحساب" : "قبض من المقاول على الحساب";
        ViewBag.SafeName = await _db.Safes.Where(s => s.Id == txn.SafeId).Select(s => s.Name).FirstOrDefaultAsync(ct);
        ViewBag.TenantId = _currentUser.TenantId;
        return View("~/Areas/Accounting/Views/Shared/PrintOne.cshtml", txn);
    }

    private async Task FillVoucherAsync(AccountVoucherFormModel model, Contractor contractor, CancellationToken ct)
    {
        model.PartyName = contractor.Name;
        model.Balance = await BalanceAsync(contractor, ct);
        model.Safes = await _db.Safes.Where(s => s.IsActive).OrderBy(s => s.Name)
            .Select(s => new SelectListItem { Value = s.Id.ToString(), Text = s.Name }).ToListAsync(ct);
    }

    /// <summary>What is owed to the contractor now (the whole account, unfiltered): + owed to them, − owed by them.</summary>
    private async Task<decimal> BalanceAsync(Contractor contractor, CancellationToken ct)
        => (await BuildStatementAsync(contractor, null, null, null, ct)).ClosingBalance;

    private async Task<ContractorStatementVm> BuildStatementAsync(Contractor contractor, DateTime? from, DateTime? to, Guid? projectId, CancellationToken ct)
    {
        var orders = await _db.WorkOrders.Include(o => o.Items).Where(o => o.ContractorId == contractor.Id).ToListAsync(ct);
        var projNames = await _db.Projects.ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var payments = await _db.WorkOrderPayments.Where(p => p.ContractorId == contractor.Id).ToListAsync(ct);

        var orderProjects = orders.ToDictionary(o => o.Id, o => o.ProjectId);

        var rows = new List<ContractorLedgerRow>();
        // One statement line per work order row (البيان prefixed with the order number when the order has several rows).
        foreach (var o in orders)
            foreach (var it in o.Items.OrderBy(i => i.SortOrder))
                rows.Add(new ContractorLedgerRow
                {
                    Kind = ContractorLedgerKind.Order, Id = o.Id, Number = o.Number, Date = o.OrderDate,
                    Project = projNames.GetValueOrDefault(o.ProjectId, "—"), ProjectId = o.ProjectId,
                    Statement = $"WO-{o.Number} — {it.Description}", Total = it.Total,
                    ExecutionPercent = it.ExecutionPercent, Due = it.Due, UpliftPercent = it.UpliftPercent,
                    Deductions = it.Deductions, ActualTotal = it.ActualTotal, Notes = o.Notes
                });
        foreach (var p in payments)
            rows.Add(new ContractorLedgerRow
            {
                Kind = ContractorLedgerKind.Payment, Id = p.Id, Number = p.ReceiptNo, Date = p.PaidDate,
                Statement = $"إيصال صرف نقدية رقم {p.ReceiptNo:D5}", Payment = p.Amount,
                ProjectId = p.WorkOrderId is Guid wo && orderProjects.TryGetValue(wo, out var woProject) ? woProject : null
            });

        // The opening balance (الأرصدة الافتتاحية): credit = owed to the contractor (+), debit = owed by them (−).
        var opening = await _db.AccountOpeningBalances.AsNoTracking()
            .FirstOrDefaultAsync(b => b.Account!.SubKind == "Contractor" && b.Account.SubRefId == contractor.Id, ct);
        if (opening is { Amount: > 0 })
            rows.Add(new ContractorLedgerRow
            {
                Kind = ContractorLedgerKind.Opening, Id = contractor.Id, Date = opening.Date,
                Statement = opening.IsDebit ? "رصيد افتتاحي مدين — مستحق على المقاول" : "رصيد افتتاحي دائن — مستحق للمقاول",
                ActualTotal = opening.IsDebit ? 0 : opening.Amount,
                Payment = opening.IsDebit ? opening.Amount : 0
            });

        // Vouchers on the contractor's account from المصروفات / الإيرادات: a سند صرف settles what's owed (الدفعة),
        // a سند قبض (money the contractor paid back) adds to it.
        var accountVouchers = await _db.SafeTransactions.Where(t => t.Source == TxnSource.ContractorAccount && t.ContractorId == contractor.Id).ToListAsync(ct);
        foreach (var t in accountVouchers)
        {
            var isPay = t.Type == TxnType.Expense;
            rows.Add(new ContractorLedgerRow
            {
                Kind = isPay ? ContractorLedgerKind.AccountPayment : ContractorLedgerKind.AccountReceipt, Id = t.Id, Number = t.Serial, Date = t.OccurredAt,
                Statement = isPay ? $"سداد على الحساب — سند صرف رقم {t.Serial}" : $"قبض من المقاول على الحساب — سند قبض رقم {t.Serial}",
                Notes = string.IsNullOrWhiteSpace(t.Description) ? null : t.Description,
                ActualTotal = isPay ? 0 : t.Amount,
                Payment = isPay ? t.Amount : 0
            });
        }

        // Balance adjustments (تسوية رصيد): up — owed to the contractor (المستحق), down — settles it (الدفعة).
        var adjustments = await _db.BalanceAdjustments.Where(a => a.ContractorId == contractor.Id).ToListAsync(ct);
        foreach (var a in adjustments)
            rows.Add(new ContractorLedgerRow
            {
                Kind = ContractorLedgerKind.Adjustment, Id = a.Id, Number = a.Number, Date = a.Date,
                Statement = $"تسوية رصيد ADJ-{a.Number} — " + (a.Increase ? "زيادة المستحق للمقاول" : "تخفيض المستحق للمقاول"),
                Notes = string.IsNullOrWhiteSpace(a.Reason) ? null : a.Reason,
                ActualTotal = a.Increase ? a.Amount : 0,
                Payment = a.Increase ? 0 : a.Amount
            });

        var projects = await StatementProject.OptionsAsync(_db, rows.Select(r => r.ProjectId), projectId, ct);
        // One project: only its movements, with their own running balance (the cards stay the whole account's).
        StatementProject? project = null;
        if (await StatementProject.NameAsync(_db, projectId, ct) is string projectName)
        {
            rows = rows.Where(r => r.ProjectId == projectId).ToList();
            project = new StatementProject(projectId!.Value, projectName, rows.Sum(r => r.ActualTotal), rows.Sum(r => r.Payment),
                "المستحق بعد التعلية", "المدفوع على أوامر شغله");
        }

        // Chronological running balance (owed to contractor): the opening balance first, then orders before payments on
        // the same date. Each row adds what it owes the contractor (ActualTotal) and takes off what settles it (Payment).
        var ordered = rows.OrderBy(r => r.Date)
            .ThenBy(r => r.Kind switch { ContractorLedgerKind.Opening => -1, ContractorLedgerKind.Order => 0, _ => 1 }).ToList();
        decimal running = 0;
        foreach (var r in ordered)
        {
            running += r.ActualTotal - r.Payment;
            r.Balance = running;
        }

        bool InRange(DateTime d) => (from is null || d >= from) && (to is null || d < to.Value.Date.AddDays(1));
        decimal closing = to is null ? running
            : ordered.Where(r => r.Date < to.Value.Date.AddDays(1)).Select(r => r.Balance).DefaultIfEmpty(0m).Last();

        var paidByOrder = payments.Where(p => p.WorkOrderId.HasValue)
            .GroupBy(p => p.WorkOrderId!.Value).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
        var hasPayable = orders.Any(o => o.ActualTotal - paidByOrder.GetValueOrDefault(o.Id, 0) > 0);

        return new ContractorStatementVm
        {
            Contractor = contractor, From = from, To = to,
            // The opening balance counts with what's owed (credit) or what's settled (debit), so the totals match the balance.
            // Adjustments follow their columns: up with what's owed, down with what's settled.
            TotalObligations = orders.Sum(o => o.ActualTotal) + (opening is { IsDebit: false } ? opening.Amount : 0)
                               + accountVouchers.Where(t => t.Type == TxnType.Income).Sum(t => t.Amount)
                               + adjustments.Where(a => a.Increase).Sum(a => a.Amount),
            TotalPaid = payments.Sum(p => p.Amount) + (opening is { IsDebit: true } ? opening.Amount : 0)
                        + accountVouchers.Where(t => t.Type == TxnType.Expense).Sum(t => t.Amount)
                        + adjustments.Where(a => !a.Increase).Sum(a => a.Amount),
            OrdersCount = orders.Count, PaymentsCount = payments.Count + accountVouchers.Count(t => t.Type == TxnType.Expense),
            HasPayableOrders = hasPayable,
            Rows = WithPeriodOpening(ordered, from, ordered.Where(r => InRange(r.Date)).ToList(), project is not null),
            ClosingBalance = closing, Project = project, Projects = projects
        };
    }

    /// <summary>
    /// A period that starts after the account's first movement opens with «الرصيد الافتتاحي للفترة»: the balance
    /// accumulated by every movement before <paramref name="from"/>.
    /// </summary>
    private static List<ContractorLedgerRow> WithPeriodOpening(List<ContractorLedgerRow> all, DateTime? from, List<ContractorLedgerRow> inRange, bool project)
    {
        if (from is null || all.LastOrDefault(r => r.Date < from.Value) is not { } last) return inRange;
        inRange.Insert(0, new ContractorLedgerRow
        {
            Kind = ContractorLedgerKind.PeriodOpening, Date = from.Value,
            Statement = $"الرصيد الافتتاحي للفترة — {(project ? "رصيد المشروع" : "رصيد الحساب")} المُرحَّل قبل {RealState.Web.AppCulture.Day(from.Value)}",
            Balance = last.Balance
        });
        return inRange;
    }
}

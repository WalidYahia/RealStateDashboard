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

namespace RealState.Web.Areas.Contracting.Controllers;

[Area("Contracting")]
[Authorize(Policy = PermissionNames.ContractingView)]
public class WorkOrdersController : Controller
{
    private readonly IApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly IAccountingService _accounting;

    public WorkOrdersController(IApplicationDbContext db, ICurrentUserService currentUser, IAccountingService accounting)
    {
        _db = db;
        _currentUser = currentUser;
        _accounting = accounting;
    }

    private bool Can(string permission) => User.HasClaim("permission", permission);
    private string CurrentName() => User.FindFirst("full_name")?.Value ?? User.Identity?.Name ?? "—";

    // ---------- List ----------
    public async Task<IActionResult> Index(DateTime? from, DateTime? to, Guid? contractorId, Guid? projectId, CancellationToken ct)
    {
        (from, to) = DateFilterDefaults.TodayIfFresh(Request, from, to);
        ViewData["CanCreate"] = Can(PermissionNames.ContractingCreate);
        ViewData["CanEdit"] = Can(PermissionNames.ContractingEdit);
        ViewBag.From = from; ViewBag.To = to; ViewBag.ContractorId = contractorId; ViewBag.ProjectId = projectId;
        ViewBag.Contractors = await _db.Contractors.OrderBy(c => c.Name)
            .Select(c => new SelectListItem { Value = c.Id.ToString(), Text = c.Name }).ToListAsync(ct);
        ViewBag.Projects = await _db.Projects.OrderBy(p => p.Name)
            .Select(p => new SelectListItem { Value = p.Id.ToString(), Text = p.Name }).ToListAsync(ct);

        return View(await BuildRowsAsync(from, to, contractorId, projectId, ct));
    }

    private async Task<List<WorkOrderListItem>> BuildRowsAsync(DateTime? from, DateTime? to, Guid? contractorId, Guid? projectId, CancellationToken ct)
    {
        var q = _db.WorkOrders.Include(o => o.Items).AsQueryable();
        if (from.HasValue) q = q.Where(o => o.OrderDate >= from.Value.Date);
        if (to.HasValue) q = q.Where(o => o.OrderDate < to.Value.Date.AddDays(1));
        if (contractorId.HasValue) q = q.Where(o => o.ContractorId == contractorId.Value);
        if (projectId.HasValue) q = q.Where(o => o.ProjectId == projectId.Value);
        var orders = await q.OrderByDescending(o => o.Number).ToListAsync(ct);
        var conNames = await _db.Contractors.ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var projNames = await _db.Projects.ToDictionaryAsync(p => p.Id, p => p.Name, ct);

        return orders.Select(o => new WorkOrderListItem
        {
            Id = o.Id, Number = o.Number, OrderDate = o.OrderDate,
            Contractor = conNames.GetValueOrDefault(o.ContractorId, "—"),
            Project = projNames.GetValueOrDefault(o.ProjectId, "—"),
            Summary = o.Summary, ItemsCount = o.Items.Count,
            Total = o.Total, Deductions = o.Deductions, ActualTotal = o.ActualTotal
        }).ToList();
    }

    // ---------- Prints ----------
    [HttpGet]
    public async Task<IActionResult> PrintList(DateTime? from, DateTime? to, Guid? contractorId, Guid? projectId, CancellationToken ct)
    {
        ViewBag.TenantId = _currentUser.TenantId;
        return View("PrintList", await BuildRowsAsync(from, to, contractorId, projectId, ct));
    }

    [HttpGet]
    public async Task<IActionResult> Csv(DateTime? from, DateTime? to, Guid? contractorId, Guid? projectId, CancellationToken ct)
    {
        var rows = await BuildRowsAsync(from, to, contractorId, projectId, ct);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var headers = new[] { "رقم الأمر", "التاريخ", "المقاول", "المشروع", "البنود", "الإجمالي", "الخصومات", "الإجمالي الفعلي" };
        var data = rows.Select(o => (IReadOnlyList<object?>)new object?[]
        {
            "WO-" + o.Number, o.OrderDate.ToString("yyyy-MM-dd", inv), o.Contractor, o.Project, o.Summary,
            o.Total, o.Deductions, o.ActualTotal
        });
        var totals = new object?[] { "الإجمالي", null, null, null, null, rows.Sum(o => o.Total),
            rows.Sum(o => o.Deductions), rows.Sum(o => o.ActualTotal) };
        return RealState.Web.Common.Xlsx.File($"أوامر الشغل {ClientTime.Now:yyyy-MM-dd}.xlsx", "أوامر الشغل", headers, data, totals);
    }

    [HttpGet]
    public async Task<IActionResult> PrintOrder(Guid id, CancellationToken ct)
    {
        var o = await LoadAsync(id, ct);
        if (o is null) return NotFound();
        ViewBag.TenantId = _currentUser.TenantId;
        return View("PrintOrder", new WorkOrderDetailsVm
        {
            Order = o,
            ContractorName = await _db.Contractors.Where(c => c.Id == o.ContractorId).Select(c => c.Name).FirstOrDefaultAsync(ct) ?? "—",
            ProjectName = await _db.Projects.Where(p => p.Id == o.ProjectId).Select(p => p.Name).FirstOrDefaultAsync(ct) ?? "—",
            Logs = await _db.WorkOrderLogs.Where(l => l.WorkOrderId == id).OrderByDescending(l => l.At).ToListAsync(ct)
        });
    }

    // ---------- Create / edit (order header + one or more rows, mandatory project) ----------
    [HttpGet]
    public async Task<IActionResult> Form(Guid? id, CancellationToken ct)
    {
        if (!Can(id is null ? PermissionNames.ContractingCreate : PermissionNames.ContractingEdit)) return Forbid();
        var model = new WorkOrderFormModel();
        if (id is not null)
        {
            var o = await LoadAsync(id.Value, ct);
            if (o is null) return NotFound();
            model = new WorkOrderFormModel
            {
                Id = o.Id, Number = o.Number, ContractorId = o.ContractorId, ProjectId = o.ProjectId,
                OrderDate = o.OrderDate, Notes = o.Notes,
                Items = o.Items.OrderBy(i => i.SortOrder).Select(i => new WorkOrderItemFormRow
                {
                    Id = i.Id, Description = i.Description, Total = i.Total,
                    ExecutionPercent = i.ExecutionPercent, UpliftPercent = i.UpliftPercent, Deductions = i.Deductions
                }).ToList()
            };
            if (model.Items.Count == 0) model.Items.Add(new());
        }
        await FillListsAsync(model, ct);
        return PartialView("_WorkOrderForm", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Form(WorkOrderFormModel model, CancellationToken ct)
    {
        if (!Can(model.Id == Guid.Empty ? PermissionNames.ContractingCreate : PermissionNames.ContractingEdit)) return Forbid();
        if (model.ContractorId is null || !await _db.Contractors.AnyAsync(c => c.Id == model.ContractorId, ct))
            ModelState.AddModelError(nameof(model.ContractorId), "اختر مقاولًا صالحًا.");
        if (model.ProjectId is null || !await _db.Projects.AnyAsync(p => p.Id == model.ProjectId, ct))
            ModelState.AddModelError(nameof(model.ProjectId), "اختر مشروعًا صالحًا.");

        // Fully blank rows are ignored; every other row needs a البيان and valid numbers.
        model.Items = (model.Items ?? new()).Where(r => !r.IsBlank).ToList();
        if (model.Items.Count == 0)
            ModelState.AddModelError(string.Empty, "أضف بندًا واحدًا على الأقل.");
        for (var i = 0; i < model.Items.Count; i++)
        {
            var r = model.Items[i];
            var n = $"البند {i + 1}: ";
            if (string.IsNullOrWhiteSpace(r.Description)) ModelState.AddModelError(string.Empty, n + "البيان مطلوب.");
            if (r.Total < 0) ModelState.AddModelError(string.Empty, n + "الإجمالي لا يمكن أن يكون سالبًا.");
            if (r.ExecutionPercent is < 0 or > 100) ModelState.AddModelError(string.Empty, n + "نسبة التنفيذ يجب أن تكون بين 0 و 100.");
            if (r.UpliftPercent is < 0 or > 100) ModelState.AddModelError(string.Empty, n + "نسبة التعلية يجب أن تكون بين 0 و 100.");
            if (r.Deductions < 0) ModelState.AddModelError(string.Empty, n + "الخصومات لا يمكن أن تكون سالبة.");
        }
        // Row-level binding errors (keys like Items[0].Total) aren't shown by the summary — surface them once.
        if (ModelState.Any(kv => kv.Key.StartsWith("Items[") && kv.Value.Errors.Count > 0))
            ModelState.AddModelError(string.Empty, "تحقق من القيم الرقمية في البنود.");

        if (!ModelState.IsValid)
        {
            if (model.Items.Count == 0) model.Items.Add(new());
            await FillListsAsync(model, ct);
            return PartialView("_WorkOrderForm", model);
        }

        WorkOrder order;
        if (model.Id == Guid.Empty)
        {
            var yearBase = model.OrderDate.Year * 100000;
            var last = await _db.WorkOrders.Where(o => o.Number >= yearBase && o.Number < yearBase + 100000)
                .MaxAsync(o => (int?)o.Number, ct);
            order = new WorkOrder { Number = (last ?? yearBase) + 1 };
            _db.WorkOrders.Add(order);
        }
        else
        {
            order = await LoadAsync(model.Id, ct);
            if (order is null) return NotFound();
        }
        order.ContractorId = model.ContractorId!.Value; order.ProjectId = model.ProjectId!.Value;
        order.OrderDate = model.OrderDate; order.Notes = model.Notes;

        // Rows: update the posted existing ones, add the new ones, remove the ones dropped from the form.
        // Every change to a progress field (and a non-zero value on a new row) appends a log entry.
        var existing = order.Items.ToDictionary(i => i.Id);
        var kept = new HashSet<Guid>();
        for (var i = 0; i < model.Items.Count; i++)
        {
            var r = model.Items[i];
            var desc = r.Description!.Trim();
            decimal total = r.Total ?? 0, exec = r.ExecutionPercent ?? 0, uplift = r.UpliftPercent ?? 0, ded = r.Deductions ?? 0;
            if (r.Id is Guid rid && existing.TryGetValue(rid, out var item) && kept.Add(rid))
            {
                if (item.ExecutionPercent != exec) Log(order, desc, WorkOrderField.Execution, exec);
                if (item.UpliftPercent != uplift) Log(order, desc, WorkOrderField.Uplift, uplift);
                if (item.Deductions != ded) Log(order, desc, WorkOrderField.Deductions, ded);
            }
            else
            {
                item = new WorkOrderItem { WorkOrderId = order.Id };
                order.Items.Add(item);
                if (exec != 0) Log(order, desc, WorkOrderField.Execution, exec);
                if (uplift != 0) Log(order, desc, WorkOrderField.Uplift, uplift);
                if (ded != 0) Log(order, desc, WorkOrderField.Deductions, ded);
            }
            item.SortOrder = i; item.Description = desc; item.Total = total;
            item.ExecutionPercent = exec; item.UpliftPercent = uplift; item.Deductions = ded;
        }
        foreach (var gone in existing.Values.Where(i => !kept.Contains(i.Id)))
        {
            order.Items.Remove(gone);
            _db.WorkOrderItems.Remove(gone);
        }

        // Keep the contractor-cost / payable entry in sync with the order's current الإجمالي الفعلي.
        await _accounting.SyncWorkOrderAsync(order, ct);
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم حفظ أمر الشغل WO-{order.Number}.";
        return Json(new { ok = true });
    }

    private void Log(WorkOrder o, string itemDescription, WorkOrderField field, decimal value) =>
        _db.WorkOrderLogs.Add(new WorkOrderLog
        {
            WorkOrderId = o.Id, ItemDescription = itemDescription, Field = field, Value = value,
            At = ClientTime.Now, ByName = CurrentName()
        });

    [HttpPost]
    [Authorize(Policy = PermissionNames.ContractingDelete)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var o = await LoadAsync(id, ct);
        if (o is null) return NotFound();
        if (await _db.WorkOrderPayments.AnyAsync(p => p.WorkOrderId == id, ct))
        {
            TempData["ErrorMessage"] = "لا يمكن حذف أمر شغل له مدفوعات — احذف سندات الصرف المسجلة عليه أولًا.";
            return RedirectToAction(nameof(Index));
        }
        foreach (var l in await _db.WorkOrderLogs.Where(l => l.WorkOrderId == id).ToListAsync(ct)) _db.WorkOrderLogs.Remove(l);
        foreach (var it in o.Items.ToList()) _db.WorkOrderItems.Remove(it);
        await _accounting.RemoveObligationAsync("WorkOrder", id, ct);   // reverse the contractor-cost entry
        _db.WorkOrders.Remove(o);
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم حذف أمر الشغل WO-{o.Number}.";
        return RedirectToAction(nameof(Index));
    }

    // ---------- Details (order + its progress logs) ----------
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var o = await LoadAsync(id, ct);
        if (o is null) return NotFound();
        ViewData["CanEdit"] = Can(PermissionNames.ContractingEdit);
        ViewData["CanDeletePayment"] = Can(PermissionNames.ContractingDeletePayment);
        return View(new WorkOrderDetailsVm
        {
            Order = o,
            ContractorName = await _db.Contractors.Where(c => c.Id == o.ContractorId).Select(c => c.Name).FirstOrDefaultAsync(ct) ?? "—",
            ProjectName = await _db.Projects.Where(p => p.Id == o.ProjectId).Select(p => p.Name).FirstOrDefaultAsync(ct) ?? "—",
            Logs = await _db.WorkOrderLogs.Where(l => l.WorkOrderId == id).OrderByDescending(l => l.At).ToListAsync(ct),
            Payments = await _db.WorkOrderPayments.Where(p => p.WorkOrderId == id).OrderBy(p => p.PaidDate).ThenBy(p => p.ReceiptNo).ToListAsync(ct),
            SafeNames = await _db.Safes.ToDictionaryAsync(s => s.Id, s => s.Name, ct)
        });
    }

    // The update log (سجل التحديثات) is a read-only history: entries are only appended when a row's progress field
    // changes on save (Form) and can't be edited or deleted.

    // Payments are made on the contractor's account (سند صرف على حساب مقاول — كشف الحساب), not on the order — like
    // sales / purchase invoices. Only payments recorded on an order before that change remain (receipt + delete below).

    // ---------- Legacy payments (سندات صرف) on the order: receipt + delete ----------
    /// <summary>The payment's cash-payment voucher (إيصال صرف نقدية) — the linked expense movement.</summary>
    [HttpGet]
    public async Task<IActionResult> Receipt(Guid id, CancellationToken ct)
    {
        var p = await _db.WorkOrderPayments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return NotFound();
        var txn = await PaymentTxnAsync(p, ct) ?? new SafeTransaction
        {
            Type = TxnType.Expense, Source = TxnSource.ContractorPayment, Serial = p.ReceiptNo,
            Amount = p.Amount, OccurredAt = p.PaidDate, SafeId = p.SafeId, Description = p.Description ?? ""
        };
        var orderNo = p.WorkOrderId is Guid oid ? await _db.WorkOrders.Where(o => o.Id == oid).Select(o => (int?)o.Number).FirstOrDefaultAsync(ct) : null;
        ViewBag.PartyLabel = "المقاول";
        ViewBag.Party = await _db.Contractors.Where(c => c.Id == p.ContractorId).Select(c => c.Name).FirstOrDefaultAsync(ct);
        ViewBag.About = orderNo.HasValue ? $"سداد أمر الشغل WO-{orderNo}" : "سداد للمقاول";
        ViewBag.SafeName = await _db.Safes.Where(s => s.Id == p.SafeId).Select(s => s.Name).FirstOrDefaultAsync(ct);
        ViewBag.TenantId = _currentUser.TenantId;
        return View("~/Areas/Accounting/Views/Shared/PrintOne.cshtml", txn);
    }

    /// <summary>
    /// Deletes a payment (سند صرف) made on a work order: removes its expense movement and journal entry (the money goes
    /// back to the safe and the amount is owed to the contractor again). Needs «حذف دفعات المقاولين».
    /// </summary>
    [HttpPost]
    [Authorize(Policy = PermissionNames.ContractingDeletePayment)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeletePayment(Guid id, CancellationToken ct)
    {
        var p = await _db.WorkOrderPayments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return NotFound();
        var txn = await PaymentTxnAsync(p, ct);
        if (txn is not null) await _accounting.RemoveTransactionAsync(txn, ct);   // movement + its journal entry
        _db.WorkOrderPayments.Remove(p);
        await _db.SaveChangesAsync(ct);
        var safe = await _db.Safes.Where(s => s.Id == p.SafeId).Select(s => s.Name).FirstOrDefaultAsync(ct);
        TempData["StatusMessage"] = $"تم حذف سند الصرف رقم {p.ReceiptNo} ({p.Amount:N2} ج.م) وإعادة المبلغ إلى الخزنة «{safe}».";
        return p.WorkOrderId is Guid oid ? RedirectToAction(nameof(Details), new { id = oid }) : RedirectToAction(nameof(Index));
    }

    /// <summary>The expense movement a payment created (its serial is the payment's receipt number).</summary>
    private Task<SafeTransaction?> PaymentTxnAsync(WorkOrderPayment p, CancellationToken ct)
        => _db.SafeTransactions.FirstOrDefaultAsync(t => t.Type == TxnType.Expense && t.Source == TxnSource.ContractorPayment && t.Serial == p.ReceiptNo, ct);

    // ---------- helpers ----------
    /// <summary>An order with its rows (the totals are sums over them).</summary>
    private Task<WorkOrder?> LoadAsync(Guid id, CancellationToken ct)
        => _db.WorkOrders.Include(o => o.Items).FirstOrDefaultAsync(x => x.Id == id, ct);

    private async Task FillListsAsync(WorkOrderFormModel model, CancellationToken ct)
    {
        model.Contractors = await _db.Contractors.OrderBy(c => c.Name)
            .Select(c => new SelectListItem { Value = c.Id.ToString(), Text = c.Name }).ToListAsync(ct);
        model.Projects = await _db.Projects.OrderBy(p => p.Name)
            .Select(p => new SelectListItem { Value = p.Id.ToString(), Text = p.Name }).ToListAsync(ct);
    }
}

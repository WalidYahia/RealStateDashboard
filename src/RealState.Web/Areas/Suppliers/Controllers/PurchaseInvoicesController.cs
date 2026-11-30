using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Accounting;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Application.Inventory;
using RealState.Web.Areas.Suppliers.Models;
using static RealState.Web.Areas.Suppliers.Controllers.PurchasingLookups;

namespace RealState.Web.Areas.Suppliers.Controllers;

/// <summary>
/// Purchase invoices (فواتير المشتريات) — the second purchasing stage. An invoice bills a supplier for
/// products, optionally against a project and/or a purchase order, and posts the supplier obligation:
/// Dr بضاعة واردة لم تُفوتر (stock products) / Dr المشتريات (non-stock products), Cr الموردون.
/// Its stock-tracked lines are received into the chosen warehouse by an automatic, posted goods receipt
/// at the invoice unit costs (Dr المخزون / Cr بضاعة واردة لم تُفوتر), so stock and product cost follow the
/// invoice under the costing method and the GRNI account nets to zero.
/// Supplier payments are made per invoice (see <see cref="PaymentsController"/>).
/// </summary>
[Area("Suppliers")]
[Authorize(Policy = PermissionNames.PurchaseInvoicesView)]
public class PurchaseInvoicesController : Controller
{
    private readonly IApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly IAccountingService _accounting;
    private readonly IInventoryEngine _inventory;
    private readonly ISafeBalanceGuard _guard;

    public PurchaseInvoicesController(IApplicationDbContext db, ICurrentUserService currentUser,
        IAccountingService accounting, IInventoryEngine inventory, ISafeBalanceGuard guard)
    {
        _db = db;
        _currentUser = currentUser;
        _accounting = accounting;
        _inventory = inventory;
        _guard = guard;
    }

    private bool Can(string permission) => User.HasClaim("permission", permission);

    // ---------- Invoices list ----------
    public async Task<IActionResult> Index(DateTime? from, DateTime? to, Guid? supplierId, Guid? projectId, Guid? orderId, InvoicePaymentType? payment, CancellationToken ct)
    {
        (from, to) = DateFilterDefaults.TodayIfFresh(Request, from, to);
        ViewData["CanCreate"] = Can(PermissionNames.PurchaseInvoicesCreate);
        ViewData["CanEdit"] = Can(PermissionNames.PurchaseInvoicesEdit);
        ViewBag.From = from;
        ViewBag.To = to;
        ViewBag.SupplierId = supplierId;
        ViewBag.ProjectId = projectId;
        ViewBag.OrderId = orderId;
        ViewBag.Payment = payment;
        ViewBag.Suppliers = await SuppliersAsync(_db, ct);
        ViewBag.Projects = await ProjectsAsync(_db, ct);
        ViewBag.Orders = await OrdersAsync(_db, ct);
        return View(await BuildRowsAsync(ct, from, to, supplierId, projectId, orderId, payment));
    }

    private async Task<List<InvoiceListItem>> BuildRowsAsync(CancellationToken ct, DateTime? from = null, DateTime? to = null,
        Guid? supplierId = null, Guid? projectId = null, Guid? orderId = null, InvoicePaymentType? payment = null)
    {
        var q = _db.PurchaseInvoices.AsQueryable();
        var (fromAt, toAt) = ClientTime.DayRange(from, to);   // [from, to) of the picked days
        if (fromAt.HasValue) q = q.Where(i => i.InvoiceDate >= fromAt.Value);
        if (toAt.HasValue) q = q.Where(i => i.InvoiceDate < toAt.Value);
        if (supplierId.HasValue) q = q.Where(i => i.SupplierId == supplierId.Value);
        if (projectId.HasValue) q = q.Where(i => i.ProjectId == projectId.Value);
        if (orderId.HasValue) q = q.Where(i => i.PurchaseOrderId == orderId.Value);
        if (payment.HasValue) q = q.Where(i => i.PaymentType == payment.Value);
        var invoices = await q.OrderByDescending(i => i.Number).ToListAsync(ct);
        var ids = invoices.Select(i => i.Id).ToList();
        var supNames = await _db.Suppliers.ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var projNames = await _db.Projects.ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var orderNumbers = await _db.SupplierOrders.ToDictionaryAsync(o => o.Id, o => o.Number, ct);
        var itemsByInvoice = (await _db.PurchaseInvoiceItems.Where(i => ids.Contains(i.PurchaseInvoiceId)).GroupBy(i => i.PurchaseInvoiceId)
            .Select(g => new { g.Key, Sum = g.Sum(x => x.LineTotal), Count = g.Count() }).ToListAsync(ct))
            .ToDictionary(x => x.Key, x => (x.Sum, x.Count));
        var returns = await InvoiceReturns.PurchaseAsync(_db, ids, ct);

        return invoices.Select(i =>
        {
            itemsByInvoice.TryGetValue(i.Id, out var agg);
            return new InvoiceListItem
            {
                Id = i.Id,
                Number = i.Number,
                InvoiceDate = i.InvoiceDate,
                Supplier = supNames.GetValueOrDefault(i.SupplierId, "—"),
                PaymentType = i.PaymentType,
                Project = i.ProjectId.HasValue ? projNames.GetValueOrDefault(i.ProjectId.Value, "—") : "—",
                OrderId = i.PurchaseOrderId,
                OrderNumber = i.PurchaseOrderId.HasValue && orderNumbers.TryGetValue(i.PurchaseOrderId.Value, out var n) ? n : null,
                Total = agg.Sum,
                ItemCount = agg.Count,
                Returned = returns.GetValueOrDefault(i.Id).Returned,
            };
        }).ToList();
    }

    // ---------- Create / edit invoice (modal) ----------
    [HttpGet]
    public async Task<IActionResult> Form(Guid? id, Guid? orderId, CancellationToken ct)
    {
        if (!Can(id is null ? PermissionNames.PurchaseInvoicesCreate : PermissionNames.PurchaseInvoicesEdit)) return Forbid();
        if (id is null)
        {
            var model = new InvoiceFormModel
            {
                Number = await NextNumberAsync(ClientTime.Today.Year, ct),
                WarehouseId = await _db.Warehouses.Where(w => w.IsDefault && w.IsActive).Select(w => (Guid?)w.Id).FirstOrDefaultAsync(ct)
            };
            // Opened from an order: pre-select it and copy its product lines + project.
            var order = orderId.HasValue ? await _db.SupplierOrders.FirstOrDefaultAsync(o => o.Id == orderId, ct) : null;
            if (order is not null)
            {
                model.PurchaseOrderId = order.Id;
                model.ProjectId = order.ProjectId;
                // Only what's still to be invoiced on the order (ordered − already invoiced), per product.
                model.Items = (await RemainingOrderLinesAsync(order.Id, null, ct))
                    .Select(l => new DocItemInput { ProductId = l.ProductId, Cost = l.Cost ?? 0, Quantity = l.Remaining, UnitLevel = l.UnitLevel }).ToList();
            }
            if (model.Items.Count == 0) model.Items.Add(new DocItemInput());
            return PartialView("_InvoiceForm", await FillAsync(model, ct));
        }

        var inv = await _db.PurchaseInvoices.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (inv is null) return NotFound();
        if (await _db.PurchaseReturns.AnyAsync(r => r.PurchaseInvoiceId == inv.Id, ct))
            ModelState.AddModelError(string.Empty, HasReturnsMessage(inv.Number, "تعديل"));
        var items = await _db.PurchaseInvoiceItems.Where(i => i.PurchaseInvoiceId == inv.Id).OrderBy(i => i.CreatedAt).ToListAsync(ct);
        return PartialView("_InvoiceForm", await FillAsync(new InvoiceFormModel
        {
            Id = inv.Id,
            Number = inv.Number,
            SupplierId = inv.SupplierId,
            ProjectId = inv.ProjectId,
            AutoIssueToProject = inv.AutoIssueToProject,
            PurchaseOrderId = inv.PurchaseOrderId,
            WarehouseId = inv.WarehouseId,
            InvoiceDate = inv.InvoiceDate,
            Notes = inv.Notes,
            PaymentType = inv.PaymentType,
            CashSafeId = inv.CashSafeId,
            Items = items.Select(i => new DocItemInput { ProductId = i.ProductId, Cost = i.Cost, Quantity = i.Quantity, UnitLevel = i.UnitLevel }).ToList()
        }, ct));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Form(InvoiceFormModel model, CancellationToken ct)
    {
        var isNew = model.Id == Guid.Empty;
        if (!Can(isNew ? PermissionNames.PurchaseInvoicesCreate : PermissionNames.PurchaseInvoicesEdit)) return Forbid();

        var items = (model.Items ?? new()).Where(i => i.ProductId.HasValue).ToList();
        foreach (var it in items) if (it.Quantity <= 0) it.Quantity = 1m;   // a blank quantity means one unit
        var productIds = items.Select(i => i.ProductId!.Value).Distinct().ToList();
        var products = await _db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var total = items.Sum(i => i.LineTotal);
        var units = await ProductUnits.LoadAsync(_db, productIds, ct);   // each line's unit + its factor to the smallest unit
        decimal BaseQty(DocItemInput i) => i.Quantity * ResolveUnit(units, i.ProductId!.Value, i.UnitLevel).Factor;
        if (model.InvoiceDate.Date > ClientTime.Today) ModelState.AddModelError(nameof(model.InvoiceDate), "لا يمكن إصدار فاتورة بتاريخ مستقبلي.");

        if (items.Count == 0) ModelState.AddModelError(string.Empty, "أضف صنفًا واحدًا على الأقل.");
        if (items.Any(i => i.Cost <= 0)) ModelState.AddModelError(string.Empty, "أدخل تكلفة الوحدة (أكبر من صفر) لكل صنف.");
        if (productIds.Count != items.Count) ModelState.AddModelError(string.Empty, "لا يمكن تكرار نفس الصنف في أكثر من سطر — ادمج الكميات في سطر واحد.");
        if (productIds.Count != products.Count) ModelState.AddModelError(string.Empty, "أحد الأصناف المختارة غير موجود.");
        // Stock-tracked lines are received into a warehouse by the invoice's automatic goods receipt.
        var hasStockLines = products.Values.Any(p => p.TrackInventory);
        if (hasStockLines && (model.WarehouseId is null || !await _db.Warehouses.AnyAsync(w => w.Id == model.WarehouseId && w.IsActive, ct)))
            ModelState.AddModelError(nameof(model.WarehouseId), "اختر المخزن الذي تُستلم فيه الأصناف المخزنية.");
        if (model.SupplierId is null || !await _db.Suppliers.AnyAsync(s => s.Id == model.SupplierId, ct))
            ModelState.AddModelError(nameof(model.SupplierId), "المورد غير موجود.");

        // نقدي / آجل: a cash invoice is paid in full from a safe on save (needs the supplier-pay permission); the
        // built-in «مورد نقدي» sells for cash only.
        var cashSupplierId = await CashSupplierIdAsync(ct);
        if (model.PaymentType == InvoicePaymentType.Cash)
        {
            if (!Can(PermissionNames.SuppliersPay))
                ModelState.AddModelError(nameof(model.PaymentType), "لا تملك صلاحية السداد للموردين — لا يمكن إصدار فاتورة نقدية.");
            if (model.CashSafeId is null || !await _db.Safes.AnyAsync(s => s.Id == model.CashSafeId && s.IsActive, ct))
                ModelState.AddModelError(nameof(model.CashSafeId), "اختر الخزنة التي يُدفع منها ثمن الفاتورة النقدية.");
        }
        else if (model.SupplierId is Guid sid && sid == cashSupplierId)
            ModelState.AddModelError(nameof(model.SupplierId), $"«{CashParties.SupplierName}» للفواتير النقدية فقط — اختر موردًا آخر للفاتورة الآجلة.");
        if (model.ProjectId.HasValue && !await _db.Projects.AnyAsync(p => p.Id == model.ProjectId, ct))
            ModelState.AddModelError(nameof(model.ProjectId), "المشروع غير موجود.");
        if (model.PurchaseOrderId.HasValue)
        {
            var order = await _db.SupplierOrders.FirstOrDefaultAsync(o => o.Id == model.PurchaseOrderId, ct);
            if (order is null) ModelState.AddModelError(nameof(model.PurchaseOrderId), "أمر التوريد غير موجود.");
            else
            {
                // An invoice linked to an order may only bill the order's products, and — together with the order's
                // other invoices — no more of each than was ordered.
                var ordered = await OrderedQtyAsync(_db, order.Id, ct);
                var invoiced = await InvoicedQtyAsync(_db, order.Id, isNew ? null : model.Id, ct);
                foreach (var g in items.GroupBy(i => i.ProductId!.Value))
                {
                    var label = products.TryGetValue(g.Key, out var pr) ? ProductLabel(pr.Sku, pr.Name) : "—";
                    var qty = g.Sum(BaseQty);   // compared in the product's smallest unit
                    var u = units.Of(g.Key);
                    if (!ordered.TryGetValue(g.Key, out var orderedQty))
                    {
                        ModelState.AddModelError(string.Empty, $"الصنف «{label}» غير موجود في أمر التوريد {PO(order.Number)}.");
                        continue;
                    }
                    var remaining = orderedQty - invoiced.GetValueOrDefault(g.Key);
                    if (qty > remaining)
                        ModelState.AddModelError(string.Empty,
                            $"كمية الصنف «{label}» ({u.Breakdown(qty)}) تتجاوز المتبقي في أمر التوريد {PO(order.Number)} " +
                            $"({u.Breakdown(Math.Max(remaining, 0))} من {u.Breakdown(orderedQty)} — المُفوتَر في فواتير أخرى {u.Breakdown(invoiced.GetValueOrDefault(g.Key))}).");
                }
            }
        }

        PurchaseInvoice? inv = null;
        if (!isNew)
        {
            inv = await _db.PurchaseInvoices.FirstOrDefaultAsync(x => x.Id == model.Id, ct);
            if (inv is null) return NotFound();
            // Returns are tied to the invoice's lines, quantities and costs — editing under them would unbalance them.
            if (await _db.PurchaseReturns.AnyAsync(r => r.PurchaseInvoiceId == inv.Id, ct))
                ModelState.AddModelError(string.Empty, HasReturnsMessage(inv.Number, "تعديل"));
            // The automatic payment of a cash invoice follows the invoice; only the other payments bind it.
            var payments = await _db.SupplierPayments.Where(p => p.PurchaseInvoiceId == inv.Id && !p.IsInvoiceCash).ToListAsync(ct);
            var alreadyPaid = payments.Sum(p => p.Amount);
            if (payments.Count > 0 && model.SupplierId != inv.SupplierId)
                ModelState.AddModelError(nameof(model.SupplierId), "لا يمكن تغيير مورد فاتورة عليها مدفوعات.");
            if (total < alreadyPaid)
                ModelState.AddModelError(string.Empty, $"لا يمكن أن يقل إجمالي الفاتورة ({total:N2}) عن المبلغ المسدَّد عليها ({alreadyPaid:N2}).");
            if (inv.PaymentType == InvoicePaymentType.Cash && model.PaymentType != InvoicePaymentType.Cash && !Can(PermissionNames.SuppliersPay))
                ModelState.AddModelError(nameof(model.PaymentType), "لا تملك صلاحية السداد للموردين — لا يمكن تحويل الفاتورة النقدية إلى آجلة.");
        }

        // The cash payment takes money out of a safe: a new / raised / moved one may not overdraw it.
        if (ModelState.IsValid)
        {
            var oldAuto = isNew ? null : await _db.SupplierPayments.AsNoTracking().FirstOrDefaultAsync(p => p.PurchaseInvoiceId == inv!.Id && p.IsInvoiceCash, ct);
            var manual = isNew ? 0m : await _db.SupplierPayments.Where(p => p.PurchaseInvoiceId == inv!.Id && !p.IsInvoiceCash).SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;
            var changes = new List<(Guid, decimal)>();
            if (oldAuto is not null) changes.Add((oldAuto.SafeId, oldAuto.Amount));
            if (model.PaymentType == InvoicePaymentType.Cash && total - manual > 0) changes.Add((model.CashSafeId!.Value, -(total - manual)));
            if (await _guard.CheckChangesAsync(changes, ct) is string overdraw)
                ModelState.AddModelError(nameof(model.CashSafeId), overdraw);
        }

        if (!ModelState.IsValid) return PartialView("_InvoiceForm", await FillAsync(model, ct));

        // Seeds/repairs the GRNI account + posting profile the entry posts to (commits on its own, before our changes).
        await _inventory.EnsureDefaultsAsync(ct);

        if (inv is null)
        {
            inv = new PurchaseInvoice { Number = await NextNumberAsync(model.InvoiceDate.Year, ct) };
            _db.PurchaseInvoices.Add(inv);
        }
        else
        {
            _db.PurchaseInvoiceItems.RemoveRange(await _db.PurchaseInvoiceItems.Where(i => i.PurchaseInvoiceId == inv.Id).ToListAsync(ct));
            inv.UpdatedAt = ClientTime.Now;   // only the lines changed — the document still counts as updated (LastUpdateTime)
        }

        inv.InvoiceDate = model.InvoiceDate;   // date + time entered by the user
        inv.SupplierId = model.SupplierId!.Value;
        inv.ProjectId = model.ProjectId;
        inv.AutoIssueToProject = model.ProjectId.HasValue && model.AutoIssueToProject;
        inv.PurchaseOrderId = model.PurchaseOrderId;
        inv.WarehouseId = model.WarehouseId;
        inv.Notes = model.Notes;
        inv.PaymentType = model.PaymentType;
        inv.CashSafeId = model.PaymentType == InvoicePaymentType.Cash ? model.CashSafeId : null;
        var newItems = items.Select(it =>
        {
            var p = products[it.ProductId!.Value];
            var unit = ResolveUnit(units, p.Id, it.UnitLevel);   // snapshot the line's unit + factor
            return new PurchaseInvoiceItem
            {
                PurchaseInvoiceId = inv.Id, ProductId = p.Id, Name = ProductLabel(p.Sku, p.Name),
                Unit = unit.Name, UnitLevel = unit.Level, UnitFactor = unit.Factor,
                Cost = it.Cost, Quantity = it.Quantity, LineTotal = it.LineTotal
            };
        }).ToList();
        _db.PurchaseInvoiceItems.AddRange(newItems);
        await _accounting.SyncPurchaseInvoiceAsync(inv, newItems, ct);   // Dr GRNI / المشتريات  Cr الموردون

        ReceiptSync receipt;
        IssueSync issue;
        var stockLines = newItems.Where(i => products[i.ProductId].TrackInventory).ToList();
        try
        {
            // The project issue goes first: a changed one is reversed before the receipt it took the goods from.
            var pendingIssue = await PrepareIssueAsync(inv, stockLines, ct);
            // Dr المخزون / Cr GRNI — brings the stock in at the invoice costs (feeds the costing method).
            receipt = await SyncReceiptAsync(inv, stockLines, ct);
            // «البضاعة تُصرف تلقائيًا من المخزن»: Dr مصروف الاستهلاك (المشروع) / Cr المخزون — straight back out to the project.
            issue = await SyncIssueAsync(inv, stockLines, pendingIssue, ct);
        }
        catch (InvalidOperationException ex)
        {
            // Engine refusal (future / back-dated posting, reversing goods already issued, …). Nothing is saved.
            ModelState.AddModelError(string.Empty, $"تعذّر استلام / صرف الأصناف في المخزن: {ex.Message}");
            return PartialView("_InvoiceForm", await FillAsync(model, ct));
        }

        // نقدي: Dr الموردون / Cr الخزنة for what the other payments haven't covered — kept in step with the total.
        var cashPart = await SyncCashPaymentAsync(inv, total, ct);

        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            return Json(new { ok = false, error = "تعذّر الحفظ — قد يكون رقم الفاتورة أو إذن الاستلام مستخدمًا بالفعل. أعد المحاولة." });
        }
        var receiptPart = receipt switch
        {
            { Posted: { } r, Reversed: { } old } => $" — عُكس إذن الاستلام {old.Number} وأُنشئ بدلًا منه إذن الاستلام {r.Number}",
            { Posted: { } r } => $" — وأُنشئ إذن الاستلام {r.Number}",
            { Reversed: { } old } => $" — وعُكس إذن الاستلام {old.Number}",
            _ => ""
        };
        var issuePart = issue switch
        {
            { Posted: { } x, Reversed: { } old } => $" — عُكس إذن الصرف {old.Number} وأُنشئ بدلًا منه إذن الصرف {x.Number} للمشروع",
            { Posted: { } x } => $" — وأُنشئ إذن الصرف {x.Number} للمشروع",
            { Reversed: { } old } => $" — وعُكس إذن الصرف {old.Number}",
            _ => ""
        };
        TempData["StatusMessage"] = isNew
            ? $"تم إنشاء فاتورة المشتريات {PI(inv.Number)} ({inv.PaymentType.Ar()}) بإجمالي {total:N2} ج.م{receiptPart}{issuePart}{cashPart}."
            : $"تم تعديل فاتورة المشتريات {PI(inv.Number)} ({inv.PaymentType.Ar()}){receiptPart}{issuePart}{cashPart}.";
        return Json(new { ok = true, redirect = Url.Action(nameof(Details), new { id = inv.Id }) });
    }

    /// <summary>
    /// Keeps a cash (نقدي) invoice's automatic payment in step with it: the part of the total the other payments don't
    /// cover, from the invoice's safe, dated the invoice date. The voucher (and its receipt number) is kept and re-posted
    /// when it changes; it's removed when the invoice turns آجل or nothing is left to pay. Adds to the unit of work only.
    /// Returns the phrase for the status message.
    /// </summary>
    private async Task<string> SyncCashPaymentAsync(PurchaseInvoice inv, decimal total, CancellationToken ct)
    {
        var auto = await _db.SupplierPayments.FirstOrDefaultAsync(p => p.PurchaseInvoiceId == inv.Id && p.IsInvoiceCash, ct);
        // A supplier payment's voucher is the expense movement carrying its receipt number.
        var txn = auto is null ? null : await _db.SafeTransactions.FirstOrDefaultAsync(
            t => t.Type == TxnType.Expense && t.Source == TxnSource.SupplierPayment && t.Serial == auto.ReceiptNo, ct);
        var manual = await _db.SupplierPayments.Where(p => p.PurchaseInvoiceId == inv.Id && !p.IsInvoiceCash).SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;
        var amount = inv.PaymentType == InvoicePaymentType.Cash ? total - manual : 0m;

        if (amount <= 0)
        {
            if (auto is null) return "";
            if (txn is not null) await _accounting.RemoveTransactionAsync(txn, ct);
            _db.SupplierPayments.Remove(auto);
            return $" — وأُلغي السداد النقدي (سند صرف رقم {auto.ReceiptNo})";
        }

        var supName = await _db.Suppliers.Where(s => s.Id == inv.SupplierId).Select(s => s.Name).FirstOrDefaultAsync(ct) ?? "—";
        var desc = $"سداد نقدي لفاتورة المشتريات {PI(inv.Number)} — {supName}";
        if (auto is null || txn is null)
        {
            if (auto is not null) _db.SupplierPayments.Remove(auto);   // a payment that lost its voucher is rebuilt
            txn = await _accounting.AddTransactionAsync(inv.CashSafeId!.Value, TxnType.Expense, TxnSource.SupplierPayment,
                amount, inv.InvoiceDate, desc, projectId: inv.ProjectId, supplierId: inv.SupplierId, ct: ct);
            txn.Description = $"{desc} (إيصال صرف نقدية رقم {txn.Serial:D5})";
            _db.SupplierPayments.Add(new SupplierPayment
            {
                SupplierId = inv.SupplierId, PurchaseInvoiceId = inv.Id, Amount = amount, PaidDate = inv.InvoiceDate,
                SafeId = inv.CashSafeId.Value, ReceiptNo = txn.Serial, IsInvoiceCash = true, Description = "سداد تلقائي — فاتورة نقدية"
            });
            return $" — وسُدِّد نقدًا {amount:N2} ج.م (سند صرف رقم {txn.Serial})";
        }

        if (auto.Amount == amount && auto.SafeId == inv.CashSafeId && auto.SupplierId == inv.SupplierId && txn.OccurredAt == inv.InvoiceDate
            && txn.ProjectId == inv.ProjectId)
            return "";
        // Same voucher, new amount / safe / date / supplier / project: re-post its entry.
        txn.Amount = amount; txn.SafeId = inv.CashSafeId!.Value; txn.OccurredAt = inv.InvoiceDate; txn.SupplierId = inv.SupplierId; txn.ProjectId = inv.ProjectId;
        txn.Description = $"{desc} (إيصال صرف نقدية رقم {txn.Serial:D5})";
        await _accounting.RemoveObligationAsync("SafeTransaction", txn.Id, ct);
        await _accounting.PostCashSettlementAsync(txn, projectId: inv.ProjectId, supplierId: inv.SupplierId, ct: ct);
        auto.Amount = amount; auto.SafeId = inv.CashSafeId.Value; auto.SupplierId = inv.SupplierId; auto.PaidDate = inv.InvoiceDate;
        return $" — وعُدِّل السداد النقدي إلى {amount:N2} ج.م (سند صرف رقم {txn.Serial})";
    }

    /// <summary>The tenant's built-in «مورد نقدي».</summary>
    private Task<Guid?> CashSupplierIdAsync(CancellationToken ct)
        => _db.Suppliers.Where(s => s.IsDefaultCash).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);

    /// <summary>What <see cref="SyncReceiptAsync"/> did: the receipt it posted, the one it reversed, or the one it kept unchanged.</summary>
    private sealed record ReceiptSync(GoodsReceipt? Posted, GoodsReceipt? Reversed, GoodsReceipt? Kept);

    /// <summary>
    /// Keeps the invoice's automatic goods receipt in step with its stock-tracked lines. An unchanged receipt
    /// is kept; otherwise the current one is reversed (the inventory audit trail keeps it as معكوس) and a new
    /// one is created and posted at the invoice date, warehouse and unit costs. Adds to the unit of work
    /// only; throws <see cref="InvalidOperationException"/> when the inventory engine refuses.
    /// </summary>
    private async Task<ReceiptSync> SyncReceiptAsync(PurchaseInvoice inv, List<PurchaseInvoiceItem> stockLines, CancellationToken ct)
    {
        var current = await _db.GoodsReceipts.Include(r => r.Lines)
            .FirstOrDefaultAsync(r => r.PurchaseInvoiceId == inv.Id && r.Status == InventoryDocStatus.Posted, ct);

        if (current is not null && stockLines.Count > 0
            && current.WarehouseId == inv.WarehouseId && current.Date == inv.InvoiceDate
            && current.Lines.Count == stockLines.Count
            && stockLines.All(l => current.Lines.Any(x => x.ProductId == l.ProductId && x.Quantity == l.Quantity * l.UnitFactor
                                                          && x.TotalCost == l.LineTotal && x.UnitFactor == l.UnitFactor)))
        {
            current.SupplierId = inv.SupplierId;
            return new ReceiptSync(null, null, current);
        }

        if (current is not null)
        {
            await _inventory.ReverseAsync(InventorySources.GoodsReceipt, current.Id, ct);
            current.Status = InventoryDocStatus.Reversed;
        }
        if (stockLines.Count == 0) return new ReceiptSync(null, current, null);

        var receipt = new GoodsReceipt
        {
            Number = await _inventory.NextNumberAsync(_db.GoodsReceipts.Select(x => x.Number), _db.GoodsReceipts.Local.Select(x => x.Number), inv.InvoiceDate.Year, ct),
            Date = inv.InvoiceDate,   // the invoice's date/time
            WarehouseId = inv.WarehouseId!.Value,
            SupplierId = inv.SupplierId,
            PurchaseInvoiceId = inv.Id,
            Notes = $"استلام تلقائي من فاتورة المشتريات {PI(inv.Number)}",
            // Stock is received in the smallest unit at the per-smallest-unit cost; TotalCost keeps the invoice line total
            // exact (the GRNI the invoice debits nets to zero), and the line remembers the unit it was entered in.
            Lines = stockLines.Select(l => new GoodsReceiptLine
            {
                ProductId = l.ProductId, Quantity = l.Quantity * l.UnitFactor, UnitCost = Math.Round(l.Cost / l.UnitFactor, 6), TotalCost = l.LineTotal,
                UnitLevel = l.UnitLevel, UnitFactor = l.UnitFactor, UnitName = l.Unit
            }).ToList()
        };
        _db.GoodsReceipts.Add(receipt);
        await _inventory.PostReceiptAsync(receipt, ct);
        return new ReceiptSync(receipt, current, null);
    }

    /// <summary>What the project issue sync did: the issue it posted, the one it reversed, or the one it kept unchanged.</summary>
    private sealed record IssueSync(GoodsIssue? Posted, GoodsIssue? Reversed, GoodsIssue? Kept);
    /// <summary>The invoice's current project issue, and whether it stays as it is (otherwise it was just reversed).</summary>
    private sealed record PendingIssue(GoodsIssue? Current, bool Keep);

    /// <summary>«البضاعة تُصرف تلقائيًا من المخزن» applies: a project, the option on, and stock-tracked lines received.</summary>
    private static bool WantsIssue(PurchaseInvoice inv, List<PurchaseInvoiceItem> stockLines)
        => inv.AutoIssueToProject && inv.ProjectId.HasValue && inv.WarehouseId.HasValue && stockLines.Count > 0;

    /// <summary>
    /// First half of keeping the invoice's automatic project issue (إذن صرف) in step: an issue that still matches the
    /// invoice (project, warehouse, date, lines, costs) is kept; otherwise it is reversed now — before the goods receipt
    /// it took the goods from is re-built — and kept as معكوس for the audit trail. Adds to the unit of work only.
    /// </summary>
    private async Task<PendingIssue> PrepareIssueAsync(PurchaseInvoice inv, List<PurchaseInvoiceItem> stockLines, CancellationToken ct)
    {
        var current = await _db.GoodsIssues.Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.PurchaseInvoiceId == inv.Id && i.Status == InventoryDocStatus.Posted, ct);
        if (current is null) return new PendingIssue(null, false);

        var keep = WantsIssue(inv, stockLines)
                   && current.ProjectId == inv.ProjectId && current.WarehouseId == inv.WarehouseId && current.Date == inv.InvoiceDate
                   && current.Lines.Count == stockLines.Count
                   && stockLines.All(l => current.Lines.Any(x => x.ProductId == l.ProductId && x.Quantity == l.Quantity * l.UnitFactor
                                                                 && x.TotalCost == l.LineTotal && x.UnitFactor == l.UnitFactor));
        if (!keep)
        {
            await _inventory.ReverseAsync(InventorySources.GoodsIssue, current.Id, ct);
            current.Status = InventoryDocStatus.Reversed;
        }
        return new PendingIssue(current, keep);
    }

    /// <summary>
    /// Second half: after the goods receipt, posts a new automatic issue of the received stock lines to the invoice's
    /// project at the invoice costs (Dr مصروف الاستهلاك — المشروع / Cr المخزون) when the option applies and the current
    /// one wasn't kept. Throws <see cref="InvalidOperationException"/> when the inventory engine refuses.
    /// </summary>
    private async Task<IssueSync> SyncIssueAsync(PurchaseInvoice inv, List<PurchaseInvoiceItem> stockLines, PendingIssue pending, CancellationToken ct)
    {
        if (pending.Keep) return new IssueSync(null, null, pending.Current);
        var reversed = pending.Current;   // not kept → reversed by PrepareIssueAsync
        if (!WantsIssue(inv, stockLines)) return new IssueSync(null, reversed, null);

        var projName = await _db.Projects.Where(p => p.Id == inv.ProjectId).Select(p => p.Name).FirstOrDefaultAsync(ct);
        var issue = new GoodsIssue
        {
            Number = await _inventory.NextNumberAsync(_db.GoodsIssues.Select(x => x.Number), _db.GoodsIssues.Local.Select(x => x.Number), inv.InvoiceDate.Year, ct),
            Date = inv.InvoiceDate,   // the invoice's date/time — right after its receipt
            WarehouseId = inv.WarehouseId!.Value,
            Reason = IssueReason.Project,
            PurchaseInvoiceId = inv.Id,
            ProjectId = inv.ProjectId,
            Notes = $"صرف تلقائي للمشروع «{projName}» من فاتورة المشتريات {PI(inv.Number)}",
            // Same lines as the receipt, in the smallest unit; TotalCost = the invoice line total, so the goods leave at
            // exactly what they cost (the engine issues a project issue at that fixed cost).
            Lines = stockLines.Select(l => new GoodsIssueLine
            {
                ProductId = l.ProductId, Quantity = l.Quantity * l.UnitFactor, TotalCost = l.LineTotal,
                UnitLevel = l.UnitLevel, UnitFactor = l.UnitFactor, UnitName = l.Unit
            }).ToList()
        };
        _db.GoodsIssues.Add(issue);
        await _inventory.PostIssueAsync(issue, ct);
        return new IssueSync(issue, reversed, null);
    }

    [HttpPost]
    [Authorize(Policy = PermissionNames.PurchaseInvoicesDelete)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var inv = await _db.PurchaseInvoices.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (inv is null) return NotFound();
        if (await _db.SupplierPayments.AnyAsync(p => p.PurchaseInvoiceId == id && !p.IsInvoiceCash, ct))
        {
            TempData["ErrorMessage"] = $"لا يمكن حذف فاتورة المشتريات {PI(inv.Number)} لوجود مدفوعات عليها.";
            return RedirectToAction(nameof(Details), new { id });
        }
        // A cash invoice takes its automatic payment with it (the money goes back into the safe).
        var cashPayment = await _db.SupplierPayments.FirstOrDefaultAsync(p => p.PurchaseInvoiceId == id && p.IsInvoiceCash, ct);
        if (await _db.PurchaseReturns.AnyAsync(r => r.PurchaseInvoiceId == id, ct))
        {
            TempData["ErrorMessage"] = HasReturnsMessage(inv.Number, "حذف");
            return RedirectToAction(nameof(Details), new { id });
        }
        // Bring the goods issued to the project back first (its receipt can't be reversed while they're out), then
        // take the received stock back out: reverse the invoice's goods receipt. Both are kept as معكوس for the audit trail.
        var issue = await _db.GoodsIssues.FirstOrDefaultAsync(i => i.PurchaseInvoiceId == id && i.Status == InventoryDocStatus.Posted, ct);
        if (issue is not null)
        {
            try { await _inventory.ReverseAsync(InventorySources.GoodsIssue, issue.Id, ct); }
            catch (InvalidOperationException ex)
            {
                TempData["ErrorMessage"] = $"لا يمكن حذف فاتورة المشتريات {PI(inv.Number)}: {ex.Message}";
                return RedirectToAction(nameof(Details), new { id });
            }
            issue.Status = InventoryDocStatus.Reversed;
        }
        var receipt = await _db.GoodsReceipts.FirstOrDefaultAsync(r => r.PurchaseInvoiceId == id && r.Status == InventoryDocStatus.Posted, ct);
        if (receipt is not null)
        {
            try { await _inventory.ReverseAsync(InventorySources.GoodsReceipt, receipt.Id, ct); }
            catch (InvalidOperationException ex)
            {
                TempData["ErrorMessage"] = $"لا يمكن حذف فاتورة المشتريات {PI(inv.Number)}: {ex.Message}";
                return RedirectToAction(nameof(Details), new { id });
            }
            receipt.Status = InventoryDocStatus.Reversed;
        }
        if (cashPayment is not null)
        {
            var cashTxn = await _db.SafeTransactions.FirstOrDefaultAsync(
                t => t.Type == TxnType.Expense && t.Source == TxnSource.SupplierPayment && t.Serial == cashPayment.ReceiptNo, ct);
            if (cashTxn is not null) await _accounting.RemoveTransactionAsync(cashTxn, ct);   // the expense voucher + its entry
            _db.SupplierPayments.Remove(cashPayment);
        }
        _db.PurchaseInvoiceItems.RemoveRange(await _db.PurchaseInvoiceItems.Where(i => i.PurchaseInvoiceId == id).ToListAsync(ct));
        await _accounting.RemoveObligationAsync(AccountingSources.PurchaseInvoice, id, ct);   // reverse the purchase entry
        _db.PurchaseInvoices.Remove(inv);
        await _db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"تم حذف فاتورة المشتريات {PI(inv.Number)}"
            + (receipt is null ? "" : $" وعكس إذن الاستلام {receipt.Number}")
            + (issue is null ? "" : $" وإذن الصرف {issue.Number}") + ".";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Deletes a payment (سند صرف) made on the invoice: its expense movement and journal entry are removed (the money
    /// goes back into the safe, Dr الخزنة / Cr الموردون reversed) and the amount is owed to the supplier again. Only for
    /// payments recorded on an invoice before payments moved to the supplier's account.
    /// </summary>
    [HttpPost]
    [Authorize(Policy = PermissionNames.PurchaseInvoicesDeletePayment)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeletePayment(Guid id, CancellationToken ct)
    {
        var p = await _db.SupplierPayments.FirstOrDefaultAsync(x => x.Id == id && x.PurchaseInvoiceId != null, ct);
        if (p is null) return NotFound();
        var invId = p.PurchaseInvoiceId!.Value;
        var invNo = await _db.PurchaseInvoices.Where(i => i.Id == invId).Select(i => i.Number).FirstOrDefaultAsync(ct);
        if (p.IsInvoiceCash)
        {
            HttpContext.Items[RealState.Web.Filters.ActivityLogFilter.SkipItem] = true;   // refused — nothing changed
            TempData["ErrorMessage"] = $"سند الصرف رقم {p.ReceiptNo} هو سداد الفاتورة النقدية {PI(invNo)} — عدّل الفاتورة إلى «آجل» أو احذفها.";
            return RedirectToAction(nameof(Details), new { id = invId });
        }
        var txn = await _db.SafeTransactions.FirstOrDefaultAsync(
            t => t.Type == TxnType.Expense && t.Source == TxnSource.SupplierPayment && t.Serial == p.ReceiptNo, ct);
        if (txn is not null) await _accounting.RemoveTransactionAsync(txn, ct);   // the expense + its journal entry
        _db.SupplierPayments.Remove(p);
        await _db.SaveChangesAsync(ct);
        var safe = await _db.Safes.Where(s => s.Id == p.SafeId).Select(s => s.Name).FirstOrDefaultAsync(ct);
        TempData["StatusMessage"] = $"تم حذف سند الصرف رقم {p.ReceiptNo} ({p.Amount:N2} ج.م) على فاتورة المشتريات {PI(invNo)} وإعادة المبلغ إلى الخزنة «{safe}».";
        return RedirectToAction(nameof(Details), new { id = invId });
    }

    [HttpGet]
    public IActionResult Help() => PartialView("_Help");

    /// <summary>مرتجعات المشتريات — kept for old links; the returns live in <see cref="PurchaseReturnsController"/>.</summary>
    [HttpGet]
    public IActionResult Returns() => RedirectToAction(nameof(PurchaseReturnsController.Index), "PurchaseReturns");

    // ---------- Single invoice (view + print) ----------
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var vm = await LoadAsync(id, ct);
        if (vm is null) return NotFound();
        ViewData["CanDeletePayment"] = Can(PermissionNames.PurchaseInvoicesDeletePayment);
        ViewData["CanViewSuppliers"] = Can(PermissionNames.SuppliersView);
        return View(vm);
    }

    [HttpGet]
    public async Task<IActionResult> PrintInvoice(Guid id, CancellationToken ct)
    {
        var vm = await LoadAsync(id, ct);
        if (vm is null) return NotFound();
        ViewBag.TenantId = _currentUser.TenantId;
        return View("PrintInvoice", vm);
    }

    [HttpGet]
    public async Task<IActionResult> PrintList(DateTime? from, DateTime? to, Guid? supplierId, Guid? projectId, Guid? orderId, InvoicePaymentType? payment, CancellationToken ct)
    {
        ViewBag.TenantId = _currentUser.TenantId;
        return View("PrintList", await BuildRowsAsync(ct, from, to, supplierId, projectId, orderId, payment));
    }

    /// <summary>A purchase order's product lines + project as JSON — the invoice form copies them when an order is picked.</summary>
    [HttpGet]
    public async Task<IActionResult> OrderLines(Guid id, Guid? exceptInvoiceId, CancellationToken ct)
    {
        var order = await _db.SupplierOrders.FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null) return NotFound();
        var lines = (await RemainingOrderLinesAsync(id, exceptInvoiceId, ct))
            .Select(l => new { productId = l.ProductId, cost = l.Cost, quantity = l.Remaining, unitLevel = l.UnitLevel });
        return Json(new { projectId = order.ProjectId, lines });
    }

    /// <summary>
    /// An order's products still to be invoiced: per product, ordered − already invoiced by the order's other
    /// invoices (excluding <paramref name="exceptInvoiceId"/> when editing), in order-line order; fully invoiced
    /// products are left out. Cost is null unless the (legacy) order carried one — orders are quantity-only.
    /// </summary>
    // Counted in the smallest unit; returned in the product's first order line's unit.
    private async Task<List<(Guid ProductId, decimal? Cost, decimal Remaining, byte UnitLevel)>> RemainingOrderLinesAsync(Guid orderId, Guid? exceptInvoiceId, CancellationToken ct)
    {
        var lines = await _db.SupplierOrderItems.Where(i => i.SupplierOrderId == orderId && i.ProductId != null)
            .OrderBy(i => i.CreatedAt).Select(i => new { ProductId = i.ProductId!.Value, i.Cost, i.UnitLevel, i.UnitFactor }).ToListAsync(ct);
        var ordered = await OrderedQtyAsync(_db, orderId, ct);
        var invoiced = await InvoicedQtyAsync(_db, orderId, exceptInvoiceId, ct);
        var result = new List<(Guid ProductId, decimal? Cost, decimal Remaining, byte UnitLevel)>();
        foreach (var g in lines.GroupBy(l => l.ProductId))
        {
            var remaining = ordered.GetValueOrDefault(g.Key) - invoiced.GetValueOrDefault(g.Key);
            if (remaining <= 0) continue;
            var first = g.First();
            var f = first.UnitFactor > 0 ? first.UnitFactor : 1m;
            var cost = g.Max(x => x.Cost);
            result.Add((g.Key, cost > 0 ? cost : null, Math.Round(remaining / f, 4), first.UnitLevel));
        }
        return result;
    }

    // ---------- helpers ----------
    private async Task<InvoiceDetailsVm?> LoadAsync(Guid id, CancellationToken ct)
    {
        var inv = await _db.PurchaseInvoices.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (inv is null) return null;
        inv.Items = await _db.PurchaseInvoiceItems.Where(i => i.PurchaseInvoiceId == id).OrderBy(i => i.CreatedAt).ToListAsync(ct);
        inv.Payments = await _db.SupplierPayments.Where(p => p.PurchaseInvoiceId == id).OrderBy(p => p.PaidDate).ToListAsync(ct);
        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == inv.SupplierId, ct);
        var project = inv.ProjectId.HasValue ? await _db.Projects.FirstOrDefaultAsync(p => p.Id == inv.ProjectId.Value, ct) : null;
        var orderNumber = inv.PurchaseOrderId.HasValue
            ? await _db.SupplierOrders.Where(o => o.Id == inv.PurchaseOrderId.Value).Select(o => (int?)o.Number).FirstOrDefaultAsync(ct)
            : null;
        return new InvoiceDetailsVm
        {
            Invoice = inv,
            Supplier = supplier?.Name ?? "—",
            SupplierPhone = supplier?.Phone,
            Project = project is null ? null : $"#{project.Code} {project.Name}",
            OrderNumber = orderNumber,
            Warehouse = inv.WarehouseId.HasValue
                ? await _db.Warehouses.Where(w => w.Id == inv.WarehouseId.Value).Select(w => w.Name).FirstOrDefaultAsync(ct)
                : null,
            CashSafe = inv.CashSafeId.HasValue
                ? await _db.Safes.Where(s => s.Id == inv.CashSafeId.Value).Select(s => s.Name).FirstOrDefaultAsync(ct)
                : null,
            Receipts = (await _db.GoodsReceipts.Where(r => r.PurchaseInvoiceId == id).OrderByDescending(r => r.Number)
                    .Select(r => new { r.Id, r.Number, r.Date, r.Status }).ToListAsync(ct))
                .Select(r => new InvoiceReceiptRef(r.Id, r.Number, r.Date, r.Status)).ToList(),
            Issues = (await _db.GoodsIssues.Where(r => r.PurchaseInvoiceId == id).OrderByDescending(r => r.Number)
                    .Select(r => new { r.Id, r.Number, r.Date, r.Status }).ToListAsync(ct))
                .Select(r => new InvoiceReceiptRef(r.Id, r.Number, r.Date, r.Status)).ToList(),
            Returns = await ReturnRefsAsync(id, ct),
        };
    }

    /// <summary>The invoice's purchase returns (debit notes), oldest first.</summary>
    private async Task<List<RealState.Web.Areas.Sales.Models.InvoiceReturnRef>> ReturnRefsAsync(Guid invoiceId, CancellationToken ct)
    {
        var rets = await _db.PurchaseReturns.Where(r => r.PurchaseInvoiceId == invoiceId).OrderBy(r => r.ReturnDate).ThenBy(r => r.Number).ToListAsync(ct);
        var retIds = rets.Select(r => r.Id).ToList();
        var totals = await _db.PurchaseReturnItems.Where(i => retIds.Contains(i.PurchaseReturnId)).GroupBy(i => i.PurchaseReturnId)
            .Select(g => new { g.Key, Sum = g.Sum(x => x.LineTotal) }).ToDictionaryAsync(x => x.Key, x => x.Sum, ct);
        return rets.Select(r => new RealState.Web.Areas.Sales.Models.InvoiceReturnRef(r.Id, r.Number, r.ReturnDate, totals.GetValueOrDefault(r.Id), r.RefundAmount, r.RefundVoucherNo)).ToList();
    }

    private static string HasReturnsMessage(int number, string verb)
        => $"لا يمكن {verb} فاتورة المشتريات {PI(number)} لوجود مرتجعات عليها — احذف المرتجعات أولًا.";


    // Year-prefixed serial (PI-2026000001 = 2026 × 1000000 + 1), resetting each year.
    private Task<int> NextNumberAsync(int year, CancellationToken ct)
        => _inventory.NextNumberAsync(_db.PurchaseInvoices.Select(x => x.Number), _db.PurchaseInvoices.Local.Select(x => x.Number), year, ct);

    private async Task<InvoiceFormModel> FillAsync(InvoiceFormModel model, CancellationToken ct)
    {
        model.Suppliers = await SuppliersAsync(_db, ct);
        model.CashSupplierId = await CashSupplierIdAsync(ct);
        model.CanCash = Can(PermissionNames.SuppliersPay);
        model.Safes = await SafesAsync(_db, ct);
        model.Projects = await ProjectsAsync(_db, ct);
        // Only orders with something left to bill (plus the invoice's own order when editing).
        model.Orders = await OpenOrdersAsync(_db, model.Id == Guid.Empty ? null : model.Id, model.PurchaseOrderId, ct);
        model.Warehouses = await _db.Warehouses.Where(w => w.IsActive || w.Id == model.WarehouseId).OrderBy(w => w.Name)
            .Select(w => new Microsoft.AspNetCore.Mvc.Rendering.SelectListItem { Value = w.Id.ToString(), Text = w.Name }).ToListAsync(ct);
        model.Products = await ProductsAsync(_db, model.Items.Where(i => i.ProductId.HasValue).Select(i => i.ProductId!.Value), ct);
        if (model.Id == Guid.Empty && model.Number == 0) model.Number = await NextNumberAsync(model.InvoiceDate.Year, ct);
        return model;
    }
}

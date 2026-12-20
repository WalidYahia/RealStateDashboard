using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Application.Inventory;
using RealState.Web.Areas.Inventory.Controllers;

namespace RealState.Web.Api.Mobile;

// ---------- DTOs ----------
public sealed record MobileOption(string Value, string Text);
public sealed record InvUnitDto(byte Level, string Name, decimal Factor);
public sealed record InvProductPickDto(Guid Id, string Sku, string Name, byte DefaultLevel, IReadOnlyList<InvUnitDto> Units);

/// <summary>A document line: <c>ProductId</c> + quantity in the chosen unit level (0 = the product's default unit).</summary>
public sealed class InvDocLineInput
{
    public Guid ProductId { get; set; }
    public byte UnitLevel { get; set; }
    public decimal Quantity { get; set; }
}

/// <summary>Receipt / issue / transfer draft (the same fields as the web forms).</summary>
public sealed class InvDocInput
{
    /// <summary>Local date and time of the document (default now).</summary>
    public DateTime? Date { get; set; }
    public Guid? WarehouseId { get; set; }
    /// <summary>Receipts only, optional.</summary>
    public Guid? SupplierId { get; set; }
    /// <summary>Issues only (as a number): Sale 0 / Consumption 1 / Damage 2 / Other 3 — the reasons the web form offers.</summary>
    public IssueReason? Reason { get; set; }
    /// <summary>Transfers only.</summary>
    public Guid? FromWarehouseId { get; set; }
    public Guid? ToWarehouseId { get; set; }
    [StringLength(2000)] public string? Notes { get; set; }
    public List<InvDocLineInput> Lines { get; set; } = new();
}

public sealed class InvWarehouseInput
{
    [Required(ErrorMessage = "الكود مطلوب"), StringLength(50)] public string Code { get; set; } = string.Empty;
    [Required(ErrorMessage = "الاسم مطلوب"), StringLength(200)] public string Name { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class InvProductInput
{
    [Required(ErrorMessage = "الكود مطلوب"), StringLength(100)] public string Sku { get; set; } = string.Empty;
    [Required(ErrorMessage = "الاسم مطلوب"), StringLength(300)] public string Name { get; set; } = string.Empty;
    public Guid? CategoryId { get; set; }
    public Guid? UnitOfMeasureId { get; set; }
    public Guid? Unit2Id { get; set; }
    public decimal? Unit2Factor { get; set; }
    public Guid? Unit3Id { get; set; }
    public decimal? Unit3Factor { get; set; }
    public byte DefaultUnitLevel { get; set; } = 1;
    [Range(0, 999999999999, ErrorMessage = "سعر غير صالح")] public decimal? SalePrice { get; set; }
    [Range(0, 999999999999, ErrorMessage = "سعر غير صالح")] public decimal? SalePrice2 { get; set; }
    [Range(0, 999999999999, ErrorMessage = "سعر غير صالح")] public decimal? SalePrice3 { get; set; }
    [Range(0, 999999999999, ErrorMessage = "قيمة غير صالحة")] public decimal ReorderLevel { get; set; }
    public bool TrackInventory { get; set; } = true;
    public bool TrackCost { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
}

/// <summary>
/// المخزون for the mobile app — the same pages and rules as the web «المخزون» workspace: dashboard, products, warehouses,
/// the five inventory documents (receipts, issues, transfers, adjustments, counts), the reports, opening stock, cost updates
/// and settings. Inventory.View opens the module; Inventory.Manage edits products / warehouses; Inventory.Documents
/// creates, posts, reverses and deletes documents; Inventory.Reports / Inventory.OpeningStock / Inventory.UpdateCost open
/// their pages. Document entry is offered for receipts, issues and transfers; adjustments and counts are entered on the
/// web (their drafts can still be posted, reversed or deleted here). Opening stock, cost updates and settings are read-only.
/// </summary>
[Route("api/mobile/inventory")]
public sealed class MobileInventoryController : MobileApiController
{
    private readonly IApplicationDbContext _db;
    private readonly IInventoryEngine _engine;
    public MobileInventoryController(IApplicationDbContext db, IInventoryEngine engine) { _db = db; _engine = engine; }

    private bool CanView => Has(PermissionNames.InventoryView);
    private bool CanManage => Has(PermissionNames.InventoryManage);
    private bool CanDoc => Has(PermissionNames.InventoryDocuments);
    private ObjectResult Forbidden(string what = "عرض المخزون") => Error(403, "forbidden", $"ليس لديك صلاحية {what}.");
    private ObjectResult Invalid(string message) => Error(400, "invalid", message);
    private ObjectResult Missing() => Error(404, "not_found", "العنصر غير موجود.");
    private OkObjectResult Done(string message, object? id = null) => Ok(new { id, message });

    private static string StatusCode(InventoryDocStatus s) => s switch
    {
        InventoryDocStatus.Posted => "posted", InventoryDocStatus.Reversed => "reversed", _ => "draft"
    };
    private static string StatusAr(InventoryDocStatus s) => s switch
    {
        InventoryDocStatus.Posted => "مُرحَّل", InventoryDocStatus.Reversed => "معكوس", _ => "مسودة"
    };
    private static string IssueReasonAr(IssueReason r) => r switch
    {
        IssueReason.Sale => "بيع", IssueReason.Consumption => "استهلاك داخلي", IssueReason.Damage => "تلف",
        IssueReason.PurchaseReturn => "مرتجع مشتريات", IssueReason.Project => "صرف لمشروع", _ => "أخرى"
    };
    private static string AdjustmentReasonAr(AdjustmentReason r) => r switch
    {
        AdjustmentReason.Opening => "رصيد افتتاحي", AdjustmentReason.Count => "فرق جرد", _ => "تصحيح"
    };
    private static readonly IssueReason[] EntryIssueReasons = { IssueReason.Sale, IssueReason.Consumption, IssueReason.Damage, IssueReason.Other };

    private static string MovementTypeAr(InventoryMovementType t) => t switch
    {
        InventoryMovementType.Receipt => "استلام",
        InventoryMovementType.Issue => "صرف",
        InventoryMovementType.TransferIn => "تحويل وارد",
        InventoryMovementType.TransferOut => "تحويل صادر",
        InventoryMovementType.AdjustmentIn => "تسوية زيادة",
        InventoryMovementType.AdjustmentOut => "تسوية نقص",
        InventoryMovementType.Opening => "رصيد افتتاحي",
        _ => t.ToString()
    };
    private static string RefTypeAr(string? refType) => refType switch
    {
        InventorySources.GoodsReceipt => "إذن استلام",
        InventorySources.GoodsIssue => "إذن صرف",
        InventorySources.StockTransfer => "تحويل",
        InventorySources.InventoryAdjustment => "تسوية",
        InventorySources.StockCount => "جرد",
        _ => refType ?? ""
    };

    private async Task<Dictionary<Guid, string>> ProductNamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var set = ids.Distinct().ToList();
        return await _db.Products.IgnoreQueryFilters().Where(p => set.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Sku + " — " + p.Name, ct);
    }

    private static IReadOnlyList<InvUnitDto> Units(ProductUnitSet set) =>
        set.Levels.Select(l => new InvUnitDto(l.Level, l.Name, l.Factor)).ToList();

    // =====================================================================
    // Dashboard (لوحة المخزون)
    // =====================================================================

    /// <summary>GET /api/mobile/inventory/dashboard — KPI tiles, value per warehouse and the products needing attention.</summary>
    [HttpGet("dashboard")]
    public async Task<IActionResult> Dashboard(CancellationToken ct)
    {
        if (!CanView) return Forbidden();
        await _engine.EnsureDefaultsAsync(ct);
        var cutoff = ClientTime.Today;
        var products = await _db.Products.Where(p => p.IsActive && p.TrackInventory)
            .Select(p => new { p.Id, p.Sku, p.Name, p.ReorderLevel }).ToListAsync(ct);
        var ids = products.Select(p => p.Id).ToList();
        var units = await ProductUnits.LoadAsync(_db, ids, ct);
        var agg = await _db.InventoryMovements
            .Where(m => m.Date < cutoff.AddDays(1) && ids.Contains(m.ProductId))
            .GroupBy(m => new { m.ProductId, m.WarehouseId })
            .Select(g => new
            {
                g.Key.ProductId, g.Key.WarehouseId,
                Qty = g.Sum(x => x.QuantityIn - x.QuantityOut),
                Value = g.Sum(x => x.QuantityOut > 0 ? -x.TotalCost : x.TotalCost)
            }).ToListAsync(ct);
        var warehouses = await _db.Warehouses.Select(w => new { w.Id, w.Name, w.IsActive }).ToListAsync(ct);
        var whName = warehouses.ToDictionary(w => w.Id, w => w.Name);

        int negative = 0, outOf = 0, low = 0;
        var alerts = new List<(int Rank, decimal Qty, object Row)>();
        var qtyByProduct = agg.GroupBy(a => a.ProductId).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
        foreach (var p in products)
        {
            var qty = qtyByProduct.GetValueOrDefault(p.Id);
            string? state = null; int rank = 0;
            if (qty < 0) { negative++; state = "negative"; rank = 0; }
            else if (qty == 0) { outOf++; state = "out"; rank = 1; }
            else if (p.ReorderLevel > 0 && qty <= p.ReorderLevel) { low++; state = "low"; rank = 2; }
            if (state is null) continue;
            alerts.Add((rank, qty, new
            {
                productId = p.Id, sku = p.Sku, product = p.Name, state,
                stateLabel = state switch { "negative" => "سالب", "out" => "نفد", _ => "منخفض" },
                quantity = qty, quantityText = units.Of(p.Id).Breakdown(qty),
                reorderText = p.ReorderLevel > 0 ? units.Of(p.Id).Breakdown(p.ReorderLevel) : "—"
            }));
        }
        var byWarehouse = agg.GroupBy(a => a.WarehouseId)
            .Select(g => new { warehouse = whName.GetValueOrDefault(g.Key, ""), quantity = g.Sum(x => x.Qty), value = g.Sum(x => x.Value) })
            .Where(r => r.value != 0 || r.quantity != 0).OrderByDescending(r => r.value).ToList();

        return Ok(new
        {
            asOf = At(cutoff),
            totalValue = agg.Sum(a => a.Value),
            totalProducts = products.Count,
            activeWarehouses = warehouses.Count(w => w.IsActive),
            negativeStock = negative, outOfStock = outOf, lowStock = low,
            alerts = alerts.OrderBy(a => a.Rank).ThenBy(a => a.Qty).Select(a => a.Row).ToList(),
            byWarehouse
        });
    }

    // =====================================================================
    // Products (الأصناف)
    // =====================================================================

    /// <summary>GET /api/mobile/inventory/products?q=&amp;active= — every product with its units and current stock.</summary>
    [HttpGet("products")]
    public async Task<IActionResult> Products(string? q, bool? active, CancellationToken ct)
    {
        if (!CanView) return Forbidden();
        await _engine.EnsureDefaultsAsync(ct);
        var rows = await (from p in _db.Products
                          join c in _db.ProductCategories on p.CategoryId equals c.Id into cj
                          from c in cj.DefaultIfEmpty()
                          orderby p.Sku
                          select new { p.Id, p.Sku, p.Name, Category = c != null ? c.Name : null, p.IsActive, p.TrackInventory, p.ReorderLevel, p.SalePrice })
            .ToListAsync(ct);
        if (active is bool a) rows = rows.Where(r => r.IsActive == a).ToList();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim();
            rows = rows.Where(r => r.Sku.Contains(t, StringComparison.OrdinalIgnoreCase) || r.Name.Contains(t, StringComparison.OrdinalIgnoreCase)
                                   || (r.Category ?? "").Contains(t, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        var units = await ProductUnits.LoadAsync(_db, null, ct);
        var stock = await _db.InventoryMovements.GroupBy(m => m.ProductId)
            .Select(g => new { g.Key, Qty = g.Sum(m => m.QuantityIn - m.QuantityOut) }).ToDictionaryAsync(x => x.Key, x => x.Qty, ct);
        return Ok(new
        {
            canManage = CanManage,
            items = rows.Select(r =>
            {
                var set = units.Of(r.Id);
                var qty = stock.GetValueOrDefault(r.Id);
                return new
                {
                    id = r.Id, sku = r.Sku, name = r.Name, category = r.Category, isActive = r.IsActive, trackInventory = r.TrackInventory,
                    unitsChain = set.Chain(), defaultUnit = set.Default.Name, quantity = qty, quantityText = set.Breakdown(qty),
                    low = r.TrackInventory && (qty <= 0 || (r.ReorderLevel > 0 && qty <= r.ReorderLevel)), salePrice = r.SalePrice
                };
            }).ToList()
        });
    }

    /// <summary>GET /api/mobile/inventory/products/{id} — the product, its form values and its stock per warehouse.</summary>
    [HttpGet("products/{id:guid}")]
    public async Task<IActionResult> Product(Guid id, CancellationToken ct)
    {
        if (!CanView) return Forbidden();
        var p = await _db.Products.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Missing();
        var units = await ProductUnits.LoadAsync(_db, new[] { id }, ct);
        var set = units.Of(id);
        var category = p.CategoryId is null ? null : await _db.ProductCategories.Where(c => c.Id == p.CategoryId).Select(c => c.Name).FirstOrDefaultAsync(ct);
        var whNames = await _db.Warehouses.ToDictionaryAsync(w => w.Id, w => w.Name, ct);
        var byWh = (await _db.InventoryMovements.Where(m => m.ProductId == id).GroupBy(m => m.WarehouseId)
                .Select(g => new { g.Key, Qty = g.Sum(m => m.QuantityIn - m.QuantityOut), Value = g.Sum(m => m.QuantityOut > 0 ? -m.TotalCost : m.TotalCost) })
                .ToListAsync(ct))
            .Where(x => x.Qty != 0 || x.Value != 0)
            .Select(x => new { warehouseId = x.Key, warehouse = whNames.GetValueOrDefault(x.Key, "—"), quantity = x.Qty, quantityText = set.Breakdown(x.Qty), value = x.Value })
            .OrderBy(x => x.warehouse).ToList();
        var total = byWh.Sum(x => x.quantity);
        return Ok(new
        {
            id = p.Id, sku = p.Sku, name = p.Name, categoryId = p.CategoryId, category,
            unitOfMeasureId = p.UnitOfMeasureId, unit2Id = p.Unit2Id, unit2Factor = p.Unit2Id is null ? (decimal?)null : p.Unit2Factor,
            unit3Id = p.Unit3Id, unit3Factor = p.Unit3Id is null ? (decimal?)null : p.Unit3Factor, defaultUnitLevel = p.DefaultUnitLevel,
            salePrice = p.SalePrice > 0 ? p.SalePrice : (decimal?)null, salePrice2 = p.SalePrice2 > 0 ? p.SalePrice2 : (decimal?)null,
            salePrice3 = p.SalePrice3 > 0 ? p.SalePrice3 : (decimal?)null,
            trackInventory = p.TrackInventory, trackCost = p.TrackCost, isActive = p.IsActive, reorderLevel = p.ReorderLevel, notes = p.Notes,
            units = set.Levels.Select(l => new { level = l.Level, name = l.Name, factor = l.Factor, salePrice = l.SalePrice }).ToList(),
            unitsChain = set.Chain(), defaultUnit = set.Default.Name,
            quantity = total, quantityText = set.Breakdown(total), value = byWh.Sum(x => x.value),
            reorderText = p.ReorderLevel > 0 ? set.Breakdown(p.ReorderLevel) : null,
            byWarehouse = byWh, canManage = CanManage
        });
    }

    /// <summary>GET /api/mobile/inventory/products/options — categories and units for the product form.</summary>
    [HttpGet("products/options")]
    public async Task<IActionResult> ProductOptions(CancellationToken ct)
    {
        if (!CanView) return Forbidden();
        var categories = await _db.ProductCategories.Where(c => c.IsActive).OrderBy(c => c.Name)
            .Select(c => new MobileOption(c.Id.ToString(), c.Name)).ToListAsync(ct);
        var unitList = await _db.UnitsOfMeasure.Where(u => u.IsActive).OrderBy(u => u.Code)
            .Select(u => new MobileOption(u.Id.ToString(), u.Code + " — " + u.Name)).ToListAsync(ct);
        return Ok(new { categories, units = unitList });
    }

    [HttpPost("products")]
    public Task<IActionResult> CreateProduct(InvProductInput input, CancellationToken ct) => SaveProduct(null, input, ct);

    [HttpPut("products/{id:guid}")]
    public Task<IActionResult> UpdateProduct(Guid id, InvProductInput input, CancellationToken ct) => SaveProduct(id, input, ct);

    private async Task<IActionResult> SaveProduct(Guid? id, InvProductInput m, CancellationToken ct)
    {
        if (!CanManage) return Forbidden("إدارة الأصناف");
        m.Sku = m.Sku.Trim(); m.Name = m.Name.Trim();
        if (await _db.Products.AnyAsync(p => p.Sku == m.Sku && p.Id != id, ct)) return Invalid("يوجد صنف بنفس الكود.");
        // Unit rules — same as the web form (ProductsController.ValidateUnitsAsync).
        if (m.Unit3Id is not null && m.Unit2Id is null) return Invalid("حدّد «الوحدة الأكبر» أولًا.");
        if (m.Unit2Id is not null)
        {
            if (m.UnitOfMeasureId is null) return Invalid("حدّد الوحدة الصغرى أولًا.");
            if (m.Unit2Factor is null || m.Unit2Factor <= 1) return Invalid("أدخل عدد الوحدات الصغرى في الوحدة الأكبر (أكبر من 1).");
        }
        if (m.Unit3Id is not null && (m.Unit3Factor is null || m.Unit3Factor <= 1))
            return Invalid("أدخل عدد «الوحدة الأكبر» في الوحدة الأكبر منها (أكبر من 1).");
        var chosen = new[] { m.UnitOfMeasureId, m.Unit2Id, m.Unit3Id }.Where(x => x is not null).ToList();
        if (chosen.Count != chosen.Distinct().Count()) return Invalid("لا يمكن تكرار نفس الوحدة في أكثر من مستوى.");

        Product? p = null;
        if (id is Guid pid)
        {
            p = await _db.Products.FirstOrDefaultAsync(x => x.Id == pid, ct);
            if (p is null) return Missing();
            if (p.UnitOfMeasureId != m.UnitOfMeasureId && await _db.InventoryMovements.IgnoreQueryFilters().AnyAsync(x => x.ProductId == pid, ct))
                return Invalid("لا يمكن تغيير الوحدة الصغرى لصنف له حركات مخزون — الأرصدة والتكلفة محسوبة بها.");
        }
        if (m.Unit2Id is null) m.Unit3Id = null;
        var u2f = m.Unit2Id is null ? 0m : m.Unit2Factor!.Value;
        var u3f = m.Unit3Id is null ? 0m : m.Unit3Factor!.Value;
        var defLevel = m.DefaultUnitLevel switch { 2 when m.Unit2Id is not null => (byte)2, 3 when m.Unit3Id is not null => (byte)3, _ => (byte)1 };
        var sp1 = m.SalePrice ?? 0m;
        var sp2 = m.Unit2Id is null ? 0m : m.SalePrice2 ?? 0m;
        var sp3 = m.Unit3Id is null ? 0m : m.SalePrice3 ?? 0m;
        if (p is null) { p = new Product(); _db.Products.Add(p); }
        p.Sku = m.Sku; p.Name = m.Name; p.CategoryId = m.CategoryId; p.UnitOfMeasureId = m.UnitOfMeasureId;
        p.Unit2Id = m.Unit2Id; p.Unit2Factor = u2f; p.Unit3Id = m.Unit3Id; p.Unit3Factor = u3f; p.DefaultUnitLevel = defLevel;
        p.SalePrice = sp1; p.SalePrice2 = sp2; p.SalePrice3 = sp3;
        p.TrackInventory = m.TrackInventory; p.TrackCost = m.TrackCost; p.IsActive = m.IsActive; p.ReorderLevel = m.ReorderLevel; p.Notes = m.Notes;
        await _db.SaveChangesAsync(ct);
        return Done(id is null ? $"تمت إضافة الصنف «{p.Name}»." : $"تم حفظ الصنف «{p.Name}».", p.Id);
    }

    [HttpDelete("products/{id:guid}")]
    public async Task<IActionResult> DeleteProduct(Guid id, CancellationToken ct)
    {
        if (!CanManage) return Forbidden("إدارة الأصناف");
        var p = await _db.Products.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Missing();
        if (await _db.InventoryMovements.IgnoreQueryFilters().AnyAsync(m => m.ProductId == id, ct))
            return Invalid("لا يمكن حذف صنف له حركات مخزون — يمكن إيقافه بدلًا من حذفه.");
        if (await _db.PurchaseInvoiceItems.AnyAsync(i => i.ProductId == id, ct) ||
            await _db.SupplierOrderItems.AnyAsync(i => i.ProductId == id, ct) ||
            await _db.ProductSalesInvoiceItems.AnyAsync(i => i.ProductId == id, ct))
            return Invalid("لا يمكن حذف صنف مستخدم في أوامر توريد أو فواتير مشتريات أو مبيعات — يمكن إيقافه بدلًا من حذفه.");
        _db.Products.Remove(p);
        await _db.SaveChangesAsync(ct);
        return Done($"تم حذف الصنف «{p.Name}».");
    }

    // =====================================================================
    // Warehouses (المخازن)
    // =====================================================================

    [HttpGet("warehouses")]
    public async Task<IActionResult> Warehouses(CancellationToken ct)
    {
        if (!CanView) return Forbidden();
        await _engine.EnsureDefaultsAsync(ct);
        var list = await _db.Warehouses.OrderBy(w => w.Code).ToListAsync(ct);
        var values = await _db.InventoryMovements.GroupBy(m => m.WarehouseId)
            .Select(g => new { g.Key, Value = g.Sum(x => x.QuantityOut > 0 ? -x.TotalCost : x.TotalCost), Products = g.Select(x => x.ProductId).Distinct().Count() })
            .ToDictionaryAsync(x => x.Key, ct);
        return Ok(new
        {
            canManage = CanManage,
            items = list.Select(w => new
            {
                id = w.Id, code = w.Code, name = w.Name, isDefault = w.IsDefault, isActive = w.IsActive,
                value = values.TryGetValue(w.Id, out var v) ? v.Value : 0m, products = v?.Products ?? 0
            }).ToList()
        });
    }

    [HttpPost("warehouses")]
    public Task<IActionResult> CreateWarehouse(InvWarehouseInput input, CancellationToken ct) => SaveWarehouse(null, input, ct);

    [HttpPut("warehouses/{id:guid}")]
    public Task<IActionResult> UpdateWarehouse(Guid id, InvWarehouseInput input, CancellationToken ct) => SaveWarehouse(id, input, ct);

    private async Task<IActionResult> SaveWarehouse(Guid? id, InvWarehouseInput m, CancellationToken ct)
    {
        if (!CanManage) return Forbidden("إدارة المخازن");
        m.Code = m.Code.Trim(); m.Name = m.Name.Trim();
        if (await _db.Warehouses.AnyAsync(x => x.Code == m.Code && x.Id != id, ct)) return Invalid("يوجد مخزن بنفس الكود.");
        await _engine.EnsureDefaultsAsync(ct);
        Warehouse? w;
        if (id is Guid wid)
        {
            w = await _db.Warehouses.FirstOrDefaultAsync(x => x.Id == wid, ct);
            if (w is null) return Missing();
        }
        else { w = new Warehouse(); _db.Warehouses.Add(w); }
        w.Code = m.Code; w.Name = m.Name; w.IsDefault = m.IsDefault; w.IsActive = m.IsActive;
        if (m.IsDefault)
            await _db.Warehouses.Where(x => x.Id != w.Id && x.IsDefault).ForEachAsync(x => x.IsDefault = false, ct);
        await _engine.EnsureWarehouseAccountAsync(w, ct);
        await _db.SaveChangesAsync(ct);
        return Done(id is null ? $"تمت إضافة المخزن «{w.Name}»." : $"تم حفظ المخزن «{w.Name}».", w.Id);
    }

    [HttpDelete("warehouses/{id:guid}")]
    public async Task<IActionResult> DeleteWarehouse(Guid id, CancellationToken ct)
    {
        if (!CanManage) return Forbidden("إدارة المخازن");
        var w = await _db.Warehouses.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (w is null) return Missing();
        var hasMovements = await _db.InventoryMovements.IgnoreQueryFilters().AnyAsync(m => m.WarehouseId == id, ct);
        var acc = await _db.Accounts.FirstOrDefaultAsync(a => a.SubKind == InventorySources.WarehouseSubKind && a.SubRefId == id, ct);
        var hasEntries = acc is not null && await _db.JournalLines.IgnoreQueryFilters().AnyAsync(l => l.AccountId == acc.Id, ct);
        if (hasMovements || hasEntries) return Invalid("لا يمكن حذف مخزن له حركات أو قيود محاسبية — يمكن إيقافه بدلًا من حذفه.");
        if (acc is not null) _db.Accounts.Remove(acc);
        _db.Warehouses.Remove(w);
        await _db.SaveChangesAsync(ct);
        return Done($"تم حذف المخزن «{w.Name}».");
    }

    // =====================================================================
    // Documents: receipts / issues / transfers / adjustments / counts
    // =====================================================================

    private static readonly string[] DocKinds = { "receipts", "issues", "transfers", "adjustments", "counts" };
    private static bool Enterable(string kind) => kind is "receipts" or "issues" or "transfers";
    private static string DocTitle(string kind) => kind switch
    {
        "receipts" => "إذن الاستلام", "issues" => "إذن الصرف", "transfers" => "التحويل", "adjustments" => "التسوية", _ => "الجرد"
    };

    private sealed record DocRow(Guid Id, int Number, DateTime Date, InventoryDocStatus Status, string Warehouse, int Lines,
        decimal TotalCost, string? Source, string? Reason);

    /// <summary>GET /api/mobile/inventory/docs/options — warehouses, stock products (with units), suppliers and issue reasons.</summary>
    [HttpGet("docs/options")]
    public async Task<IActionResult> DocOptions(CancellationToken ct)
    {
        if (!CanView) return Forbidden();
        await _engine.EnsureDefaultsAsync(ct);
        var warehouses = await _db.Warehouses.Where(w => w.IsActive).OrderByDescending(w => w.IsDefault).ThenBy(w => w.Name)
            .Select(w => new MobileOption(w.Id.ToString(), w.Name)).ToListAsync(ct);
        var defaultWarehouse = await _db.Warehouses.Where(w => w.IsDefault && w.IsActive).Select(w => (Guid?)w.Id).FirstOrDefaultAsync(ct);
        var picks = (await InvDocUnits.PicksAsync(_db, ct))
            .Select(p => new InvProductPickDto(p.ProductId, p.Text?.Split(" — ")[0] ?? "", p.Text ?? "", p.Units!.DefaultLevel, Units(p.Units!)))
            .ToList();
        var suppliers = await _db.Suppliers.OrderBy(s => s.Name).Select(s => new MobileOption(s.Id.ToString(), s.Name)).ToListAsync(ct);
        return Ok(new
        {
            warehouses, defaultWarehouseId = defaultWarehouse, products = picks, suppliers,
            issueReasons = EntryIssueReasons.Select(r => new MobileOption(((int)r).ToString(), IssueReasonAr(r))).ToList(),
            canDocuments = CanDoc
        });
    }

    /// <summary>GET /api/mobile/inventory/docs/{kind}?from=&amp;to=&amp;status= — kind: receipts | issues | transfers | adjustments | counts.</summary>
    [HttpGet("docs/{kind}")]
    public async Task<IActionResult> Docs(string kind, DateTime? from, DateTime? to, string? status, CancellationToken ct)
    {
        if (!CanView) return Forbidden();
        if (!DocKinds.Contains(kind)) return Missing();
        var whNames = await _db.Warehouses.IgnoreQueryFilters().ToDictionaryAsync(w => w.Id, w => w.Name, ct);
        DateTime? f = from?.Date, t = to?.Date.AddDays(1);
        List<DocRow> rows;
        switch (kind)
        {
            case "receipts":
            {
                var q = _db.GoodsReceipts.AsQueryable();
                if (f is DateTime a) q = q.Where(d => d.Date >= a);
                if (t is DateTime b) q = q.Where(d => d.Date < b);
                var list = await q.Select(d => new { d.Id, d.Number, d.Date, d.Status, d.WarehouseId, Lines = d.Lines.Count, Cost = d.Lines.Sum(l => (decimal?)l.TotalCost) ?? 0m, d.PurchaseInvoiceId, d.SalesReturnId }).ToListAsync(ct);
                var inv = await _db.PurchaseInvoices.IgnoreQueryFilters().Where(i => list.Select(x => x.PurchaseInvoiceId).Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number, ct);
                var ret = await _db.ProductSalesReturns.IgnoreQueryFilters().Where(i => list.Select(x => x.SalesReturnId).Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number, ct);
                rows = list.Select(d => new DocRow(d.Id, d.Number, d.Date, d.Status, whNames.GetValueOrDefault(d.WarehouseId, ""), d.Lines, d.Cost,
                    d.PurchaseInvoiceId is Guid pi ? (inv.TryGetValue(pi, out var n) ? $"PI-{n}" : "فاتورة محذوفة")
                    : d.SalesReturnId is Guid sr ? (ret.TryGetValue(sr, out var n2) ? $"SR-{n2}" : "مرتجع محذوف") : null, null)).ToList();
                break;
            }
            case "issues":
            {
                var q = _db.GoodsIssues.AsQueryable();
                if (f is DateTime a) q = q.Where(d => d.Date >= a);
                if (t is DateTime b) q = q.Where(d => d.Date < b);
                var list = await q.Select(d => new { d.Id, d.Number, d.Date, d.Status, d.WarehouseId, Lines = d.Lines.Count, Cost = d.Lines.Sum(l => (decimal?)l.TotalCost) ?? 0m, d.SalesInvoiceId, d.PurchaseReturnId, d.PurchaseInvoiceId, d.Reason }).ToListAsync(ct);
                var si = await _db.ProductSalesInvoices.IgnoreQueryFilters().Where(i => list.Select(x => x.SalesInvoiceId).Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number, ct);
                var pr = await _db.PurchaseReturns.IgnoreQueryFilters().Where(i => list.Select(x => x.PurchaseReturnId).Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number, ct);
                var pi = await _db.PurchaseInvoices.IgnoreQueryFilters().Where(i => list.Select(x => x.PurchaseInvoiceId).Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number, ct);
                rows = list.Select(d => new DocRow(d.Id, d.Number, d.Date, d.Status, whNames.GetValueOrDefault(d.WarehouseId, ""), d.Lines, d.Cost,
                    d.SalesInvoiceId is Guid s ? (si.TryGetValue(s, out var n) ? $"SI-{n}" : "فاتورة محذوفة")
                    : d.PurchaseReturnId is Guid r ? (pr.TryGetValue(r, out var n2) ? $"PR-{n2}" : "مرتجع محذوف")
                    : d.PurchaseInvoiceId is Guid p ? (pi.TryGetValue(p, out var n3) ? $"PI-{n3}" : "فاتورة محذوفة") : null,
                    IssueReasonAr(d.Reason))).ToList();
                break;
            }
            case "transfers":
            {
                var q = _db.StockTransfers.AsQueryable();
                if (f is DateTime a) q = q.Where(d => d.Date >= a);
                if (t is DateTime b) q = q.Where(d => d.Date < b);
                var list = await q.Select(d => new { d.Id, d.Number, d.Date, d.Status, d.FromWarehouseId, d.ToWarehouseId, Lines = d.Lines.Count }).ToListAsync(ct);
                rows = list.Select(d => new DocRow(d.Id, d.Number, d.Date, d.Status,
                    $"{whNames.GetValueOrDefault(d.FromWarehouseId, "")} ← {whNames.GetValueOrDefault(d.ToWarehouseId, "")}", d.Lines, 0m, null, null)).ToList();
                break;
            }
            case "adjustments":
            {
                var q = _db.InventoryAdjustments.AsQueryable();
                if (f is DateTime a) q = q.Where(d => d.Date >= a);
                if (t is DateTime b) q = q.Where(d => d.Date < b);
                var list = await q.Select(d => new { d.Id, d.Number, d.Date, d.Status, d.WarehouseId, Lines = d.Lines.Count, Cost = d.Lines.Sum(l => (decimal?)l.TotalCost) ?? 0m, d.Reason }).ToListAsync(ct);
                rows = list.Select(d => new DocRow(d.Id, d.Number, d.Date, d.Status, whNames.GetValueOrDefault(d.WarehouseId, ""), d.Lines, d.Cost, null, AdjustmentReasonAr(d.Reason))).ToList();
                break;
            }
            default:
            {
                var q = _db.StockCounts.AsQueryable();
                if (f is DateTime a) q = q.Where(d => d.Date >= a);
                if (t is DateTime b) q = q.Where(d => d.Date < b);
                var list = await q.Select(d => new { d.Id, d.Number, d.Date, d.Status, d.WarehouseId, Lines = d.Lines.Count }).ToListAsync(ct);
                rows = list.Select(d => new DocRow(d.Id, d.Number, d.Date, d.Status, whNames.GetValueOrDefault(d.WarehouseId, ""), d.Lines, 0m, null, null)).ToList();
                break;
            }
        }
        if (!string.IsNullOrWhiteSpace(status)) rows = rows.Where(r => StatusCode(r.Status) == status).ToList();
        return Ok(new
        {
            canDocuments = CanDoc, canCreate = CanDoc && Enterable(kind),
            items = rows.OrderByDescending(r => r.Number).Select(r => new
            {
                id = r.Id, number = r.Number, date = At(r.Date), status = StatusCode(r.Status), statusLabel = StatusAr(r.Status),
                warehouse = r.Warehouse, lines = r.Lines, totalCost = r.TotalCost, source = r.Source, reason = r.Reason
            }).ToList()
        });
    }

    /// <summary>GET /api/mobile/inventory/docs/{kind}/{id} — header, lines (in the unit entered) and what the user may do.</summary>
    [HttpGet("docs/{kind}/{id:guid}")]
    public async Task<IActionResult> Doc(string kind, Guid id, CancellationToken ct)
    {
        if (!CanView) return Forbidden();
        var whNames = await _db.Warehouses.IgnoreQueryFilters().ToDictionaryAsync(w => w.Id, w => w.Name, ct);
        var extra = new List<object>();
        object header; List<object> lines; InventoryDocStatus status; bool fromOther = false; string? notes;
        List<(Guid ProductId, byte UnitLevel, decimal Qty)> raw;
        switch (kind)
        {
            case "receipts":
            {
                var d = await _db.GoodsReceipts.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct);
                if (d is null) return Missing();
                var names = await ProductNamesAsync(d.Lines.Select(l => l.ProductId), ct);
                status = d.Status; notes = d.Notes; fromOther = d.PurchaseInvoiceId is not null || d.SalesReturnId is not null;
                header = new { number = d.Number, date = At(d.Date), warehouseId = d.WarehouseId, warehouse = whNames.GetValueOrDefault(d.WarehouseId, ""), supplierId = d.SupplierId };
                lines = d.Lines.Select(l => (object)new { product = names.GetValueOrDefault(l.ProductId, ""), unit = l.UnitName, quantity = InvDocUnits.Entered(l.Quantity, l.UnitFactor), unitCost = InvDocUnits.EnteredCost(l.UnitCost, l.UnitFactor), totalCost = l.TotalCost }).ToList();
                raw = d.Lines.Select(l => (l.ProductId, l.UnitLevel, InvDocUnits.Entered(l.Quantity, l.UnitFactor))).ToList();
                if (d.SupplierId is Guid sup && await _db.Suppliers.IgnoreQueryFilters().Where(s => s.Id == sup).Select(s => s.Name).FirstOrDefaultAsync(ct) is string sn)
                    extra.Add(new { label = "المورد", value = sn });
                if (d.PurchaseInvoiceId is Guid inv)
                {
                    var n = await _db.PurchaseInvoices.IgnoreQueryFilters().Where(i => i.Id == inv).Select(i => (int?)i.Number).FirstOrDefaultAsync(ct);
                    extra.Add(new { label = "فاتورة المشتريات", value = n.HasValue ? $"PI-{n}" : "فاتورة محذوفة" });
                }
                if (d.SalesReturnId is Guid ret)
                {
                    var n = await _db.ProductSalesReturns.IgnoreQueryFilters().Where(i => i.Id == ret).Select(i => (int?)i.Number).FirstOrDefaultAsync(ct);
                    extra.Add(new { label = "مرتجع المبيعات", value = n.HasValue ? $"SR-{n}" : "مرتجع محذوف" });
                }
                break;
            }
            case "issues":
            {
                var d = await _db.GoodsIssues.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct);
                if (d is null) return Missing();
                var names = await ProductNamesAsync(d.Lines.Select(l => l.ProductId), ct);
                status = d.Status; notes = d.Notes; fromOther = d.SalesInvoiceId is not null || d.PurchaseReturnId is not null || d.PurchaseInvoiceId is not null;
                header = new { number = d.Number, date = At(d.Date), warehouseId = d.WarehouseId, warehouse = whNames.GetValueOrDefault(d.WarehouseId, ""), reason = (int)d.Reason, reasonLabel = IssueReasonAr(d.Reason) };
                lines = d.Lines.Select(l => (object)new { product = names.GetValueOrDefault(l.ProductId, ""), unit = l.UnitName, quantity = InvDocUnits.Entered(l.Quantity, l.UnitFactor), unitCost = InvDocUnits.EnteredCost(l.UnitCost, l.UnitFactor), totalCost = l.TotalCost }).ToList();
                raw = d.Lines.Select(l => (l.ProductId, l.UnitLevel, InvDocUnits.Entered(l.Quantity, l.UnitFactor))).ToList();
                extra.Add(new { label = "سبب الصرف", value = IssueReasonAr(d.Reason) });
                if (d.CustomerId is Guid cust && await _db.Customers.IgnoreQueryFilters().Where(c => c.Id == cust).Select(c => c.FullName).FirstOrDefaultAsync(ct) is string cn)
                    extra.Add(new { label = "العميل", value = cn });
                if (d.SalesInvoiceId is Guid si)
                {
                    var n = await _db.ProductSalesInvoices.IgnoreQueryFilters().Where(i => i.Id == si).Select(i => (int?)i.Number).FirstOrDefaultAsync(ct);
                    extra.Add(new { label = "فاتورة المبيعات", value = n.HasValue ? $"SI-{n}" : "فاتورة محذوفة" });
                }
                if (d.PurchaseReturnId is Guid pr)
                {
                    var n = await _db.PurchaseReturns.IgnoreQueryFilters().Where(i => i.Id == pr).Select(i => (int?)i.Number).FirstOrDefaultAsync(ct);
                    extra.Add(new { label = "مرتجع المشتريات", value = n.HasValue ? $"PR-{n}" : "مرتجع محذوف" });
                }
                if (d.PurchaseInvoiceId is Guid pi)
                {
                    var n = await _db.PurchaseInvoices.IgnoreQueryFilters().Where(i => i.Id == pi).Select(i => (int?)i.Number).FirstOrDefaultAsync(ct);
                    extra.Add(new { label = "فاتورة المشتريات", value = n.HasValue ? $"PI-{n}" : "فاتورة محذوفة" });
                }
                if (d.ProjectId is Guid proj && await _db.Projects.IgnoreQueryFilters().Where(p => p.Id == proj).Select(p => p.Name).FirstOrDefaultAsync(ct) is string pn)
                    extra.Add(new { label = "صُرف للمشروع", value = pn });
                break;
            }
            case "transfers":
            {
                var d = await _db.StockTransfers.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct);
                if (d is null) return Missing();
                var names = await ProductNamesAsync(d.Lines.Select(l => l.ProductId), ct);
                status = d.Status; notes = d.Notes;
                header = new
                {
                    number = d.Number, date = At(d.Date), fromWarehouseId = d.FromWarehouseId, toWarehouseId = d.ToWarehouseId,
                    warehouse = $"{whNames.GetValueOrDefault(d.FromWarehouseId, "")} ← {whNames.GetValueOrDefault(d.ToWarehouseId, "")}"
                };
                lines = d.Lines.Select(l => (object)new { product = names.GetValueOrDefault(l.ProductId, ""), unit = l.UnitName, quantity = InvDocUnits.Entered(l.Quantity, l.UnitFactor) }).ToList();
                raw = d.Lines.Select(l => (l.ProductId, l.UnitLevel, InvDocUnits.Entered(l.Quantity, l.UnitFactor))).ToList();
                extra.Add(new { label = "من مخزن", value = whNames.GetValueOrDefault(d.FromWarehouseId, "") });
                extra.Add(new { label = "إلى مخزن", value = whNames.GetValueOrDefault(d.ToWarehouseId, "") });
                break;
            }
            case "adjustments":
            {
                var d = await _db.InventoryAdjustments.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct);
                if (d is null) return Missing();
                var names = await ProductNamesAsync(d.Lines.Select(l => l.ProductId), ct);
                status = d.Status; notes = d.Notes;
                header = new { number = d.Number, date = At(d.Date), warehouseId = d.WarehouseId, warehouse = whNames.GetValueOrDefault(d.WarehouseId, ""), reason = (int)d.Reason, reasonLabel = AdjustmentReasonAr(d.Reason) };
                lines = d.Lines.Select(l => (object)new { product = names.GetValueOrDefault(l.ProductId, ""), unit = l.UnitName, quantity = InvDocUnits.Entered(l.QuantityDelta, l.UnitFactor), unitCost = InvDocUnits.EnteredCost(l.UnitCost, l.UnitFactor), totalCost = l.TotalCost }).ToList();
                raw = new();
                extra.Add(new { label = "السبب", value = AdjustmentReasonAr(d.Reason) });
                break;
            }
            case "counts":
            {
                var d = await _db.StockCounts.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct);
                if (d is null) return Missing();
                var names = await ProductNamesAsync(d.Lines.Select(l => l.ProductId), ct);
                status = d.Status; notes = d.Notes;
                header = new { number = d.Number, date = At(d.Date), warehouseId = d.WarehouseId, warehouse = whNames.GetValueOrDefault(d.WarehouseId, "") };
                lines = d.Lines.Select(l => (object)new
                {
                    product = names.GetValueOrDefault(l.ProductId, ""), unit = l.UnitName,
                    quantity = InvDocUnits.Entered(l.CountedQty, l.UnitFactor), systemQty = InvDocUnits.Entered(l.SystemQty, l.UnitFactor),
                    difference = InvDocUnits.Entered(l.CountedQty - l.SystemQty, l.UnitFactor)
                }).ToList();
                raw = new();
                break;
            }
            default: return Missing();
        }
        var draft = status == InventoryDocStatus.Draft;
        return Ok(new
        {
            id, kind, title = DocTitle(kind), header, status = StatusCode(status), statusLabel = StatusAr(status), notes, extra, lines,
            editLines = raw.Select(l => new { productId = l.ProductId, unitLevel = l.UnitLevel, quantity = l.Qty }).ToList(),
            autoCreated = fromOther,
            canEdit = CanDoc && draft && !fromOther && Enterable(kind),
            canPost = CanDoc && draft && !fromOther,
            canReverse = CanDoc && status == InventoryDocStatus.Posted && !fromOther,
            canDelete = CanDoc && draft && !fromOther
        });
    }

    [HttpPost("docs/{kind}")]
    public Task<IActionResult> CreateDoc(string kind, InvDocInput input, CancellationToken ct) => SaveDoc(kind, null, input, ct);

    [HttpPut("docs/{kind}/{id:guid}")]
    public Task<IActionResult> UpdateDoc(string kind, Guid id, InvDocInput input, CancellationToken ct) => SaveDoc(kind, id, input, ct);

    /// <summary>Saves a receipt / issue / transfer as a draft — the same rules as the web forms.</summary>
    private async Task<IActionResult> SaveDoc(string kind, Guid? id, InvDocInput m, CancellationToken ct)
    {
        if (!CanDoc) return Forbidden("إنشاء مستندات المخزون");
        if (!Enterable(kind)) return Invalid("يُدخل هذا المستند من الموقع.");
        var lines = m.Lines.Where(l => l.ProductId != Guid.Empty && l.Quantity > 0).ToList();
        if (kind == "transfers")
        {
            if (m.FromWarehouseId is null || m.ToWarehouseId is null) return Invalid("اختر المخزنين.");
            if (m.FromWarehouseId == m.ToWarehouseId) return Invalid("لا يمكن التحويل إلى نفس المخزن.");
        }
        else if (m.WarehouseId is null || m.WarehouseId == Guid.Empty) return Invalid("اختر المخزن.");
        if (lines.Count == 0) return Invalid("أضف سطرًا واحدًا على الأقل بكمية موجبة.");
        if (kind == "issues" && m.Reason is IssueReason r && !EntryIssueReasons.Contains(r)) return Invalid("سبب الصرف غير متاح.");

        var date = DateTime.SpecifyKind(m.Date ?? ClientTime.Now, DateTimeKind.Unspecified);
        var units = await ProductUnits.LoadAsync(_db, lines.Select(l => l.ProductId), ct);
        int number;
        Guid docId;
        try
        {
            switch (kind)
            {
                case "receipts":
                {
                    GoodsReceipt d;
                    if (id is Guid eid)
                    {
                        d = (await _db.GoodsReceipts.FirstOrDefaultAsync(x => x.Id == eid, ct))!;
                        if (d is null) return Missing();
                        if (d.PurchaseInvoiceId is not null || d.SalesReturnId is not null) return Invalid(FromInvoiceMessage);
                        if (d.Status != InventoryDocStatus.Draft) return Invalid("لا يمكن تعديل مستند مُرحَّل.");
                        _db.GoodsReceiptLines.RemoveRange(await _db.GoodsReceiptLines.Where(l => l.GoodsReceiptId == d.Id).ToListAsync(ct));
                        d.UpdatedAt = ClientTime.Now;
                    }
                    else
                    {
                        d = new GoodsReceipt { Number = await _engine.NextNumberAsync(_db.GoodsReceipts.Select(x => x.Number), _db.GoodsReceipts.Local.Select(x => x.Number), date.Year, ct) };
                        _db.GoodsReceipts.Add(d);
                    }
                    d.Date = date; d.WarehouseId = m.WarehouseId!.Value; d.SupplierId = m.SupplierId; d.Notes = m.Notes; d.Status = InventoryDocStatus.Draft;
                    foreach (var l in lines)
                    {
                        var u = InvDocUnits.Resolve(units, l.ProductId, l.UnitLevel);
                        _db.GoodsReceiptLines.Add(new GoodsReceiptLine { GoodsReceiptId = d.Id, ProductId = l.ProductId, Quantity = l.Quantity * u.Factor, UnitLevel = u.Level, UnitFactor = u.Factor, UnitName = u.Name });
                    }
                    await _db.SaveChangesAsync(ct);
                    number = d.Number; docId = d.Id;
                    break;
                }
                case "issues":
                {
                    GoodsIssue d;
                    if (id is Guid eid)
                    {
                        d = (await _db.GoodsIssues.FirstOrDefaultAsync(x => x.Id == eid, ct))!;
                        if (d is null) return Missing();
                        if (d.SalesInvoiceId is not null || d.PurchaseReturnId is not null || d.PurchaseInvoiceId is not null) return Invalid(FromInvoiceMessage);
                        if (d.Status != InventoryDocStatus.Draft) return Invalid("لا يمكن تعديل مستند مُرحَّل.");
                        _db.GoodsIssueLines.RemoveRange(await _db.GoodsIssueLines.Where(l => l.GoodsIssueId == d.Id).ToListAsync(ct));
                        d.UpdatedAt = ClientTime.Now;
                    }
                    else
                    {
                        d = new GoodsIssue { Number = await _engine.NextNumberAsync(_db.GoodsIssues.Select(x => x.Number), _db.GoodsIssues.Local.Select(x => x.Number), date.Year, ct) };
                        _db.GoodsIssues.Add(d);
                    }
                    d.Date = date; d.WarehouseId = m.WarehouseId!.Value; d.Reason = m.Reason ?? IssueReason.Sale; d.Notes = m.Notes; d.Status = InventoryDocStatus.Draft;
                    foreach (var l in lines)
                    {
                        var u = InvDocUnits.Resolve(units, l.ProductId, l.UnitLevel);
                        _db.GoodsIssueLines.Add(new GoodsIssueLine { GoodsIssueId = d.Id, ProductId = l.ProductId, Quantity = l.Quantity * u.Factor, UnitLevel = u.Level, UnitFactor = u.Factor, UnitName = u.Name });
                    }
                    await _db.SaveChangesAsync(ct);
                    number = d.Number; docId = d.Id;
                    break;
                }
                default:
                {
                    StockTransfer d;
                    if (id is Guid eid)
                    {
                        d = (await _db.StockTransfers.FirstOrDefaultAsync(x => x.Id == eid, ct))!;
                        if (d is null) return Missing();
                        if (d.Status != InventoryDocStatus.Draft) return Invalid("لا يمكن تعديل مستند مُرحَّل.");
                        _db.StockTransferLines.RemoveRange(await _db.StockTransferLines.Where(l => l.StockTransferId == d.Id).ToListAsync(ct));
                        d.UpdatedAt = ClientTime.Now;
                    }
                    else
                    {
                        d = new StockTransfer { Number = await _engine.NextNumberAsync(_db.StockTransfers.Select(x => x.Number), _db.StockTransfers.Local.Select(x => x.Number), date.Year, ct) };
                        _db.StockTransfers.Add(d);
                    }
                    d.Date = date; d.FromWarehouseId = m.FromWarehouseId!.Value; d.ToWarehouseId = m.ToWarehouseId!.Value; d.Notes = m.Notes; d.Status = InventoryDocStatus.Draft;
                    foreach (var l in lines)
                    {
                        var u = InvDocUnits.Resolve(units, l.ProductId, l.UnitLevel);
                        _db.StockTransferLines.Add(new StockTransferLine { StockTransferId = d.Id, ProductId = l.ProductId, Quantity = l.Quantity * u.Factor, UnitLevel = u.Level, UnitFactor = u.Factor, UnitName = u.Name });
                    }
                    await _db.SaveChangesAsync(ct);
                    number = d.Number; docId = d.Id;
                    break;
                }
            }
        }
        catch (DbUpdateException) { return Invalid("تعذّر الحفظ — قد يكون رقم المستند مستخدمًا بالفعل. أعد المحاولة."); }
        return Done($"تم حفظ {DocTitle(kind)} {number} كمسودة.", docId);
    }

    private const string FromInvoiceMessage = "هذا المستند مُنشأ تلقائيًا من فاتورة أو مرتجع — عدّل المستند الأصلي أو احذفه بدلًا منه.";

    /// <summary>POST /api/mobile/inventory/docs/{kind}/{id}/post — posts a draft (moves the stock and the ledger).</summary>
    [HttpPost("docs/{kind}/{id:guid}/post")]
    public async Task<IActionResult> PostDoc(string kind, Guid id, CancellationToken ct)
    {
        if (!CanDoc) return Forbidden("ترحيل مستندات المخزون");
        await _engine.EnsureDefaultsAsync(ct);
        try
        {
            int number;
            switch (kind)
            {
                case "receipts":
                {
                    var d = await _db.GoodsReceipts.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct);
                    if (d is null) return Missing();
                    if (d.PurchaseInvoiceId is not null || d.SalesReturnId is not null) return Invalid(FromInvoiceMessage);
                    if (d.Status != InventoryDocStatus.Draft) return Invalid("المستند مُرحَّل بالفعل.");
                    var noCost = new List<Guid>();
                    foreach (var l in d.Lines)
                    {
                        var unitCost = await _engine.CurrentUnitCostAsync(l.ProductId, d.WarehouseId, ct);
                        if (unitCost <= 0) { noCost.Add(l.ProductId); continue; }
                        l.UnitCost = Math.Round(unitCost, 6);
                        l.TotalCost = Math.Round(l.Quantity * unitCost, 2);
                    }
                    if (noCost.Count > 0)
                    {
                        var names = await ProductNamesAsync(noCost, ct);
                        return Invalid($"لا توجد تكلفة معروفة للأصناف: {string.Join("، ", noCost.Select(x => names.GetValueOrDefault(x, "—")))} — سجّل واردها بفاتورة مشتريات أو حدّد تكلفتها من «تحديث تكلفة الأصناف» أولًا.");
                    }
                    await _engine.PostReceiptAsync(d, ct); number = d.Number;
                    break;
                }
                case "issues":
                {
                    var d = await _db.GoodsIssues.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct);
                    if (d is null) return Missing();
                    if (d.SalesInvoiceId is not null || d.PurchaseReturnId is not null || d.PurchaseInvoiceId is not null) return Invalid(FromInvoiceMessage);
                    if (d.Status != InventoryDocStatus.Draft) return Invalid("المستند مُرحَّل بالفعل.");
                    await _engine.PostIssueAsync(d, ct); number = d.Number;
                    break;
                }
                case "transfers":
                {
                    var d = await _db.StockTransfers.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct);
                    if (d is null) return Missing();
                    if (d.Status != InventoryDocStatus.Draft) return Invalid("المستند مُرحَّل بالفعل.");
                    await _engine.PostTransferAsync(d, ct); number = d.Number;
                    break;
                }
                case "adjustments":
                {
                    var d = await _db.InventoryAdjustments.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct);
                    if (d is null) return Missing();
                    if (d.Status != InventoryDocStatus.Draft) return Invalid("المستند مُرحَّل بالفعل.");
                    if (d.Reason == AdjustmentReason.Opening)
                        return Invalid("الرصيد الافتتاحي يُدخل من صفحة «الرصيد الافتتاحي للأصناف» (رصيد واحد لكل صنف في كل مخزن) — احذف هذه المسودة.");
                    await _engine.PostAdjustmentAsync(d, ct); number = d.Number;
                    break;
                }
                case "counts":
                {
                    var d = await _db.StockCounts.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct);
                    if (d is null) return Missing();
                    if (d.Status != InventoryDocStatus.Draft) return Invalid("المستند مُرحَّل بالفعل.");
                    await _engine.PostStockCountAsync(d, ct); number = d.Number;
                    break;
                }
                default: return Missing();
            }
            await _db.SaveChangesAsync(ct);
            return Done($"تم ترحيل {DocTitle(kind)} {number}.", id);
        }
        catch (InvalidOperationException ex) { return Invalid(ex.Message); }
        catch (DbUpdateConcurrencyException) { return Invalid("تم تعديل المستند من جلسة أخرى — أعد التحميل وحاول مجددًا."); }
    }

    /// <summary>POST /api/mobile/inventory/docs/{kind}/{id}/reverse — reverses a posted document.</summary>
    [HttpPost("docs/{kind}/{id:guid}/reverse")]
    public async Task<IActionResult> ReverseDoc(string kind, Guid id, CancellationToken ct)
    {
        if (!CanDoc) return Forbidden("عكس مستندات المخزون");
        try
        {
            string source; int number;
            switch (kind)
            {
                case "receipts":
                {
                    var d = await _db.GoodsReceipts.FirstOrDefaultAsync(x => x.Id == id, ct);
                    if (d is null) return Missing();
                    if (d.PurchaseInvoiceId is not null || d.SalesReturnId is not null) return Invalid(FromInvoiceMessage);
                    if (d.Status != InventoryDocStatus.Posted) return Invalid("لا يمكن عكس مستند غير مُرحَّل.");
                    source = InventorySources.GoodsReceipt; number = d.Number;
                    await _engine.ReverseAsync(source, d.Id, ct); d.Status = InventoryDocStatus.Reversed;
                    break;
                }
                case "issues":
                {
                    var d = await _db.GoodsIssues.FirstOrDefaultAsync(x => x.Id == id, ct);
                    if (d is null) return Missing();
                    if (d.SalesInvoiceId is not null || d.PurchaseReturnId is not null || d.PurchaseInvoiceId is not null) return Invalid(FromInvoiceMessage);
                    if (d.Status != InventoryDocStatus.Posted) return Invalid("لا يمكن عكس مستند غير مُرحَّل.");
                    source = InventorySources.GoodsIssue; number = d.Number;
                    await _engine.ReverseAsync(source, d.Id, ct); d.Status = InventoryDocStatus.Reversed;
                    break;
                }
                case "transfers":
                {
                    var d = await _db.StockTransfers.FirstOrDefaultAsync(x => x.Id == id, ct);
                    if (d is null) return Missing();
                    if (d.Status != InventoryDocStatus.Posted) return Invalid("لا يمكن عكس مستند غير مُرحَّل.");
                    source = InventorySources.StockTransfer; number = d.Number;
                    await _engine.ReverseAsync(source, d.Id, ct); d.Status = InventoryDocStatus.Reversed;
                    break;
                }
                case "adjustments":
                {
                    var d = await _db.InventoryAdjustments.FirstOrDefaultAsync(x => x.Id == id, ct);
                    if (d is null) return Missing();
                    if (d.Status != InventoryDocStatus.Posted) return Invalid("لا يمكن عكس مستند غير مُرحَّل.");
                    source = InventorySources.InventoryAdjustment; number = d.Number;
                    await _engine.ReverseAsync(source, d.Id, ct); d.Status = InventoryDocStatus.Reversed;
                    break;
                }
                case "counts":
                {
                    var d = await _db.StockCounts.FirstOrDefaultAsync(x => x.Id == id, ct);
                    if (d is null) return Missing();
                    if (d.Status != InventoryDocStatus.Posted) return Invalid("لا يمكن عكس مستند غير مُرحَّل.");
                    source = InventorySources.StockCount; number = d.Number;
                    await _engine.ReverseAsync(source, d.Id, ct); d.Status = InventoryDocStatus.Reversed;
                    break;
                }
                default: return Missing();
            }
            await _db.SaveChangesAsync(ct);
            return Done($"تم عكس {DocTitle(kind)} {number}.", id);
        }
        catch (InvalidOperationException ex) { return Invalid(ex.Message); }
        catch (DbUpdateConcurrencyException) { return Invalid("تم تعديل المستند من جلسة أخرى — أعد التحميل وحاول مجددًا."); }
    }

    /// <summary>DELETE /api/mobile/inventory/docs/{kind}/{id} — deletes a draft.</summary>
    [HttpDelete("docs/{kind}/{id:guid}")]
    public async Task<IActionResult> DeleteDoc(string kind, Guid id, CancellationToken ct)
    {
        if (!CanDoc) return Forbidden("حذف مستندات المخزون");
        int number;
        switch (kind)
        {
            case "receipts":
            {
                var d = await _db.GoodsReceipts.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct);
                if (d is null) return Missing();
                if (d.PurchaseInvoiceId is not null || d.SalesReturnId is not null) return Invalid(FromInvoiceMessage);
                if (d.Status != InventoryDocStatus.Draft) return Invalid("لا يمكن حذف مستند مُرحَّل — استخدم العكس.");
                _db.GoodsReceiptLines.RemoveRange(d.Lines); _db.GoodsReceipts.Remove(d); number = d.Number;
                break;
            }
            case "issues":
            {
                var d = await _db.GoodsIssues.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct);
                if (d is null) return Missing();
                if (d.SalesInvoiceId is not null || d.PurchaseReturnId is not null || d.PurchaseInvoiceId is not null) return Invalid(FromInvoiceMessage);
                if (d.Status != InventoryDocStatus.Draft) return Invalid("لا يمكن حذف مستند مُرحَّل — استخدم العكس.");
                _db.GoodsIssueLines.RemoveRange(d.Lines); _db.GoodsIssues.Remove(d); number = d.Number;
                break;
            }
            case "transfers":
            {
                var d = await _db.StockTransfers.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct);
                if (d is null) return Missing();
                if (d.Status != InventoryDocStatus.Draft) return Invalid("لا يمكن حذف مستند مُرحَّل — استخدم العكس.");
                _db.StockTransferLines.RemoveRange(d.Lines); _db.StockTransfers.Remove(d); number = d.Number;
                break;
            }
            case "adjustments":
            {
                var d = await _db.InventoryAdjustments.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct);
                if (d is null) return Missing();
                if (d.Status != InventoryDocStatus.Draft) return Invalid("لا يمكن حذف مستند مُرحَّل — استخدم العكس.");
                _db.InventoryAdjustmentLines.RemoveRange(d.Lines); _db.InventoryAdjustments.Remove(d); number = d.Number;
                break;
            }
            case "counts":
            {
                var d = await _db.StockCounts.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct);
                if (d is null) return Missing();
                if (d.Status != InventoryDocStatus.Draft) return Invalid("لا يمكن حذف مستند مُرحَّل — استخدم العكس.");
                _db.StockCountLines.RemoveRange(d.Lines); _db.StockCounts.Remove(d); number = d.Number;
                break;
            }
            default: return Missing();
        }
        await _db.SaveChangesAsync(ct);
        return Done($"تم حذف مسودة {DocTitle(kind)} {number}.");
    }

    // =====================================================================
    // Reports (تقارير المخزون) — Inventory.Reports
    // =====================================================================

    [HttpGet("reports/options")]
    public async Task<IActionResult> ReportOptions(CancellationToken ct)
    {
        if (!Has(PermissionNames.InventoryReports)) return Forbidden("عرض تقارير المخزون");
        var products = await _db.Products.OrderBy(p => p.Sku).Select(p => new MobileOption(p.Id.ToString(), p.Sku + " — " + p.Name)).ToListAsync(ct);
        var warehouses = await _db.Warehouses.OrderBy(w => w.Name).Select(w => new MobileOption(w.Id.ToString(), w.Name)).ToListAsync(ct);
        return Ok(new { products, warehouses });
    }

    /// <summary>GET reports/balance?asOf=&amp;byProduct= — أرصدة المخزون (per product × warehouse) or تقييم المخزون (byProduct).</summary>
    [HttpGet("reports/balance")]
    public async Task<IActionResult> Balance(DateTime? asOf, bool byProduct, CancellationToken ct)
    {
        if (!Has(PermissionNames.InventoryReports)) return Forbidden("عرض تقارير المخزون");
        var cutoff = (asOf ?? ClientTime.Today).Date;
        var moves = await _db.InventoryMovements.Where(m => m.Date < cutoff.AddDays(1))
            .GroupBy(m => new { m.ProductId, m.WarehouseId })
            .Select(g => new { g.Key.ProductId, g.Key.WarehouseId, Qty = g.Sum(x => x.QuantityIn - x.QuantityOut), Value = g.Sum(x => x.QuantityOut > 0 ? -x.TotalCost : x.TotalCost) })
            .ToListAsync(ct);
        var products = await _db.Products.Select(p => new { p.Id, p.Sku, p.Name }).ToDictionaryAsync(p => p.Id, ct);
        var warehouses = await _db.Warehouses.Select(w => new { w.Id, w.Name }).ToDictionaryAsync(w => w.Id, ct);
        var units = await ProductUnits.LoadAsync(_db, null, ct);
        var groups = byProduct
            ? moves.GroupBy(m => (m.ProductId, (Guid?)null)).Select(g => (g.Key.ProductId, Wh: (Guid?)null, Qty: g.Sum(x => x.Qty), Value: g.Sum(x => x.Value)))
            : moves.Select(m => (m.ProductId, Wh: (Guid?)m.WarehouseId, m.Qty, m.Value));
        var rows = groups.Where(r => r.Qty != 0 || r.Value != 0).Select(r =>
        {
            products.TryGetValue(r.ProductId, out var p);
            var u = units.Of(r.ProductId);
            return new
            {
                sku = p?.Sku ?? "", product = p?.Name ?? "",
                warehouse = r.Wh is Guid w ? (warehouses.TryGetValue(w, out var wn) ? wn.Name : "") : "— الكل —",
                quantity = r.Qty, unit = u.Base.Name, breakdown = u.Breakdown(r.Qty), value = r.Value,
                avgCost = r.Qty != 0 ? Math.Round(r.Value / r.Qty, 4) : 0m
            };
        }).OrderBy(r => r.sku).ThenBy(r => r.warehouse).ToList();
        return Ok(new { asOf = At(cutoff), totalValue = rows.Sum(r => r.value), rows });
    }

    /// <summary>GET reports/movements?productId=&amp;warehouseId=&amp;from=&amp;to=&amp;card= — حركة المخزون, or بطاقة الصنف (card: needs a product and a warehouse).</summary>
    [HttpGet("reports/movements")]
    public async Task<IActionResult> Movements(Guid? productId, Guid? warehouseId, DateTime? from, DateTime? to, bool card, CancellationToken ct)
    {
        if (!Has(PermissionNames.InventoryReports)) return Forbidden("عرض تقارير المخزون");
        if (card && (productId is null || warehouseId is null)) return Ok(new { rows = Array.Empty<object>(), totalIn = 0m, totalOut = 0m, needsSelection = true });
        var q = _db.InventoryMovements.AsQueryable();
        if (productId is Guid pid) q = q.Where(m => m.ProductId == pid);
        if (warehouseId is Guid wid) q = q.Where(m => m.WarehouseId == wid);
        if (from is DateTime f) q = q.Where(m => m.Date >= f.Date);
        if (to is DateTime t) q = q.Where(m => m.Date < t.Date.AddDays(1));
        var list = await q.OrderBy(m => m.Date).ThenBy(m => m.Id)
            .Select(m => new { m.Date, m.MovementType, m.ReferenceType, m.ReferenceNumber, m.IsReversal, m.ProductId, m.WarehouseId, m.QuantityIn, m.QuantityOut })
            .Take(2000).ToListAsync(ct);
        var products = await _db.Products.Select(p => new { p.Id, p.Sku, p.Name }).ToDictionaryAsync(p => p.Id, ct);
        var warehouses = await _db.Warehouses.Select(w => new { w.Id, w.Name }).ToDictionaryAsync(w => w.Id, ct);
        var units = await ProductUnits.LoadAsync(_db, list.Select(m => m.ProductId), ct);
        decimal running = 0m, opening = 0m;
        if (card && from is DateTime f2)
            running = opening = await _db.InventoryMovements.Where(m => m.ProductId == productId && m.WarehouseId == warehouseId && m.Date < f2.Date)
                .SumAsync(m => (decimal?)(m.QuantityIn - m.QuantityOut), ct) ?? 0m;
        var rows = new List<object>();
        foreach (var m in list)
        {
            products.TryGetValue(m.ProductId, out var p); warehouses.TryGetValue(m.WarehouseId, out var w);
            running += m.QuantityIn - m.QuantityOut;
            rows.Add(new
            {
                date = At(m.Date), type = MovementTypeAr(m.MovementType) + (m.IsReversal ? " (عكس)" : ""),
                reference = $"{RefTypeAr(m.ReferenceType)} {m.ReferenceNumber}".Trim(),
                product = p != null ? p.Sku + " — " + p.Name : "", warehouse = w?.Name ?? "",
                @in = m.QuantityIn, @out = m.QuantityOut, unit = units.Of(m.ProductId).Base.Name,
                balance = card ? running : (decimal?)null, balanceText = card ? units.Of(m.ProductId).Breakdown(running) : null
            });
        }
        return Ok(new
        {
            rows, totalIn = list.Sum(m => m.QuantityIn), totalOut = list.Sum(m => m.QuantityOut),
            opening = card ? opening : (decimal?)null, closing = card ? running : (decimal?)null, needsSelection = false
        });
    }

    /// <summary>GET reports/reconciliation?asOf= — مطابقة الأستاذ: the stock subledger value against the inventory GL account.</summary>
    [HttpGet("reports/reconciliation")]
    public async Task<IActionResult> Reconciliation(DateTime? asOf, CancellationToken ct)
    {
        if (!Has(PermissionNames.InventoryReports)) return Forbidden("عرض تقارير المخزون");
        await _engine.EnsureDefaultsAsync(ct);
        var cutoff = (asOf ?? ClientTime.Today).Date;
        var profile = await _db.InventoryPostingProfiles.FirstAsync(ct);
        var subledger = await _db.InventoryMovements.Where(m => m.Date < cutoff.AddDays(1))
            .SumAsync(m => (decimal?)(m.QuantityOut > 0 ? -m.TotalCost : m.TotalCost), ct) ?? 0m;
        var acc = await _db.Accounts.FirstOrDefaultAsync(a => a.Code == profile.InventoryCode, ct);
        decimal gl = 0m;
        if (acc is not null)
        {
            var all = await _db.Accounts.Select(a => new { a.Id, a.ParentId }).ToListAsync(ct);
            var byParent = all.ToLookup(a => a.ParentId);
            var ids = new HashSet<Guid>();
            void Collect(Guid id) { if (ids.Add(id)) foreach (var c in byParent[id]) Collect(c.Id); }
            Collect(acc.Id);
            var cutoffEnd = ClientTime.DayRange(null, cutoff).To!.Value;
            gl = await (from l in _db.JournalLines
                        join e in _db.JournalEntries on l.JournalEntryId equals e.Id
                        where ids.Contains(l.AccountId) && e.Date < cutoffEnd
                        select (decimal?)(l.Debit - l.Credit)).SumAsync(ct) ?? 0m;
        }
        subledger = Math.Round(subledger, 2); gl = Math.Round(gl, 2);
        return Ok(new
        {
            asOf = At(cutoff), accountCode = profile.InventoryCode, accountName = acc?.Name ?? "",
            subledgerValue = subledger, glValue = gl, difference = subledger - gl
        });
    }

    // =====================================================================
    // Opening stock / cost updates / settings (read-only on mobile)
    // =====================================================================

    /// <summary>GET opening-stock?warehouseId= — الرصيد الافتتاحي للأصناف of a warehouse (entered on the web).</summary>
    [HttpGet("opening-stock")]
    public async Task<IActionResult> OpeningStock(Guid? warehouseId, CancellationToken ct)
    {
        if (!Has(PermissionNames.InventoryOpeningStock)) return Forbidden("عرض الرصيد الافتتاحي للأصناف");
        var warehouses = await _db.Warehouses.Where(w => w.IsActive).OrderByDescending(w => w.IsDefault).ThenBy(w => w.Name)
            .Select(w => new MobileOption(w.Id.ToString(), w.Name)).ToListAsync(ct);
        var wh = warehouseId is Guid id && warehouses.Any(w => Guid.Parse(w.Value) == id) ? id
            : warehouses.Select(w => Guid.Parse(w.Value)).FirstOrDefault();
        var rows = await _db.ProductOpeningStocks.Where(o => o.WarehouseId == wh).ToListAsync(ct);
        var names = await ProductNamesAsync(rows.Select(r => r.ProductId), ct);
        return Ok(new
        {
            warehouseId = wh == Guid.Empty ? (Guid?)null : wh, warehouses,
            totalCost = rows.Sum(r => r.TotalCost),
            rows = rows.OrderBy(r => names.GetValueOrDefault(r.ProductId, "")).Select(r => new
            {
                product = names.GetValueOrDefault(r.ProductId, ""), date = At(r.Date), unit = r.UnitName,
                quantity = InvDocUnits.Entered(r.Quantity, r.UnitFactor), unitCost = InvDocUnits.EnteredCost(r.UnitCost, r.UnitFactor), totalCost = r.TotalCost
            }).ToList()
        });
    }

    /// <summary>GET cost-updates — each stock product's current average cost, and the last cost-update documents.</summary>
    [HttpGet("cost-updates")]
    public async Task<IActionResult> CostUpdates(CancellationToken ct)
    {
        if (!Has(PermissionNames.InventoryUpdateCost)) return Forbidden("تحديث تكلفة الأصناف");
        var products = await _db.Products.Where(p => p.IsActive && p.TrackInventory).OrderBy(p => p.Sku).ToListAsync(ct);
        var ids = products.Select(p => p.Id).ToList();
        var units = await ProductUnits.LoadAsync(_db, ids, ct);
        var stock = (await _db.InventoryMovements.Where(m => ids.Contains(m.ProductId)).GroupBy(m => m.ProductId)
                .Select(g => new { g.Key, Qty = g.Sum(m => m.QuantityIn - m.QuantityOut), Value = g.Sum(m => m.QuantityOut > 0 ? -m.TotalCost : m.TotalCost) })
                .ToListAsync(ct)).ToDictionary(x => x.Key, x => (x.Qty, x.Value));
        var lastCost = (await _db.InventoryMovements
                .Where(m => ids.Contains(m.ProductId) && m.UnitCost > 0 && !m.IsReversal
                            && (m.QuantityIn > 0 || m.MovementType == InventoryMovementType.Revaluation))
                .Select(m => new { m.ProductId, m.UnitCost, m.Date, m.CreatedAt }).ToListAsync(ct))
            .GroupBy(m => m.ProductId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(m => m.Date).ThenByDescending(m => m.CreatedAt).First().UnitCost);
        var rows = products.Select(p =>
        {
            var (qty, value) = stock.GetValueOrDefault(p.Id);
            var baseCost = qty > 0 && value > 0 ? value / qty : lastCost.GetValueOrDefault(p.Id);
            var unit = units.Of(p.Id).Default;
            return new
            {
                productId = p.Id, product = p.Sku + " — " + p.Name, unit = unit.Name,
                quantity = unit.Factor > 0 ? qty / unit.Factor : qty, currentCost = Math.Round(baseCost * unit.Factor, 4)
            };
        }).ToList();
        var history = await _db.CostRevaluations.OrderByDescending(d => d.Number).Take(20)
            .Select(d => new { d.Id, d.Number, d.Date, d.CreatedBy, d.Notes, Lines = d.Lines.Count, Change = d.Lines.Sum(l => (decimal?)l.ValueChange) ?? 0m })
            .ToListAsync(ct);
        return Ok(new
        {
            rows,
            history = history.Select(h => new { id = h.Id, number = h.Number, date = At(h.Date), by = h.CreatedBy, notes = h.Notes, lines = h.Lines, valueChange = h.Change }).ToList()
        });
    }

    /// <summary>GET settings — the posting accounts, product categories and units of measure (edited on the web).</summary>
    [HttpGet("settings")]
    public async Task<IActionResult> Settings(CancellationToken ct)
    {
        if (!CanManage) return Forbidden("عرض إعدادات المخزون");
        await _engine.EnsureDefaultsAsync(ct);
        var p = await _db.InventoryPostingProfiles.FirstAsync(ct);
        var codes = new[] { p.InventoryCode, p.CogsCode, p.PurchaseGrniCode, p.AdjustmentGainCode, p.AdjustmentLossCode, p.ConsumptionExpenseCode };
        var accNames = await _db.Accounts.Where(a => codes.Contains(a.Code)).ToDictionaryAsync(a => a.Code, a => a.Name, ct);
        object Acc(string label, string code) => new { label, code, name = accNames.GetValueOrDefault(code, "—") };
        var categories = await _db.ProductCategories.OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new { name = c.Name, isActive = c.IsActive, products = _db.Products.Count(x => x.CategoryId == c.Id) }).ToListAsync(ct);
        var unitList = await _db.UnitsOfMeasure.OrderBy(u => u.Code).Select(u => new { code = u.Code, name = u.Name, isActive = u.IsActive }).ToListAsync(ct);
        return Ok(new
        {
            costingMethod = "المتوسط المرجّح",
            accounts = new[]
            {
                Acc("حساب المخزون", p.InventoryCode), Acc("تكلفة البضاعة المباعة", p.CogsCode), Acc("بضاعة واردة لم تُفوتر", p.PurchaseGrniCode),
                Acc("أرباح تسوية المخزون", p.AdjustmentGainCode), Acc("خسائر تسوية المخزون", p.AdjustmentLossCode), Acc("مصروف الاستهلاك الداخلي", p.ConsumptionExpenseCode)
            },
            categories, units = unitList
        });
    }
}

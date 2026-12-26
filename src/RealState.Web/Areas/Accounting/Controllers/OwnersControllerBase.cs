using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Accounting;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;
using RealState.Web.Areas.Accounting.Models;

namespace RealState.Web.Areas.Accounting.Controllers;

/// <summary>What the pages of the owners / investments module share: rendering (screen, print, Excel), numbering, party
/// lists, the money form's checks and the cancel form.</summary>
[Area("Accounting")]
public abstract class OwnersControllerBase : Controller
{
    protected readonly IApplicationDbContext Db;
    protected readonly IOwnerAccounting Own;
    protected readonly ISafeBalanceGuard Guard;
    protected readonly ICurrentUserService Me;

    protected OwnersControllerBase(IApplicationDbContext db, IOwnerAccounting own, ISafeBalanceGuard guard, ICurrentUserService me)
    {
        Db = db; Own = own; Guard = guard; Me = me;
    }

    protected bool Can(string permission) => User.Can(permission);
    protected static string N(decimal v) => v.ToString("N2", AppCulture.Ar);
    protected static string Pct(decimal v) => v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) + "%";
    protected static string? F(DateTime? d) => d?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    protected static OwnBadge State(OwnerDocStatus s) => s == OwnerDocStatus.Posted ? new("مُرحَّلة", "state-on") : new("ملغاة", "state-off");
    protected static OwnBadge Active(bool active) => active ? new("نشط", "state-on") : new("موقوف", "state-off");

    // ---------- Rendering ----------
    /// <summary>The page on screen, or its print / Excel (?export=print|excel) — always from the same rows.</summary>
    protected IActionResult Show(OwnPage page, string? export)
    {
        if (export == "print")
        {
            ViewBag.TenantId = Me.TenantId;
            return View("~/Areas/Accounting/Views/Shared/OwnPrint.cshtml", page);
        }
        var key = Request.Query["section"].ToString();
        if (export == "excel" && page.Sections.FirstOrDefault(s => s.Table is not null && (key.Length == 0 || s.Key == key)) is { Table: { } t } section)
            return Common.Xlsx.File($"{page.Title} — {section.Title} {ClientTime.Now:yyyy-MM-dd}.xlsx", section.Title, t.Headers,
                t.Rows.Select(r => (IReadOnlyList<object?>)r.Cells.Select(Plain).ToArray()), t.Totals?.Select(Plain).ToArray());
        return View("~/Areas/Accounting/Views/Shared/OwnPage.cshtml", page);
    }

    private static object? Plain(object? cell) => cell switch
    {
        OwnBadge b => b.Text,
        OwnLink l => l.Text,
        DateTime d => AppCulture.When(d),
        _ => cell
    };

    protected static OwnAction Modal(string text, string? url, string title, bool primary = false, bool danger = false, bool xl = false)
        => new(text, url!, OwnActionKind.Modal, title, primary, danger, Xl: xl);
    protected static OwnAction Post(string text, string? url, string confirm, bool danger = false) => new(text, url!, OwnActionKind.Post, System.Net.WebUtility.HtmlEncode(confirm), Danger: danger);
    protected static OwnAction Link(string text, string? url, bool newTab = false) => new(text, url!, NewTab: newTab);

    protected IActionResult Done(string message) { TempData["StatusMessage"] = message; return Json(new { ok = true }); }
    protected IActionResult Fail(string message) => Json(new { ok = false, error = message });
    /// <summary>A refused non-modal post: nothing changed, so nothing is logged.</summary>
    protected IActionResult Refuse(string message, string action = "Index", object? route = null)
    {
        TempData["ErrorMessage"] = message;
        HttpContext.Items[Filters.ActivityLogFilter.SkipItem] = true;
        return RedirectToAction(action, route);
    }

    /// <summary>Saves; a clash with another user's save (same number, same line paid twice) comes back as a plain message.</summary>
    protected async Task<IActionResult?> SaveAsync(CancellationToken ct)
    {
        try { await Db.SaveChangesAsync(ct); return null; }
        catch (DbUpdateException) { return Fail("تعذّر الحفظ لأن بيانات تغيّرت في نفس اللحظة. أغلق النموذج وأعد المحاولة."); }
    }

    // ---------- Numbers ----------
    /// <summary>Next {year}{4-digit seq}; <paramref name="numbers"/> includes cancelled documents.</summary>
    protected static async Task<int> NextAsync(IQueryable<int> numbers, int year, CancellationToken ct)
    {
        var yearBase = year * 10000;
        return (await numbers.Where(n => n >= yearBase && n < yearBase + 10000).MaxAsync(n => (int?)n, ct) ?? yearBase) + 1;
    }

    // ---------- Lists ----------
    protected async Task<List<SelectListItem>> OwnerOptionsAsync(CancellationToken ct, bool activeOnly = false) =>
        await Db.CompanyOwners.Where(o => !activeOnly || o.IsActive).OrderBy(o => o.Name).Select(o => new SelectListItem(o.Name, o.Id.ToString())).ToListAsync(ct);

    protected async Task<List<SelectListItem>> ProjectOptionsAsync(CancellationToken ct) =>
        await Db.Projects.OrderBy(p => p.Name).Select(p => new SelectListItem(p.Name, p.Id.ToString())).ToListAsync(ct);

    protected async Task<List<SelectListItem>> InvestmentOptionsAsync(CancellationToken ct) =>
        await Db.CompanyInvestments.OrderByDescending(i => i.Number).Select(i => new SelectListItem("CIV-" + i.Number + " — " + i.Name, i.Id.ToString())).ToListAsync(ct);

    /// <summary>Who can share a partnership / rule: the company, the owners, the external partners.</summary>
    /// <summary><paramref name="current"/>: the form's lines — a party stopped since then stays selectable in them.</summary>
    protected async Task<List<SelectListItem>> PartyOptionsAsync(IEnumerable<OwnLine> current, CancellationToken ct)
    {
        var keep = current.Select(l => ParseParty(l.Party)).Where(p => p is not null).Select(p => p!.Value.OwnerId ?? p.Value.PartnerId ?? Guid.Empty).ToList();
        var list = new List<SelectListItem> { new("الشركة", "c") };
        list.AddRange((await Db.CompanyOwners.Where(o => o.IsActive || keep.Contains(o.Id)).OrderBy(o => o.Name).Select(o => new { o.Id, o.Name }).ToListAsync(ct)).Select(o => new SelectListItem($"{o.Name} (مالك)", "o:" + o.Id)));
        list.AddRange((await Db.ExternalPartners.Where(p => p.IsActive || keep.Contains(p.Id)).OrderBy(p => p.Name).Select(p => new { p.Id, p.Name }).ToListAsync(ct))
            .Select(p => new SelectListItem($"{p.Name} (شريك خارجي)", "p:" + p.Id)));
        return list;
    }

    protected static (PartnerType Type, Guid? OwnerId, Guid? PartnerId)? ParseParty(string? key)
    {
        if (key == "c") return (PartnerType.Company, null, null);
        if (key?.Length > 2 && Guid.TryParse(key[2..], out var id))
            return key[0] switch { 'o' => (PartnerType.Owner, id, null), 'p' => (PartnerType.External, null, id), _ => null };
        return null;
    }
    protected static string PartyKey(PartnerType t, Guid? ownerId, Guid? partnerId) =>
        t switch { PartnerType.Company => "c", PartnerType.Owner => "o:" + ownerId, _ => "p:" + partnerId };

    /// <summary>Names of owners and external partners, deleted ones included (old documents still show them).</summary>
    protected async Task<Func<PartnerType, Guid?, Guid?, string>> PartyNamesAsync(CancellationToken ct)
    {
        var tenant = Me.TenantId;
        var owners = await Db.CompanyOwners.IgnoreQueryFilters().Where(o => o.TenantId == tenant).ToDictionaryAsync(o => o.Id, o => o.Name, ct);
        var partners = await Db.ExternalPartners.IgnoreQueryFilters().Where(p => p.TenantId == tenant).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        return (t, o, p) => t switch
        {
            PartnerType.Company => "الشركة",
            PartnerType.Owner => o is Guid oid ? owners.GetValueOrDefault(oid, "—") : "—",
            _ => p is Guid pid ? partners.GetValueOrDefault(pid, "—") : "—"
        };
    }

    /// <summary>
    /// Checks the picked party lines: at least one, each one of this tenant's, none twice, and — when they are percentages —
    /// a total of exactly 100. Errors go to ModelState. Empty rows are dropped.
    /// </summary>
    protected async Task<List<OwnLine>> CheckLinesAsync(List<OwnLine>? lines, Func<OwnLine, decimal?> value, bool percent, CancellationToken ct)
    {
        var used = (lines ?? new()).Where(l => !string.IsNullOrEmpty(l.Party) && value(l) is > 0).ToList();
        if (used.Count == 0) { ModelState.AddModelError("", percent ? "أدخل نسبة واحدة على الأقل." : "أدخل مبلغًا لمالك واحد على الأقل."); return used; }
        if ((lines ?? new()).Any(l => value(l) is < 0)) ModelState.AddModelError("", "لا يُسمح بقيم سالبة.");
        if (used.GroupBy(l => l.Party).Any(g => g.Count() > 1)) ModelState.AddModelError("", "لا يتكرر نفس الطرف في أكثر من سطر.");
        var parsed = used.Select(l => ParseParty(l.Party)).ToList();
        var ownerIds = parsed.Where(p => p?.OwnerId != null).Select(p => p!.Value.OwnerId!.Value).Distinct().ToList();
        var partnerIds = parsed.Where(p => p?.PartnerId != null).Select(p => p!.Value.PartnerId!.Value).Distinct().ToList();
        if (used.Any(l => value(l) > 999999999999m)) { ModelState.AddModelError("", "القيمة أكبر من المسموح."); return used; }
        if (percent && used.Any(l => decimal.Round(value(l)!.Value, 4) != value(l))) ModelState.AddModelError("", "النسبة تقبل 4 أرقام عشرية بحد أقصى.");
        if (parsed.Any(p => p is null) || await Db.CompanyOwners.CountAsync(o => ownerIds.Contains(o.Id), ct) != ownerIds.Count
            || await Db.ExternalPartners.CountAsync(p => partnerIds.Contains(p.Id), ct) != partnerIds.Count)
            ModelState.AddModelError("", "أحد الأطراف غير موجود.");
        if (percent && Math.Round(used.Sum(l => value(l) ?? 0), 4) != 100m)
            ModelState.AddModelError("", $"مجموع النسب يجب أن يساوي 100% — المجموع الحالي {Pct(used.Sum(l => value(l) ?? 0))}.");
        return used;
    }

    /// <summary>Keeps a renamed owner's / partner's ledger accounts readable under the new name.</summary>
    protected async Task RenameAccountsAsync(Guid partyId, string oldName, string newName, CancellationToken ct)
    {
        if (oldName == newName) return;
        foreach (var a in await Db.Accounts.Where(a => a.SubRefId == partyId).ToListAsync(ct))
            if (a.Name.EndsWith(oldName, StringComparison.Ordinal)) a.Name = a.Name[..^oldName.Length] + newName;
    }

    // ---------- Money form ----------
    protected async Task<List<SafeOption>> SafeOptionsAsync(CancellationToken ct)
    {
        var safes = await Db.Safes.Where(s => s.IsActive).OrderBy(s => s.Name).ToListAsync(ct);
        var sums = await Db.SafeTransactions.GroupBy(t => new { t.SafeId, t.Type }).Select(g => new { g.Key.SafeId, g.Key.Type, Sum = g.Sum(x => x.Amount) }).ToListAsync(ct);
        return safes.Select(s => new SafeOption(s.Id, s.Name, s.Type, s.InitialAmount
            + sums.Where(x => x.SafeId == s.Id && x.Type == TxnType.Income).Sum(x => x.Sum)
            - sums.Where(x => x.SafeId == s.Id && x.Type == TxnType.Expense).Sum(x => x.Sum), s.AllowOverdraft)).ToList();
    }

    protected async Task<IActionResult> MoneyFormAsync(OwnMoneyForm m, CancellationToken ct)
    {
        if (m.Safes.Count == 0) m.Safes = await SafeOptionsAsync(ct);
        return PartialView("~/Areas/Accounting/Views/Shared/_OwnMoneyForm.cshtml", m);
    }

    /// <summary>Common checks: a positive amount, no future date, an active safe that can pay when money goes out.</summary>
    protected async Task CheckMoneyAsync(OwnMoneyForm m, bool usesSafe, decimal cashOut, CancellationToken ct, bool amountRequired = true)
    {
        if (m.Amount > 999999999999m) { m.Amount = 0; ModelState.AddModelError(nameof(m.Amount), "المبلغ أكبر من المسموح."); }
        m.Amount = Math.Round(m.Amount, 2);
        if (amountRequired ? m.Amount <= 0 : m.Amount < 0) ModelState.AddModelError(nameof(m.Amount), "أدخل مبلغًا أكبر من صفر.");
        CheckDate(m.Date, nameof(m.Date));
        if (!usesSafe) { m.SafeId = null; return; }
        if (m.SafeId is null || !await Db.Safes.AnyAsync(s => s.Id == m.SafeId && s.IsActive, ct))
            ModelState.AddModelError(nameof(m.SafeId), "اختر خزنة مفعّلة.");
        else if (cashOut > 0 && await Guard.CheckWithdrawalAsync(m.SafeId.Value, cashOut, ct) is string err)
            ModelState.AddModelError(nameof(m.SafeId), err);
    }

    protected void CheckDate(DateTime date, string field)
    {
        if (date.Year < 2000) ModelState.AddModelError(field, "أدخل تاريخًا صحيحًا.");
        else if (date.Date > ClientTime.Today) ModelState.AddModelError(field, "لا يُسمح بتاريخ مستقبلي.");
    }

    // ---------- Cancel form ----------
    protected IActionResult CancelView(OwnCancelForm m) => PartialView("~/Areas/Accounting/Views/Shared/_OwnCancelForm.cshtml", m);

    /// <summary>Cancels a posted money document: checks the date and that the safe can give the money back.</summary>
    protected async Task<IActionResult> CancelDocAsync(OwnerMoneyDoc doc, OwnCancelForm m, string done, CancellationToken ct)
    {
        if (doc.Status == OwnerDocStatus.Cancelled) return Fail("هذه الحركة ملغاة بالفعل.");
        CheckDate(m.On, nameof(m.On));
        if (m.On.Date < doc.Date.Date) ModelState.AddModelError(nameof(m.On), "تاريخ الإلغاء لا يسبق تاريخ الحركة.");
        if (ModelState.IsValid && doc.SafeTransactionId is Guid tid
            && await Db.SafeTransactions.FirstOrDefaultAsync(t => t.Id == tid, ct) is { Type: TxnType.Income } income
            && await Guard.CheckWithdrawalAsync(income.SafeId, income.Amount, ct) is string err)
            ModelState.AddModelError("", err);
        if (!ModelState.IsValid) return CancelView(m);
        // Same-day reversals keep their order: never before the document's own time.
        await Own.CancelAsync(doc, m.On < doc.Date ? doc.Date : m.On, m.Reason.Trim(), User.Identity?.Name, ct);
        return await SaveAsync(ct) ?? Done(done);
    }

    // ---------- Attachments ----------
    protected async Task<OwnSection> AttachmentsAsync(OwnerRecordType type, Guid id, bool canEdit, CancellationToken ct) => new()
    {
        Key = "files", Title = "المرفقات",
        Attachments = new OwnAttachmentsVm
        {
            Type = type, RecordId = id, CanEdit = canEdit,
            Files = (await Db.OwnerAttachments.Where(a => a.RecordType == type && a.RecordId == id).OrderBy(a => a.FileName)
                .Select(a => new { a.Id, a.FileName, a.Size, a.CreatedAt }).ToListAsync(ct)).Select(a => (a.Id, a.FileName, a.Size, a.CreatedAt)).ToList()
        }
    };
}

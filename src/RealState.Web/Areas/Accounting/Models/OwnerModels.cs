using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;
using RealState.Application.Enums;
using RealState.Web.Models;

namespace RealState.Web.Areas.Accounting.Models;

// ---------- The shared page of the owners / investments module ----------
// Every list and card of the module is described by an OwnPage and drawn by one view (OwnPage.cshtml), one print view
// (OwnPrint.cshtml) and one Excel export, so all of them look and behave alike.

public sealed record OwnBadge(string Text, string Css);
public sealed record OwnLink(string Text, string Url);

public enum OwnActionKind { Link, Modal, Post }

/// <summary>A button: opens a page, a modal form, or posts (with a confirmation).</summary>
public sealed record OwnAction(string Text, string Url, OwnActionKind Kind = OwnActionKind.Link, string? Title = null,
    bool Primary = false, bool Danger = false, bool NewTab = false, bool Xl = false);

public sealed class OwnRow
{
    public object?[] Cells { get; init; } = Array.Empty<object?>();
    public List<OwnAction> Actions { get; } = new();
    /// <summary>Cancelled / inactive: shown faded.</summary>
    public bool Faded { get; init; }
    public bool Strong { get; init; }
    public OwnRow Add(bool when, OwnAction action) { if (when) Actions.Add(action); return this; }
}

public sealed class OwnTable
{
    public string[] Headers { get; init; } = Array.Empty<string>();
    public List<OwnRow> Rows { get; init; } = new();
    public object?[]? Totals { get; set; }
    public string Empty { get; init; } = "لا توجد بيانات.";
}

public sealed class OwnSection
{
    public string Key { get; init; } = "main";
    public string Title { get; init; } = string.Empty;
    public string? Note { get; init; }
    /// <summary>Label / value pairs.</summary>
    public List<(string Label, object? Value)> Facts { get; init; } = new();
    public OwnTable? Table { get; init; }
    public List<OwnAction> Actions { get; init; } = new();
    /// <summary>Attachments box for this record.</summary>
    public OwnAttachmentsVm? Attachments { get; init; }
}

public sealed record OwnKpi(string Label, string Value, string? Foot = null, string Css = "k-tasks", string? Unit = "ج.م");

public sealed class OwnPage
{
    public string Title { get; init; } = string.Empty;
    public string? Subtitle { get; init; }
    public OwnBadge? Badge { get; init; }
    /// <summary>Topic of the ❓ help (Views/OwnersHelp/{topic}.cshtml).</summary>
    public string Help { get; init; } = string.Empty;
    public List<OwnAction> Actions { get; } = new();
    public List<OwnKpi> Kpis { get; } = new();
    /// <summary>Notes shown above the content (true = warning).</summary>
    public List<(string Text, bool Warning)> Notices { get; } = new();
    public FilterBarVm? Filter { get; set; }
    public List<OwnSection> Sections { get; } = new();
    public bool Tabs { get; init; }
    /// <summary>Line under the title of the print (period, filters).</summary>
    public string? PrintNote { get; set; }
}

public sealed class OwnAttachmentsVm
{
    public OwnerRecordType Type { get; init; }
    public Guid RecordId { get; init; }
    public bool CanEdit { get; init; }
    public List<(Guid Id, string Name, long Size, DateTime At)> Files { get; init; } = new();
}

// ---------- Forms ----------

/// <summary>An option of the type list of a money form. <see cref="Needs"/>: which optional fields show with it
/// («safe», «asset», «proceeds», «amount»); <see cref="Hint"/> says what it does and its entry.</summary>
public sealed record MoneyType(string Value, string Text, string Needs, string Hint);

/// <summary>The one form of every money document of the module (capital, owner cash, partner cash, dividend, investment).</summary>
public class OwnMoneyForm
{
    /// <summary>The record it belongs to: investment, partnership agreement or distribution line (empty for the others).</summary>
    public Guid ParentId { get; set; }

    [Display(Name = "النوع")]
    public int Type { get; set; }

    [Display(Name = "الطرف")]
    public Guid? PartyId { get; set; }

    [Display(Name = "التاريخ والوقت")]
    [Required(ErrorMessage = "أدخل التاريخ.")]
    public DateTime Date { get; set; }

    [Display(Name = "المبلغ")]
    public decimal Amount { get; set; }

    [Display(Name = "الخزنة")]
    public Guid? SafeId { get; set; }

    [Display(Name = "الأصل الثابت")]
    public Guid? FixedAssetId { get; set; }

    [Display(Name = "تكلفة الجزء المباع")]
    public decimal? CostAmount { get; set; }

    [Display(Name = "البيان / الملاحظات")]
    [MaxLength(500)]
    public string? Notes { get; set; }

    /// <summary>Set after the user confirmed a warning (e.g. withdrawing more than the current account).</summary>
    public bool Confirmed { get; set; }

    // display
    public string PostUrl { get; set; } = string.Empty;
    public string PartyLabel { get; set; } = "المالك";
    public string? Info { get; set; }
    public List<MoneyType> Types { get; set; } = new();
    public List<SelectListItem> Parties { get; set; } = new();
    public List<SafeOption> Safes { get; set; } = new();
    public List<SelectListItem> Assets { get; set; } = new();
}

public class OwnCancelForm
{
    public Guid Id { get; set; }

    [Display(Name = "تاريخ الإلغاء")]
    [Required(ErrorMessage = "أدخل تاريخ الإلغاء.")]
    public DateTime On { get; set; }

    [Display(Name = "سبب الإلغاء")]
    [Required(ErrorMessage = "اكتب سبب الإلغاء.")]
    [MaxLength(300)]
    public string Reason { get; set; } = string.Empty;

    public string PostUrl { get; set; } = string.Empty;
    public string What { get; set; } = string.Empty;
    /// <summary>False when nothing was posted (a commitment / ownership document): no date, no reversing entry.</summary>
    public bool HasEntry { get; set; } = true;
}

public class OwnerForm
{
    public Guid Id { get; set; }
    [Display(Name = "اسم المالك"), Required(ErrorMessage = "أدخل اسم المالك."), MaxLength(200)] public string Name { get; set; } = string.Empty;
    [Display(Name = "الهاتف"), MaxLength(50)] public string? Phone { get; set; }
    [Display(Name = "الرقم القومي"), MaxLength(50)] public string? NationalId { get; set; }
    [Display(Name = "البريد الإلكتروني"), MaxLength(200)] public string? Email { get; set; }
    [Display(Name = "الموظف المرتبط (اختياري)")] public Guid? EmployeeId { get; set; }
    [Display(Name = "نشط")] public bool IsActive { get; set; } = true;
    [Display(Name = "ملاحظات"), MaxLength(1000)] public string? Notes { get; set; }
    public List<SelectListItem> Employees { get; set; } = new();
}

/// <summary>A party + number line (owner amounts, percentages, members).</summary>
public class OwnLine
{
    /// <summary>«c» the company, «o:{id}» an owner, «p:{id}» an external partner.</summary>
    public string? Party { get; set; }
    public decimal? Value { get; set; }
    public decimal? Profit { get; set; }
    public decimal? Loss { get; set; }
    public decimal? Capital { get; set; }
    public string? Name { get; set; }
    public string? Notes { get; set; }
}

public class CapitalChangeForm
{
    [Display(Name = "النوع")] public CapitalChangeType Type { get; set; }
    [Display(Name = "التاريخ"), Required(ErrorMessage = "أدخل التاريخ.")] public DateTime Date { get; set; }
    [Display(Name = "المرجع (عقد / محضر)"), MaxLength(200)] public string? Reference { get; set; }
    [Display(Name = "ملاحظات"), MaxLength(500)] public string? Notes { get; set; }
    public List<OwnLine> Lines { get; set; } = new();
    public decimal CurrentCapital { get; set; }
}

public class OwnershipForm
{
    [Display(Name = "سارية من تاريخ"), Required(ErrorMessage = "أدخل التاريخ.")] public DateTime EffectiveDate { get; set; }
    [Display(Name = "المرجع (عقد / محضر)"), MaxLength(200)] public string? Reference { get; set; }
    [Display(Name = "ملاحظات"), MaxLength(500)] public string? Notes { get; set; }
    public List<OwnLine> Lines { get; set; } = new();
}

public class ExternalPartnerForm
{
    public Guid Id { get; set; }
    [Display(Name = "اسم الشريك"), Required(ErrorMessage = "أدخل اسم الشريك."), MaxLength(200)] public string Name { get; set; } = string.Empty;
    [Display(Name = "الهاتف"), MaxLength(50)] public string? Phone { get; set; }
    [Display(Name = "نشط")] public bool IsActive { get; set; } = true;
    [Display(Name = "ملاحظات"), MaxLength(1000)] public string? Notes { get; set; }
}

public class PartnershipForm
{
    /// <summary>The version being replaced (empty for a new agreement).</summary>
    public Guid PreviousId { get; set; }
    [Display(Name = "اسم الاتفاقية"), Required(ErrorMessage = "أدخل اسم الاتفاقية."), MaxLength(200)] public string Name { get; set; } = string.Empty;
    [Display(Name = "تخص")] public OwnerScope Scope { get; set; } = OwnerScope.Project;
    [Display(Name = "المشروع")] public Guid? ProjectId { get; set; }
    [Display(Name = "الاستثمار")] public Guid? InvestmentId { get; set; }
    [Display(Name = "تاريخ الاتفاقية"), Required(ErrorMessage = "أدخل التاريخ.")] public DateTime AgreementDate { get; set; }
    [Display(Name = "سارية من"), Required(ErrorMessage = "أدخل تاريخ السريان.")] public DateTime EffectiveFrom { get; set; }
    [Display(Name = "حتى (اختياري)")] public DateTime? EffectiveTo { get; set; }
    [Display(Name = "المرجع"), MaxLength(200)] public string? Reference { get; set; }
    [Display(Name = "ملاحظات"), MaxLength(500)] public string? Notes { get; set; }
    public List<OwnLine> Lines { get; set; } = new();
    public List<SelectListItem> Parties { get; set; } = new();
    public List<SelectListItem> Projects { get; set; } = new();
    public List<SelectListItem> Investments { get; set; } = new();
}

public class ProfitSharingForm
{
    public Guid Id { get; set; }
    [Display(Name = "اسم القاعدة"), Required(ErrorMessage = "أدخل الاسم."), MaxLength(200)] public string Name { get; set; } = string.Empty;
    [Display(Name = "تخص")] public OwnerScope Scope { get; set; } = OwnerScope.Company;
    [Display(Name = "المشروع")] public Guid? ProjectId { get; set; }
    [Display(Name = "الاستثمار")] public Guid? InvestmentId { get; set; }
    [Display(Name = "أساس التوزيع")] public ProfitBasis Basis { get; set; }
    [Display(Name = "سارية من"), Required(ErrorMessage = "أدخل تاريخ السريان.")] public DateTime EffectiveFrom { get; set; }
    [Display(Name = "حتى (اختياري)")] public DateTime? EffectiveTo { get; set; }
    [Display(Name = "المرجع"), MaxLength(200)] public string? Reference { get; set; }
    [Display(Name = "ملاحظات"), MaxLength(500)] public string? Notes { get; set; }
    [Display(Name = "نشطة")] public bool IsActive { get; set; } = true;
    public List<OwnLine> Lines { get; set; } = new();
    public List<SelectListItem> Parties { get; set; } = new();
    public List<SelectListItem> Projects { get; set; } = new();
    public List<SelectListItem> Investments { get; set; } = new();
}

public class DistributionForm
{
    public Guid Id { get; set; }
    [Display(Name = "أرباح")] public OwnerScope Scope { get; set; } = OwnerScope.Company;
    [Display(Name = "المشروع")] public Guid? ProjectId { get; set; }
    [Display(Name = "الاستثمار")] public Guid? InvestmentId { get; set; }
    [Display(Name = "عن سنة"), Range(2000, 2100, ErrorMessage = "سنة غير صحيحة.")] public int Year { get; set; }
    [Display(Name = "تاريخ التوزيع"), Required(ErrorMessage = "أدخل التاريخ.")] public DateTime Date { get; set; }
    [Display(Name = "قاعدة التوزيع")] public Guid? SharingAgreementId { get; set; }
    [Display(Name = "المبلغ المعتمد للتوزيع"), Range(0.01, 999999999999, ErrorMessage = "أدخل مبلغًا أكبر من صفر.")] public decimal Amount { get; set; }
    [Display(Name = "أساس المبلغ / ملاحظات"), MaxLength(1000)] public string? Notes { get; set; }
    public List<SelectListItem> Projects { get; set; } = new();
    public List<SelectListItem> Investments { get; set; } = new();
    public List<SelectListItem> Rules { get; set; } = new();
}

public class CompanyInvestmentForm
{
    public Guid Id { get; set; }
    [Display(Name = "اسم الاستثمار"), Required(ErrorMessage = "أدخل الاسم."), MaxLength(200)] public string Name { get; set; } = string.Empty;
    [Display(Name = "التصنيف")] public InvestmentClass Classification { get; set; }
    [Display(Name = "مشروع مرتبط (اختياري)")] public Guid? ProjectId { get; set; }
    [Display(Name = "تاريخ البدء"), Required(ErrorMessage = "أدخل التاريخ.")] public DateTime StartDate { get; set; }
    [Display(Name = "العائد المتوقع (معلومة فقط)"), MaxLength(200)] public string? ExpectedReturn { get; set; }
    [Display(Name = "الحالة")] public InvestmentStatus Status { get; set; } = InvestmentStatus.Active;
    [Display(Name = "ملاحظات"), MaxLength(1000)] public string? Notes { get; set; }
    public bool ClassLocked { get; set; }
    public List<SelectListItem> Projects { get; set; } = new();
}

public class ExternalInvestmentForm
{
    public Guid Id { get; set; }
    [Display(Name = "المالك"), Required(ErrorMessage = "اختر المالك.")] public Guid? OwnerId { get; set; }
    [Display(Name = "اسم الاستثمار"), Required(ErrorMessage = "أدخل الاسم."), MaxLength(200)] public string Name { get; set; } = string.Empty;
    [Display(Name = "النوع"), MaxLength(100)] public string? Type { get; set; }
    [Display(Name = "الجهة / الشركة"), MaxLength(200)] public string? ExternalEntity { get; set; }
    [Display(Name = "التاريخ")] public DateTime? Date { get; set; }
    [Display(Name = "المبلغ المستثمَر"), Range(0, 999999999999, ErrorMessage = "مبلغ غير صحيح.")] public decimal InitialAmount { get; set; }
    [Display(Name = "نسبة المشاركة %"), Range(0, 100, ErrorMessage = "النسبة من 0 إلى 100.")] public decimal? ParticipationPct { get; set; }
    [Display(Name = "العائد المتوقع"), MaxLength(200)] public string? ExpectedReturn { get; set; }
    [Display(Name = "الحالة")] public InvestmentStatus Status { get; set; } = InvestmentStatus.Active;
    [Display(Name = "ملاحظات"), MaxLength(1000)] public string? Notes { get; set; }
    public List<OwnLine> Lines { get; set; } = new();
    public List<SelectListItem> Owners { get; set; } = new();
}

// ---------- قائمة المركز المالي ----------
public sealed record BalanceSheetLine(string Code, string Name, int Depth, bool IsGroup, decimal Amount);

public sealed class BalanceSheetVm
{
    public DateTime AsOf { get; init; }
    public List<BalanceSheetLine> Assets { get; } = new();
    public List<BalanceSheetLine> Liabilities { get; } = new();
    public List<BalanceSheetLine> Equity { get; } = new();
    /// <summary>Profit of all years not closed to retained earnings yet (revenue − expense still on their accounts).</summary>
    public decimal UnclosedProfit { get; set; }
    public decimal TotalAssets { get; set; }
    public decimal TotalLiabilities { get; set; }
    /// <summary>Equity accounts + <see cref="UnclosedProfit"/>.</summary>
    public decimal TotalEquity { get; set; }
    public decimal Difference => Math.Round(TotalAssets - TotalLiabilities - TotalEquity, 2);
}

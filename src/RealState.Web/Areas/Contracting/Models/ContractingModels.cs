using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;
using RealState.Application.Entities;
using RealState.Application.Enums;

namespace RealState.Web.Areas.Contracting.Models;

// ---------- Contractor ----------
public class ContractorFormModel
{
    public Guid Id { get; set; }

    [Required(ErrorMessage = "اسم المقاول مطلوب")]
    [Display(Name = "اسم المقاول")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "رقم الهاتف مطلوب")]
    [Display(Name = "الهاتف")]
    public string Phone { get; set; } = string.Empty;

    [Display(Name = "البريد الإلكتروني")]
    public string? Email { get; set; }

    [Display(Name = "ملاحظات")]
    public string? Notes { get; set; }

    [Required(ErrorMessage = "اختر تصنيف المقاول")]
    [Display(Name = "التصنيف")]
    public Guid? ClassificationId { get; set; }

    public List<SelectListItem> Classifications { get; set; } = new();
}

/// <summary>Contractors list + its classification filter.</summary>
public class ContractorListVm
{
    public List<Contractor> Contractors { get; set; } = new();
    public Guid? ClassificationId { get; set; }
    public List<SelectListItem> Classifications { get; set; } = new();
}

// ---------- Work order create/edit ----------
public class WorkOrderFormModel
{
    public Guid Id { get; set; }
    public int Number { get; set; }   // display only, when editing

    [Required(ErrorMessage = "اختر المقاول")]
    [Display(Name = "المقاول")]
    public Guid? ContractorId { get; set; }

    [Required(ErrorMessage = "اختر المشروع")]
    [Display(Name = "المشروع")]
    public Guid? ProjectId { get; set; }

    /// <summary>Date + time of the document, entered by the user (default: now) — auto-created records take it.</summary>
    [Display(Name = "التاريخ والوقت")]
    public DateTime OrderDate { get; set; } = ClientTime.Now;

    [Display(Name = "ملاحظات")]
    public string? Notes { get; set; }

    /// <summary>The order's rows (at least one).</summary>
    public List<WorkOrderItemFormRow> Items { get; set; } = new() { new() };

    public List<SelectListItem> Contractors { get; set; } = new();
    public List<SelectListItem> Projects { get; set; } = new();
}

/// <summary>One posted row of the work order form. <see cref="Id"/> is null for a new row; blank numbers bind as null (= 0).</summary>
public class WorkOrderItemFormRow
{
    public Guid? Id { get; set; }
    public string? Description { get; set; }         // البيان
    public decimal? Total { get; set; }              // الإجمالي
    public decimal? ExecutionPercent { get; set; }   // نسبة التنفيذ
    public decimal? UpliftPercent { get; set; }      // نسبة التعلية
    public decimal? Deductions { get; set; }         // الخصومات

    public bool IsBlank => string.IsNullOrWhiteSpace(Description) && (Total ?? 0) == 0 && (ExecutionPercent ?? 0) == 0
                           && (UpliftPercent ?? 0) == 0 && (Deductions ?? 0) == 0;
}

// ---------- Work order list row ----------
public class WorkOrderListItem
{
    public Guid Id { get; set; }
    public int Number { get; set; }
    public DateTime OrderDate { get; set; }
    public string Contractor { get; set; } = "—";
    public string Project { get; set; } = "—";
    /// <summary>The rows' البيان joined (search / export only).</summary>
    public string Summary { get; set; } = "";
    public int ItemsCount { get; set; }
    public decimal Total { get; set; }         // مجموع إجمالي البنود
    public decimal Deductions { get; set; }    // مجموع الخصومات
    public decimal ActualTotal { get; set; }   // مجموع الإجمالي الفعلي
}

// ---------- Work order details view model ----------
public class WorkOrderDetailsVm
{
    public WorkOrder Order { get; set; } = default!;
    public string ContractorName { get; set; } = "—";
    public string ProjectName { get; set; } = "—";
    /// <summary>Read-only history of progress changes (each saved change appends one; logs can't be edited or deleted).</summary>
    public List<WorkOrderLog> Logs { get; set; } = new();
    /// <summary>Payments (سندات صرف) made on the order, with the safe each was paid from.</summary>
    public List<WorkOrderPayment> Payments { get; set; } = new();
    public Dictionary<Guid, string> SafeNames { get; set; } = new();
}

// ---------- Contractor statement (كشف حساب مقاول) ----------
/// <summary>Opening: the contractor's opening balance (الأرصدة الافتتاحية) — credit = owed to them (+), debit = owed by them (−).
/// PeriodOpening: «الرصيد الافتتاحي للفترة» — the balance carried in from before a filtered period (first row only).</summary>
/// <summary>AccountPayment / AccountReceipt: a سند صرف / سند قبض on the contractor's account from المصروفات / الإيرادات.
/// Adjustment: a balance adjustment (تسوية رصيد) — up in «المستحق», down in «الدفعة».</summary>
public enum ContractorLedgerKind { Order, Payment, Opening, PeriodOpening, AccountPayment, AccountReceipt, Adjustment }

public class ContractorLedgerRow
{
    public ContractorLedgerKind Kind { get; set; }
    public Guid Id { get; set; }
    public long Number { get; set; }             // WO number / receipt no (receipts are 11-digit, e.g. 20260000001)
    public DateTime Date { get; set; }
    public string Project { get; set; } = "—";
    /// <summary>The work order's project (also of a payment made on the order); null = none.</summary>
    public Guid? ProjectId { get; set; }
    public string Statement { get; set; } = "";  // البيان
    public decimal Total { get; set; }           // الإجمالي (work order row)
    public decimal ExecutionPercent { get; set; }
    public decimal Due { get; set; }             // المستحق
    public decimal UpliftPercent { get; set; }
    public decimal Deductions { get; set; }
    public decimal ActualTotal { get; set; }     // المستحق بعد التعلية
    public decimal Payment { get; set; }         // الدفعة
    public decimal Balance { get; set; }         // الرصيد
    public string? Notes { get; set; }
}

public class ContractorStatementVm
{
    public Contractor Contractor { get; set; } = default!;
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public decimal TotalObligations { get; set; }
    public decimal TotalPaid { get; set; }
    public int OrdersCount { get; set; }
    public int PaymentsCount { get; set; }
    public bool HasPayableOrders { get; set; }
    public List<ContractorLedgerRow> Rows { get; set; } = new();
    public decimal ClosingBalance { get; set; }
    /// <summary>Filtered by project: the rows and their running balance are the project's movements only.</summary>
    public RealState.Web.Models.StatementProject? Project { get; set; }
    public List<SelectListItem> Projects { get; set; } = new();
    /// <summary>The table's totals: the project's when filtered by one, else the account's.</summary>
    public decimal TableObligations => Project?.Up ?? TotalObligations;
    public decimal TablePaid => Project?.Down ?? TotalPaid;
}

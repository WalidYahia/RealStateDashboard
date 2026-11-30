using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;
using RealState.Application.Entities;
using RealState.Application.Enums;

namespace RealState.Web.Areas.Hr.Models;

// ---------- Settings ----------
public class NameFormModel
{
    public Guid Id { get; set; }
    [Required(ErrorMessage = "الاسم مطلوب")]
    [Display(Name = "الاسم")]
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true; // kept for entity; not shown in the form
    [Display(Name = "مندوب مبيعات")]
    public bool IsSalesperson { get; set; }    // only meaningful for job roles
}

public class AttendanceFormModel
{
    [Required][DataType(DataType.Time)][Display(Name = "وقت الحضور")]
    public TimeSpan TimeIn { get; set; } = new(9, 0, 0);
    [Required][DataType(DataType.Time)][Display(Name = "وقت الانصراف")]
    public TimeSpan TimeOut { get; set; } = new(17, 0, 0);
    [Display(Name = "الوقت الإضافي")]
    public bool OvertimeEnabled { get; set; }
    [Range(0, 1000)][Display(Name = "الساعة الإضافية تعادل عدد الساعات التالية")]
    public decimal OvertimeNormalHours { get; set; }
}

public class LateRuleInput
{
    public LateBracket Bracket { get; set; }
    public DeductionFraction Fraction { get; set; }
    public bool IsActive { get; set; }
}

public class LateRulesFormModel
{
    public List<LateRuleInput> Rules { get; set; } = new();
}

/// <summary>Add / edit a work location / branch — the code is assigned automatically.</summary>
public class BranchFormModel
{
    public Guid Id { get; set; }
    /// <summary>Shown read-only (BR-001 …); empty for a new branch.</summary>
    public string? Code { get; set; }
    [Required(ErrorMessage = "الاسم مطلوب")][Display(Name = "الاسم")]
    public string Name { get; set; } = string.Empty;
    [Phone(ErrorMessage = "رقم غير صالح")][Display(Name = "الهاتف (اختياري)")]
    public string? Phone { get; set; }
}

public class HrSettingsVm
{
    public List<Branch> Branches { get; set; } = new();
    /// <summary>Employees per branch.</summary>
    public Dictionary<Guid, int> BranchEmployees { get; set; } = new();
    public List<Department> Departments { get; set; } = new();
    public List<JobRole> Roles { get; set; } = new();
    public AttendanceFormModel Attendance { get; set; } = new();
    public List<LateDeductionRule> LateRules { get; set; } = new();
    public decimal DailyHours => (decimal)(Attendance.TimeOut - Attendance.TimeIn).TotalHours;
    public List<HrVariable> Variables { get; set; } = new();
    /// <summary>Entries per variable (a used variable can't be deleted).</summary>
    public Dictionary<Guid, int> VariableUsage { get; set; } = new();
    public SalarySettingsFormModel Salary { get; set; } = new();
}

/// <summary>Add / edit an HR variable type (المتغيرات) — name + effect (+ / −).</summary>
public class HrVariableFormModel
{
    public Guid Id { get; set; }
    [Required(ErrorMessage = "الاسم مطلوب")][StringLength(150)][Display(Name = "اسم المتغير")]
    public string Name { get; set; } = string.Empty;
    [Display(Name = "التأثير")]
    public HrVariableEffect Effect { get; set; } = HrVariableEffect.Addition;
    [Display(Name = "مفعّل")]
    public bool IsActive { get; set; } = true;
    [Display(Name = "ملاحظات")]
    public string? Notes { get; set; }
}

// ---------- Employees ----------
public class EmployeeFormModel
{
    public Guid Id { get; set; }

    /// <summary>Optional — left empty it's saved as the employee's Id.</summary>
    [StringLength(50, ErrorMessage = "الكود لا يزيد عن 50 حرفًا")][Display(Name = "كود الموظف")]
    public string? Code { get; set; }
    [Required(ErrorMessage = "الاسم مطلوب")][Display(Name = "الاسم")]
    public string FullName { get; set; } = string.Empty;
    [Required(ErrorMessage = "رقم الهاتف مطلوب")][Phone(ErrorMessage = "رقم غير صالح")][Display(Name = "رقم الهاتف")]
    public string? Phone { get; set; }
    [Display(Name = "هاتف بديل")] public string? AltPhone { get; set; }
    [DataType(DataType.Date)][Display(Name = "تاريخ الميلاد")] public DateTime? BirthDate { get; set; }
    [Display(Name = "الجنسية")] public string? Nationality { get; set; }
    [Required(ErrorMessage = "الرقم القومي مطلوب")][Display(Name = "الرقم القومي")] public string? NationalId { get; set; }
    [Required(ErrorMessage = "المؤهل الدراسي مطلوب")][Display(Name = "المؤهل الدراسي")] public string? AcademicQualification { get; set; }
    [Display(Name = "محل الإقامة الحالي")] public string? CurrentLocation { get; set; }
    [EmailAddress(ErrorMessage = "بريد غير صالح")][Display(Name = "البريد الإلكتروني")] public string? Email { get; set; }

    [Required(ErrorMessage = "الموقع / الفرع مطلوب")][Display(Name = "الموقع / الفرع")] public Guid? BranchId { get; set; }
    [Required(ErrorMessage = "القسم مطلوب")][Display(Name = "القسم")] public Guid? DepartmentId { get; set; }
    [Required(ErrorMessage = "الوظيفة مطلوبة")][Display(Name = "الوظيفة")] public Guid? JobRoleId { get; set; }
    [Required(ErrorMessage = "تاريخ بدء العمل مطلوب")][DataType(DataType.Date)][Display(Name = "تاريخ بدء العمل")] public DateTime? HireDate { get; set; }
    [Display(Name = "نوع التعاقد")] public EmploymentType EmploymentType { get; set; }
    [Display(Name = "تأمين اجتماعي")] public bool SocialInsurance { get; set; }
    [Display(Name = "تأمين طبي")] public bool MedicalInsurance { get; set; }
    [Range(0.01, 999999999999, ErrorMessage = "الراتب الأساسي مطلوب")][Display(Name = "الراتب الأساسي")] public decimal BasicSalary { get; set; }
    [Range(0, 999999999999)][Display(Name = "الحوافز والعمولات")] public decimal IncentivesCommissions { get; set; }

    /// <summary>Create a login account for this employee (dummy password, no permissions).</summary>
    [Display(Name = "إنشاء حساب دخول للموظف")] public bool CreateLogin { get; set; } = true;
    /// <summary>Set by the client after the user confirms linking to an already-existing account.</summary>
    public bool ConfirmLinkUser { get; set; }
    /// <summary>True (edit only) when the employee already has a linked login — the create-login section is then hidden.</summary>
    public bool HasLogin { get; set; }
    /// <summary>Login handle / phone of the linked account, shown next to the "already linked" note.</summary>
    public string? LinkedUserLabel { get; set; }

    public List<SelectListItem> Branches { get; set; } = new();
    public List<SelectListItem> Departments { get; set; } = new();
    public List<SelectListItem> Roles { get; set; } = new();
}

/// <summary>Options for linking an existing employee to an existing user account.</summary>
public class LinkUserFormModel
{
    public Guid EmployeeId { get; set; }
    public string EmployeeName { get; set; } = string.Empty;
    [Required(ErrorMessage = "اختر مستخدمًا")][Display(Name = "المستخدم")] public Guid? UserId { get; set; }
    public List<SelectListItem> Users { get; set; } = new();
}

public class EmployeeListItem
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string Branch { get; set; } = "—";
    public string Department { get; set; } = "—";
    public string Role { get; set; } = "—";
    public string EmploymentType { get; set; } = string.Empty;
    public decimal BasicSalary { get; set; }
    public string? NationalId { get; set; }
}

// ---------- Vacations ----------
public class VacationFormModel
{
    public Guid Id { get; set; }
    [DataType(DataType.Date)][Display(Name = "تاريخ التقديم")] public DateTime ApplyDate { get; set; } = ClientTime.Today;
    [Required(ErrorMessage = "الموظف مطلوب")][Display(Name = "الموظف")] public Guid? EmployeeId { get; set; }
    [Display(Name = "النوع")] public VacationType Type { get; set; }
    [Required][DataType(DataType.Date)][Display(Name = "من")] public DateTime FromDate { get; set; } = ClientTime.Today;
    [Required][DataType(DataType.Date)][Display(Name = "إلى")] public DateTime ToDate { get; set; } = ClientTime.Today;
    public List<SelectListItem> Employees { get; set; } = new();
}

public class VacationRow
{
    public Guid Id { get; set; }
    public string Employee { get; set; } = string.Empty;
    public VacationType Type { get; set; }
    public DateTime ApplyDate { get; set; }
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public int Days => (ToDate.Date - FromDate.Date).Days + 1;
}

public class VacationListVm
{
    public List<VacationRow> Rows { get; set; } = new();
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Q { get; set; }
}

// ---------- Leave / permission requests (إذن تأخير/إنصراف) ----------
public class LeaveRequestFormModel
{
    public Guid Id { get; set; }
    [Required(ErrorMessage = "الموظف مطلوب")][Display(Name = "الموظف")] public Guid? EmployeeId { get; set; }
    [Display(Name = "نوع الإذن")] public LeaveRequestType Type { get; set; }
    [DataType(DataType.Date)][Display(Name = "التاريخ")] public DateTime Date { get; set; } = ClientTime.Today;
    [Range(0.01, 24, ErrorMessage = "عدد الساعات بين 0 و 24")][Display(Name = "عدد الساعات")] public decimal Hours { get; set; }
    public List<SelectListItem> Employees { get; set; } = new();
}

public class LeaveRequestRow
{
    public Guid Id { get; set; }
    public string Employee { get; set; } = string.Empty;
    public LeaveRequestType Type { get; set; }
    public DateTime Date { get; set; }
    public decimal Hours { get; set; }
}

public class LeaveRequestListVm
{
    public List<LeaveRequestRow> Rows { get; set; } = new();
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Q { get; set; }
}

// ---------- Advances ----------
public class AdvanceFormModel
{
    public Guid Id { get; set; }
    [DataType(DataType.Date)][Display(Name = "التاريخ")] public DateTime Date { get; set; } = ClientTime.Today;
    [Required(ErrorMessage = "الموظف مطلوب")][Display(Name = "الموظف")] public Guid? EmployeeId { get; set; }
    [Range(0.01, 999999999999, ErrorMessage = "المبلغ مطلوب")][Display(Name = "المبلغ")] public decimal Amount { get; set; }
    [Display(Name = "طريقة السداد")] public AdvanceRepaymentMethod RepaymentMethod { get; set; }
    [Range(1, 600)][Display(Name = "عدد أقساط الخصم")] public int InstallmentsCount { get; set; } = 1;
    [DataType(DataType.Date)][Display(Name = "بداية الخصم الشهري")] public DateTime? MonthlyStartDate { get; set; } = ClientTime.Today;
    [Display(Name = "ملاحظات")] public string? Notes { get; set; }
    public List<SelectListItem> Employees { get; set; } = new();
}

public class AdvanceRow
{
    public Guid Id { get; set; }
    public int Number { get; set; }
    public string Employee { get; set; } = string.Empty;
    public DateTime Date { get; set; }
    public decimal Amount { get; set; }
    public AdvanceRepaymentMethod RepaymentMethod { get; set; }
    public DisbursementStatus Status { get; set; }
    public decimal Repaid { get; set; }
    public decimal Remaining => Amount - Repaid;
}

public class AdvanceListVm
{
    public List<AdvanceRow> Rows { get; set; } = new();
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Q { get; set; }
}

// ---------- Rewards ----------
public class RewardFormModel
{
    public Guid Id { get; set; }
    [DataType(DataType.Date)][Display(Name = "التاريخ")] public DateTime Date { get; set; } = ClientTime.Today;
    [Required(ErrorMessage = "الموظف مطلوب")][Display(Name = "الموظف")] public Guid? EmployeeId { get; set; }
    [Range(0.01, 999999999999, ErrorMessage = "المبلغ مطلوب")][Display(Name = "المبلغ")] public decimal Amount { get; set; }
    [Display(Name = "طريقة الصرف")] public RewardPayVia PayVia { get; set; }
    [Display(Name = "ملاحظات")] public string? Notes { get; set; }
    public List<SelectListItem> Employees { get; set; } = new();
}

public class RewardRow
{
    public Guid Id { get; set; }
    public int Number { get; set; }
    public string Employee { get; set; } = string.Empty;
    public DateTime Date { get; set; }
    public decimal Amount { get; set; }
    public RewardPayVia PayVia { get; set; }
    public PayStatus Status { get; set; }
}

public class RewardListVm
{
    public List<RewardRow> Rows { get; set; } = new();
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Q { get; set; }
}

// ---------- Employee variables (متغيرات الموظفين) ----------
public class EmployeeVariableFormModel
{
    public Guid Id { get; set; }
    [Display(Name = "التاريخ والوقت")] public DateTime Date { get; set; } = ClientTime.Now;
    [Required(ErrorMessage = "الموظف مطلوب")][Display(Name = "الموظف")] public Guid? EmployeeId { get; set; }
    [Required(ErrorMessage = "المتغير مطلوب")][Display(Name = "المتغير")] public Guid? HrVariableId { get; set; }
    [Range(0.01, 999999999999, ErrorMessage = "المبلغ مطلوب")][Display(Name = "المبلغ")] public decimal Amount { get; set; }
    [Display(Name = "ملاحظات")] public string? Notes { get; set; }
    public List<SelectListItem> Employees { get; set; } = new();
    public List<SelectListItem> Variables { get; set; } = new();
    /// <summary>Variable id → effect, so the form can show + / − as the variable is picked.</summary>
    public Dictionary<Guid, HrVariableEffect> Effects { get; set; } = new();
}

public class EmployeeVariableRow
{
    public Guid Id { get; set; }
    public int Number { get; set; }
    public DateTime Date { get; set; }
    public Guid EmployeeId { get; set; }
    public string Employee { get; set; } = string.Empty;
    /// <summary>Filled for the single-entry print.</summary>
    public string? EmployeeCode { get; set; }
    public Guid HrVariableId { get; set; }
    public string Variable { get; set; } = string.Empty;
    public HrVariableEffect Effect { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Amount with the effect's sign (+ / −).</summary>
    public decimal Signed => Effect == HrVariableEffect.Deduction ? -Amount : Amount;
    public string? Notes { get; set; }
}

public class EmployeeVariableListVm
{
    public List<EmployeeVariableRow> Rows { get; set; } = new();
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public Guid? EmployeeId { get; set; }
    public Guid? VariableId { get; set; }
    public HrVariableEffect? Effect { get; set; }
    public string? Q { get; set; }
    public List<SelectListItem> Employees { get; set; } = new();
    public List<SelectListItem> Variables { get; set; } = new();
}

// ---------- Salary settings (إعدادات الرواتب) ----------
public class SalarySettingsFormModel
{
    [Range(1, 28, ErrorMessage = "يوم بداية الشهر من 1 إلى 28")][Display(Name = "يوم بداية شهر الرواتب")]
    public int MonthStartDay { get; set; } = 1;
    [Required(ErrorMessage = "اختر عمود الكود")][Display(Name = "عمود كود الموظف")]
    public string SheetCodeColumn { get; set; } = "A";
    [Required(ErrorMessage = "اختر عمود الحضور")][Display(Name = "عمود الحضور (Check in)")]
    public string SheetCheckInColumn { get; set; } = "B";
    [Required(ErrorMessage = "اختر عمود الانصراف")][Display(Name = "عمود الانصراف (Check out)")]
    public string SheetCheckOutColumn { get; set; } = "C";
    [Display(Name = "عمود التاريخ (اختياري)")]
    public string? SheetDateColumn { get; set; }
    /// <summary>A … AZ for the column selects.</summary>
    public List<SelectListItem> ColumnOptions { get; set; } = new();
    [Display(Name = "صيغة الوقت")]
    public AttendanceTimeFormat SheetTimeFormat { get; set; } = AttendanceTimeFormat.H24;
}

// ---------- Attendance (الحضور والانصراف) ----------
/// <summary>One employee-day: first check-in, last check-out and the hours between them.</summary>
public class AttendanceDayRow
{
    public DateTime Date { get; set; }
    public Guid EmployeeId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public TimeSpan? In { get; set; }
    public TimeSpan? Out { get; set; }
    /// <summary>Out − In when both exist and Out is later; otherwise null.</summary>
    public TimeSpan? Worked => In is TimeSpan i && Out is TimeSpan o && o > i ? o - i : null;
    /// <summary>Punches of the day (more than an in + out when the sheet has several).</summary>
    public int Punches { get; set; }
    public bool FromSheet { get; set; }
}

public class AttendanceListVm
{
    public List<AttendanceDayRow> Rows { get; set; } = new();
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public Guid? EmployeeId { get; set; }
    public string? EmployeeName { get; set; }
    public List<SelectListItem> Employees { get; set; } = new();
    public int MonthStartDay { get; set; } = 1;
    public TimeSpan TotalWorked => Rows.Aggregate(TimeSpan.Zero, (t, r) => t + (r.Worked ?? TimeSpan.Zero));
}

/// <summary>Manual attendance for one employee on a day. Each given time replaces that day's punches of the same direction.</summary>
public class AttendanceManualFormModel
{
    [Required(ErrorMessage = "اختر الموظف")][Display(Name = "الموظف")] public Guid? EmployeeId { get; set; }
    [Required(ErrorMessage = "التاريخ مطلوب")][DataType(DataType.Date)][Display(Name = "التاريخ")]
    public DateTime? Date { get; set; } = ClientTime.Today;
    [DataType(DataType.Time)][Display(Name = "وقت الحضور")] public TimeSpan? TimeIn { get; set; }
    [DataType(DataType.Time)][Display(Name = "وقت الانصراف")] public TimeSpan? TimeOut { get; set; }
    /// <summary>Editing one listed day (employee fixed).</summary>
    public bool IsEdit { get; set; }
    public List<SelectListItem> Employees { get; set; } = new();
}

public class AttendanceImportFormModel
{
    /// <summary>Optional — import only this employee's rows from the sheet.</summary>
    [Display(Name = "الموظف")] public Guid? EmployeeId { get; set; }
    public List<SelectListItem> Employees { get; set; } = new();
    public SalarySetting Settings { get; set; } = new();
}

// ---------- Employee monthly report (تقرير الموظف الشهري) ----------
public class EmployeeReportVm
{
    public Guid? EmployeeId { get; set; }
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public int MonthStartDay { get; set; } = 1;
    public List<SelectListItem> Employees { get; set; } = new();

    // Employee header (null until an employee is chosen)
    public Employee? Employee { get; set; }
    public string? Branch { get; set; }
    public string? Department { get; set; }
    public string? Role { get; set; }

    public List<AttendanceDayRow> Attendance { get; set; } = new();
    public List<Vacation> Vacations { get; set; } = new();
    public List<LeaveRequest> LeaveRequests { get; set; } = new();
    public List<Advance> Advances { get; set; } = new();
    /// <summary>Advance installments due (or paid) inside the period.</summary>
    public List<(AdvanceRepayment Repayment, int AdvanceNumber)> Repayments { get; set; } = new();
    public List<Reward> Rewards { get; set; } = new();
    public List<EmployeeVariableRow> Variables { get; set; } = new();
    public List<(FinancialCustodyMovement Movement, int CustodyNumber)> CustodyMovements { get; set; } = new();
    public List<MaterialCustody> MaterialCustodies { get; set; } = new();

    // Summary
    public int AttendanceDays => Attendance.Count;
    public TimeSpan WorkedHours => Attendance.Aggregate(TimeSpan.Zero, (t, r) => t + (r.Worked ?? TimeSpan.Zero));
    /// <summary>Vacation days that fall inside the period.</summary>
    public int VacationDays => Vacations.Sum(v => Math.Max(0, ((v.ToDate.Date < To.Date ? v.ToDate.Date : To.Date) - (v.FromDate.Date > From.Date ? v.FromDate.Date : From.Date)).Days + 1));
    public decimal LeaveHours => LeaveRequests.Sum(l => l.Hours);
    public decimal AdvancesTotal => Advances.Sum(a => a.Amount);
    public decimal RepaymentsTotal => Repayments.Sum(r => r.Repayment.Amount);
    public decimal RewardsTotal => Rewards.Sum(r => r.Amount);
    public decimal VariablesAdditions => Variables.Where(v => v.Effect == HrVariableEffect.Addition).Sum(v => v.Amount);
    public decimal VariablesDeductions => Variables.Where(v => v.Effect == HrVariableEffect.Deduction).Sum(v => v.Amount);
}

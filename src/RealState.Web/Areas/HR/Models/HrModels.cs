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
    /// <summary>Geographic location — the centre of the mobile check-in / check-out circle (optional).</summary>
    [Range(-90, 90, ErrorMessage = "خط العرض بين -90 و 90")][Display(Name = "خط العرض (Latitude)")]
    public double? Latitude { get; set; }
    [Range(-180, 180, ErrorMessage = "خط الطول بين -180 و 180")][Display(Name = "خط الطول (Longitude)")]
    public double? Longitude { get; set; }
}

public class HrSettingsVm
{
    public List<Branch> Branches { get; set; } = new();
    /// <summary>Employees per branch.</summary>
    public Dictionary<Guid, int> BranchEmployees { get; set; } = new();
    public List<Department> Departments { get; set; } = new();
    /// <summary>The heads («رئيس قسم») of each department — an employee may head several.</summary>
    public Dictionary<Guid, List<string>> DepartmentHeads { get; set; } = new();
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
    /// <summary>«يرأس الأقسام»: the departments this employee heads (only kept while his job role is «رئيس قسم»).</summary>
    public List<Guid> HeadOfDepartmentIds { get; set; } = new();
    /// <summary>The tenant's «رئيس قسم» role id (the form shows the departments list only for it).</summary>
    public Guid? HeadRoleId { get; set; }
}

/// <summary>An allowed mobile check-in / check-out location of an employee.</summary>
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
    public bool IsActive { get; set; }
}

/// <summary>The employees list's filters (query string).</summary>
public class EmployeeListFilter
{
    /// <summary>"active" | "inactive"; empty = both.</summary>
    public string? Status { get; set; }
    public Guid? BranchId { get; set; }
    public Guid? DepartmentId { get; set; }
    public Guid? JobRoleId { get; set; }
}

public class EmployeeListVm
{
    public List<EmployeeListItem> Rows { get; set; } = new();
    public EmployeeListFilter Filter { get; set; } = new();
    public List<SelectListItem> Branches { get; set; } = new();
    public List<SelectListItem> Departments { get; set; } = new();
    public List<SelectListItem> Roles { get; set; } = new();
}

// ---------- Vacations ----------
public class VacationFormModel
{
    public Guid Id { get; set; }
    [DataType(DataType.Date)][Display(Name = "تاريخ التقديم")] public DateTime ApplyDate { get; set; } = ClientTime.Today;
    [Required(ErrorMessage = "الموظف مطلوب")][Display(Name = "الموظف")] public Guid? EmployeeId { get; set; }
    [Display(Name = "النوع")] public VacationType Type { get; set; }
    [Required][DataType(DataType.Date)][Display(Name = "من")] public DateTime FromDate { get; set; } = ClientTime.Today.AddDays(1);
    [Required][DataType(DataType.Date)][Display(Name = "إلى")] public DateTime ToDate { get; set; } = ClientTime.Today.AddDays(1);
    [StringLength(1000)][Display(Name = "ملاحظات")] public string? Notes { get; set; }
    public List<SelectListItem> Employees { get; set; } = new();
    /// <summary>The user files only for himself (no employee choice).</summary>
    public bool SelfOnly { get; set; }
    /// <summary>Requesting is blocked (no approver) — shown instead of the form.</summary>
    public string? BlockReason { get; set; }
}

/// <summary>What the current user may do with one request row (approval flow).</summary>
public class HrRequestRights
{
    public Guid Id { get; set; }
    public HrRequestStatus Status { get; set; }
    public bool Locked { get; set; }
    public bool CanDecide { get; set; }
    public bool CanModify { get; set; }
}

public class VacationRow : HrRequestRights
{
    public Guid EmployeeId { get; set; }
    public string Employee { get; set; } = string.Empty;
    public string? Department { get; set; }
    public VacationType Type { get; set; }
    public DateTime ApplyDate { get; set; }
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public string? Notes { get; set; }
    public int Days => (ToDate.Date - FromDate.Date).Days + 1;
    public List<HrRequestLog> Logs { get; set; } = new();
}

/// <summary>Shared by the three request lists (vacations, leave requests, missions).</summary>
public class HrRequestListVm
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Q { get; set; }
    public HrRequestStatus? Status { get; set; }
    /// <summary>The user can file a request (for himself or, for HR, anyone).</summary>
    public bool CanCreate { get; set; }
    /// <summary>Why the user can't file his own request now (no approver), shown as an info message.</summary>
    public string? BlockReason { get; set; }
    /// <summary>The user decides some requests (head / all-departments approver) — shows the «بانتظار قرارك» count.</summary>
    public bool IsApprover { get; set; }
    public int PendingForMe { get; set; }
    /// <summary>Not HR and not linked to an employee: nothing to show.</summary>
    public bool NoEmployee { get; set; }
}

public class VacationListVm : HrRequestListVm
{
    public List<VacationRow> Rows { get; set; } = new();
}

// ---------- Leave / permission requests (إذن تأخير/إنصراف) ----------
public class LeaveRequestFormModel
{
    public Guid Id { get; set; }
    [Required(ErrorMessage = "الموظف مطلوب")][Display(Name = "الموظف")] public Guid? EmployeeId { get; set; }
    [Display(Name = "نوع الإذن")] public LeaveRequestType Type { get; set; }
    [DataType(DataType.Date)][Display(Name = "التاريخ")] public DateTime Date { get; set; } = ClientTime.Today;
    [Range(0.01, 24, ErrorMessage = "عدد الساعات بين 0 و 24")][Display(Name = "عدد الساعات")] public decimal Hours { get; set; }
    [StringLength(1000)][Display(Name = "ملاحظات")] public string? Notes { get; set; }
    public List<SelectListItem> Employees { get; set; } = new();
    public bool SelfOnly { get; set; }
    public string? BlockReason { get; set; }
}

public class LeaveRequestRow : HrRequestRights
{
    public Guid EmployeeId { get; set; }
    public string Employee { get; set; } = string.Empty;
    public string? Department { get; set; }
    public LeaveRequestType Type { get; set; }
    public DateTime Date { get; set; }
    public decimal Hours { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<HrRequestLog> Logs { get; set; } = new();
}

public class LeaveRequestListVm : HrRequestListVm
{
    public List<LeaveRequestRow> Rows { get; set; } = new();
}

// ---------- Missions (مأموريات) ----------
public class MissionFormModel
{
    public Guid Id { get; set; }
    [Required(ErrorMessage = "الموظف مطلوب")][Display(Name = "الموظف")] public Guid? EmployeeId { get; set; }
    [Required(ErrorMessage = "وقت البداية مطلوب")][Display(Name = "البداية (التاريخ والوقت)")] public DateTime? StartAt { get; set; }
    [Required(ErrorMessage = "وقت النهاية مطلوب")][Display(Name = "النهاية (التاريخ والوقت)")] public DateTime? EndAt { get; set; }
    [Required(ErrorMessage = "الغرض مطلوب")][StringLength(1000)][Display(Name = "الغرض من المأمورية")] public string Purpose { get; set; } = string.Empty;
    public List<SelectListItem> Employees { get; set; } = new();
    public bool SelfOnly { get; set; }
    public string? BlockReason { get; set; }
}

public class MissionRow : HrRequestRights
{
    public int Number { get; set; }
    public string Code => "MSN-" + Number;
    public Guid EmployeeId { get; set; }
    public string Employee { get; set; } = string.Empty;
    public string? Department { get; set; }
    public DateTime ApplyDate { get; set; }
    public DateTime StartAt { get; set; }
    public DateTime EndAt { get; set; }
    public string Purpose { get; set; } = string.Empty;
    /// <summary>Length as «يوم / ساعة / دقيقة».</summary>
    public string Duration
    {
        get
        {
            var d = EndAt - StartAt;
            if (d <= TimeSpan.Zero) return "—";
            var parts = new List<string>();
            if (d.Days > 0) parts.Add($"{d.Days} يوم");
            if (d.Hours > 0) parts.Add($"{d.Hours} ساعة");
            if (d.Minutes > 0) parts.Add($"{d.Minutes} دقيقة");
            return string.Join(" و", parts);
        }
    }
    public List<HrRequestLog> Logs { get; set; } = new();
}

public class MissionListVm : HrRequestListVm
{
    public List<MissionRow> Rows { get; set; } = new();
}

/// <summary>The accept / refuse popup.</summary>
public class HrDecisionFormModel
{
    public Guid Id { get; set; }
    public string Controller { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public HrRequestStatus Current { get; set; }
    [Display(Name = "القرار")] public HrRequestStatus Status { get; set; } = HrRequestStatus.Accepted;
    [StringLength(1000)][Display(Name = "ملاحظة (اختياري)")] public string? Note { get; set; }
}

/// <summary>The status-log popup.</summary>
public class HrRequestLogVm
{
    public string Title { get; set; } = string.Empty;
    public HrRequestStatus Status { get; set; }
    public bool Locked { get; set; }
    public List<HrRequestLog> Logs { get; set; } = new();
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
    /// <summary>القسم / الموقع (الفرع) — filled for the attendance page only.</summary>
    public string? Department { get; set; }
    public string? Branch { get; set; }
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
    /// <summary>The order of the print.</summary>
    public AttendanceSort Sort { get; set; } = AttendanceSort.Default;
}

/// <summary>
/// The attendance page's «الترتيب» on the server, for the prints and Excel: the column label chosen in the filter bar
/// (sortBy / sortDir, see wwwroot/js/filter-bar.js) or <see cref="BranchAndDepartment"/>. Empty values go last either way and
/// equal ones keep the default order, as on the page.
/// </summary>
public sealed record AttendanceSort(string Column, bool Desc)
{
    public const string BranchAndDepartment = "الموقع + القسم";
    public static readonly AttendanceSort Default = new("", false);
    private static readonly StringComparer Text = StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("ar"), ignoreCase: true);

    public static AttendanceSort Parse(string? sortBy, string? sortDir) =>
        new((sortBy ?? "").Trim(), string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase));

    public bool ByDepartment => Column is "القسم" or BranchAndDepartment;
    public bool ByBranch => Column is "الموقع" or BranchAndDepartment;

    public List<AttendanceDayRow> Order(List<AttendanceDayRow> rows) => Column switch
    {
        "التاريخ" => By(rows, r => r.Date, null).ToList(),
        "الكود" => By(rows, r => r.Code, Text).ToList(),
        "الاسم" => By(rows, r => r.Name, Text).ToList(),
        "القسم" => By(rows, r => r.Department, Text).ToList(),
        "الموقع" => By(rows, r => r.Branch, Text).ToList(),
        BranchAndDepartment => By(By(rows, r => r.Department, Text), r => r.Branch, Text).ToList(),
        "الحضور" => By(rows, r => r.In, null).ToList(),
        "الانصراف" => By(rows, r => r.Out, null).ToList(),
        "إجمالي ساعات العمل" => By(rows, r => r.Worked, null).ToList(),
        _ => rows
    };

    /// <summary>One block per employee: only the employee columns apply; otherwise by name.</summary>
    public List<AttendanceMonthlyEmployee> OrderEmployees(IEnumerable<AttendanceMonthlyEmployee> employees)
    {
        var list = employees.OrderBy(e => e.Name, Text).ToList();
        return Column switch
        {
            "الكود" => By(list, e => e.Code, Text).ToList(),
            "الاسم" => By(list, e => e.Name, Text).ToList(),
            "القسم" => By(list, e => e.Department, Text).ToList(),
            "الموقع" => By(list, e => e.Branch, Text).ToList(),
            BranchAndDepartment => By(By(list, e => e.Department, Text), e => e.Branch, Text).ToList(),
            _ => list
        };
    }

    /// <summary>Stable sort (LINQ's OrderBy is), so sorting by the second key first and then the first gives both.</summary>
    private IEnumerable<T> By<T, TKey>(IEnumerable<T> items, Func<T, TKey> key, IComparer<TKey>? comparer)
    {
        var emptyLast = items.OrderBy(x => key(x) is null or "");
        return Desc ? emptyLast.ThenByDescending(key, comparer) : emptyLast.ThenBy(key, comparer);
    }
}

/// <summary>طباعة شهرية — a block per employee, the days ten per row.</summary>
public class AttendanceMonthlyVm
{
    public string Company { get; set; } = string.Empty;
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public DateTime Today { get; set; }
    public AttendanceSort Sort { get; set; } = AttendanceSort.Default;
    public List<AttendanceMonthlyEmployee> Employees { get; set; } = new();
}

public class AttendanceMonthlyEmployee
{
    public Guid EmployeeId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Department { get; set; }
    public string? Branch { get; set; }
    public Dictionary<DateTime, AttendanceDayRow> Days { get; set; } = new();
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

// ---------------- كشوف الرواتب ----------------

public class SalarySheetRow
{
    public Guid Id { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public string Label { get; set; } = string.Empty;
    public DateTime PeriodFrom { get; set; }
    public DateTime PeriodTo { get; set; }
    public int Employees { get; set; }
    public decimal Total { get; set; }
    public DisbursementStatus Status { get; set; }
    public DateTime? PaidAt { get; set; }
    public decimal PaidTotal { get; set; }
    public decimal Remaining => Math.Max(Total - PaidTotal, 0);
    /// <summary>Fully paid.</summary>
    public bool IsPaid => Status == DisbursementStatus.Disbursed;
    /// <summary>Anything paid on it — it can no longer be recalculated or deleted.</summary>
    public bool HasPayments => Status != DisbursementStatus.NotDisbursed;
}

/// <summary>One expense that paid (part of) a salary sheet.</summary>
public class SalarySheetPaymentRow
{
    public Guid TxnId { get; set; }
    public long Serial { get; set; }
    public DateTime Date { get; set; }
    public string? Safe { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public int Employees { get; set; }
}

public class SalarySheetListVm
{
    public List<SalarySheetRow> Rows { get; set; } = new();
    public int? Year { get; set; }
    public List<int> Years { get; set; } = new();
}

/// <summary>إضافة / تعديل رواتب: the chosen month and its computed lines (read-only), saved as «لم يُصرف».</summary>
public class SalaryBuildVm
{
    /// <summary>Set when re-calculating a saved (unpaid) sheet.</summary>
    public Guid? SheetId { get; set; }
    public int? Year { get; set; }
    public int? Month { get; set; }
    /// <summary>"yyyy-MM" options of the month dropdown (months that already have a sheet are marked).</summary>
    public List<SelectListItem> Months { get; set; } = new();
    public DateTime? PeriodFrom { get; set; }
    public DateTime? PeriodTo { get; set; }
    public int MonthStartDay { get; set; } = 1;
    public string? MonthLabel { get; set; }
    /// <summary>The month already has a sheet (a new one can't be added) — its id, to open it instead.</summary>
    public Guid? ExistingSheetId { get; set; }
    public List<SalarySheetLine> Lines { get; set; } = new();
    public decimal Total => Lines.Sum(l => l.NetSalary);
    public bool IsEdit => SheetId.HasValue;
    /// <summary>«ترتيب حسب» — الكود / القسم / الاسم / الموقع.</summary>
    public SalarySort Sort { get; set; }
}

public class SalarySheetDetailsVm
{
    public SalarySheet Sheet { get; set; } = default!;
    public string Label { get; set; } = string.Empty;
    public List<SalarySheetLine> Lines { get; set; } = new();
    /// <summary>Paid so far per line (from the expenses that paid it).</summary>
    public Dictionary<Guid, decimal> PaidByLine { get; set; } = new();
    /// <summary>The expenses (Expenses page, البند: رواتب) that paid it.</summary>
    public List<SalarySheetPaymentRow> Payments { get; set; } = new();
    public decimal PaidOf(SalarySheetLine l) => PaidByLine.GetValueOrDefault(l.Id);
    public decimal RemainingOf(SalarySheetLine l) => Math.Max(Math.Max(l.NetSalary, 0) - PaidOf(l), 0);
    public decimal Remaining => Math.Max(Sheet.Total - Sheet.PaidTotal, 0);
    /// <summary>«ترتيب حسب» on the page / prints / Excel (within each group when grouped).</summary>
    public SalarySort Sort { get; set; }
    /// <summary>Prints / Excel: «التجميع» — a block per department or per الموقع / الفرع, each with its subtotal.</summary>
    public SalaryGrouping Grouping { get; set; }
    public bool IsGrouped => Grouping != SalaryGrouping.None;
    /// <summary>The group heading's word: «قسم» / «الموقع».</summary>
    public string GroupWord => Grouping == SalaryGrouping.Branch ? "الموقع" : "قسم";

    /// <summary>The lines by the chosen grouping (in the shown order within each), the «بدون …» group last.</summary>
    public IEnumerable<IGrouping<string, SalarySheetLine>> Groups
    {
        get
        {
            var none = Grouping == SalaryGrouping.Branch ? SalaryDepartments.NoBranch : SalaryDepartments.None;
            return Lines.GroupBy(l => (Grouping == SalaryGrouping.Branch ? l.Branch : l.Department) ?? none)
                .OrderBy(g => g.Key == none).ThenBy(g => g.Key);
        }
    }
}

/// <summary>«ترتيب حسب» of the salary lines (the page, the prints and Excel).</summary>
public enum SalarySort
{
    Code = 0,        // الكود
    Department = 1,  // القسم
    Name = 2,        // الاسم
    Branch = 3,      // الموقع
}

/// <summary>How the salary prints / Excel group the employees.</summary>
public enum SalaryGrouping
{
    None = 0,        // بدون تجميع
    Department = 1,  // حسب القسم
    Branch = 2,      // حسب المواقع والفروع
}

public static class SalaryDepartments
{
    public const string None = "بدون قسم";
    public const string NoBranch = "بدون موقع";

    /// <summary>The «group» query value: "dept" / "branch" (also the old "true" = by department).</summary>
    public static SalaryGrouping ParseGrouping(string? value) => value?.ToLowerInvariant() switch
    {
        "dept" or "department" or "true" => SalaryGrouping.Department,
        "branch" => SalaryGrouping.Branch,
        _ => SalaryGrouping.None
    };

    /// <summary>The «sort» query value: "dept" / "name" / "branch" (anything else = by code).</summary>
    public static SalarySort ParseSort(string? value) => value?.ToLowerInvariant() switch
    {
        "dept" or "department" => SalarySort.Department,
        "name" => SalarySort.Name,
        "branch" => SalarySort.Branch,
        _ => SalarySort.Code
    };

    /// <summary>The query value of a sort (for links / hidden fields).</summary>
    public static string SortValue(SalarySort s) => s switch
    {
        SalarySort.Department => "dept", SalarySort.Name => "name", SalarySort.Branch => "branch", _ => "code"
    };

    public static string SortLabel(SalarySort s) => s switch
    {
        SalarySort.Department => "القسم", SalarySort.Name => "الاسم", SalarySort.Branch => "الموقع", _ => "الكود"
    };

    /// <summary>The «ترتيب حسب» options, the chosen one selected.</summary>
    public static List<SelectListItem> SortOptions(SalarySort current) =>
        new[] { SalarySort.Code, SalarySort.Department, SalarySort.Name, SalarySort.Branch }
            .Select(s => new SelectListItem { Value = SortValue(s), Text = SortLabel(s), Selected = s == current }).ToList();

    /// <summary>Lines in the chosen order — the department / الموقع («بدون …» last) or the name first, then the code.</summary>
    public static List<SalarySheetLine> Order(IEnumerable<SalarySheetLine> lines, SalarySort sort) => sort switch
    {
        SalarySort.Department => lines.OrderBy(l => l.Department is null).ThenBy(l => l.Department).ThenBy(l => l.EmployeeCode).ThenBy(l => l.EmployeeName).ToList(),
        SalarySort.Branch => lines.OrderBy(l => l.Branch is null).ThenBy(l => l.Branch).ThenBy(l => l.EmployeeCode).ThenBy(l => l.EmployeeName).ToList(),
        SalarySort.Name => lines.OrderBy(l => l.EmployeeName).ThenBy(l => l.EmployeeCode).ToList(),
        _ => lines.OrderBy(l => l.EmployeeCode).ThenBy(l => l.EmployeeName).ToList()
    };
}

/// <summary>One employee's salary details (the popup / the employee's slip).</summary>
public class SalaryLineDetailsVm
{
    public SalarySheetLine Line { get; set; } = default!;
    public string MonthLabel { get; set; } = string.Empty;
    public DateTime PeriodFrom { get; set; }
    public DateTime PeriodTo { get; set; }
    /// <summary>Saved line (prints from the sheet) vs. a preview while adding the month.</summary>
    public bool IsSaved { get; set; }
    public DisbursementStatus? Status { get; set; }
    public decimal Paid { get; set; }
    public decimal Remaining { get; set; }
}

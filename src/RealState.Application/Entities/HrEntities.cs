using RealState.Application.Common;
using RealState.Application.Enums;

namespace RealState.Application.Entities;

/// <summary>An organizational department (قسم).</summary>
public class Department : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
}

/// <summary>
/// A work location / branch (الموقع / الفرع) every employee is assigned to. Each tenant has the built-in
/// «الموقع الرئيسي» (<see cref="IsDefault"/>) — new employees start on it and it can't be deleted.
/// </summary>
public class Branch : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    /// <summary>Sequential per tenant (1, 2, …) — assigned automatically, shown as <see cref="Code"/>.</summary>
    public int Number { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public bool IsDefault { get; set; }

    /// <summary>
    /// Geographic location (WGS-84 decimal degrees) — the centre of the mobile check-in / check-out circle for the
    /// branch's employees who have geofencing on (each employee sets the allowed radius). Null = not set.
    /// </summary>
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public bool HasLocation => Latitude.HasValue && Longitude.HasValue;

    /// <summary>The branch code, e.g. BR-001.</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string Code => $"BR-{Number:D3}";
}

/// <summary>A job role / title (محاسب، مهندس، ...).</summary>
public class JobRole : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    /// <summary>Employees in this role are salespersons (the only employees assignable to customers).</summary>
    public bool IsSalesperson { get; set; }
    /// <summary>
    /// The built-in «رئيس قسم» role (one per tenant, can't be edited or deleted). An active employee in this role
    /// approves / refuses the requests (vacations, leave requests, missions) of the employees of the departments he
    /// heads (<see cref="DepartmentHead"/>: one or more).
    /// </summary>
    public bool IsDepartmentHead { get; set; }
}

/// <summary>
/// «يرأس قسم»: an employee heading a department. Many-to-many: an employee may head several departments and a
/// department may have several heads. Counts only while the employee is active and in the «رئيس قسم» job role.
/// Existing heads (role «رئيس قسم» + his own department) were carried over by the DepartmentHeadsManyToMany migration.
/// </summary>
public class DepartmentHead : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public Guid DepartmentId { get; set; }
    public Department? Department { get; set; }
}

/// <summary>Per-tenant attendance settings (single row). Daily hours = TimeOut − TimeIn.</summary>
public class AttendanceSetting : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public TimeSpan TimeIn { get; set; } = new(9, 0, 0);
    public TimeSpan TimeOut { get; set; } = new(17, 0, 0);

    /// <summary>Whether overtime is counted.</summary>
    public bool OvertimeEnabled { get; set; }
    /// <summary>Normal working hours that equal one overtime hour.</summary>
    public decimal OvertimeNormalHours { get; set; }

    public decimal DailyHours => (decimal)(TimeOut - TimeIn).TotalHours;
}

/// <summary>A late-arrival deduction rule for one bracket. Seeded once per tenant (4 brackets).</summary>
public class LateDeductionRule : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public LateBracket Bracket { get; set; }
    public DeductionFraction Fraction { get; set; } = DeductionFraction.None;
    public bool IsActive { get; set; }
}

/// <summary>
/// A company employee. Salespersons (Type = Salesperson) are created from the Customers section;
/// the same entity is the HR registry (personal + work data, attachments, vacations, advances, rewards).
/// </summary>
public class Employee : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }

    /// <summary>
    /// Employee code (كود الموظف) — editable and unique per tenant. Left empty on save it takes the employee's Id
    /// (existing employees were filled the same way by the EmployeeCode migration).
    /// </summary>
    public string Code { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public EmployeeType Type { get; set; } = EmployeeType.Salesperson;
    /// <summary>
    /// نشط / غير نشط. An inactive employee is listed on the employees page only (to activate him again): not in HR lists,
    /// choices or new salary sheets. Salary sheets that already include him and company records (tasks, custodies, vouchers) keep him.
    /// </summary>
    public bool IsActive { get; set; } = true;
    public DateTime? HireDate { get; set; } // start date

    /// <summary>The login account created for this employee (default dummy password, no permissions until an admin grants them).</summary>
    public Guid? UserId { get; set; }

    // --- Personal ---
    public DateTime? BirthDate { get; set; }
    public string? Nationality { get; set; }
    public string? NationalId { get; set; }
    public string? AcademicQualification { get; set; }
    public string? CurrentLocation { get; set; }
    public string? AltPhone { get; set; }

    // --- Work ---
    /// <summary>The work location / branch (الموقع / الفرع) — required; existing employees were put on «الموقع الرئيسي».</summary>
    public Guid? BranchId { get; set; }
    public Branch? Branch { get; set; }
    public Guid? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public Guid? JobRoleId { get; set; }
    public JobRole? JobRole { get; set; }
    public EmploymentType EmploymentType { get; set; } = EmploymentType.Permanent;
    public bool SocialInsurance { get; set; }
    public bool MedicalInsurance { get; set; }
    public decimal BasicSalary { get; set; }
    public decimal IncentivesCommissions { get; set; }

    // --- Mobile attendance (التقييد الجغرافي) ---
    /// <summary>
    /// When on, the mobile app may record a check-in / check-out only within <see cref="GeoRadiusMeters"/> of the
    /// location of the employee's <see cref="Branch"/>. Off = the mobile punch is accepted anywhere (its location is
    /// still recorded).
    /// </summary>
    public bool GeoFenceEnabled { get; set; }
    /// <summary>Allowed distance from the branch location, in metres (used when <see cref="GeoFenceEnabled"/>).</summary>
    public int GeoRadiusMeters { get; set; } = 100;

    public ICollection<EmployeeAttachment> Attachments { get; set; } = new List<EmployeeAttachment>();
    /// <summary>The departments this employee heads (used while he is in the «رئيس قسم» role).</summary>
    public ICollection<DepartmentHead> HeadOf { get; set; } = new List<DepartmentHead>();
}

/// <summary>A document attached to an employee (stored in DB).</summary>
public class EmployeeAttachment : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public EmployeeAttachmentKind Kind { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string? ContentType { get; set; }
    public long Size { get; set; }
    public byte[] Data { get; set; } = Array.Empty<byte>();
}

/// <summary>
/// An employee request that goes through the approval flow: «مقدَّم» → «مقبول» / «مرفوض», decided by the head of the
/// employee's department or by a user holding <c>HR.Requests.ApproveAll</c>. Once <see cref="LockAt"/> has come the
/// request is frozen (no edit, delete or status change). Every change is kept in <see cref="HrRequestLog"/>.
/// </summary>
public interface IHrRequest
{
    Guid Id { get; }
    Guid EmployeeId { get; }
    HrRequestStatus Status { get; set; }
    /// <summary>The moment the request starts — from then on it can't be edited, deleted or decided.</summary>
    DateTime LockAt { get; }
}

/// <summary>An employee vacation request.</summary>
public class Vacation : AuditableEntity, ITenantEntity, IHrRequest
{
    public Guid TenantId { get; set; }
    public DateTime ApplyDate { get; set; } = DateTime.Today;
    public Guid EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public VacationType Type { get; set; }
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }

    public string? Notes { get; set; }
    public HrRequestStatus Status { get; set; } = HrRequestStatus.Requested;

    public int Days => (ToDate.Date - FromDate.Date).Days + 1;

    /// <summary>Frozen from the start date on.</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public DateTime LockAt => FromDate.Date;
}

/// <summary>An hourly permission/leave request (طلب إذن) — a late arrival, early leave, or personal permission.</summary>
public class LeaveRequest : AuditableEntity, ITenantEntity, IHrRequest
{
    public Guid TenantId { get; set; }
    public Guid EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public LeaveRequestType Type { get; set; }
    public DateTime Date { get; set; } = DateTime.Today;
    public decimal Hours { get; set; }
    public string? Notes { get; set; }
    public HrRequestStatus Status { get; set; } = HrRequestStatus.Requested;

    /// <summary>
    /// A late / early-leave permission is usually asked for on the day itself, so it stays open until the day ends.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public DateTime LockAt => Date.Date.AddDays(1);
}

/// <summary>An official errand / business trip (مأمورية) of an employee — numbered MSN-{year}{4-digit seq}.</summary>
public class Mission : AuditableEntity, ITenantEntity, IHrRequest
{
    public Guid TenantId { get; set; }
    public int Number { get; set; }
    public DateTime ApplyDate { get; set; }
    public Guid EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    /// <summary>Start / end date and time (user's local time, stored in UTC like every moment).</summary>
    public DateTime StartAt { get; set; }
    public DateTime EndAt { get; set; }
    /// <summary>الغرض من المأمورية.</summary>
    public string Purpose { get; set; } = string.Empty;
    public HrRequestStatus Status { get; set; } = HrRequestStatus.Requested;

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string Code => "MSN-" + Number;

    /// <summary>Frozen from its start time on.</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public DateTime LockAt => StartAt;
}

/// <summary>One line of a request's status log (سجل الحالة): when, which status, by whom.</summary>
public class HrRequestLog : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public HrRequestKind Kind { get; set; }
    public Guid RequestId { get; set; }
    public DateTime At { get; set; }
    public HrRequestStatus Status { get; set; }
    /// <summary>What happened — «تقديم الطلب», «تعديل الطلب», «قبول», «رفض».</summary>
    public string Action { get; set; } = string.Empty;
    public Guid? ByUserId { get; set; }
    public string? ByName { get; set; }
    public string? Note { get; set; }
}

/// <summary>An employee salary advance (سلفة).</summary>
public class Advance : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public int Number { get; set; }              // serial, shown as ADV-####
    public DateTime Date { get; set; } = DateTime.Today;

    public Guid EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public decimal Amount { get; set; }
    public AdvanceRepaymentMethod RepaymentMethod { get; set; }
    public int InstallmentsCount { get; set; }   // for FromSalary
    public DateTime? MonthlyStartDate { get; set; } // for FromSalary
    public string? Notes { get; set; }

    public DisbursementStatus Status { get; set; } = DisbursementStatus.NotDisbursed;
    public Guid? ExpenseTxnId { get; set; }       // the disbursement expense transaction

    public ICollection<AdvanceRepayment> Repayments { get; set; } = new List<AdvanceRepayment>();
}

/// <summary>One repayment installment / cash payment against an advance.</summary>
public class AdvanceRepayment : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid AdvanceId { get; set; }
    public Advance? Advance { get; set; }

    public int SeqNo { get; set; }
    public decimal Amount { get; set; }
    public DateTime? DueDate { get; set; }
    public PayStatus Status { get; set; } = PayStatus.NotPaid;
    public DateTime? PaidDate { get; set; }
    public Guid? IncomeTxnId { get; set; }        // for cash repayment (income)
    /// <summary>The salary sheet that deducted this installment (marked paid with it; released when the sheet is edited / deleted).</summary>
    public Guid? SalarySheetId { get; set; }
}

/// <summary>An employee reward / bonus (مكافأة). Paid once via salary or cash.</summary>
public class Reward : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public int Number { get; set; }              // serial, shown as RWD-####
    public DateTime Date { get; set; } = DateTime.Today;

    public Guid EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public decimal Amount { get; set; }
    public RewardPayVia PayVia { get; set; }
    public string? Notes { get; set; }

    public PayStatus Status { get; set; } = PayStatus.NotPaid;
    public Guid? ExpenseTxnId { get; set; }       // the payout expense transaction (cash)
    /// <summary>A «مع الراتب» reward: the salary sheet that includes it (paid when that sheet is paid).</summary>
    public Guid? SalarySheetId { get; set; }
}

/// <summary>
/// An HR variable type defined in HR settings (المتغيرات) — e.g. خصم، جزاء، بونص، مأمورية — with its effect on the
/// employee's due: addition (+) or deduction (−).
/// </summary>
public class HrVariable : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public HrVariableEffect Effect { get; set; } = HrVariableEffect.Addition;
    /// <summary>Inactive variables stay on old entries but can't be chosen for new ones.</summary>
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
}

/// <summary>A variable recorded for an employee (متغير موظف) — numbered VAR-{year}{4-digit seq}.</summary>
public class EmployeeVariable : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public int Number { get; set; }
    /// <summary>Date and time entered by the user (default now).</summary>
    public DateTime Date { get; set; }

    public Guid EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public Guid HrVariableId { get; set; }
    public HrVariable? Variable { get; set; }
    /// <summary>The variable's effect when the entry was saved — editing the variable later doesn't rewrite history.</summary>
    public HrVariableEffect Effect { get; set; }

    /// <summary>Always positive — the sign comes from <see cref="Effect"/>.</summary>
    public decimal Amount { get; set; }
    public string? Notes { get; set; }
}

/// <summary>
/// Per-tenant salary settings (single row): the salary month start day and how to read the attendance sheet
/// (Excel column letters for code / check in / check out, optional date column, 12- or 24-hour times).
/// Imported sheet rows are linked to employees by <see cref="Employee.Code"/>.
/// </summary>
public class SalarySetting : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    /// <summary>Day of month the salary month starts on (1–28), e.g. 26 → 26/10 … 25/11.</summary>
    public int MonthStartDay { get; set; } = 1;

    /// <summary>Sheet column letters (A, B, … AZ).</summary>
    public string SheetCodeColumn { get; set; } = "A";
    public string SheetCheckInColumn { get; set; } = "B";
    public string SheetCheckOutColumn { get; set; } = "C";
    /// <summary>Optional column letter — when empty the date is read from the check-in / check-out cells (date + time).</summary>
    public string? SheetDateColumn { get; set; }
    public AttendanceTimeFormat SheetTimeFormat { get; set; } = AttendanceTimeFormat.H24;
}

/// <summary>One attendance punch (حضور / انصراف) of an employee on a date — entered manually or imported from the sheet.</summary>
public class AttendanceRecord : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    /// <summary>The employee's code when the punch was recorded (the sheet links by it).</summary>
    public string EmployeeCode { get; set; } = string.Empty;
    /// <summary>The work day (date only).</summary>
    public DateTime Date { get; set; }
    public AttendanceDirection Direction { get; set; }
    /// <summary>Time of day of the punch.</summary>
    public TimeSpan Time { get; set; }
    public AttendanceSource Source { get; set; } = AttendanceSource.Manual;

    // --- Mobile punches (Source = Mobile): where the phone was when it was recorded ---
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    /// <summary>GPS accuracy reported by the phone, in metres.</summary>
    public double? AccuracyMeters { get; set; }
    /// <summary>The branch whose location the punch was checked against (null when the branch had no location).</summary>
    public Guid? GeoBranchId { get; set; }
    /// <summary>Distance from that branch location, in metres.</summary>
    public double? DistanceMeters { get; set; }
}

/// <summary>
/// كشف رواتب شهر — one per salary month (<see cref="Year"/> / <see cref="Month"/>; the period follows إعدادات الرواتب → يوم
/// بداية الشهر). Saved as «لم يُصرف»: posted as an accrual (Dr الرواتب والمكافآت / Cr رواتب مستحقة الدفع + Cr سلف الموظفين for
/// the advance installments it deducts). Paid from the Expenses page (البند: رواتب) → «تم الصرف» (Dr رواتب مستحقة / Cr الخزنة).
/// </summary>
public class SalarySheet : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    /// <summary>The salary month's days (inclusive), from the settings when the sheet was built.</summary>
    public DateTime PeriodFrom { get; set; }
    public DateTime PeriodTo { get; set; }
    /// <summary>Sum of the lines' «الراتب المستحق» — what the payment takes out of the safe.</summary>
    public decimal Total { get; set; }
    /// <summary>لم يُصرف / صُرف جزئيًا / تم الصرف — kept in step with its <see cref="SalarySheetPayment"/> rows.</summary>
    public DisbursementStatus Status { get; set; } = DisbursementStatus.NotDisbursed;
    /// <summary>Sheets paid before partial payments: the one expense that paid it all (its share rows are carried over).</summary>
    public Guid? PaymentTxnId { get; set; }
    /// <summary>The latest payment's date.</summary>
    public DateTime? PaidAt { get; set; }
    /// <summary>Σ of its payments (the expenses that paid its employees).</summary>
    public decimal PaidTotal { get; set; }
    public ICollection<SalarySheetLine> Lines { get; set; } = new List<SalarySheetLine>();
}

/// <summary>
/// One employee's share of a salary payment (an expense, البند: رواتب). An expense can pay one employee, several, or the
/// whole remaining sheet; an employee can be paid in several expenses until their «الراتب المستحق» is covered.
/// </summary>
public class SalarySheetPayment : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid SheetId { get; set; }
    public Guid LineId { get; set; }
    public Guid EmployeeId { get; set; }
    /// <summary>The expense movement (TxnSource.SalaryPayment).</summary>
    public Guid TxnId { get; set; }
    public decimal Amount { get; set; }
    public DateTime PaidAt { get; set; }
}

/// <summary>One employee on a salary sheet — a snapshot taken when the sheet was saved (read-only).</summary>
public class SalarySheetLine : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid SheetId { get; set; }
    public SalarySheet? Sheet { get; set; }
    public Guid EmployeeId { get; set; }
    public string EmployeeCode { get; set; } = string.Empty;
    public string EmployeeName { get; set; } = string.Empty;
    public string? Department { get; set; }
    /// <summary>The employee's الموقع / الفرع when the sheet was saved (prints / Excel can group by it).</summary>
    public string? Branch { get; set; }
    /// <summary>الراتب = الراتب الأساسي + الحوافز والعمولات (both kept for the details).</summary>
    public decimal BasicSalary { get; set; }
    public decimal Incentives { get; set; }
    public decimal Salary { get; set; }
    /// <summary>Hours worked in the period (from attendance) — for information.</summary>
    public decimal WorkingHours { get; set; }
    public int WorkingDays { get; set; }
    /// <summary>متغيرات (+): addition variables + «مع الراتب» rewards.</summary>
    public decimal Additions { get; set; }
    /// <summary>متغيرات (−): deduction variables.</summary>
    public decimal Deductions { get; set; }
    /// <summary>سداد سلفة: «خصم من الراتب» installments due by the period's end.</summary>
    public decimal AdvanceRepayment { get; set; }
    /// <summary>الراتب المستحق = الراتب + الإضافات − الخصومات − سداد السلف.</summary>
    public decimal NetSalary { get; set; }
    public ICollection<SalarySheetItem> Items { get; set; } = new List<SalarySheetItem>();
}

/// <summary>One component behind a line's totals (a variable, a reward, an advance installment) — for the details popup / print.</summary>
public class SalarySheetItem : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid LineId { get; set; }
    public SalarySheetLine? Line { get; set; }
    public SalaryItemKind Kind { get; set; }
    public DateTime? Date { get; set; }
    public string Label { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    /// <summary>The source record (employee variable / reward / advance repayment).</summary>
    public Guid? RefId { get; set; }
}

namespace RealState.Application.Enums;

/// <summary>Employee job type. Salespersons are entered here and reused by the HR module later.</summary>
public enum EmployeeType
{
    Salesperson = 0,
    SalesManager = 1,
    Accountant = 2,
    HrOfficer = 3,
    Other = 4,
}

/// <summary>Employment/contract type of an employee.</summary>
public enum EmploymentType
{
    Permanent = 0,   // دائم
    Temporary = 1,   // مؤقت
    Training = 2,     // تدريب
}

/// <summary>Kind of an employee document/attachment.</summary>
public enum EmployeeAttachmentKind
{
    NationalId = 0,       // بطاقة الرقم القومي
    PersonalImage = 1,    // صورة شخصية
    CriminalRecord = 2,   // فيش وتشبيه
    Qualification = 3,    // مؤهل دراسي
    Cv = 4,               // السيرة الذاتية
    WorkExperience = 5,   // خبرات عمل
    Other = 6,            // أخرى
}

/// <summary>Vacation category.</summary>
public enum VacationType
{
    Sick = 0,        // مرضية
    Normal = 1,      // اعتيادية
    Emergency = 2,   // عارضة/طارئة
}

/// <summary>Kind of an hourly permission/leave request (تأخير / انصراف مبكر / إذن).</summary>
public enum LeaveRequestType
{
    Late = 0,        // تأخير (وصول متأخر)
    EarlyLeave = 1,  // انصراف مبكر
    Personal = 2,    // إذن شخصي
}

/// <summary>Late-arrival brackets used by the deduction rules.</summary>
public enum LateBracket
{
    Upto15 = 0,   // حتى 15 دقيقة
    Upto30 = 1,   // حتى 30 دقيقة
    Upto60 = 2,   // حتى ساعة
    Over60 = 3,   // أكثر من ساعة
}

/// <summary>Deduction size expressed as a fraction of a day's pay (None = no deduction).</summary>
public enum DeductionFraction
{
    None = 0,      // بدون
    Quarter = 1,   // ربع يوم
    Half = 2,      // نصف يوم
    Full = 3,      // يوم كامل
}

/// <summary>How an advance is repaid.</summary>
public enum AdvanceRepaymentMethod
{
    FromSalary = 0,   // خصم من الراتب
    Cash = 1,         // نقدًا
}

/// <summary>Whether the money has left the safe yet.</summary>
public enum DisbursementStatus
{
    NotDisbursed = 0,  // لم يُصرف
    Disbursed = 1,     // تم الصرف
    PartiallyDisbursed = 2,   // صُرف جزئيًا (salary sheets: some employees / amounts paid)
}

/// <summary>Paid / not-paid status for repayments and reward payouts.</summary>
public enum PayStatus
{
    NotPaid = 0,   // لم يُسدَّد
    Paid = 1,      // تم السداد
}

/// <summary>How a reward is paid to the employee.</summary>
public enum RewardPayVia
{
    Salary = 0,   // مع الراتب
    Cash = 1,     // نقدًا
}

/// <summary>Category chosen on an income/expense entry (drives HR advance/reward linkage).</summary>
public enum AccountingEntryKind
{
    General = 0,   // عام
    Advance = 1,   // سلفة
    Reward = 2,    // مكافأة
    Salary = 3,    // رواتب — pays a month's salary sheet (كشف الرواتب)
}

/// <summary>One component behind a salary sheet line (the details of «الراتب المستحق»).</summary>
public enum SalaryItemKind
{
    Addition = 1,          // متغير إضافة (+)
    Deduction = 2,         // متغير خصم (−)
    Reward = 3,            // مكافأة «مع الراتب» (+)
    AdvanceRepayment = 4,  // قسط سلفة «خصم من الراتب» (−)
}

/// <summary>Where a customer came from.</summary>
public enum CustomerSource
{
    Facebook = 0,
    Instagram = 1,
    Google = 2,
    Website = 3,
    Referral = 4,
    WalkIn = 5,
    Other = 6,
    Salesperson = 7, // shown as the top option in the source dropdown
}

/// <summary>How an HR variable (المتغير) affects the employee's due: an addition (+) or a deduction (−).</summary>
public enum HrVariableEffect
{
    Addition = 1,    // إضافة (+)
    Deduction = 2,   // خصم (−)
}

/// <summary>Direction of an attendance punch.</summary>
public enum AttendanceDirection
{
    In = 1,    // حضور
    Out = 2,   // انصراف
}

/// <summary>Clock format of the times in the imported attendance sheet.</summary>
public enum AttendanceTimeFormat
{
    H24 = 24,  // 24 ساعة (17:30)
    H12 = 12,  // 12 ساعة (5:30 PM / م)
}

/// <summary>Where an attendance punch came from.</summary>
public enum AttendanceSource
{
    Manual = 1,   // يدوي
    Sheet = 2,    // من شيت الحضور
    Mobile = 3,   // من تطبيق الموبايل
}

/// <summary>
/// Approval status of an employee request (إجازة / إذن تأخير-انصراف / مأمورية). A new request is «مقدَّم»; the head of the
/// employee's department (or a user with «قبول / رفض الطلبات لكل الأقسام») accepts or refuses it until it starts.
/// </summary>
public enum HrRequestStatus
{
    Requested = 0,   // مقدَّم (بانتظار الموافقة)
    Accepted = 1,    // مقبول
    Refused = 2,     // مرفوض
}

/// <summary>Which kind of employee request a status-log row / notification is about.</summary>
public enum HrRequestKind
{
    Vacation = 1,      // إجازة
    LeaveRequest = 2,  // إذن تأخير / انصراف
    Mission = 3,       // مأمورية
}

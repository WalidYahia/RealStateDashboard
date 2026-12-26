namespace RealState.Application.Enums;

/// <summary>State of an owners / investments document. A posted one is never edited or deleted — it's cancelled by a reversal.</summary>
public enum OwnerDocStatus
{
    Posted = 0,    // مُرحَّل / ساري
    Cancelled = 1, // ملغى (بقيد عكسي)
}

/// <summary>A change of the agreed capital (رأس المال المتفق عليه).</summary>
public enum CapitalChangeType
{
    Founding = 0, // تأسيس
    Increase = 1, // زيادة
    Decrease = 2, // تخفيض
}

/// <summary>What actually moved on an owner's capital account.</summary>
public enum CapitalTxnType
{
    Cash = 0,      // مساهمة نقدية
    InKind = 1,    // مساهمة عينية (أصل ثابت مسجَّل برصيد افتتاحي)
    Refund = 2,    // رد رأس مال نقدًا
    Opening = 3,   // رصيد افتتاحي (رأس مال مدفوع قبل البرنامج)
    Allocate = 4,  // تخصيص من رأس المال غير الموزَّع
}

/// <summary>Money between the company and an owner that is not capital.</summary>
public enum OwnerCashKind
{
    Withdrawal = 0,     // سحب على الجاري
    Deposit = 1,        // إيداع على الجاري
    Advance = 2,        // سلفة على المالك
    AdvanceRepay = 3,   // سداد سلفة من المالك
    Loan = 4,           // قرض من المالك
    LoanRepay = 5,      // سداد قرض للمالك
}

/// <summary>What a partnership / profit rule / distribution applies to.</summary>
public enum OwnerScope
{
    Company = 0,    // الشركة
    Project = 1,    // مشروع
    Investment = 2, // استثمار
    Other = 3,      // أخرى (اتفاقيات الشراكة فقط)
}

public enum PartnerType
{
    Company = 0,  // الشركة
    Owner = 1,    // مالك
    External = 2, // شريك خارجي
}

public enum PartnershipStatus
{
    Active = 0,   // سارية
    Ended = 1,    // منتهية
    Replaced = 2, // حلّت محلها نسخة أحدث
}

public enum PartnerCashKind
{
    Contribution = 0, // مساهمة من الشريك
    Settlement = 1,   // تسوية مدفوعة للشريك
}

/// <summary>Where the profit percentages come from.</summary>
public enum ProfitBasis
{
    Ownership = 0,   // حسب نسب الملكية في تاريخ التوزيع
    Partnership = 1, // حسب اتفاقية الشراكة
    Custom = 2,      // نسب مخصصة
}

public enum DistributionStatus
{
    Draft = 0,         // مسودة
    Approved = 1,      // معتمدة
    PartiallyPaid = 2, // مدفوعة جزئيًا
    Paid = 3,          // مدفوعة
    Cancelled = 4,     // ملغاة
}

/// <summary>Classification of a company investment — it decides the control account (16xx).</summary>
public enum InvestmentClass
{
    Property = 0,     // استثمار عقاري (1610)
    Financial = 1,    // استثمار مالي وحصص (1620)
    JointVenture = 2, // مشروع مشترك (1630)
    Other = 3,        // أخرى (1690)
}

public enum InvestmentStatus
{
    Planned = 0, // مخطط
    Active = 1,  // نشط
    Ended = 2,   // منتهي
}

public enum InvestmentTxnType
{
    Initial = 0,    // مساهمة أولية
    Additional = 1, // مساهمة إضافية
    DirectCost = 2, // تكلفة مباشرة
    Income = 3,     // إيراد
    Expense = 4,    // مصروف
    Refund = 5,     // استرداد من رأس المال المستثمر
    Disposal = 6,   // بيع / استبعاد
    AdjustUp = 7,   // تسوية بالزيادة
    AdjustDown = 8, // تسوية بالنقص
}

public enum OwnerRecordType
{
    Owner = 0,
    Partnership = 1,
    Investment = 2,
    ExternalInvestment = 3,
}

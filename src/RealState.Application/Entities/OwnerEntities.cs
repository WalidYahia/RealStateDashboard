using RealState.Application.Common;
using RealState.Application.Enums;

namespace RealState.Application.Entities;

// الملاك والاستثمارات — owners, capital, ownership percentages, partnerships, profit distributions and investments.
// Ownership %, capital, partnership % and profit % are four separate things: none is ever derived from another silently.

/// <summary>
/// Base of a document of this module that posts to the ledger. It posts when saved and is never edited or deleted after:
/// cancelling keeps it, posts the mirror entry (<see cref="CancelEntryId"/>) and, for cash, an opposite voucher.
/// </summary>
public abstract class OwnerMoneyDoc : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    /// <summary>{year}{4-digit seq} per tenant and document type.</summary>
    public int Number { get; set; }
    /// <summary>Date + time entered by the user; the voucher and the entry take it.</summary>
    public DateTime Date { get; set; }
    public decimal Amount { get; set; }
    public string? Notes { get; set; }

    public Guid? SafeId { get; set; }
    public Guid? SafeTransactionId { get; set; }
    public Guid? JournalEntryId { get; set; }

    public OwnerDocStatus Status { get; set; } = OwnerDocStatus.Posted;
    public DateTime? CancelledOn { get; set; }
    public string? CancelledBy { get; set; }
    public string? CancelReason { get; set; }
    public Guid? CancelTransactionId { get; set; }
    public Guid? CancelEntryId { get; set; }
}

/// <summary>A company owner (مالك). Deactivated rather than deleted once anything refers to them.</summary>
public class CompanyOwner : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? NationalId { get; set; }
    public string? Email { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>The owner's employee record, when they also work in the company.</summary>
    public Guid? EmployeeId { get; set; }
}

/// <summary>A change of the agreed capital (تأسيس / زيادة / تخفيض), split per owner. A commitment only — no journal entry.</summary>
public class CompanyCapitalChange : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public int Number { get; set; }
    public DateTime Date { get; set; }
    public CapitalChangeType Type { get; set; }
    /// <summary>Always positive; a <see cref="CapitalChangeType.Decrease"/> takes it off the agreed capital.</summary>
    public decimal Amount { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public OwnerDocStatus Status { get; set; } = OwnerDocStatus.Posted;
    public string? CancelReason { get; set; }
    public ICollection<OwnerCapitalCommitment> Lines { get; set; } = new List<OwnerCapitalCommitment>();
}

public class OwnerCapitalCommitment : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid CapitalChangeId { get; set; }
    public CompanyCapitalChange? Change { get; set; }
    public Guid OwnerId { get; set; }
    public CompanyOwner? Owner { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>Capital actually paid in / returned by an owner (numbered CAP-…).</summary>
public class OwnerCapitalTransaction : OwnerMoneyDoc
{
    public Guid OwnerId { get; set; }
    public CompanyOwner? Owner { get; set; }
    public CapitalTxnType Type { get; set; }
    /// <summary>The asset of an in-kind contribution.</summary>
    public Guid? FixedAssetId { get; set; }
}

/// <summary>
/// The full ownership split from a date on (نسب الملكية): its lines total 100%. The latest one not cancelled on or before a
/// date is the ownership on that date, so periods can't overlap and history stays readable.
/// </summary>
public class OwnershipChange : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public int Number { get; set; }
    public DateTime EffectiveDate { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public OwnerDocStatus Status { get; set; } = OwnerDocStatus.Posted;
    public string? CancelReason { get; set; }
    public ICollection<OwnershipChangeLine> Lines { get; set; } = new List<OwnershipChangeLine>();
}

public class OwnershipChangeLine : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid OwnershipChangeId { get; set; }
    public OwnershipChange? Change { get; set; }
    public Guid OwnerId { get; set; }
    public CompanyOwner? Owner { get; set; }
    public decimal Percentage { get; set; }
}

/// <summary>Withdrawals, deposits, advances and loans between the company and an owner (OWD-…). Never capital.</summary>
public class OwnerCashMovement : OwnerMoneyDoc
{
    public Guid OwnerId { get; set; }
    public CompanyOwner? Owner { get; set; }
    public OwnerCashKind Kind { get; set; }
}

/// <summary>A partner who isn't an owner (شريك خارجي).</summary>
public class ExternalPartner : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>
/// A partnership on one project / investment (PTN-…). Agreements aren't edited: a new version replaces the old one from its
/// effective date and the old one stays readable. No journal entry.
/// </summary>
public class PartnershipAgreement : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public int Number { get; set; }
    public int Version { get; set; } = 1;
    public Guid? PreviousVersionId { get; set; }
    public string Name { get; set; } = string.Empty;
    public OwnerScope Scope { get; set; } = OwnerScope.Project;
    public Guid? ProjectId { get; set; }
    public Guid? InvestmentId { get; set; }
    public DateTime AgreementDate { get; set; }
    public DateTime EffectiveFrom { get; set; }
    /// <summary>Last day it applies (null = open).</summary>
    public DateTime? EffectiveTo { get; set; }
    public PartnershipStatus Status { get; set; } = PartnershipStatus.Active;
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public ICollection<PartnershipMember> Members { get; set; } = new List<PartnershipMember>();
}

public class PartnershipMember : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid AgreementId { get; set; }
    public PartnershipAgreement? Agreement { get; set; }
    public PartnerType PartnerType { get; set; }
    public Guid? OwnerId { get; set; }
    public Guid? ExternalPartnerId { get; set; }
    public decimal CapitalCommitment { get; set; }
    public decimal PartnershipPct { get; set; }
    /// <summary>Profit / loss shares; the partnership % unless agreed otherwise.</summary>
    public decimal ProfitPct { get; set; }
    public decimal LossPct { get; set; }
}

/// <summary>An external partner's money in (مساهمة) or out (تسوية) on a partnership (PTC-…).</summary>
public class PartnerCashMovement : OwnerMoneyDoc
{
    public Guid AgreementId { get; set; }
    public PartnershipAgreement? Agreement { get; set; }
    public Guid ExternalPartnerId { get; set; }
    public ExternalPartner? Partner { get; set; }
    public PartnerCashKind Kind { get; set; }
}

/// <summary>A rule for splitting profit (اتفاقية توزيع أرباح) over a scope and period. No journal entry.</summary>
public class ProfitSharingAgreement : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public OwnerScope Scope { get; set; }
    public Guid? ProjectId { get; set; }
    public Guid? InvestmentId { get; set; }
    public ProfitBasis Basis { get; set; }
    public Guid? PartnershipAgreementId { get; set; }
    public DateTime EffectiveFrom { get; set; }
    public DateTime? EffectiveTo { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public ICollection<ProfitSharingMember> Members { get; set; } = new List<ProfitSharingMember>();
}

/// <summary>A share of a <see cref="ProfitBasis.Custom"/> rule.</summary>
public class ProfitSharingMember : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid AgreementId { get; set; }
    public ProfitSharingAgreement? Agreement { get; set; }
    public PartnerType PartnerType { get; set; }
    public Guid? OwnerId { get; set; }
    public Guid? ExternalPartnerId { get; set; }
    public decimal Percentage { get; set; }
}

/// <summary>
/// A decision to distribute profit (DIV-…): a draft until approved. Approving freezes its lines and posts
/// Dr الأرباح المحتجزة / Cr توزيعات أرباح مستحقة per beneficiary; lines are then paid in one or more payments.
/// </summary>
public class ProfitDistribution : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public int Number { get; set; }
    /// <summary>The financial (calendar) year the profit belongs to.</summary>
    public int Year { get; set; }
    public DateTime Date { get; set; }
    public OwnerScope Scope { get; set; }
    public Guid? ProjectId { get; set; }
    public Guid? InvestmentId { get; set; }
    public Guid? SharingAgreementId { get; set; }
    /// <summary>What the system suggested when the draft was saved (retained earnings / the project's undistributed profit).</summary>
    public decimal SuggestedAmount { get; set; }
    /// <summary>The amount the user approves for distribution.</summary>
    public decimal Amount { get; set; }
    public string? Notes { get; set; }
    public DistributionStatus Status { get; set; } = DistributionStatus.Draft;
    public DateTime? ApprovedAt { get; set; }
    public string? ApprovedBy { get; set; }
    public Guid? JournalEntryId { get; set; }
    public DateTime? CancelledOn { get; set; }
    public string? CancelReason { get; set; }
    public Guid? CancelEntryId { get; set; }
    public ICollection<ProfitDistributionLine> Lines { get; set; } = new List<ProfitDistributionLine>();
}

public class ProfitDistributionLine : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid DistributionId { get; set; }
    public ProfitDistribution? Distribution { get; set; }
    /// <summary>A <see cref="PartnerType.Company"/> line is the company's own share: it stays in retained earnings.</summary>
    public PartnerType PartnerType { get; set; }
    public Guid? OwnerId { get; set; }
    public Guid? ExternalPartnerId { get; set; }
    /// <summary>The percentage as it was on the distribution date.</summary>
    public decimal Percentage { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Σ its payments that aren't cancelled (kept here so two payments at once can't overpay the line).</summary>
    public decimal PaidAmount { get; set; }
}

/// <summary>A payment of a distribution line (DVP-…).</summary>
public class ProfitDistributionPayment : OwnerMoneyDoc
{
    public Guid LineId { get; set; }
    public ProfitDistributionLine? Line { get; set; }
}

/// <summary>
/// Money the company put into something outside its normal activity (CIV-…). Buildings bought for resale stay in Projects
/// and property the company uses stays in Fixed assets, so nothing is booked twice.
/// </summary>
public class CompanyInvestment : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public int Number { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>Decides the control account; fixed once anything is posted.</summary>
    public InvestmentClass Classification { get; set; }
    public Guid? ProjectId { get; set; }
    public DateTime StartDate { get; set; }
    /// <summary>For information only.</summary>
    public string? ExpectedReturn { get; set; }
    public InvestmentStatus Status { get; set; } = InvestmentStatus.Active;
    public string? Notes { get; set; }
}

/// <summary>A movement on a company investment (IVT-…).</summary>
public class InvestmentTransaction : OwnerMoneyDoc
{
    public Guid InvestmentId { get; set; }
    public CompanyInvestment? Investment { get; set; }
    public InvestmentTxnType Type { get; set; }
    /// <summary>What this movement did to the carrying value (+ / −). A disposal takes off the cost of the part sold.</summary>
    public decimal CarryingChange { get; set; }
    /// <summary>What it did to the investment's result: income, −expense, or a disposal / adjustment gain or loss.</summary>
    public decimal ResultChange { get; set; }
}

/// <summary>
/// An investment an owner holds outside the company (EXT-…). Information only: it has no accounts and never posts anything,
/// and only users with its own permission ever see it.
/// </summary>
public class ExternalOwnerInvestment : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public int Number { get; set; }
    public Guid OwnerId { get; set; }
    public CompanyOwner? Owner { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Type { get; set; }
    public string? ExternalEntity { get; set; }
    public DateTime? Date { get; set; }
    public decimal InitialAmount { get; set; }
    public decimal? ParticipationPct { get; set; }
    public string? ExpectedReturn { get; set; }
    public InvestmentStatus Status { get; set; } = InvestmentStatus.Active;
    public string? Notes { get; set; }
    public ICollection<ExternalInvestmentPartner> Partners { get; set; } = new List<ExternalInvestmentPartner>();
}

public class ExternalInvestmentPartner : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid InvestmentId { get; set; }
    public ExternalOwnerInvestment? Investment { get; set; }
    public string PartnerName { get; set; } = string.Empty;
    public decimal? Percentage { get; set; }
    public string? Notes { get; set; }
}

/// <summary>
/// The closing of a calendar year (إقفال السنة): one entry dated 31 December that zeroes the year's revenue and expense
/// accounts into «الأرباح المحتجزة». Reopening reverses it on the same date.
/// </summary>
public class YearClosing : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public int Year { get; set; }
    /// <summary>The profit (+) or loss (−) moved to retained earnings.</summary>
    public decimal NetProfit { get; set; }
    public Guid? JournalEntryId { get; set; }
    public OwnerDocStatus Status { get; set; } = OwnerDocStatus.Posted;
    public string? CancelReason { get; set; }
    public Guid? CancelEntryId { get; set; }
}

/// <summary>A file attached to an owner, partnership or investment, stored in the database.</summary>
public class OwnerAttachment : AuditableEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public OwnerRecordType RecordType { get; set; }
    public Guid RecordId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string? ContentType { get; set; }
    public long Size { get; set; }
    public byte[] Data { get; set; } = Array.Empty<byte>();
}

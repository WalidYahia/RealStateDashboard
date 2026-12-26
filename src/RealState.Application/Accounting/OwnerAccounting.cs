using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;

namespace RealState.Application.Accounting;

/// <summary>A beneficiary's share of a profit, resolved from ownership, a partnership or a custom rule.</summary>
public sealed record ProfitShare(PartnerType Type, Guid? OwnerId, Guid? ExternalPartnerId, decimal Percentage);

/// <summary>A calendar year's result: its net profit without closing entries, and what is still on revenue / expense accounts.</summary>
public sealed record YearResult(int Year, decimal Revenue, decimal Expense, decimal Remaining, bool HasOpen)
{
    public decimal NetProfit => Revenue - Expense;
}

/// <summary>
/// Posts the owners / investments documents through the accounting engine. Each owner, partner and investment has its own
/// account under a control account, one kind per balance (capital, current, advances, loans, dividends) so they never mix.
/// Cancelling posts the mirror entry and an opposite voucher; nothing is removed. No method here calls SaveChanges.
/// </summary>
public interface IOwnerAccounting
{
    LedgerLine Capital(CompanyOwner o);
    LedgerLine Current(CompanyOwner o);
    LedgerLine Advance(CompanyOwner o);
    LedgerLine Loan(CompanyOwner o);
    LedgerLine OwnerDividend(CompanyOwner o);
    LedgerLine PartnerDividend(ExternalPartner p);
    LedgerLine PartnerCurrent(ExternalPartner p);
    LedgerLine InvestmentAccount(CompanyInvestment i);

    /// <summary>Cash document: a voucher on the safe, and one entry of the cash line and <paramref name="others"/>.
    /// The project goes on the entry lines only: a voucher charged to a project counts as its expense in the profits report.</summary>
    Task PostCashAsync(OwnerMoneyDoc doc, TxnType type, TxnSource source, decimal cash, string description,
        IReadOnlyList<LedgerLine> others, Guid? projectId = null, CancellationToken ct = default);

    /// <summary>Non-cash document.</summary>
    Task PostEntryAsync(OwnerMoneyDoc doc, string source, string description, IReadOnlyList<LedgerLine> lines, CancellationToken ct = default);

    /// <summary>Reverses a posted document on <paramref name="on"/>: mirror entry + opposite voucher; marks it cancelled.</summary>
    Task CancelAsync(OwnerMoneyDoc doc, DateTime on, string reason, string? by, CancellationToken ct = default);

    /// <summary>The mirror of a saved entry, linked to it by <see cref="JournalEntry.ReversalOfId"/>.</summary>
    Task<JournalEntry> ReverseEntryAsync(Guid entryId, DateTime on, string reason, string? sourceType, Guid? sourceId, CancellationToken ct = default);

    /// <summary>Credit − debit of the accounts of the kind, per entity.</summary>
    Task<Dictionary<Guid, decimal>> CreditBalancesAsync(string subKind, CancellationToken ct = default);

    /// <summary>Credit − debit of one account by code (0 when it doesn't exist yet).</summary>
    Task<decimal> CreditBalanceAsync(string code, CancellationToken ct = default);

    Task<List<OwnershipChangeLine>> OwnershipOnAsync(DateTime date, CancellationToken ct = default);

    /// <summary>The version of the scope's partnership that applies on a date.</summary>
    Task<PartnershipAgreement?> PartnershipOnAsync(OwnerScope scope, Guid? projectId, Guid? investmentId, DateTime date, CancellationToken ct = default);

    /// <summary>Who shares a profit on a date under the given rule (null rule: ownership for the company, else the partnership).
    /// Throws with an Arabic reason when nothing applies.</summary>
    Task<List<ProfitShare>> SharesAsync(OwnerScope scope, Guid? projectId, Guid? investmentId, ProfitSharingAgreement? rule, DateTime date, CancellationToken ct = default);

    Task<List<YearResult>> YearsAsync(CancellationToken ct = default);
    Task<YearClosing> CloseYearAsync(int year, CancellationToken ct = default);
    Task ReopenYearAsync(YearClosing closing, string reason, CancellationToken ct = default);
}

public sealed class OwnerAccounting : IOwnerAccounting
{
    public const string CapitalKind = "OwnerCapital";
    public const string CurrentKind = "OwnerCurrent";
    public const string AdvanceKind = "OwnerAdvance";
    public const string LoanKind = "OwnerLoan";
    public const string OwnerDividendKind = "OwnerDividend";
    public const string PartnerDividendKind = "PartnerDividend";
    public const string PartnerCurrentKind = "PartnerCurrent";
    public const string InvestmentKind = "Investment";

    private readonly IApplicationDbContext _db;
    private readonly IAccountingEngine _engine;
    private readonly IAccountingService _accounting;

    public OwnerAccounting(IApplicationDbContext db, IAccountingEngine engine, IAccountingService accounting)
    {
        _db = db; _engine = engine; _accounting = accounting;
    }

    private static LedgerLine Sub(string code, string kind, Guid id, string name) => new(code, 0, 0, SubKind: kind, SubRefId: id, SubName: name);
    public LedgerLine Capital(CompanyOwner o) => Sub(LedgerAccounts.OwnerCapital, CapitalKind, o.Id, $"رأس مال — {o.Name}");
    public LedgerLine Current(CompanyOwner o) => Sub(LedgerAccounts.OwnersCurrent, CurrentKind, o.Id, $"جاري — {o.Name}");
    public LedgerLine Advance(CompanyOwner o) => Sub(LedgerAccounts.OwnerAdvances, AdvanceKind, o.Id, $"سلف — {o.Name}");
    public LedgerLine Loan(CompanyOwner o) => Sub(LedgerAccounts.OwnerLoans, LoanKind, o.Id, $"قرض — {o.Name}");
    public LedgerLine OwnerDividend(CompanyOwner o) => Sub(LedgerAccounts.DividendsPayable, OwnerDividendKind, o.Id, $"توزيعات — {o.Name}");
    public LedgerLine PartnerDividend(ExternalPartner p) => Sub(LedgerAccounts.DividendsPayable, PartnerDividendKind, p.Id, $"توزيعات — {p.Name}");
    public LedgerLine PartnerCurrent(ExternalPartner p) => Sub(LedgerAccounts.PartnersCurrent, PartnerCurrentKind, p.Id, $"جاري شريك — {p.Name}");
    public LedgerLine InvestmentAccount(CompanyInvestment i) => Sub(ControlOf(i.Classification), InvestmentKind, i.Id, $"CIV-{i.Number} — {i.Name}");

    public static string ControlOf(InvestmentClass c) => c switch
    {
        InvestmentClass.Property => LedgerAccounts.InvestmentProperty,
        InvestmentClass.Financial => LedgerAccounts.FinancialInvestments,
        InvestmentClass.JointVenture => LedgerAccounts.JointVentures,
        _ => LedgerAccounts.OtherInvestments
    };

    public async Task PostCashAsync(OwnerMoneyDoc doc, TxnType type, TxnSource source, decimal cash, string description,
        IReadOnlyList<LedgerLine> others, Guid? projectId = null, CancellationToken ct = default)
    {
        var safeId = doc.SafeId ?? throw new InvalidOperationException("اختر الخزنة.");
        var txn = await _accounting.AddVoucherAsync(safeId, type, source, cash, doc.Date, description, ct);
        var safeName = await _db.Safes.Where(s => s.Id == safeId).Select(s => s.Name).FirstOrDefaultAsync(ct);
        var cashLine = new LedgerLine(LedgerAccounts.CashAndBanks, type == TxnType.Income ? cash : 0, type == TxnType.Income ? 0 : cash,
            description, SubKind: "Safe", SubRefId: safeId, SubName: safeName, ProjectId: projectId);
        var lines = others.Select(l => l with { Memo = l.Memo ?? description, ProjectId = l.ProjectId ?? projectId }).ToList();
        if (type == TxnType.Income) lines.Insert(0, cashLine); else lines.Add(cashLine);   // debit side first
        var entry = await _engine.PostAsync(doc.Date, description, "SafeTransaction", txn.Id, lines, ct);
        doc.SafeTransactionId = txn.Id;
        doc.JournalEntryId = entry.Id;
    }

    public async Task PostEntryAsync(OwnerMoneyDoc doc, string source, string description, IReadOnlyList<LedgerLine> lines, CancellationToken ct = default)
    {
        var entry = await _engine.PostAsync(doc.Date, description, source, doc.Id, lines.Select(l => l with { Memo = l.Memo ?? description }).ToList(), ct);
        doc.JournalEntryId = entry.Id;
    }

    public async Task CancelAsync(OwnerMoneyDoc doc, DateTime on, string reason, string? by, CancellationToken ct = default)
    {
        if (doc.Status == OwnerDocStatus.Cancelled) throw new InvalidOperationException("هذه الحركة ملغاة بالفعل.");
        if (on.Date < doc.Date.Date) throw new InvalidOperationException("تاريخ الإلغاء لا يسبق تاريخ الحركة.");
        SafeTransaction? opposite = null;
        if (doc.SafeTransactionId is Guid txnId)
        {
            var txn = await _db.SafeTransactions.FirstOrDefaultAsync(t => t.Id == txnId, ct)
                      ?? throw new InvalidOperationException("سند الحركة غير موجود.");
            opposite = await _accounting.AddVoucherAsync(txn.SafeId, txn.Type == TxnType.Income ? TxnType.Expense : TxnType.Income,
                txn.Source, txn.Amount, on, $"إلغاء: {txn.Description} — {reason}", ct);
            doc.CancelTransactionId = opposite.Id;
        }
        if (doc.JournalEntryId is Guid entryId)
        {
            var source = opposite is not null ? "SafeTransaction"
                : await _db.JournalEntries.Where(e => e.Id == entryId).Select(e => e.SourceType).FirstOrDefaultAsync(ct);
            doc.CancelEntryId = (await ReverseEntryAsync(entryId, on, reason, source, opposite?.Id ?? doc.Id, ct)).Id;
        }
        doc.Status = OwnerDocStatus.Cancelled;
        doc.CancelledOn = on;
        doc.CancelReason = reason;
        doc.CancelledBy = by;
    }

    public async Task<JournalEntry> ReverseEntryAsync(Guid entryId, DateTime on, string reason, string? sourceType, Guid? sourceId, CancellationToken ct = default)
    {
        var entry = await _db.JournalEntries.FirstOrDefaultAsync(e => e.Id == entryId, ct)
                    ?? throw new InvalidOperationException("قيد الحركة غير موجود.");
        var lines = await _db.JournalLines.Where(l => l.JournalEntryId == entryId).ToListAsync(ct);
        var reversal = await _engine.PostByIdsAsync(on, $"قيد عكسي للقيد {entry.Number}: {entry.Description} — {reason}", sourceType,
            lines.Select(l => (l.AccountId, l.Credit, l.Debit, l.Memo)).ToList(), ct, sourceId);
        reversal.ReversalOfId = entryId;
        foreach (var (line, old) in reversal.Lines.Zip(lines)) { line.ProjectId = old.ProjectId; }
        return reversal;
    }

    public async Task<Dictionary<Guid, decimal>> CreditBalancesAsync(string subKind, CancellationToken ct = default) =>
        await (from l in _db.JournalLines
               join a in _db.Accounts on l.AccountId equals a.Id
               where a.SubKind == subKind && a.SubRefId != null
               group l by a.SubRefId!.Value into g
               select new { g.Key, Sum = g.Sum(x => x.Credit - x.Debit) }).ToDictionaryAsync(x => x.Key, x => x.Sum, ct);

    public async Task<decimal> CreditBalanceAsync(string code, CancellationToken ct = default) =>
        await (from l in _db.JournalLines
               join a in _db.Accounts on l.AccountId equals a.Id
               where a.Code == code
               select (decimal?)(l.Credit - l.Debit)).SumAsync(ct) ?? 0m;

    public async Task<List<OwnershipChangeLine>> OwnershipOnAsync(DateTime date, CancellationToken ct = default)
    {
        var end = date.Date.AddDays(1);
        var id = await _db.OwnershipChanges.Where(c => c.Status == OwnerDocStatus.Posted && c.EffectiveDate < end)
            .OrderByDescending(c => c.EffectiveDate).ThenByDescending(c => c.Number).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct);
        return id is null ? new() : await _db.OwnershipChangeLines.Where(l => l.OwnershipChangeId == id).OrderByDescending(l => l.Percentage).ToListAsync(ct);
    }

    public async Task<PartnershipAgreement?> PartnershipOnAsync(OwnerScope scope, Guid? projectId, Guid? investmentId, DateTime date, CancellationToken ct = default)
    {
        var day = date.Date; var end = day.AddDays(1);
        return await _db.PartnershipAgreements.Include(a => a.Members)
            .Where(a => a.Scope == scope && a.ProjectId == projectId && a.InvestmentId == investmentId
                        && a.EffectiveFrom < end && (a.EffectiveTo == null || a.EffectiveTo >= day))
            .OrderByDescending(a => a.EffectiveFrom).ThenByDescending(a => a.Version).FirstOrDefaultAsync(ct);
    }

    public async Task<List<ProfitShare>> SharesAsync(OwnerScope scope, Guid? projectId, Guid? investmentId, ProfitSharingAgreement? rule, DateTime date, CancellationToken ct = default)
    {
        var basis = rule?.Basis ?? (scope == OwnerScope.Company ? ProfitBasis.Ownership : ProfitBasis.Partnership);
        switch (basis)
        {
            case ProfitBasis.Custom:
                return (await _db.ProfitSharingMembers.Where(m => m.AgreementId == rule!.Id).OrderByDescending(m => m.Percentage).ToListAsync(ct))
                    .Select(m => new ProfitShare(m.PartnerType, m.OwnerId, m.ExternalPartnerId, m.Percentage)).ToList();
            case ProfitBasis.Partnership:
                var agreement = await PartnershipOnAsync(scope, projectId, investmentId, date, ct)
                    ?? throw new InvalidOperationException("لا توجد اتفاقية شراكة سارية في هذا التاريخ — سجّلها من «اتفاقيات الشراكة» أو اختر قاعدة توزيع أخرى.");
                return agreement.Members.Where(m => m.ProfitPct > 0).OrderByDescending(m => m.ProfitPct)
                    .Select(m => new ProfitShare(m.PartnerType, m.OwnerId, m.ExternalPartnerId, m.ProfitPct)).ToList();
            default:
                var lines = await OwnershipOnAsync(date, ct);
                if (lines.Count == 0) throw new InvalidOperationException("لا توجد نسب ملكية مسجَّلة في هذا التاريخ — سجّلها من «نسب الملكية» أولًا.");
                return lines.Select(l => new ProfitShare(PartnerType.Owner, l.OwnerId, null, l.Percentage)).ToList();
        }
    }

    // ---------- Year end ----------
    private static (DateTime From, DateTime To) Bounds(int year) => (new DateTime(year, 1, 1), new DateTime(year + 1, 1, 1));

    private async Task<List<(Guid AccountId, AccountType Type, decimal Net, decimal NetBeforeClosing)>> ResultAccountsAsync(int year, CancellationToken ct)
    {
        var (from, to) = Bounds(year);
        var rows = await (from l in _db.JournalLines
                          join e in _db.JournalEntries on l.JournalEntryId equals e.Id
                          join a in _db.Accounts on l.AccountId equals a.Id
                          where e.Date >= @from && e.Date < to && (a.Type == AccountType.Revenue || a.Type == AccountType.Expense)
                          group new { l, e } by new { a.Id, a.Type } into g
                          select new
                          {
                              g.Key.Id, g.Key.Type, Net = g.Sum(x => x.l.Credit - x.l.Debit),
                              Closing = g.Sum(x => x.e.SourceType == AccountingSources.YearClose ? x.l.Credit - x.l.Debit : 0m)
                          }).ToListAsync(ct);
        return rows.Select(r => (r.Id, r.Type, r.Net, r.Net - r.Closing)).ToList();
    }

    public async Task<List<YearResult>> YearsAsync(CancellationToken ct = default)
    {
        var first = await _db.JournalEntries.MinAsync(e => (DateTime?)e.Date, ct);
        var last = await _db.JournalEntries.MaxAsync(e => (DateTime?)e.Date, ct);
        var result = new List<YearResult>();
        if (first is null || last is null) return result;
        for (var y = last.Value.Year; y >= first.Value.Year; y--)
        {
            var rows = await ResultAccountsAsync(y, ct);
            result.Add(new YearResult(y, rows.Where(r => r.Type == AccountType.Revenue).Sum(r => r.NetBeforeClosing),
                -rows.Where(r => r.Type == AccountType.Expense).Sum(r => r.NetBeforeClosing), rows.Sum(r => r.Net), rows.Any(r => Math.Round(r.Net, 2) != 0m)));
        }
        return result;
    }

    public async Task<YearClosing> CloseYearAsync(int year, CancellationToken ct = default)
    {
        var rows = (await ResultAccountsAsync(year, ct)).Where(r => Math.Round(r.Net, 2) != 0m).ToList();
        if (rows.Count == 0) throw new InvalidOperationException($"لا توجد أرصدة إيرادات أو مصروفات تحتاج إقفالًا في سنة {year}.");
        var net = rows.Sum(r => r.Net);
        var closing = new YearClosing { Year = year, NetProfit = net };
        var desc = $"إقفال السنة المالية {year} — ترحيل {(net >= 0 ? "صافي الربح" : "صافي الخسارة")} إلى الأرباح المحتجزة";
        var lines = rows.Select(r => (r.AccountId, r.Net > 0 ? r.Net : 0m, r.Net < 0 ? -r.Net : 0m, (string?)desc)).ToList();
        if (Math.Round(net, 2) != 0m)
        {
            var retained = await _engine.ResolveAccountAsync(LedgerAccounts.RetainedEarnings, null, null, null, ct);
            lines.Add((retained.Id, net < 0 ? -net : 0m, net > 0 ? net : 0m, desc));
        }
        var entry = await _engine.PostByIdsAsync(new DateTime(year, 12, 31, 23, 59, 0), desc, AccountingSources.YearClose, lines, ct, closing.Id);
        closing.JournalEntryId = entry.Id;
        _db.YearClosings.Add(closing);
        return closing;
    }

    public async Task ReopenYearAsync(YearClosing closing, string reason, CancellationToken ct = default)
    {
        if (closing.Status == OwnerDocStatus.Cancelled) throw new InvalidOperationException("هذا الإقفال ملغى بالفعل.");
        var entry = await ReverseEntryAsync(closing.JournalEntryId!.Value, new DateTime(closing.Year, 12, 31, 23, 59, 0), reason, AccountingSources.YearClose, closing.Id, ct);
        closing.CancelEntryId = entry.Id;
        closing.CancelReason = reason;
        closing.Status = OwnerDocStatus.Cancelled;
    }
}

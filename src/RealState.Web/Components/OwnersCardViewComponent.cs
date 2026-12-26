using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Accounting;
using RealState.Application.Common;
using RealState.Application.Enums;
using RealState.Application.Interfaces;

namespace RealState.Web.Components;

public sealed record OwnersCardVm(int Owners, decimal Capital, decimal Current, decimal Retained, decimal DividendsDue, decimal Investments);

/// <summary>The dashboard's owners & investments figures — only for holders of OwnersReports.View, and once an owner exists.</summary>
public class OwnersCardViewComponent : ViewComponent
{
    private readonly IApplicationDbContext _db;
    private readonly IOwnerAccounting _own;
    public OwnersCardViewComponent(IApplicationDbContext db, IOwnerAccounting own) { _db = db; _own = own; }

    public async Task<IViewComponentResult> InvokeAsync()
    {
        if (!UserClaimsPrincipal.Can(PermissionNames.OwnersReportsView)) return Content(string.Empty);
        var owners = await _db.CompanyOwners.CountAsync(o => o.IsActive);
        if (owners == 0) return Content(string.Empty);
        async Task<decimal> Sum(string kind) => (await _own.CreditBalancesAsync(kind)).Values.Sum();
        return View(new OwnersCardVm(owners, await Sum(OwnerAccounting.CapitalKind), await Sum(OwnerAccounting.CurrentKind), await _own.CreditBalanceAsync(LedgerAccounts.RetainedEarnings),
            await Sum(OwnerAccounting.OwnerDividendKind) + await Sum(OwnerAccounting.PartnerDividendKind),
            await _db.InvestmentTransactions.Where(t => t.Status == OwnerDocStatus.Posted).SumAsync(t => t.CarryingChange)));
    }
}

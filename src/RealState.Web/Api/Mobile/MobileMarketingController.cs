using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Interfaces;

namespace RealState.Web.Api.Mobile;

public sealed class MobileCampaignInput
{
    [Required(ErrorMessage = "اسم الحملة مطلوب"), StringLength(300)] public string Name { get; set; } = string.Empty;
    public CampaignPlatform Platform { get; set; }
    public CampaignType Type { get; set; }
    public CampaignObjective Objective { get; set; }
    public CampaignStatus Status { get; set; } = CampaignStatus.Active;
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    [Range(0, 999999999999, ErrorMessage = "قيمة غير صالحة")] public decimal Budget { get; set; }
    public string? Notes { get; set; }
}

/// <summary>The latest cumulative reading of a campaign; the server stores the difference from the current totals.</summary>
public sealed class MobileCampaignReadingInput
{
    public DateTime? Date { get; set; }
    [Range(0, int.MaxValue, ErrorMessage = "قيمة غير صالحة")] public int ReachTotal { get; set; }
    [Range(0, int.MaxValue, ErrorMessage = "قيمة غير صالحة")] public int LeadsTotal { get; set; }
    [Range(0, 999999999999, ErrorMessage = "قيمة غير صالحة")] public decimal CostTotal { get; set; }
    [Range(0, 999999999999, ErrorMessage = "قيمة غير صالحة")] public decimal SalesTotal { get; set; }
    [Range(0, int.MaxValue, ErrorMessage = "قيمة غير صالحة")] public int ReservationsTotal { get; set; }
    public string? Notes { get; set; }
}

public sealed class MobileLeadInput
{
    /// <summary>Creation date of a new lead (default today).</summary>
    public DateTime? CreatedOn { get; set; }
    [Required(ErrorMessage = "اسم العميل مطلوب"), StringLength(300)] public string FullName { get; set; } = string.Empty;
    [Required(ErrorMessage = "رقم الهاتف مطلوب"), Phone(ErrorMessage = "رقم هاتف غير صالح")] public string Phone { get; set; } = string.Empty;
    [EmailAddress(ErrorMessage = "بريد إلكتروني غير صالح")] public string? Email { get; set; }
    public LeadChannel Channel { get; set; } = LeadChannel.SocialMedia;
    public CustomerSource Source { get; set; }
    public Guid? SourceCampaignId { get; set; }
    public Guid? SalesPersonId { get; set; }
    public string? Notes { get; set; }
}

public sealed class MobileLeadLogInput
{
    public DateTime? Date { get; set; }
    [Required(ErrorMessage = "الوصف مطلوب"), StringLength(4000)] public string Description { get; set; } = string.Empty;
}

public sealed class MobileLeadStatusInput
{
    /// <summary>null = بدون.</summary>
    public LeadInterest? Interest { get; set; }
}

public sealed class MobileLeadAssignInput
{
    public Guid SalespersonId { get; set; }
    public List<Guid> LeadIds { get; set; } = new();
}

/// <summary>
/// التسويق for the mobile app — الحملات (Campaigns.*), العملاء المحتملون (Customers.View / Leads.Control / Leads.Convert,
/// plus Leads.Update / Leads.Delete / Leads.Assign) and المناديب (Salespersons.View). Same rules as the web pages: a
/// salesperson user sees only the leads assigned to them; only the assigned salesperson writes the communication log;
/// the status needs Leads.Control (or being the assigned salesperson), the conversion Leads.Convert (or the same).
/// The Excel import / export and printing stay on the web.
/// </summary>
[Route("api/mobile/marketing")]
public sealed class MobileMarketingController : MobileApiController
{
    private readonly IApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;
    public MobileMarketingController(IApplicationDbContext db, ICurrentUserService currentUser) { _db = db; _currentUser = currentUser; }

    private ObjectResult Forbidden(string what) => Error(403, "forbidden", $"ليس لديك صلاحية {what}.");
    private ObjectResult Invalid(string message) => Error(400, "invalid", message);
    private ObjectResult Missing() => Error(404, "not_found", "العنصر غير موجود.");
    private OkObjectResult Done(string message, object? id = null) => Ok(new { id, message });
    private string MyName => User.FindFirst("full_name")?.Value ?? User.Identity?.Name ?? "—";

    private static List<MobileOption> Options<T>(Func<T, string> label) where T : struct, Enum =>
        Enum.GetValues<T>().Select(v => new MobileOption(Convert.ToInt32(v).ToString(), label(v))).ToList();

    // =====================================================================
    // Campaigns (الحملات)
    // =====================================================================

    private bool CanCampaigns => Has(PermissionNames.CampaignsView);

    private sealed record CampaignTotals(int Reach, int Leads, decimal Cost, decimal Sales, int Reservations, int Count, DateTime? Last);

    private async Task<Dictionary<Guid, CampaignTotals>> TotalsAsync(CancellationToken ct) =>
        (await _db.CampaignUpdates.GroupBy(u => u.CampaignId)
            .Select(g => new { g.Key, Reach = g.Sum(x => x.Reach), Leads = g.Sum(x => x.Leads), Cost = g.Sum(x => x.Cost), Sales = g.Sum(x => x.Sales), Res = g.Sum(x => x.Reservations), Count = g.Count(), Last = (DateTime?)g.Max(x => x.Date) })
            .ToListAsync(ct))
        .ToDictionary(x => x.Key, x => new CampaignTotals(x.Reach, x.Leads, x.Cost, x.Sales, x.Res, x.Count, x.Last));

    /// <summary>GET campaigns?q= — the marketing dashboard: totals, leads by platform and every campaign.</summary>
    [HttpGet("campaigns")]
    public async Task<IActionResult> Campaigns(string? q, CancellationToken ct)
    {
        if (!CanCampaigns) return Forbidden("عرض الحملات");
        var campaigns = await _db.Campaigns.OrderByDescending(c => c.CreatedAt).ToListAsync(ct);
        var totals = await TotalsAsync(ct);
        var rows = campaigns.Select(c =>
        {
            var s = totals.GetValueOrDefault(c.Id) ?? new CampaignTotals(0, 0, 0, 0, 0, 0, null);
            return new
            {
                id = c.Id, name = c.Name, platform = (int)c.Platform, platformLabel = c.Platform.Ar(), status = (int)c.Status, statusLabel = c.Status.Ar(),
                budget = c.Budget, reach = s.Reach, leads = s.Leads, cost = s.Cost, sales = s.Sales, reservations = s.Reservations,
                updatesCount = s.Count, lastUpdate = At(s.Last)
            };
        }).ToList();
        var totalLeads = rows.Sum(r => r.leads);
        var totalCost = rows.Sum(r => r.cost);
        var totalSales = rows.Sum(r => r.sales);
        var sources = rows.GroupBy(r => r.platformLabel).Select(g => new { platform = g.Key, leads = g.Sum(x => x.leads) })
            .Where(x => x.leads > 0).OrderByDescending(x => x.leads)
            .Select(x => new { x.platform, x.leads, percent = totalLeads <= 0 ? 0 : (int)Math.Round(100.0 * x.leads / totalLeads) }).ToList();
        var list = rows;
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim();
            list = rows.Where(r => r.name.Contains(t, StringComparison.OrdinalIgnoreCase) || r.platformLabel.Contains(t)).ToList();
        }
        return Ok(new
        {
            totalLeads, totalReach = rows.Sum(r => r.reach), totalCost, totalSales, totalReservations = rows.Sum(r => r.reservations),
            totalBudget = rows.Sum(r => r.budget),
            cpl = totalLeads <= 0 ? 0 : Math.Round(totalCost / totalLeads, 1),
            roas = totalCost <= 0 ? 0 : Math.Round(totalSales / totalCost, 1),
            sources, items = list,
            canCreate = Has(PermissionNames.CampaignsCreate), canEdit = Has(PermissionNames.CampaignsEdit), canDelete = Has(PermissionNames.CampaignsDelete)
        });
    }

    /// <summary>GET campaigns/options — platform / type / objective / status choices.</summary>
    [HttpGet("campaigns/options")]
    public IActionResult CampaignOptions()
    {
        if (!CanCampaigns) return Forbidden("عرض الحملات");
        return Ok(new
        {
            platforms = Options<CampaignPlatform>(x => x.Ar()), types = Options<CampaignType>(x => x.Ar()),
            objectives = Options<CampaignObjective>(x => x.Ar()), statuses = Options<CampaignStatus>(x => x.Ar())
        });
    }

    /// <summary>GET campaigns/{id} — the campaign, its totals and its reading history (newest first).</summary>
    [HttpGet("campaigns/{id:guid}")]
    public async Task<IActionResult> Campaign(Guid id, CancellationToken ct)
    {
        if (!CanCampaigns) return Forbidden("عرض الحملات");
        var c = await _db.Campaigns.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Missing();
        var updates = await _db.CampaignUpdates.Where(u => u.CampaignId == id).OrderBy(u => u.Date).ThenBy(u => u.CreatedAt).ToListAsync(ct);
        int reach = 0, leads = 0;
        var series = new List<object>();
        foreach (var u in updates) { reach += u.Reach; leads += u.Leads; series.Add(new { date = At(u.Date), reach, leads }); }
        decimal cost = updates.Sum(u => u.Cost), sales = updates.Sum(u => u.Sales);
        return Ok(new
        {
            id = c.Id, name = c.Name, platform = (int)c.Platform, platformLabel = c.Platform.Ar(), type = (int)c.Type, typeLabel = c.Type.Ar(),
            objective = (int)c.Objective, objectiveLabel = c.Objective.Ar(), status = (int)c.Status, statusLabel = c.Status.Ar(),
            startDate = At(c.StartDate), endDate = At(c.EndDate), budget = c.Budget, notes = c.Notes,
            reach, leads, cost, sales, reservations = updates.Sum(u => u.Reservations),
            cpl = leads <= 0 ? 0 : Math.Round(cost / leads, 1), roas = cost <= 0 ? 0 : Math.Round(sales / cost, 1),
            series,
            updates = updates.OrderByDescending(u => u.Date).ThenByDescending(u => u.CreatedAt).Select(u => new
            {
                id = u.Id, date = At(u.Date), reach = u.Reach, leads = u.Leads, cost = u.Cost, sales = u.Sales, reservations = u.Reservations, notes = u.Notes
            }).ToList(),
            canEdit = Has(PermissionNames.CampaignsEdit), canDelete = Has(PermissionNames.CampaignsDelete)
        });
    }

    [HttpPost("campaigns")]
    public Task<IActionResult> CreateCampaign(MobileCampaignInput input, CancellationToken ct) => SaveCampaign(null, input, ct);

    [HttpPut("campaigns/{id:guid}")]
    public Task<IActionResult> UpdateCampaign(Guid id, MobileCampaignInput input, CancellationToken ct) => SaveCampaign(id, input, ct);

    private async Task<IActionResult> SaveCampaign(Guid? id, MobileCampaignInput m, CancellationToken ct)
    {
        if (!Has(id is null ? PermissionNames.CampaignsCreate : PermissionNames.CampaignsEdit))
            return Forbidden(id is null ? "إضافة الحملات" : "تعديل الحملات");
        if (!Enum.IsDefined(m.Platform) || !Enum.IsDefined(m.Type) || !Enum.IsDefined(m.Objective) || !Enum.IsDefined(m.Status))
            return Invalid("قيمة غير صالحة.");
        Campaign? c;
        if (id is Guid cid)
        {
            c = await _db.Campaigns.FirstOrDefaultAsync(x => x.Id == cid, ct);
            if (c is null) return Missing();
        }
        else { c = new Campaign(); _db.Campaigns.Add(c); }
        c.Name = m.Name.Trim(); c.Platform = m.Platform; c.Type = m.Type; c.Objective = m.Objective; c.Status = m.Status;
        c.StartDate = m.StartDate?.Date; c.EndDate = m.EndDate?.Date; c.Budget = m.Budget; c.Notes = m.Notes;
        await _db.SaveChangesAsync(ct);
        return Done(id is null ? $"تمت إضافة الحملة «{c.Name}»." : $"تم حفظ الحملة «{c.Name}».", c.Id);
    }

    /// <summary>POST campaigns/{id}/readings — the latest cumulative totals; the difference is stored as a new reading.</summary>
    [HttpPost("campaigns/{id:guid}/readings")]
    public async Task<IActionResult> AddReading(Guid id, MobileCampaignReadingInput m, CancellationToken ct)
    {
        if (!Has(PermissionNames.CampaignsEdit)) return Forbidden("تحديث نتائج الحملات");
        var c = await _db.Campaigns.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Missing();
        var updates = await _db.CampaignUpdates.Where(u => u.CampaignId == id).ToListAsync(ct);
        int reach = updates.Sum(u => u.Reach), leads = updates.Sum(u => u.Leads), res = updates.Sum(u => u.Reservations);
        decimal cost = updates.Sum(u => u.Cost), sales = updates.Sum(u => u.Sales);
        if (m.ReachTotal < reach || m.LeadsTotal < leads || m.CostTotal < cost || m.SalesTotal < sales || m.ReservationsTotal < res)
            return Invalid("لا يمكن أن تقل الإجماليات الجديدة عن الإجماليات الحالية.");
        _db.CampaignUpdates.Add(new CampaignUpdate
        {
            CampaignId = id, Date = (m.Date ?? ClientTime.Today).Date,
            Reach = m.ReachTotal - reach, Leads = m.LeadsTotal - leads, Cost = m.CostTotal - cost,
            Sales = m.SalesTotal - sales, Reservations = m.ReservationsTotal - res, Notes = m.Notes
        });
        await _db.SaveChangesAsync(ct);
        return Done($"تم تحديث نتائج الحملة «{c.Name}».", id);
    }

    [HttpDelete("campaigns/{id:guid}")]
    public async Task<IActionResult> DeleteCampaign(Guid id, CancellationToken ct)
    {
        if (!Has(PermissionNames.CampaignsDelete)) return Forbidden("حذف الحملات");
        var c = await _db.Campaigns.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Missing();
        _db.Campaigns.Remove(c);
        await _db.SaveChangesAsync(ct);
        return Done($"تم حذف الحملة «{c.Name}».");
    }

    // =====================================================================
    // Leads (العملاء المحتملون)
    // =====================================================================

    private bool CanLeads => Has(PermissionNames.CustomersView) || Has(PermissionNames.LeadsControl) || Has(PermissionNames.LeadsConvert);

    private async Task<List<Guid>> SalesRoleIdsAsync(CancellationToken ct) =>
        await _db.JobRoles.Where(r => r.IsSalesperson).Select(r => r.Id).ToListAsync(ct);

    /// <summary>The signed-in user's salesperson-employee id when they are a salesperson (their leads only), else null.</summary>
    private async Task<Guid?> RestrictedSalespersonIdAsync(CancellationToken ct)
    {
        var uid = _currentUser.UserId;
        if (uid is null) return null;
        var roles = await SalesRoleIdsAsync(ct);
        return await _db.Employees.Where(e => e.UserId == uid && e.JobRoleId != null && roles.Contains(e.JobRoleId.Value))
            .Select(e => (Guid?)e.Id).FirstOrDefaultAsync(ct);
    }

    private async Task<bool> IsRelatedSalespersonAsync(Customer c, CancellationToken ct)
    {
        var uid = _currentUser.UserId;
        if (uid is null || c.SalesPersonId is null) return false;
        return await _db.Employees.AnyAsync(e => e.Id == c.SalesPersonId && e.UserId == uid, ct);
    }

    private async Task<List<MobileOption>> SalespersonOptionsAsync(CancellationToken ct)
    {
        var roles = await SalesRoleIdsAsync(ct);
        return await _db.Employees.Where(e => e.IsActive && e.JobRoleId != null && roles.Contains(e.JobRoleId.Value))
            .OrderBy(e => e.FullName).Select(e => new MobileOption(e.Id.ToString(), e.FullName)).ToListAsync(ct);
    }

    private static string? ExtraByKeyword(string? json, string keyword)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            var d = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            return d?.FirstOrDefault(p => p.Key.Contains(keyword, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(p.Value)).Value;
        }
        catch { return null; }
    }

    /// <summary>GET leads?q=&amp;salespersonId=&amp;source=&amp;interest=&amp;from=&amp;to= — the leads list with its filter choices.</summary>
    [HttpGet("leads")]
    public async Task<IActionResult> Leads(string? q, Guid? salespersonId, string? source, string? interest, DateTime? from, DateTime? to, CancellationToken ct)
    {
        if (!CanLeads) return Forbidden("عرض العملاء المحتملين");
        var salesNames = await _db.Employees.ToDictionaryAsync(e => e.Id, e => e.FullName, ct);
        var campNames = await _db.Campaigns.ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var query = _db.Customers.Where(c => c.IsLead);
        var restricted = await RestrictedSalespersonIdAsync(ct);
        if (restricted is Guid me) query = query.Where(c => c.SalesPersonId == me);
        var leads = await query.OrderByDescending(c => c.CreatedAt).ToListAsync(ct);
        var ids = leads.Select(c => c.Id).ToList();
        var logs = (await _db.CustomerLogs.Where(l => ids.Contains(l.CustomerId)).Select(l => new { l.CustomerId, l.Date, l.CreatedAt, l.Description }).ToListAsync(ct))
            .GroupBy(l => l.CustomerId).ToDictionary(g => g.Key, g => g.ToList());
        var camp = (await _db.CampaignLeads.Where(cl => ids.Contains(cl.CustomerId)).ToListAsync(ct))
            .GroupBy(cl => cl.CustomerId).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.CreatedTime).First());

        var rows = leads.Select(c =>
        {
            logs.TryGetValue(c.Id, out var cl);
            camp.TryGetValue(c.Id, out var cp);
            var latest = cl?.OrderByDescending(l => l.Date).ThenByDescending(l => l.CreatedAt).FirstOrDefault();
            return new
            {
                id = c.Id, name = c.FullName, phone = c.Phone, createdOn = At(c.CreatedAt), salespersonId = c.SalesPersonId,
                salesperson = c.SalesPersonId is Guid s ? salesNames.GetValueOrDefault(s, "—") : "—",
                source = c.SourceLabel(campNames), interest = c.Interest.HasValue ? (int?)c.Interest.Value : null,
                interestLabel = c.Interest?.Ar(), logCount = cl?.Count ?? 0, latestLog = latest?.Description, latestLogAt = At(latest?.Date),
                campaign = cp?.CampaignName, platform = cp?.Platform, unitType = ExtraByKeyword(cp?.ExtraFieldsJson, "نوع"),
                paymentPlan = ExtraByKeyword(cp?.ExtraFieldsJson, "سداد"), created = c.CreatedAt
            };
        }).ToList();
        var sources = rows.Select(r => r.source).Where(s => s != "—").Distinct().OrderBy(s => s).ToList();

        var list = rows.AsEnumerable();
        if (from.HasValue) list = list.Where(r => r.created >= from.Value.Date);
        if (to.HasValue) list = list.Where(r => r.created < to.Value.Date.AddDays(1));
        if (salespersonId.HasValue) list = list.Where(r => r.salespersonId == salespersonId);
        if (!string.IsNullOrWhiteSpace(source)) list = list.Where(r => r.source == source);
        if (interest == "none") list = list.Where(r => r.interest == null);
        else if (int.TryParse(interest, out var iv)) list = list.Where(r => r.interest == iv);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim();
            list = list.Where(r => r.name.Contains(t, StringComparison.OrdinalIgnoreCase) || (r.phone ?? "").Contains(t)
                                   || (r.campaign ?? "").Contains(t, StringComparison.OrdinalIgnoreCase));
        }
        var monthStart = new DateTime(ClientTime.Today.Year, ClientTime.Today.Month, 1);
        return Ok(new
        {
            total = rows.Count, newThisMonth = rows.Count(r => r.created >= monthStart),
            items = list.Select(r => new
            {
                r.id, r.name, r.phone, r.createdOn, r.salespersonId, r.salesperson, r.source, r.interest, r.interestLabel,
                r.logCount, r.latestLog, r.latestLogAt, r.campaign, r.platform, r.unitType, r.paymentPlan
            }).ToList(),
            salespersons = await SalespersonOptionsAsync(ct), sources,
            restrictedToMine = restricted is not null,
            canCreate = Has(PermissionNames.CustomersCreate) || Has(PermissionNames.LeadsControl),
            canAssign = Has(PermissionNames.LeadsAssign)
        });
    }

    /// <summary>GET leads/options — the form's choices: channels, sources per channel, active campaigns, salespersons, statuses.</summary>
    [HttpGet("leads/options")]
    public async Task<IActionResult> LeadOptions(CancellationToken ct)
    {
        if (!CanLeads) return Forbidden("عرض العملاء المحتملين");
        static MobileOption Src(CustomerSource s) => new(((int)s).ToString(), s.Ar());
        var campaigns = await _db.Campaigns.Where(x => x.Status == CampaignStatus.Active).OrderBy(x => x.Name)
            .Select(x => new MobileOption(x.Id.ToString(), x.Name)).ToListAsync(ct);
        return Ok(new
        {
            channels = Options<LeadChannel>(x => x.Ar()),
            socialSources = ArabicLabels.SocialMediaSources.Select(Src).ToList(),
            otherSources = ArabicLabels.OtherSources.Select(Src).ToList(),
            campaigns, salespersons = await SalespersonOptionsAsync(ct),
            interests = Options<LeadInterest>(x => x.Ar())
        });
    }

    /// <summary>GET leads/{id} — the lead profile: data, campaign-import details, communication log and allowed actions.</summary>
    [HttpGet("leads/{id:guid}")]
    public async Task<IActionResult> Lead(Guid id, CancellationToken ct)
    {
        if (!CanLeads) return Forbidden("عرض العملاء المحتملين");
        var c = await _db.Customers.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Missing();
        if (!c.IsLead && !Has(PermissionNames.CustomersView)) return Forbidden("عرض العملاء");
        var related = await IsRelatedSalespersonAsync(c, ct);
        if (c.IsLead && await RestrictedSalespersonIdAsync(ct) is not null && !related) return Forbidden("عرض هذا العميل المحتمل");
        var salesName = c.SalesPersonId is null ? null : await _db.Employees.Where(e => e.Id == c.SalesPersonId).Select(e => e.FullName).FirstOrDefaultAsync(ct);
        var campNames = await _db.Campaigns.ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var logs = await _db.CustomerLogs.Where(l => l.CustomerId == id).OrderByDescending(l => l.Date).ThenByDescending(l => l.CreatedAt).ToListAsync(ct);
        var camp = await _db.CampaignLeads.Where(x => x.CustomerId == id).OrderByDescending(x => x.CreatedTime).ToListAsync(ct);
        var channel = c.Channel ?? (c.Source == CustomerSource.Salesperson ? LeadChannel.Salesperson
            : ArabicLabels.SocialMediaSources.Contains(c.Source) ? LeadChannel.SocialMedia : LeadChannel.Other);
        return Ok(new
        {
            id = c.Id, name = c.FullName, phone = c.Phone, email = c.Email, notes = c.Notes, isLead = c.IsLead,
            createdOn = At(c.CreatedAt), channel = (int)channel, channelLabel = channel.Ar(), source = (int)c.Source, sourceLabel = c.SourceLabel(campNames),
            sourceCampaignId = c.SourceCampaignId, salespersonId = c.SalesPersonId, salesperson = salesName,
            interest = c.Interest.HasValue ? (int?)c.Interest.Value : null, interestLabel = c.Interest?.Ar(),
            logs = logs.Select(l => new
            {
                id = l.Id, date = At(l.Date), description = l.Description, kind = (int)l.Kind, kindLabel = l.Kind.Ar(),
                by = l.ByName, manual = l.Kind == CustomerLogKind.Manual
            }).ToList(),
            campaignLeads = camp.Select(x => new
            {
                createdTime = At(x.CreatedTime), campaign = x.CampaignName, ad = x.AdName, form = x.FormName, platform = x.Platform,
                status = x.LeadStatus, jobTitle = x.JobTitle,
                extras = string.IsNullOrEmpty(x.ExtraFieldsJson) ? null : SafeExtras(x.ExtraFieldsJson)
            }).ToList(),
            canLog = related,
            canStatus = c.IsLead && (Has(PermissionNames.LeadsControl) || related),
            canConvert = c.IsLead && (Has(PermissionNames.LeadsConvert) || related),
            canEdit = Has(c.IsLead ? PermissionNames.LeadsUpdate : PermissionNames.CustomersEdit),
            canDelete = c.IsLead && Has(PermissionNames.LeadsDelete)
        });
    }

    private static Dictionary<string, string>? SafeExtras(string json)
    {
        try { return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(json); } catch { return null; }
    }

    [HttpPost("leads")]
    public Task<IActionResult> CreateLead(MobileLeadInput input, CancellationToken ct) => SaveLead(null, input, ct);

    [HttpPut("leads/{id:guid}")]
    public Task<IActionResult> UpdateLead(Guid id, MobileLeadInput input, CancellationToken ct) => SaveLead(id, input, ct);

    /// <summary>Adds / edits a lead — the customer form flagged as a lead (CustomersController.Form).</summary>
    private async Task<IActionResult> SaveLead(Guid? id, MobileLeadInput m, CancellationToken ct)
    {
        Customer? c = null;
        if (id is Guid cid)
        {
            c = await _db.Customers.FirstOrDefaultAsync(x => x.Id == cid, ct);
            if (c is null) return Missing();
            if (!c.IsLead) return Invalid("هذا عميل وليس عميلًا محتملًا — يُعدَّل من صفحة العملاء.");
            if (!Has(PermissionNames.LeadsUpdate)) return Forbidden("تعديل العملاء المحتملين");
        }
        else if (!Has(PermissionNames.CustomersCreate) && !Has(PermissionNames.LeadsControl)) return Forbidden("إضافة العملاء المحتملين");
        if (!Enum.IsDefined(m.Channel) || !Enum.IsDefined(m.Source)) return Invalid("قيمة غير صالحة.");

        if (m.SalesPersonId is Guid sp)
        {
            var roles = await SalesRoleIdsAsync(ct);
            var keep = c?.SalesPersonId;   // a lead may stay with a deactivated salesperson, not be given to one
            if (!await _db.Employees.AnyAsync(e => e.Id == sp && (e.IsActive || e.Id == keep) && e.JobRoleId != null && roles.Contains(e.JobRoleId.Value), ct))
                return Invalid("المندوب المحدد غير موجود.");
        }
        if (m.Channel == LeadChannel.Salesperson && m.SalesPersonId is null)
            return Invalid("يجب اختيار المندوب عندما تكون القناة «مندوب مبيعات».");
        if (m.Channel == LeadChannel.Campaign && m.SourceCampaignId is null) return Invalid("اختر الحملة.");
        m.Phone = m.Phone.Trim();
        if (await _db.Customers.AnyAsync(x => x.Id != id && x.Phone == m.Phone, ct)) return Invalid("رقم الهاتف مستخدم بالفعل.");

        var isNew = c is null;
        if (c is null)
        {
            var created = (m.CreatedOn ?? ClientTime.Today).Date;
            c = new Customer { IsLead = true, Interest = null, CreatedAt = created == ClientTime.Today ? ClientTime.Now : created };
            _db.Customers.Add(c);
            _db.CustomerLogs.Add(new CustomerLog
            {
                CustomerId = c.Id, Date = ClientTime.Today, Kind = CustomerLogKind.Created,
                ByName = MyName, ByUserId = _currentUser.UserId, Description = "تم إنشاء العميل المحتمل"
            });
        }
        c.FullName = m.FullName.Trim(); c.Phone = m.Phone; c.Email = string.IsNullOrWhiteSpace(m.Email) ? null : m.Email.Trim();
        c.SalesPersonId = m.SalesPersonId; c.Notes = m.Notes;
        c.Channel = m.Channel;
        switch (m.Channel)
        {
            case LeadChannel.Salesperson: c.Source = CustomerSource.Salesperson; c.SourceCampaignId = null; break;
            case LeadChannel.Campaign: c.SourceCampaignId = m.SourceCampaignId; c.Source = CustomerSource.Other; break;
            default: c.Source = m.Source; c.SourceCampaignId = null; break;
        }
        await _db.SaveChangesAsync(ct);
        return Done(isNew ? $"تمت إضافة العميل المحتمل «{c.FullName}»." : $"تم حفظ العميل المحتمل «{c.FullName}».", c.Id);
    }

    [HttpDelete("leads/{id:guid}")]
    public async Task<IActionResult> DeleteLead(Guid id, CancellationToken ct)
    {
        if (!Has(PermissionNames.LeadsDelete)) return Forbidden("حذف العملاء المحتملين");
        var c = await _db.Customers.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Missing();
        if (!c.IsLead) return Invalid("هذا عميل وليس عميلًا محتملًا.");
        if (await RestrictedSalespersonIdAsync(ct) is not null && !await IsRelatedSalespersonAsync(c, ct)) return Forbidden("حذف هذا العميل المحتمل");
        // Leads are hard-deleted (their campaign rows and logs cascade), like the web page.
        await _db.Customers.Where(x => x.Id == id).ExecuteDeleteAsync(ct);
        return Done($"تم حذف العميل المحتمل «{c.FullName}».");
    }

    /// <summary>POST leads/{id}/convert — turns the lead into a customer (logged).</summary>
    [HttpPost("leads/{id:guid}/convert")]
    public async Task<IActionResult> ConvertLead(Guid id, CancellationToken ct)
    {
        var c = await _db.Customers.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Missing();
        if (!Has(PermissionNames.LeadsConvert) && !await IsRelatedSalespersonAsync(c, ct)) return Forbidden("تحويل العميل المحتمل");
        if (!c.IsLead) return Invalid("تم تحويله إلى عميل بالفعل.");
        c.IsLead = false;
        _db.CustomerLogs.Add(new CustomerLog
        {
            CustomerId = c.Id, Date = ClientTime.Today, Kind = CustomerLogKind.Conversion,
            ByName = MyName, ByUserId = _currentUser.UserId, Description = "تم تحويل العميل المحتمل إلى عميل"
        });
        await _db.SaveChangesAsync(ct);
        return Done($"تم تحويل «{c.FullName}» إلى عميل.", id);
    }

    /// <summary>POST leads/{id}/status — sets the interest (or none), logging the change.</summary>
    [HttpPost("leads/{id:guid}/status")]
    public async Task<IActionResult> LeadStatus(Guid id, MobileLeadStatusInput m, CancellationToken ct)
    {
        var c = await _db.Customers.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Missing();
        if (!Has(PermissionNames.LeadsControl) && !await IsRelatedSalespersonAsync(c, ct)) return Forbidden("تغيير حالة العميل المحتمل");
        if (m.Interest is LeadInterest li && !Enum.IsDefined(li)) return Invalid("قيمة غير صالحة.");
        if (c.Interest != m.Interest)
        {
            c.Interest = m.Interest;
            _db.CustomerLogs.Add(new CustomerLog
            {
                CustomerId = c.Id, Date = ClientTime.Today, Kind = CustomerLogKind.StatusChange,
                ByName = MyName, ByUserId = _currentUser.UserId, Description = $"تغيير الحالة إلى: {(m.Interest.HasValue ? m.Interest.Value.Ar() : "بدون")}"
            });
            await _db.SaveChangesAsync(ct);
        }
        return Done("تم تحديث الحالة.", id);
    }

    [HttpPost("leads/{id:guid}/logs")]
    public Task<IActionResult> AddLog(Guid id, MobileLeadLogInput input, CancellationToken ct) => SaveLog(id, null, input, ct);

    [HttpPut("leads/{id:guid}/logs/{logId:guid}")]
    public Task<IActionResult> UpdateLog(Guid id, Guid logId, MobileLeadLogInput input, CancellationToken ct) => SaveLog(id, logId, input, ct);

    /// <summary>The communication log — only the lead's assigned salesperson writes it (same as the web).</summary>
    private async Task<IActionResult> SaveLog(Guid customerId, Guid? logId, MobileLeadLogInput m, CancellationToken ct)
    {
        var c = await _db.Customers.FirstOrDefaultAsync(x => x.Id == customerId, ct);
        if (c is null) return Missing();
        if (!await IsRelatedSalespersonAsync(c, ct)) return Forbidden("تسجيل التواصل (المندوب المسؤول فقط)");
        var date = (m.Date ?? ClientTime.Today).Date;
        if (logId is Guid lid)
        {
            var log = await _db.CustomerLogs.FirstOrDefaultAsync(l => l.Id == lid && l.CustomerId == customerId, ct);
            if (log is null) return Missing();
            log.Date = date; log.Description = m.Description.Trim();
        }
        else
            _db.CustomerLogs.Add(new CustomerLog
            {
                CustomerId = customerId, Date = date, Description = m.Description.Trim(),
                Kind = CustomerLogKind.Manual, ByName = MyName, ByUserId = _currentUser.UserId
            });
        await _db.SaveChangesAsync(ct);
        return Done("تم حفظ السجل.", customerId);
    }

    [HttpDelete("leads/{id:guid}/logs/{logId:guid}")]
    public async Task<IActionResult> DeleteLog(Guid id, Guid logId, CancellationToken ct)
    {
        var c = await _db.Customers.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Missing();
        if (!await IsRelatedSalespersonAsync(c, ct)) return Forbidden("حذف سجل التواصل (المندوب المسؤول فقط)");
        var log = await _db.CustomerLogs.FirstOrDefaultAsync(l => l.Id == logId && l.CustomerId == id, ct);
        if (log is not null) { _db.CustomerLogs.Remove(log); await _db.SaveChangesAsync(ct); }
        return Done("تم حذف السجل.");
    }

    /// <summary>POST leads/assign — assigns one salesperson to the selected leads (Leads.Assign).</summary>
    [HttpPost("leads/assign")]
    public async Task<IActionResult> Assign(MobileLeadAssignInput m, CancellationToken ct)
    {
        if (!Has(PermissionNames.LeadsAssign)) return Forbidden("إسناد العملاء المحتملين");
        if (m.LeadIds.Count == 0) return Invalid("اختر عميلاً محتملاً واحداً على الأقل.");
        var roles = await SalesRoleIdsAsync(ct);
        var sp = await _db.Employees.FirstOrDefaultAsync(e => e.Id == m.SalespersonId && e.IsActive && e.JobRoleId != null && roles.Contains(e.JobRoleId.Value), ct);
        if (sp is null) return Invalid("اختر مندوبًا صالحًا.");
        var q = _db.Customers.Where(c => c.IsLead && m.LeadIds.Contains(c.Id));
        if (await RestrictedSalespersonIdAsync(ct) is Guid me) q = q.Where(c => c.SalesPersonId == me);
        var leads = await q.ToListAsync(ct);
        if (leads.Count == 0) return Invalid("لا توجد عملاء محتملون صالحون للإسناد.");
        foreach (var l in leads) l.SalesPersonId = sp.Id;
        await _db.SaveChangesAsync(ct);
        return Done($"تم إسناد {leads.Count} عميل محتمل إلى «{sp.FullName}».");
    }

    // =====================================================================
    // Salespersons (المناديب) — view only, managed from HR › Employees
    // =====================================================================

    [HttpGet("salespersons")]
    public async Task<IActionResult> Salespersons(CancellationToken ct)
    {
        if (!Has(PermissionNames.SalespersonsView)) return Forbidden("عرض المناديب");
        var roles = await SalesRoleIdsAsync(ct);
        var list = await _db.Employees.Where(e => e.IsActive && e.JobRoleId != null && roles.Contains(e.JobRoleId.Value)).OrderBy(e => e.FullName).ToListAsync(ct);
        var depts = await _db.Departments.ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var roleNames = await _db.JobRoles.ToDictionaryAsync(r => r.Id, r => r.Name, ct);
        var ids = list.Select(e => (Guid?)e.Id).ToList();
        var leadCounts = await _db.Customers.Where(c => c.IsLead && ids.Contains(c.SalesPersonId))
            .GroupBy(c => c.SalesPersonId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key!.Value, x => x.Count, ct);
        return Ok(list.Select(e => new
        {
            id = e.Id, code = e.Code, name = e.FullName, phone = e.Phone, email = e.Email, isActive = e.IsActive,
            department = e.DepartmentId is Guid d ? depts.GetValueOrDefault(d) : null,
            jobRole = e.JobRoleId is Guid r ? roleNames.GetValueOrDefault(r) : null,
            hireDate = At(e.HireDate), leads = leadCounts.GetValueOrDefault(e.Id)
        }).ToList());
    }
}

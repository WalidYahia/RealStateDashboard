using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Enums;
using RealState.Application.Identity;

namespace RealState.Infrastructure.Persistence;

/// <summary>
/// Seeds the default tenant, security (permissions/role/admin), lookups and a coherent set of sample
/// business data sized so the executive dashboard reproduces the mockup (85% sales/collection, etc.).
/// Idempotent: safe to run on every startup.
/// </summary>
public static class DbSeeder
{
    public static async Task SeedAsync(IServiceProvider sp)
    {
        var db = sp.GetRequiredService<ApplicationDbContext>();

        // Only the permission catalog (41 privileges) is seeded. The default tenant, roles,
        // admin user and lookups are intentionally NOT created here — they are provisioned
        // separately. (Re-enable the calls below to restore full bootstrap seeding.)
        await SeedPermissionsAsync(db);

        // One-time data fix: bring legacy income/expense serials onto the year-prefixed scheme.
        await MigrateTransactionSerialsAsync(db);
        // One-time data fix: year-prefix advance (ADV) and supplier-order (PO) serials.
        await MigrateAdvanceAndOrderSerialsAsync(db);

        // Every tenant has its «عميل نقدي» / «مورد نقدي» (cash invoices default to them).
        await SeedCashPartiesAsync(db);

        // One-time data fix: each fixed asset gets its own accounts under its category's (الأصول › الأصول الثابتة › الفئة › الأصل).
        await MigrateFixedAssetAccountsAsync(db);

        // One-time data fix: «رأس المال» (3100) becomes a control account with one child per owner.
        await MigrateOwnerCapitalAccountAsync(db);

        // var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();
        // var roleManager = sp.GetRequiredService<RoleManager<ApplicationRole>>();
        // await SeedTenantAsync(db);
        // await SeedRoleAndAdminAsync(db, roleManager, userManager);
        // await SeedLookupsAsync(db);
    }

    /// <summary>
    /// One-time data fix: every posted fixed asset gets its own accounts in the chart under its category's —
    /// الأصول › الأصول الثابتة › الفئة › «FA-… — الأصل», mirrored under مجمع إهلاك الأصول الثابتة — and the category accounts
    /// become groups. Each asset's existing acquisition / depreciation / disposal lines move from its category's account (or
    /// one picked for the category before) to its own, so balances match the new tree. A category account left with lines
    /// that aren't any asset's stays postable. Idempotent: nothing to do once every posted asset has its accounts and no
    /// category group is postable.
    /// </summary>
    private static async Task MigrateFixedAssetAccountsAsync(ApplicationDbContext db)
    {
        const string CostKind = RealState.Application.Accounting.FixedAssetAccounting.CategoryCostKind;
        const string AccumulatedKind = RealState.Application.Accounting.FixedAssetAccounting.CategoryAccumulatedKind;
        const string AssetCostKind = RealState.Application.Accounting.FixedAssetAccounting.AssetCostKind;
        const string AssetAccumulatedKind = RealState.Application.Accounting.FixedAssetAccounting.AssetAccumulatedKind;

        var accounts = await db.Accounts.IgnoreQueryFilters().Where(a => !a.IsDeleted).ToListAsync();
        var assets = await db.FixedAssets.IgnoreQueryFilters()
            .Where(a => !a.IsDeleted && a.AcquisitionMethod != null && a.CategoryId != null).ToListAsync();
        var withAccounts = accounts.Where(a => a.SubKind == AssetCostKind).Select(a => a.SubRefId).ToHashSet();
        var todo = assets.Where(a => !withAccounts.Contains(a.Id)).ToList();
        if (todo.Count == 0 && !accounts.Any(a => a.IsPostable && a.SubKind is CostKind or AccumulatedKind)) return;

        Account Child(Account parent, string kind, Guid refId, string name, bool postable)
        {
            var acc = new Account
            {
                TenantId = parent.TenantId, Code = $"{parent.Code}.{refId.ToString("N")[..8]}", Name = name, Type = parent.Type,
                ParentId = parent.Id, IsPostable = postable, IsActive = true, SubKind = kind, SubRefId = refId
            };
            db.Accounts.Add(acc);
            accounts.Add(acc);
            return acc;
        }
        Account? Find(string kind, Guid refId) => accounts.FirstOrDefault(a => a.SubKind == kind && a.SubRefId == refId);
        Account? Control(Guid tenantId, string code) => accounts.FirstOrDefault(a => a.TenantId == tenantId && a.Code == code);

        // The journal entries of the assets to move: acquisition (incl. a cash purchase's voucher), depreciation, disposal.
        var depsByAsset = (await db.FixedAssetDepreciations.IgnoreQueryFilters().Where(d => !d.IsDeleted)
                .Select(d => new { d.Id, d.FixedAssetId }).ToListAsync())
            .ToLookup(d => d.FixedAssetId, d => d.Id);
        var purchaseTxns = todo.Where(a => a.PurchaseTransactionId != null).Select(a => a.PurchaseTransactionId!.Value).ToList();
        var entries = await db.JournalEntries.IgnoreQueryFilters()
            .Where(e => !e.IsDeleted && e.SourceId != null
                        && (e.SourceType == "FixedAsset" || e.SourceType == "FixedAssetDisposal" || e.SourceType == "FixedAssetDepreciation"
                            || (e.SourceType == "SafeTransaction" && purchaseTxns.Contains(e.SourceId!.Value))))
            .Select(e => new { e.Id, e.SourceType, SourceId = e.SourceId!.Value }).ToListAsync();
        var entryIds = entries.Select(e => e.Id).ToList();
        var lines = await db.JournalLines.IgnoreQueryFilters().Where(l => !l.IsDeleted && entryIds.Contains(l.JournalEntryId)).ToListAsync();
        var linesByEntry = lines.ToLookup(l => l.JournalEntryId);

        foreach (var c in await db.FixedAssetCategories.IgnoreQueryFilters().Where(c => !c.IsDeleted).ToListAsync())
        {
            if (Control(c.TenantId, LedgerAccounts.FixedAssetsCost) is not { } costControl
                || Control(c.TenantId, LedgerAccounts.AccumulatedDepreciation) is not { } accumulatedControl) continue;   // chart not seeded yet

            var costGroup = Find(CostKind, c.Id) ?? Child(costControl, CostKind, c.Id, c.Name, false);
            var accumulatedGroup = Find(AccumulatedKind, c.Id)
                                   ?? Child(accumulatedControl, AccumulatedKind, c.Id, RealState.Application.Accounting.FixedAssetAccounting.CategoryAccumulatedName(c.Name), false);
            var oldCost = c.AssetAccountId;
            var oldAccumulated = c.AccumulatedDepreciationAccountId;
            c.AssetAccountId = costGroup.Id;
            c.AccumulatedDepreciationAccountId = accumulatedGroup.Id;
            c.DepreciationExpenseAccountId ??= Control(c.TenantId, LedgerAccounts.DepreciationExpense)?.Id;

            foreach (var a in todo.Where(a => a.CategoryId == c.Id))
            {
                var cost = Find(AssetCostKind, a.Id) ?? Child(costGroup, AssetCostKind, a.Id, RealState.Application.Accounting.FixedAssetAccounting.AssetCostName(a), true);
                var accumulated = Find(AssetAccumulatedKind, a.Id)
                                  ?? Child(accumulatedGroup, AssetAccumulatedKind, a.Id, RealState.Application.Accounting.FixedAssetAccounting.AssetAccumulatedName(a), true);
                var deps = depsByAsset[a.Id].ToHashSet();
                foreach (var e in entries.Where(e => (e.SourceType is "FixedAsset" or "FixedAssetDisposal" && e.SourceId == a.Id)
                                                     || (e.SourceType == "FixedAssetDepreciation" && deps.Contains(e.SourceId))
                                                     || (e.SourceType == "SafeTransaction" && e.SourceId == a.PurchaseTransactionId)))
                    foreach (var l in linesByEntry[e.Id])
                    {
                        if (l.AccountId == oldCost || l.AccountId == costGroup.Id) l.AccountId = cost.Id;
                        else if (l.AccountId == oldAccumulated || l.AccountId == accumulatedGroup.Id) l.AccountId = accumulated.Id;
                    }
            }
        }
        await db.SaveChangesAsync();

        // The category accounts are groups now — unless lines that aren't any asset's are still on them.
        var groups = accounts.Where(a => a.IsPostable && a.SubKind is CostKind or AccumulatedKind).ToList();
        var groupIds = groups.Select(a => a.Id).ToList();
        var used = (await db.JournalLines.IgnoreQueryFilters().Where(l => !l.IsDeleted && groupIds.Contains(l.AccountId))
            .Select(l => l.AccountId).Distinct().ToListAsync()).ToHashSet();
        foreach (var g in groups.Where(g => !used.Contains(g.Id))) g.IsPostable = false;
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// «رأس المال» (3100) used to be one postable account; owners now have their own accounts under it. Lines (and an opening
    /// balance) already on it move to «رأس المال — غير موزَّع على الملاك» under it, so no balance changes; the user then
    /// allocates it to the owners. Idempotent: only a still-postable 3100 is touched.
    /// </summary>
    private static async Task MigrateOwnerCapitalAccountAsync(ApplicationDbContext db)
    {
        var controls = await db.Accounts.IgnoreQueryFilters()
            .Where(a => !a.IsDeleted && a.Code == LedgerAccounts.OwnerCapital && a.IsPostable).ToListAsync();
        if (controls.Count == 0) return;
        foreach (var control in controls)
        {
            var lines = await db.JournalLines.IgnoreQueryFilters().Where(l => l.AccountId == control.Id).ToListAsync();
            var openings = await db.AccountOpeningBalances.IgnoreQueryFilters().Where(b => b.AccountId == control.Id).ToListAsync();
            if (lines.Count > 0 || openings.Count > 0)
            {
                var child = new Account
                {
                    TenantId = control.TenantId, Code = LedgerAccounts.UnallocatedCapital, Name = LedgerAccounts.UnallocatedCapitalName,
                    Type = control.Type, ParentId = control.Id, IsPostable = true, IsActive = true
                };
                db.Accounts.Add(child);
                foreach (var l in lines) l.AccountId = child.Id;
                foreach (var b in openings) b.AccountId = child.Id;
                // An opening-balance entry is found by its account's id.
                foreach (var e in await db.JournalEntries.IgnoreQueryFilters()
                             .Where(e => e.SourceType == RealState.Application.Accounting.AccountingSources.OpeningBalance && e.SourceId == control.Id).ToListAsync())
                    e.SourceId = child.Id;
            }
            control.IsPostable = false;
        }
        await db.SaveChangesAsync();
    }

    /// <summary>Adds the built-in cash customer / supplier to every tenant missing them. Idempotent.</summary>
    private static async Task SeedCashPartiesAsync(ApplicationDbContext db)
    {
        var tenantIds = await db.Tenants.IgnoreQueryFilters().Select(t => t.Id).ToListAsync();
        var added = false;
        foreach (var id in tenantIds) added |= await CashParties.EnsureAsync(db, id);
        if (added) await db.SaveChangesAsync();
    }

    private static async Task SeedTenantAsync(ApplicationDbContext db)
    {
        if (!await db.Tenants.AnyAsync(t => t.Id == AppConstants.DefaultTenantId))
        {
            db.Tenants.Add(new Tenant
            {
                Id = AppConstants.DefaultTenantId,
                Name = AppConstants.DefaultTenantName,
                IsActive = true,
            });
            await db.SaveChangesAsync();
        }
    }

    private static async Task SeedPermissionsAsync(ApplicationDbContext db)
    {
        var existing = await db.Permissions.ToListAsync();
        var byName = existing.ToDictionary(p => p.Name);
        var changed = false;
        var added = new List<Permission>();

        foreach (var info in PermissionNames.Catalog)
        {
            if (byName.TryGetValue(info.Name, out var row))
            {
                // Keep Arabic label/group in sync as the catalog evolves.
                if (row.DisplayName != info.Display || row.Group != info.Group)
                {
                    row.DisplayName = info.Display;
                    row.Group = info.Group;
                    changed = true;
                }
            }
            else
            {
                var perm = new Permission { Name = info.Name, DisplayName = info.Display, Group = info.Group };
                db.Permissions.Add(perm);
                added.Add(perm);
                changed = true;
            }
        }

        // A newly-added permission that splits off an existing one is granted to every role holding the
        // source permission — once, at creation — so upgrading doesn't hide a screen users already reached.
        foreach (var perm in added)
        {
            if (!PermissionNames.InheritedFrom.TryGetValue(perm.Name, out var sourceName)) continue;
            if (!byName.TryGetValue(sourceName, out var source)) continue;
            var roleIds = await db.RolePermissions.Where(rp => rp.PermissionId == source.Id).Select(rp => rp.RoleId).ToListAsync();
            foreach (var roleId in roleIds)
                db.RolePermissions.Add(new RolePermission { RoleId = roleId, Permission = perm });
            // Users hold their permissions as direct claims (the user module is permission-based) — grant them too.
            var userIds = await db.UserClaims.Where(c => c.ClaimType == "permission" && c.ClaimValue == sourceName)
                .Select(c => c.UserId).Distinct().ToListAsync();
            foreach (var userId in userIds)
                db.UserClaims.Add(new IdentityUserClaim<Guid> { UserId = userId, ClaimType = "permission", ClaimValue = perm.Name });
        }

        // Prune permissions that no longer exist in the catalog (e.g. after consolidating a module's
        // permissions) so the privileges screen doesn't show stale/orphaned entries.
        var catalogNames = PermissionNames.Catalog.Select(c => c.Name).ToHashSet();
        var stale = existing.Where(p => !catalogNames.Contains(p.Name)).ToList();
        if (stale.Count > 0)
        {
            var staleIds = stale.Select(p => p.Id).ToList();
            db.RolePermissions.RemoveRange(await db.RolePermissions.Where(rp => staleIds.Contains(rp.PermissionId)).ToListAsync());
            db.Permissions.RemoveRange(stale);
            changed = true;
        }

        if (changed) await db.SaveChangesAsync();
    }

    /// <summary>
    /// One-time data fix: renumber legacy safe-transaction serials (small counters from before year prefixes)
    /// onto the voucher scheme (year × 10,000,000 + sequence — e.g. 20260000001 — reset per year, per
    /// transaction type, per tenant), preserving each group's chronological order. Supplier- and
    /// contractor-payment receipt numbers (which mirror the expense serial) are remapped to match.
    /// Idempotent: skips once every serial is prefixed. (The 9-digit year × 100000 serials were converted
    /// in place by the VoucherSerials11Digits migration, keeping their sequence numbers.)
    /// </summary>
    private static async Task MigrateTransactionSerialsAsync(ApplicationDbContext db)
    {
        // Year-prefixed serials are >= 1,000,000,000 (smallest: year 100 × 10,000,000); legacy ones are small counters.
        const long YearPrefixFloor = 1_000_000_000L;

        // Safe-transfer movements carry no receipt serial (0) — they are not income/expense vouchers.
        var txns = await db.SafeTransactions.IgnoreQueryFilters().Where(t => t.Source != TxnSource.SafeTransfer).ToListAsync();
        if (txns.Count == 0 || txns.All(t => t.Serial >= YearPrefixFloor)) return;   // nothing legacy to fix

        // (tenant, type, old serial) -> new serial, so payment receipt numbers can follow.
        var remap = new Dictionary<(Guid Tenant, TxnType Type, long OldSerial), long>();

        var groups = txns.GroupBy(t => (t.TenantId, t.Type, Year: t.OccurredAt.Year)).ToList();
        foreach (var g in groups)
        {
            var yearBase = g.Key.Year * RealState.Application.Accounting.VoucherSerials.YearMultiplier;
            var ordered = g.OrderBy(t => t.Serial).ThenBy(t => t.CreatedAt).ToList();   // fix order before mutating
            var seq = 0;
            foreach (var t in ordered)
            {
                var newSerial = yearBase + (++seq);
                remap[(t.TenantId, t.Type, t.Serial)] = newSerial;
                t.Serial = newSerial;
            }
        }

        // Supplier / contractor payment ReceiptNo == the linked Expense transaction's serial — keep them in sync.
        foreach (var p in await db.SupplierPayments.IgnoreQueryFilters().ToListAsync())
            if (remap.TryGetValue((p.TenantId, TxnType.Expense, p.ReceiptNo), out var ns))
                p.ReceiptNo = ns;
        foreach (var p in await db.WorkOrderPayments.IgnoreQueryFilters().ToListAsync())
            if (remap.TryGetValue((p.TenantId, TxnType.Expense, p.ReceiptNo), out var ns))
                p.ReceiptNo = ns;

        await db.SaveChangesAsync();
    }

    /// <summary>
    /// One-time data fix: renumber existing advance (ADV) and supplier-order (PO) serials onto the
    /// year-prefixed scheme (year × 10000 + sequence — e.g. 20260001 — reset per year, per tenant),
    /// preserving each group's order. Idempotent: skips once every serial is already prefixed.
    /// </summary>
    private static async Task MigrateAdvanceAndOrderSerialsAsync(ApplicationDbContext db)
    {
        const int YearPrefixFloor = 1_000_000;   // year-prefixed serials are >= ~20,000,000; legacy are small

        var advances = await db.Advances.IgnoreQueryFilters().ToListAsync();
        var orders = await db.SupplierOrders.IgnoreQueryFilters().ToListAsync();
        var changed = false;

        if (advances.Any(a => a.Number < YearPrefixFloor))
        {
            foreach (var g in advances.GroupBy(a => (a.TenantId, Year: a.Date.Year)).ToList())
            {
                var yearBase = g.Key.Year * 10000;
                var seq = 0;
                foreach (var a in g.OrderBy(a => a.Number).ThenBy(a => a.CreatedAt).ToList())
                    a.Number = yearBase + (++seq);
            }
            changed = true;
        }

        if (orders.Any(o => o.Number < YearPrefixFloor))
        {
            foreach (var g in orders.GroupBy(o => (o.TenantId, Year: o.OrderDate.Year)).ToList())
            {
                var yearBase = g.Key.Year * 10000;
                var seq = 0;
                foreach (var o in g.OrderBy(o => o.Number).ThenBy(o => o.CreatedAt).ToList())
                    o.Number = yearBase + (++seq);
            }
            changed = true;
        }

        if (changed) await db.SaveChangesAsync();
    }

    private static async Task SeedRoleAndAdminAsync(
        ApplicationDbContext db, RoleManager<ApplicationRole> roleManager, UserManager<ApplicationUser> userManager)
    {
        // Roles are global capability sets; tenant isolation is enforced on users + data filters.
        var superAdmin = await EnsureRoleWithPermissionsAsync(
            db, roleManager, AppConstants.SuperAdminRole,
            "وصول كامل لكل الوحدات والصلاحيات.", PermissionNames.ForSuperAdmin);

        await EnsureRoleWithPermissionsAsync(
            db, roleManager, AppConstants.TenantAdminRole,
            "إدارة كاملة داخل المؤسسة (بدون إنشاء مؤسسات).", PermissionNames.ForTenantAdmin);

        var role = superAdmin;

        var admin = await userManager.FindByNameAsync(AppConstants.DefaultAdminUserName);
        if (admin is null)
        {
            admin = new ApplicationUser
            {
                UserName = AppConstants.DefaultAdminUserName,
                Email = AppConstants.DefaultAdminEmail,
                EmailConfirmed = true,
                FullName = "مدير النظام",
                TenantId = AppConstants.DefaultTenantId,
                IsActive = true,
                CreatedAt = DateTime.Now,
            };
            await userManager.CreateAsync(admin, AppConstants.DefaultAdminPassword);
        }

        if (!await userManager.IsInRoleAsync(admin, AppConstants.SuperAdminRole))
            await userManager.AddToRoleAsync(admin, AppConstants.SuperAdminRole);
    }

    /// <summary>Creates the role if missing and grants it exactly the requested permissions (adds any missing).</summary>
    private static async Task<ApplicationRole> EnsureRoleWithPermissionsAsync(
        ApplicationDbContext db, RoleManager<ApplicationRole> roleManager,
        string roleName, string description, IReadOnlyList<string> permissionNames)
    {
        var role = await roleManager.FindByNameAsync(roleName);
        if (role is null)
        {
            role = new ApplicationRole(roleName)
            {
                TenantId = AppConstants.DefaultTenantId,
                Description = description,
            };
            await roleManager.CreateAsync(role);
        }

        var wanted = await db.Permissions.Where(p => permissionNames.Contains(p.Name)).ToListAsync();
        var granted = await db.RolePermissions.Where(rp => rp.RoleId == role.Id).Select(rp => rp.PermissionId).ToListAsync();
        foreach (var perm in wanted.Where(p => !granted.Contains(p.Id)))
            db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = perm.Id });
        await db.SaveChangesAsync();

        return role;
    }

    private static async Task SeedLookupsAsync(ApplicationDbContext db)
    {
        if (!await db.Currencies.IgnoreQueryFilters().AnyAsync())
        {
            db.Currencies.AddRange(
                new Currency { Name = "جنيه مصري", Code = "EGP", Symbol = "ج.م" },
                new Currency { Name = "دولار أمريكي", Code = "USD", Symbol = "$" });
        }

        if (!await db.Sections.IgnoreQueryFilters().AnyAsync())
        {
            db.Sections.AddRange(
                new Section { Name = "المبيعات" },
                new Section { Name = "التسويق" },
                new Section { Name = "المالية" },
                new Section { Name = "الموارد البشرية" });
        }

        if (!await db.Countries.IgnoreQueryFilters().AnyAsync())
        {
            var egypt = new Country { Name = "مصر", Code = "EG" };
            egypt.Cities.Add(new City { Name = "القاهرة" });
            egypt.Cities.Add(new City { Name = "الجيزة" });
            egypt.Cities.Add(new City { Name = "الإسكندرية" });
            db.Countries.Add(egypt);
        }

        await db.SaveChangesAsync();
    }

    private static async Task SeedBusinessDataAsync(ApplicationDbContext db, ILogger logger)
    {
        if (await db.Projects.IgnoreQueryFilters().AnyAsync()) return; // already seeded

        var today = DateTime.Today;
        var monthStart = new DateTime(today.Year, today.Month, 1);
        var rnd = new Random(128);

        // --- Projects (targets sum to 7,000,000) ---
        var projects = new List<Project>
        {
            new() { Name = "كمبوند زايد 128", Location = "الشيخ زايد", TotalUnits = 320, SoldUnits = 262, TargetAmount = 2_500_000, AchievedAmount = 2_050_000, ProgressPercent = 82 },
            new() { Name = "مشروع بيت الوطن", Location = "التجمع الخامس", TotalUnits = 200, SoldUnits = 126, TargetAmount = 2_000_000, AchievedAmount = 1_260_000, ProgressPercent = 63 },
            new() { Name = "مشروع الحي الثالث", Location = "٦ أكتوبر", TotalUnits = 150, SoldUnits = 61, TargetAmount = 1_500_000, AchievedAmount = 615_000, ProgressPercent = 41 },
            new() { Name = "مول العاصمة الإدارية", Location = "العاصمة الإدارية", TotalUnits = 90, SoldUnits = 25, TargetAmount = 1_000_000, AchievedAmount = 280_000, ProgressPercent = 28 },
        };
        db.Projects.AddRange(projects);

        // --- Customers ---
        var customerNames = new[]
        {
            "أحمد محمد", "منى علي", "خالد حسن", "سارة إبراهيم", "محمود سمير", "هبة فؤاد",
            "عمرو زكي", "ريم عادل", "طارق فهمي", "دينا مصطفى", "يوسف كمال", "نورا صبحي",
        };
        var customers = customerNames.Select((n, i) => new Customer
        {
            FullName = n,
            Phone = $"010{rnd.Next(10000000, 99999999)}",
            Email = $"customer{i + 1}@example.com",
        }).ToList();
        db.Customers.AddRange(customers);

        // --- Leads: 146 this month, grouped by 4 marketing campaigns, weighted toward recent days ---
        var campaigns = new (string Source, int Count)[]
        {
            ("حملة مشروع زايد 128", 52),
            ("حملة بيت الوطن", 44),
            ("حملة الحي الثالث", 28),
            ("حملة العاصمة الإدارية", 22),
        };
        var maxOffset = today.Day - 1; // keep all leads within the current month
        foreach (var (source, count) in campaigns)
        {
            for (var i = 0; i < count; i++)
            {
                // Bias toward recent days so the trend line rises.
                var offset = maxOffset - (int)(maxOffset * Math.Sqrt(rnd.NextDouble()));
                var created = today.AddDays(-offset).AddHours(rnd.Next(8, 20)).AddMinutes(rnd.Next(60));
                db.Leads.Add(new Lead
                {
                    FullName = $"عميل محتمل {source[^2..]} {i + 1}",
                    Phone = $"011{rnd.Next(10000000, 99999999)}",
                    Source = source,
                    Status = (LeadStatus)rnd.Next(0, 6),
                    EstimatedValue = rnd.Next(200, 2000) * 1000,
                    CreatedAt = created,
                });
            }
        }

        // --- Sales invoices (non-reservation), all fully paid. Monthly total = 5,920,000 ---
        int inv = 1000;
        SalesInvoice Sale(decimal amount, DateTime date, Guid customerId, Guid projectId, bool reservation = false) => new()
        {
            Number = $"INV-{inv++}",
            CustomerId = customerId,
            ProjectId = projectId,
            Amount = amount,
            PaidAmount = reservation ? 0 : amount,
            Status = reservation ? InvoiceStatus.Confirmed : InvoiceStatus.Paid,
            InvoiceDate = date,
            IsReservation = reservation,
            CreatedAt = date,
        };

        Guid Cust() => customers[rnd.Next(customers.Count)].Id;
        Guid Proj() => projects[rnd.Next(projects.Count)].Id;

        // Today's sales -> 3,250,000
        db.SalesInvoices.Add(Sale(1_500_000, today.AddHours(9), Cust(), Proj()));
        db.SalesInvoices.Add(Sale(1_000_000, today.AddHours(11), Cust(), Proj()));
        db.SalesInvoices.Add(Sale(750_000, today.AddHours(13), Cust(), Proj()));

        // Earlier this month -> 2,670,000 (monthly non-reservation total = 5,920,000)
        var earlier = new decimal[] { 600_000, 520_000, 450_000, 400_000, 380_000, 320_000 };
        for (int i = 0; i < earlier.Length; i++)
        {
            var day = monthStart.AddDays(rnd.Next(0, Math.Max(1, maxOffset)));
            db.SalesInvoices.Add(Sale(earlier[i], day.AddHours(rnd.Next(9, 17)), Cust(), Proj()));
        }

        // --- Reservations: 18 today ---
        for (int i = 0; i < 18; i++)
            db.SalesInvoices.Add(Sale(50_000, today.AddHours(rnd.Next(9, 18)), Cust(), Proj(), reservation: true));

        // --- Tasks: 39 total (34 completed, 4 in progress, 1 overdue) ---
        for (int i = 0; i < 34; i++)
            db.Tasks.Add(new TaskItem { Title = $"مهمة منجزة {i + 1}", State = TaskState.Completed, CompletedAt = today.AddHours(-rnd.Next(1, 8)), DueDate = today });
        for (int i = 0; i < 4; i++)
            db.Tasks.Add(new TaskItem { Title = $"مهمة قيد التنفيذ {i + 1}", State = TaskState.InProgress, DueDate = today.AddDays(1) });
        db.Tasks.Add(new TaskItem { Title = "متابعة عقد متأخرة", State = TaskState.Overdue, DueDate = today.AddDays(-2) });

        // --- Notifications: 4 urgent + 2 complaints + 11 info (all unread) + 15 read ---
        void Notify(string title, string? msg, NotificationLevel level, bool read, int minutesAgo)
            => db.Notifications.Add(new Notification
            {
                Title = title, Message = msg, Level = level, IsRead = read,
                Timestamp = DateTime.Now.AddMinutes(-minutesAgo),
            });

        Notify("تم استحقاق دفعة للعميل أحمد محمد", "دفعة مستحقة اليوم", NotificationLevel.Urgent, false, 10);
        Notify("عقد جديد في مشروع زايد 128", "تم توقيع عقد جديد", NotificationLevel.Urgent, false, 45);
        Notify("تم إضافة Lead جديد", "عميل محتمل جديد من حملة بيت الوطن", NotificationLevel.Urgent, false, 60);
        Notify("تنبيه تحصيل متأخر", "قسط متأخر عن السداد", NotificationLevel.Urgent, false, 90);
        Notify("شكوى عميل مفتوحة", "شكوى بخصوص التسليم", NotificationLevel.Warning, false, 120);
        Notify("شكوى عميل مفتوحة", "استفسار عن التعاقد", NotificationLevel.Warning, false, 150);
        for (int i = 0; i < 11; i++) Notify($"طلب خدمة عملاء جديد {i + 1}", "طلب جديد", NotificationLevel.Info, false, 30 + i * 7);
        for (int i = 0; i < 15; i++) Notify($"طلب مغلق {i + 1}", "تمت المعالجة", NotificationLevel.Info, true, 200 + i * 15);

        await db.SaveChangesAsync();
        logger.LogInformation("Seeded sample business data for the executive dashboard.");
    }
}

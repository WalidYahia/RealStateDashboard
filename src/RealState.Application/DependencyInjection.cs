using Microsoft.Extensions.DependencyInjection;
using RealState.Application.Dashboards;

namespace RealState.Application;

public static class DependencyInjection
{
    /// <summary>Registers application services (dashboard aggregation, validators, mappers).</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddScoped<Accounting.IAccountingService, Accounting.AccountingService>();
        services.AddScoped<Accounting.IAccountingEngine, Accounting.AccountingEngine>();
        services.AddScoped<Accounting.ILedgerBackfillService, Accounting.LedgerBackfillService>();
        services.AddScoped<Accounting.ISafeBalanceGuard, Accounting.SafeBalanceGuard>();
        services.AddScoped<Accounting.IFixedAssetAccounting, Accounting.FixedAssetAccounting>();
        services.AddScoped<Accounting.IOpeningBalanceService, Accounting.OpeningBalanceService>();
        services.AddScoped<Accounting.IOwnerAccounting, Accounting.OwnerAccounting>();
        services.AddScoped<Inventory.IInventoryEngine, Inventory.InventoryEngine>();
        services.AddScoped<Activity.IActivityLogger, Activity.ActivityLogger>();
        services.AddScoped<Notifications.IUserNotifier, Notifications.UserNotifier>();
        return services;
    }
}

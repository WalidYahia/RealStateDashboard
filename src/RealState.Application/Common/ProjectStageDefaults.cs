using Microsoft.EntityFrameworkCore;
using RealState.Application.Entities;
using RealState.Application.Interfaces;

namespace RealState.Application.Common;

/// <summary>
/// Built-in project stage definitions (مراحل المشاريع). Existing tenants are seeded by the <c>SeedPurchaseContractStage</c>
/// migration; a new tenant is seeded when it's created. A definition the tenant later deletes is not brought back.
/// </summary>
public static class ProjectStageDefaults
{
    /// <summary>«التعاقد على الشراء» — added to a «شراء و بيع» project automatically when its building purchase is recorded.</summary>
    public const string PurchaseContract = "التعاقد على الشراء";

    /// <summary>Seeds the built-in stage definitions for <paramref name="tenantId"/>. Returns whether anything was added (no SaveChanges).</summary>
    public static async Task<bool> EnsureAsync(IApplicationDbContext db, Guid tenantId, CancellationToken ct = default)
    {
        if (await db.StageDefinitions.IgnoreQueryFilters().AnyAsync(d => d.TenantId == tenantId && d.Name == PurchaseContract && !d.IsDeleted, ct))
            return false;
        db.StageDefinitions.Add(new StageDefinition { TenantId = tenantId, Name = PurchaseContract, SortOrder = 0, IsActive = true });
        return true;
    }
}

using Microsoft.EntityFrameworkCore;
using RealState.Application.Common;
using RealState.Application.Entities;
using RealState.Application.Interfaces;

namespace RealState.Web.Areas.Projects;

/// <summary>Project stage rules shared by the stages screens and the building purchase («عقد شراء العقار»).</summary>
public static class ProjectStages
{
    /// <summary>Auto-generated activities that mark a stage's start / end (their presence tracks the stage status).</summary>
    public const string StartActivity = "بدء المرحلة";
    public const string EndActivity = "إنهاء المرحلة";

    /// <summary>
    /// The project's actual start = the earliest stage actual start; actual end = the latest stage actual end, but only once
    /// every stage has ended. Reads the saved stages — call after SaveChanges when stages were just added / removed.
    /// </summary>
    public static async Task RecalcProjectActualsAsync(IApplicationDbContext db, Guid projectId, CancellationToken ct)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null) return;
        var stages = await db.ProjectStages.Where(s => s.ProjectId == projectId).ToListAsync(ct);
        var starts = stages.Where(s => s.ActualStartDate.HasValue).Select(s => s.ActualStartDate!.Value).ToList();
        project.ActualStartDate = starts.Count > 0 ? starts.Min() : (DateTime?)null;
        project.ActualEndDate = stages.Count > 0 && stages.All(s => s.ActualEndDate.HasValue)
            ? stages.Max(s => s.ActualEndDate!.Value) : (DateTime?)null;
    }

    /// <summary>
    /// «التعاقد على الشراء»: the stage a «شراء و بيع» project gets when its building purchase is recorded — started and
    /// completed at the contract's date (with its start / end activities). Kept at that date when the contract's date
    /// changes. No SaveChanges; returns whether the stage was just created.
    /// </summary>
    public static async Task<bool> SyncPurchaseContractStageAsync(IApplicationDbContext db, Guid projectId, DateTime date, string? note, CancellationToken ct)
    {
        var stage = await db.ProjectStages.FirstOrDefaultAsync(s => s.ProjectId == projectId && s.Name == ProjectStageDefaults.PurchaseContract, ct);
        if (stage is null)
        {
            stage = new ProjectStage
            {
                ProjectId = projectId, Name = ProjectStageDefaults.PurchaseContract,
                PlannedStartDate = date, PlannedEndDate = date, ActualStartDate = date, ActualEndDate = date, Notes = note
            };
            db.ProjectStages.Add(stage);
            db.StageActivities.Add(new StageActivity { StageId = stage.Id, Activity = StartActivity, Date = date });
            db.StageActivities.Add(new StageActivity { StageId = stage.Id, Activity = EndActivity, Date = date });
            return true;
        }

        // The contract's date moved: the stage (and its start / end activities) moves with it.
        stage.PlannedStartDate = stage.PlannedEndDate = stage.ActualStartDate = stage.ActualEndDate = date;
        foreach (var a in await db.StageActivities.Where(a => a.StageId == stage.Id && (a.Activity == StartActivity || a.Activity == EndActivity)).ToListAsync(ct))
            a.Date = date;
        return false;
    }

    /// <summary>
    /// Removes the «التعاقد على الشراء» stage when its contract is deleted — unless the user has since recorded their own
    /// activities or expenses on it (then it stays as it is). No SaveChanges; returns whether it was removed.
    /// </summary>
    public static async Task<bool> RemovePurchaseContractStageAsync(IApplicationDbContext db, Guid projectId, CancellationToken ct)
    {
        var stage = await db.ProjectStages.FirstOrDefaultAsync(s => s.ProjectId == projectId && s.Name == ProjectStageDefaults.PurchaseContract, ct);
        if (stage is null) return false;
        var activities = await db.StageActivities.Where(a => a.StageId == stage.Id).ToListAsync(ct);
        if (activities.Any(a => a.Activity != StartActivity && a.Activity != EndActivity)
            || await db.StageExpenses.AnyAsync(e => e.StageId == stage.Id, ct))
            return false;
        db.StageActivities.RemoveRange(activities);
        db.ProjectStages.Remove(stage);
        return true;
    }
}

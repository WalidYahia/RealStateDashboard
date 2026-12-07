using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealState.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PurchaseDescriptionAndContractStage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "RealEstatePurchases",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "");

            // Contracts saved before the description existed.
            migrationBuilder.Sql(@"UPDATE RealEstatePurchases SET Description = N'شراء عقار' WHERE Description = N'';");

            // The built-in stage definition «التعاقد على الشراء» for every tenant that lacks it.
            migrationBuilder.Sql(@"
INSERT INTO StageDefinitions (Id, TenantId, Name, SortOrder, IsActive, CreatedAt, IsDeleted)
SELECT NEWID(), t.Id, N'التعاقد على الشراء', 0, 1, SYSUTCDATETIME(), 0
FROM Tenants t
WHERE NOT EXISTS (SELECT 1 FROM StageDefinitions d WHERE d.TenantId = t.Id AND d.Name = N'التعاقد على الشراء' AND d.IsDeleted = 0);");

            // Contracts recorded before this: their project gets the stage too, started and completed at the contract's date
            // (dates are stored in UTC on both sides, so they copy as they are), with its start / end activities.
            migrationBuilder.Sql(@"
DECLARE @new TABLE (StageId uniqueidentifier, TenantId uniqueidentifier, ProjectId uniqueidentifier, D datetime2);
INSERT INTO @new
SELECT NEWID(), p.TenantId, p.ProjectId, p.PurchaseDate
FROM RealEstatePurchases p
WHERE p.IsDeleted = 0
  AND NOT EXISTS (SELECT 1 FROM ProjectStages s WHERE s.ProjectId = p.ProjectId AND s.Name = N'التعاقد على الشراء' AND s.IsDeleted = 0);

INSERT INTO ProjectStages (Id, TenantId, ProjectId, Name, PlannedStartDate, ActualStartDate, PlannedEndDate, ActualEndDate, Notes, CreatedAt, IsDeleted)
SELECT StageId, TenantId, ProjectId, N'التعاقد على الشراء', D, D, D, D, N'أُضيفت تلقائيًا مع عقد شراء العقار.', SYSUTCDATETIME(), 0 FROM @new;

INSERT INTO StageActivities (Id, TenantId, StageId, Activity, Date, CreatedAt, IsDeleted)
SELECT NEWID(), TenantId, StageId, N'بدء المرحلة', D, SYSUTCDATETIME(), 0 FROM @new
UNION ALL
SELECT NEWID(), TenantId, StageId, N'إنهاء المرحلة', D, SYSUTCDATETIME(), 0 FROM @new;

-- The project's actual start = earliest stage start; actual end = latest stage end once every stage has ended.
UPDATE pr SET
    ActualStartDate = (SELECT MIN(s.ActualStartDate) FROM ProjectStages s WHERE s.ProjectId = pr.Id AND s.IsDeleted = 0),
    ActualEndDate = CASE WHEN EXISTS (SELECT 1 FROM ProjectStages s WHERE s.ProjectId = pr.Id AND s.IsDeleted = 0 AND s.ActualEndDate IS NULL)
                         THEN NULL
                         ELSE (SELECT MAX(s.ActualEndDate) FROM ProjectStages s WHERE s.ProjectId = pr.Id AND s.IsDeleted = 0) END
FROM Projects pr
WHERE pr.Id IN (SELECT ProjectId FROM @new);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Description",
                table: "RealEstatePurchases");
        }
    }
}

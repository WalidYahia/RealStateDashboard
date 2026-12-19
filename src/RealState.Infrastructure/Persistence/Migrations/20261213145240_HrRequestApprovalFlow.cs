using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealState.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HrRequestApprovalFlow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Notes",
                table: "Vacations",
                type: "nvarchar(max)",
                nullable: true);

            // Vacations / leave requests recorded before the approval flow were entered by HR — they stay accepted.
            migrationBuilder.AddColumn<int>(
                name: "Status",
                table: "Vacations",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "Notes",
                table: "LeaveRequests",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Status",
                table: "LeaveRequests",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<bool>(
                name: "IsDepartmentHead",
                table: "JobRoles",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "HrRequestLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    At = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ByName = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeletedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HrRequestLogs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Missions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    ApplyDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StartAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EndAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Purpose = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeletedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Missions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Missions_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Vacations_TenantId_Status",
                table: "Vacations",
                columns: new[] { "TenantId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_LeaveRequests_TenantId_Status",
                table: "LeaveRequests",
                columns: new[] { "TenantId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_HrRequestLogs_Kind_RequestId",
                table: "HrRequestLogs",
                columns: new[] { "Kind", "RequestId" });

            migrationBuilder.CreateIndex(
                name: "IX_Missions_EmployeeId",
                table: "Missions",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Missions_TenantId_Number",
                table: "Missions",
                columns: new[] { "TenantId", "Number" });

            // The built-in job role «رئيس قسم» for every tenant: adopt an existing role with that name, otherwise add it.
            migrationBuilder.Sql(@"
;WITH h AS (
    SELECT Id, ROW_NUMBER() OVER (PARTITION BY TenantId ORDER BY CreatedAt) AS rn
    FROM JobRoles WHERE Name = N'رئيس قسم' AND IsDeleted = 0)
UPDATE JobRoles SET IsDepartmentHead = 1, IsActive = 1 WHERE Id IN (SELECT Id FROM h WHERE rn = 1);

INSERT INTO JobRoles (Id, TenantId, Name, IsActive, IsSalesperson, IsDepartmentHead, CreatedAt, CreatedBy, IsDeleted)
SELECT NEWID(), t.Id, N'رئيس قسم', 1, 0, 1, SYSUTCDATETIME(), N'system', 0
FROM Tenants t
WHERE t.IsDeleted = 0
  AND NOT EXISTS (SELECT 1 FROM JobRoles r WHERE r.TenantId = t.Id AND r.IsDepartmentHead = 1 AND r.IsDeleted = 0);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HrRequestLogs");

            migrationBuilder.DropTable(
                name: "Missions");

            migrationBuilder.DropIndex(
                name: "IX_Vacations_TenantId_Status",
                table: "Vacations");

            migrationBuilder.DropIndex(
                name: "IX_LeaveRequests_TenantId_Status",
                table: "LeaveRequests");

            migrationBuilder.DropColumn(
                name: "Notes",
                table: "Vacations");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "Vacations");

            migrationBuilder.DropColumn(
                name: "Notes",
                table: "LeaveRequests");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "LeaveRequests");

            migrationBuilder.DropColumn(
                name: "IsDepartmentHead",
                table: "JobRoles");
        }
    }
}

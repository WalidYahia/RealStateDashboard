using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealState.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TaskStatuses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "StatusId",
                table: "WorkTasks",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "WorkTaskStatuses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Color = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IsDefault = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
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
                    table.PrimaryKey("PK_WorkTaskStatuses", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkTasks_StatusId",
                table: "WorkTasks",
                column: "StatusId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkTaskStatuses_TenantId_SortOrder",
                table: "WorkTaskStatuses",
                columns: new[] { "TenantId", "SortOrder" });

            migrationBuilder.AddForeignKey(
                name: "FK_WorkTasks_WorkTaskStatuses_StatusId",
                table: "WorkTasks",
                column: "StatusId",
                principalTable: "WorkTaskStatuses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Seed every tenant's statuses: the three built-in ones (same names as before) plus «معلّقة» and
            // «تحتاج مناقشة» (TaskStatusDefaults keeps the same list for tenants created later).
            migrationBuilder.Sql(@"
INSERT INTO [WorkTaskStatuses] ([Id],[TenantId],[Name],[Color],[Kind],[SortOrder],[IsDefault],[IsActive],[CreatedAt],[CreatedBy],[IsDeleted])
SELECT NEWID(), t.[Id], v.[Name], v.[Color], v.[Kind], v.[SortOrder], v.[IsDefault], 1, SYSUTCDATETIME(), N'system', 0
FROM [Tenants] t
CROSS JOIN (VALUES
    (N'قيد الانتظار', N'#64748b', 0, 1, 1),
    (N'قيد التنفيذ', N'#2563eb', 1, 2, 0),
    (N'معلّقة', N'#dc2626', 1, 3, 0),
    (N'تحتاج مناقشة', N'#d97706', 1, 4, 0),
    (N'مكتملة', N'#16a34a', 2, 5, 0)) AS v([Name],[Color],[Kind],[SortOrder],[IsDefault])
WHERE t.[IsDeleted] = 0
  AND NOT EXISTS (SELECT 1 FROM [WorkTaskStatuses] s WHERE s.[TenantId] = t.[Id]);");

            // Link each existing task to its tenant's status matching its old built-in status
            // (Todo → قيد الانتظار, InProgress → قيد التنفيذ, Completed → مكتملة).
            migrationBuilder.Sql(@"
UPDATE w
SET w.[StatusId] = (SELECT TOP 1 s.[Id] FROM [WorkTaskStatuses] s
                    WHERE s.[TenantId] = w.[TenantId] AND s.[Kind] = w.[Status] AND s.[IsDeleted] = 0
                    ORDER BY s.[SortOrder])
FROM [WorkTasks] w
WHERE w.[StatusId] IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_WorkTasks_WorkTaskStatuses_StatusId",
                table: "WorkTasks");

            migrationBuilder.DropTable(
                name: "WorkTaskStatuses");

            migrationBuilder.DropIndex(
                name: "IX_WorkTasks_StatusId",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "StatusId",
                table: "WorkTasks");
        }
    }
}

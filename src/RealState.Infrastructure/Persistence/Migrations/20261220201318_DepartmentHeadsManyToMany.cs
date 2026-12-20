using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealState.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DepartmentHeadsManyToMany : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DepartmentHeads",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DepartmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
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
                    table.PrimaryKey("PK_DepartmentHeads", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DepartmentHeads_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalTable: "Departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DepartmentHeads_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentHeads_DepartmentId",
                table: "DepartmentHeads",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentHeads_EmployeeId",
                table: "DepartmentHeads",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentHeads_TenantId_EmployeeId_DepartmentId",
                table: "DepartmentHeads",
                columns: new[] { "TenantId", "EmployeeId", "DepartmentId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            // Carry over the existing heads: every live employee in the «رئيس قسم» role heads his own department.
            migrationBuilder.Sql("""
                INSERT INTO [DepartmentHeads] ([Id], [TenantId], [EmployeeId], [DepartmentId], [CreatedAt], [CreatedBy], [IsDeleted])
                SELECT NEWID(), e.[TenantId], e.[Id], e.[DepartmentId], SYSUTCDATETIME(), N'migration', 0
                FROM [Employees] e
                INNER JOIN [JobRoles] r ON r.[Id] = e.[JobRoleId] AND r.[IsDepartmentHead] = 1
                INNER JOIN [Departments] d ON d.[Id] = e.[DepartmentId] AND d.[IsDeleted] = 0
                WHERE e.[IsDeleted] = 0 AND e.[DepartmentId] IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DepartmentHeads");
        }
    }
}

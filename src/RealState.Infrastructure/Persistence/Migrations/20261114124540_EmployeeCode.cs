using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealState.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EmployeeCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Code",
                table: "Employees",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            // Seed: existing employees (soft-deleted too) take their Id as the code — lower-case, the same text as
            // Guid.ToString() that the app uses for new employees left without a code. Runs before the unique index.
            migrationBuilder.Sql("UPDATE [Employees] SET [Code] = LOWER(CONVERT(nvarchar(36), [Id])) WHERE [Code] = N'';");

            migrationBuilder.CreateIndex(
                name: "IX_Employees_TenantId_Code",
                table: "Employees",
                columns: new[] { "TenantId", "Code" },
                unique: true,
                filter: "[IsDeleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Employees_TenantId_Code",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "Code",
                table: "Employees");
        }
    }
}

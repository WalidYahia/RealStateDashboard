using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealState.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SalaryLineBranch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Branch",
                table: "SalarySheetLines",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            // Lines saved before the branch was kept: take the employee's current الموقع / الفرع.
            migrationBuilder.Sql(@"
UPDATE l SET l.Branch = b.Name
FROM SalarySheetLines l
JOIN Employees e ON e.Id = l.EmployeeId
JOIN Branches b ON b.Id = e.BranchId
WHERE l.Branch IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Branch",
                table: "SalarySheetLines");
        }
    }
}

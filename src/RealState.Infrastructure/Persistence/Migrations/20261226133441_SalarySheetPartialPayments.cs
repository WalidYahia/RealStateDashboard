using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealState.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SalarySheetPartialPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "PaidTotal",
                table: "SalarySheets",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "SalarySheetPayments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SheetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TxnId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PaidAt = table.Column<DateTime>(type: "datetime2", nullable: false),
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
                    table.PrimaryKey("PK_SalarySheetPayments", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SalarySheetPayments_LineId",
                table: "SalarySheetPayments",
                column: "LineId");

            migrationBuilder.CreateIndex(
                name: "IX_SalarySheetPayments_SheetId",
                table: "SalarySheetPayments",
                column: "SheetId");

            migrationBuilder.CreateIndex(
                name: "IX_SalarySheetPayments_TxnId",
                table: "SalarySheetPayments",
                column: "TxnId");

            // Sheets paid before partial payments: their one expense paid every employee in full — carry that over as
            // one share per employee, so the sheet / row states and later deletes work the same way.
            migrationBuilder.Sql(@"
INSERT INTO SalarySheetPayments (Id, TenantId, SheetId, LineId, EmployeeId, TxnId, Amount, PaidAt, CreatedAt, CreatedBy, IsDeleted)
SELECT NEWID(), l.TenantId, s.Id, l.Id, l.EmployeeId, s.PaymentTxnId, l.NetSalary, COALESCE(s.PaidAt, s.CreatedAt), SYSUTCDATETIME(), 'migration', 0
FROM SalarySheets s
JOIN SalarySheetLines l ON l.SheetId = s.Id AND l.IsDeleted = 0
WHERE s.Status = 1 AND s.PaymentTxnId IS NOT NULL AND s.IsDeleted = 0 AND l.NetSalary > 0;

UPDATE s SET PaidTotal = p.Total
FROM SalarySheets s
JOIN (SELECT SheetId, SUM(Amount) AS Total FROM SalarySheetPayments WHERE IsDeleted = 0 GROUP BY SheetId) p ON p.SheetId = s.Id;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SalarySheetPayments");

            migrationBuilder.DropColumn(
                name: "PaidTotal",
                table: "SalarySheets");
        }
    }
}

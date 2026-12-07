using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealState.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EstatePurchaseAsExpense : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SupplierPayments_EstateInstallmentId",
                table: "SupplierPayments");

            migrationBuilder.DropColumn(
                name: "EstateInstallmentId",
                table: "SupplierPayments");

            // A building purchase is now a project expense (المشتريات 5300), like a purchase invoice — move the debit of the
            // purchases posted earlier off «مخزون العقارات» (1400), to the same tenant's 5300.
            migrationBuilder.Sql(@"
UPDATE l SET l.AccountId = np.Id
FROM JournalLines l
JOIN JournalEntries e ON e.Id = l.JournalEntryId
JOIN Accounts oa ON oa.Id = l.AccountId
CROSS APPLY (SELECT TOP 1 a.Id FROM Accounts a WHERE a.TenantId = l.TenantId AND a.Code = '5300' AND a.IsDeleted = 0) np
WHERE e.SourceType = 'RealEstatePurchase' AND oa.Code = '1400' AND l.Debit > 0;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "EstateInstallmentId",
                table: "SupplierPayments",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierPayments_EstateInstallmentId",
                table: "SupplierPayments",
                column: "EstateInstallmentId");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealState.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ContractorClassifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ClassificationId",
                table: "Contractors",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ContractorClassifications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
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
                    table.PrimaryKey("PK_ContractorClassifications", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Contractors_ClassificationId",
                table: "Contractors",
                column: "ClassificationId");

            migrationBuilder.AddForeignKey(
                name: "FK_Contractors_ContractorClassifications_ClassificationId",
                table: "Contractors",
                column: "ClassificationId",
                principalTable: "ContractorClassifications",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Every company gets «مقاول عام», and its existing contractors are put on it.
            migrationBuilder.Sql(@"
INSERT INTO ContractorClassifications (Id, TenantId, Name, CreatedAt, CreatedBy, IsDeleted)
SELECT NEWID(), t.Id, N'مقاول عام', SYSUTCDATETIME(), N'migration', 0
FROM Tenants t
WHERE NOT EXISTS (SELECT 1 FROM ContractorClassifications c WHERE c.TenantId = t.Id AND c.Name = N'مقاول عام' AND c.IsDeleted = 0);

UPDATE ct SET ClassificationId = cl.Id
FROM Contractors ct
JOIN ContractorClassifications cl ON cl.TenantId = ct.TenantId AND cl.Name = N'مقاول عام' AND cl.IsDeleted = 0
WHERE ct.ClassificationId IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Contractors_ContractorClassifications_ClassificationId",
                table: "Contractors");

            migrationBuilder.DropTable(
                name: "ContractorClassifications");

            migrationBuilder.DropIndex(
                name: "IX_Contractors_ClassificationId",
                table: "Contractors");

            migrationBuilder.DropColumn(
                name: "ClassificationId",
                table: "Contractors");
        }
    }
}

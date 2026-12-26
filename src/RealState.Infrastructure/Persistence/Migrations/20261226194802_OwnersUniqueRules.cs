using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealState.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OwnersUniqueRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "ExternalPartners",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "CompanyOwners",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.CreateIndex(
                name: "IX_OwnershipChanges_TenantId_EffectiveDate",
                table: "OwnershipChanges",
                columns: new[] { "TenantId", "EffectiveDate" },
                unique: true,
                filter: "[IsDeleted] = 0 AND [Status] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalPartners_TenantId_Name",
                table: "ExternalPartners",
                columns: new[] { "TenantId", "Name" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_CompanyOwners_TenantId_Name",
                table: "CompanyOwners",
                columns: new[] { "TenantId", "Name" },
                unique: true,
                filter: "[IsDeleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_OwnershipChanges_TenantId_EffectiveDate",
                table: "OwnershipChanges");

            migrationBuilder.DropIndex(
                name: "IX_ExternalPartners_TenantId_Name",
                table: "ExternalPartners");

            migrationBuilder.DropIndex(
                name: "IX_CompanyOwners_TenantId_Name",
                table: "CompanyOwners");

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "ExternalPartners",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200);

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "CompanyOwners",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200);
        }
    }
}

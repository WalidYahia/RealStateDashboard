using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealState.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BranchGeoLocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "GeoRadiusMeters",
                table: "Employees",
                type: "int",
                nullable: false,
                defaultValue: 100);

            migrationBuilder.AddColumn<double>(
                name: "Latitude",
                table: "Branches",
                type: "float",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "Longitude",
                table: "Branches",
                type: "float",
                nullable: true);

            // Carry over what was set with the per-employee zones: each employee keeps the radius of their first active
            // zone, and a branch takes the centre of the first active zone of one of its employees.
            migrationBuilder.Sql(@"
UPDATE e SET GeoRadiusMeters = z.RadiusMeters
FROM Employees e
CROSS APPLY (SELECT TOP 1 RadiusMeters FROM EmployeeGeoZones
             WHERE EmployeeId = e.Id AND IsActive = 1 AND IsDeleted = 0 ORDER BY CreatedAt) z;

UPDATE b SET Latitude = z.Latitude, Longitude = z.Longitude
FROM Branches b
CROSS APPLY (SELECT TOP 1 g.Latitude, g.Longitude FROM EmployeeGeoZones g
             JOIN Employees e ON e.Id = g.EmployeeId
             WHERE e.BranchId = b.Id AND g.IsActive = 1 AND g.IsDeleted = 0 ORDER BY g.CreatedAt) z;

UPDATE e SET GeoFenceEnabled = 0
FROM Employees e LEFT JOIN Branches b ON b.Id = e.BranchId
WHERE e.GeoFenceEnabled = 1 AND (b.Latitude IS NULL OR b.Longitude IS NULL);");

            migrationBuilder.DropTable(
                name: "EmployeeGeoZones");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "GeoRadiusMeters",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "Latitude",
                table: "Branches");

            migrationBuilder.DropColumn(
                name: "Longitude",
                table: "Branches");

            migrationBuilder.CreateTable(
                name: "EmployeeGeoZones",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeletedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    Latitude = table.Column<double>(type: "float", nullable: false),
                    Longitude = table.Column<double>(type: "float", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    RadiusMeters = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Usage = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeGeoZones", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EmployeeGeoZones_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeGeoZones_EmployeeId",
                table: "EmployeeGeoZones",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeGeoZones_TenantId_EmployeeId",
                table: "EmployeeGeoZones",
                columns: new[] { "TenantId", "EmployeeId" });
        }
    }
}

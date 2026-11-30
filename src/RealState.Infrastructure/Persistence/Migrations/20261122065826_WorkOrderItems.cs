using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealState.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Work orders move from a single built-in item (بيان/وحدة/كمية/فئة + progress fields) to one or more rows
    /// (WorkOrderItems). Each existing order becomes one row: الإجمالي = الكمية × الفئة, the progress fields are copied,
    /// and the old unit/quantity/rate breakdown is kept in the row's البيان. Existing progress logs are stamped with
    /// that row's البيان. The old columns are dropped only after the data is copied.
    /// </summary>
    public partial class WorkOrderItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ItemDescription",
                table: "WorkOrderLogs",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "WorkOrderItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkOrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Total = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ExecutionPercent = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    UpliftPercent = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Deductions = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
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
                    table.PrimaryKey("PK_WorkOrderItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkOrderItems_WorkOrders_WorkOrderId",
                        column: x => x.WorkOrderId,
                        principalTable: "WorkOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkOrderItems_WorkOrderId",
                table: "WorkOrderItems",
                column: "WorkOrderId");

            // Existing orders → one row each (soft-deleted orders keep a soft-deleted row). The old breakdown
            // «(الكمية × الفئة)» is appended to البيان so nothing is lost when the columns are dropped.
            migrationBuilder.Sql(@"
INSERT INTO [WorkOrderItems] ([Id], [TenantId], [WorkOrderId], [SortOrder], [Description], [Total],
    [ExecutionPercent], [UpliftPercent], [Deductions], [CreatedAt], [CreatedBy], [UpdatedAt], [UpdatedBy],
    [IsDeleted], [DeletedAt], [DeletedBy])
SELECT NEWID(), o.[TenantId], o.[Id], 0,
    o.[ItemDescription] + N' (' + CAST(CAST(o.[Quantity] AS decimal(18,2)) AS nvarchar(40))
        + CASE WHEN LTRIM(RTRIM(o.[Unit])) = N'' THEN N'' ELSE N' ' + o.[Unit] END
        + N' × ' + CAST(CAST(o.[Rate] AS decimal(18,2)) AS nvarchar(40)) + N')',
    CAST(ROUND(o.[Quantity] * o.[Rate], 2) AS decimal(18,2)),
    o.[ExecutionPercent], o.[UpliftPercent], o.[Deductions],
    o.[CreatedAt], o.[CreatedBy], o.[UpdatedAt], o.[UpdatedBy], o.[IsDeleted], o.[DeletedAt], o.[DeletedBy]
FROM [WorkOrders] o;");

            migrationBuilder.Sql(@"
UPDATE l SET l.[ItemDescription] = i.[Description]
FROM [WorkOrderLogs] l
INNER JOIN [WorkOrderItems] i ON i.[WorkOrderId] = l.[WorkOrderId];");

            migrationBuilder.DropColumn(name: "Deductions", table: "WorkOrders");
            migrationBuilder.DropColumn(name: "ExecutionPercent", table: "WorkOrders");
            migrationBuilder.DropColumn(name: "ItemDescription", table: "WorkOrders");
            migrationBuilder.DropColumn(name: "Quantity", table: "WorkOrders");
            migrationBuilder.DropColumn(name: "Rate", table: "WorkOrders");
            migrationBuilder.DropColumn(name: "Unit", table: "WorkOrders");
            migrationBuilder.DropColumn(name: "UpliftPercent", table: "WorkOrders");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "Deductions", table: "WorkOrders", type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "ExecutionPercent", table: "WorkOrders", type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<string>(
                name: "ItemDescription", table: "WorkOrders", type: "nvarchar(max)", nullable: false, defaultValue: "");
            migrationBuilder.AddColumn<decimal>(
                name: "Quantity", table: "WorkOrders", type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "Rate", table: "WorkOrders", type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<string>(
                name: "Unit", table: "WorkOrders", type: "nvarchar(max)", nullable: false, defaultValue: "");
            migrationBuilder.AddColumn<decimal>(
                name: "UpliftPercent", table: "WorkOrders", type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m);

            // Best effort: the first row goes back into the order (quantity 1 × its الإجمالي); further rows are lost.
            migrationBuilder.Sql(@"
UPDATE o SET o.[ItemDescription] = i.[Description], o.[Quantity] = 1, o.[Rate] = i.[Total],
    o.[ExecutionPercent] = i.[ExecutionPercent], o.[UpliftPercent] = i.[UpliftPercent], o.[Deductions] = i.[Deductions]
FROM [WorkOrders] o
INNER JOIN [WorkOrderItems] i ON i.[WorkOrderId] = o.[Id]
WHERE i.[SortOrder] = (SELECT MIN(x.[SortOrder]) FROM [WorkOrderItems] x WHERE x.[WorkOrderId] = o.[Id] AND x.[IsDeleted] = 0)
  AND i.[IsDeleted] = 0;");

            migrationBuilder.DropTable(name: "WorkOrderItems");

            migrationBuilder.DropColumn(name: "ItemDescription", table: "WorkOrderLogs");
        }
    }
}

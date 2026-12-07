using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealState.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ProjectIsBuySell : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsBuySell",
                table: "Projects",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // «سمسرة» briefly existed as a project type (BaseType 3) before it became this option — drop any such type
            // definition seeded meanwhile, unless a project uses it.
            migrationBuilder.Sql(@"
DELETE t FROM ProjectTypes t
WHERE t.BaseType = 3 AND NOT EXISTS (SELECT 1 FROM Projects p WHERE p.ProjectTypeId = t.Id);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsBuySell",
                table: "Projects");
        }
    }
}

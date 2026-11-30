using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealState.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SalarySheetColumnLetters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The attendance-sheet settings switched from header names ("Code", "Check In" …) to Excel column letters.
            // Any value that isn't already a 1–2 letter column becomes the default (A / B / C; the optional date → none).
            migrationBuilder.Sql(@"
UPDATE [SalarySettings] SET [SheetCodeColumn] = N'A'
    WHERE [SheetCodeColumn] NOT LIKE N'[A-Z]' AND [SheetCodeColumn] NOT LIKE N'[A-Z][A-Z]';
UPDATE [SalarySettings] SET [SheetCheckInColumn] = N'B'
    WHERE [SheetCheckInColumn] NOT LIKE N'[A-Z]' AND [SheetCheckInColumn] NOT LIKE N'[A-Z][A-Z]';
UPDATE [SalarySettings] SET [SheetCheckOutColumn] = N'C'
    WHERE [SheetCheckOutColumn] NOT LIKE N'[A-Z]' AND [SheetCheckOutColumn] NOT LIKE N'[A-Z][A-Z]';
UPDATE [SalarySettings] SET [SheetDateColumn] = NULL
    WHERE [SheetDateColumn] IS NOT NULL AND [SheetDateColumn] NOT LIKE N'[A-Z]' AND [SheetDateColumn] NOT LIKE N'[A-Z][A-Z]';
UPDATE [SalarySettings] SET [SheetCodeColumn] = UPPER([SheetCodeColumn]), [SheetCheckInColumn] = UPPER([SheetCheckInColumn]),
    [SheetCheckOutColumn] = UPPER([SheetCheckOutColumn]), [SheetDateColumn] = UPPER([SheetDateColumn]);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}

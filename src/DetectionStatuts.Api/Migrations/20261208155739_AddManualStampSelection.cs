using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DetectionStatuts.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddManualStampSelection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ConfirmationDate",
                table: "ExtractedDates",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExtractionStatus",
                table: "ExtractedDates",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "ManualVerificationRequired");

            migrationBuilder.AddColumn<bool>(
                name: "IsConfirmed",
                table: "ExtractedDates",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsSelected",
                table: "DetectedStamps",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SelectionDate",
                table: "DetectedStamps",
                type: "datetimeoffset",
                nullable: true);

            // Rétro-remplissage des lignes existantes depuis les champs historiques.
            migrationBuilder.Sql(
                "UPDATE [ExtractedDates] SET [ExtractionStatus] = 'DateDetected' WHERE [ExtractedDate] IS NOT NULL");
            migrationBuilder.Sql(
                "UPDATE [ExtractedDates] SET [IsConfirmed] = [IsValidated], [ConfirmationDate] = [ValidationDate] WHERE [IsValidated] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ConfirmationDate",
                table: "ExtractedDates");

            migrationBuilder.DropColumn(
                name: "ExtractionStatus",
                table: "ExtractedDates");

            migrationBuilder.DropColumn(
                name: "IsConfirmed",
                table: "ExtractedDates");

            migrationBuilder.DropColumn(
                name: "IsSelected",
                table: "DetectedStamps");

            migrationBuilder.DropColumn(
                name: "SelectionDate",
                table: "DetectedStamps");
        }
    }
}

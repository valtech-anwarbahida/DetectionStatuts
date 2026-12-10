using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DetectionStatuts.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddDateRecognitionFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OcrConfig",
                table: "ExtractedDates",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RegionHeight",
                table: "ExtractedDates",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RegionWidth",
                table: "ExtractedDates",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RegionX",
                table: "ExtractedDates",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RegionY",
                table: "ExtractedDates",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "RotationAngle",
                table: "ExtractedDates",
                type: "float",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OcrConfig",
                table: "ExtractedDates");

            migrationBuilder.DropColumn(
                name: "RegionHeight",
                table: "ExtractedDates");

            migrationBuilder.DropColumn(
                name: "RegionWidth",
                table: "ExtractedDates");

            migrationBuilder.DropColumn(
                name: "RegionX",
                table: "ExtractedDates");

            migrationBuilder.DropColumn(
                name: "RegionY",
                table: "ExtractedDates");

            migrationBuilder.DropColumn(
                name: "RotationAngle",
                table: "ExtractedDates");
        }
    }
}

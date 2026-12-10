using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DetectionStatuts.Api.Migrations
{
    /// <inheritdoc />
    public partial class RemoveOcrTextColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RawText",
                table: "ExtractedDates");

            migrationBuilder.DropColumn(
                name: "DetectedText",
                table: "DetectedStamps");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RawText",
                table: "ExtractedDates",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "DetectedText",
                table: "DetectedStamps",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");
        }
    }
}

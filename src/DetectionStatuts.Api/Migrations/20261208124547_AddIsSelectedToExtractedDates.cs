using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DetectionStatuts.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddIsSelectedToExtractedDates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsSelected",
                table: "ExtractedDates",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsSelected",
                table: "ExtractedDates");
        }
    }
}

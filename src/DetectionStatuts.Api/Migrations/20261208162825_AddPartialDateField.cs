using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DetectionStatuts.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddPartialDateField : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PartialDate",
                table: "ExtractedDates",
                type: "nvarchar(7)",
                maxLength: 7,
                nullable: true);

            // Rétro-remplissage : les dates complètes déjà connues fournissent leur mois+année.
            migrationBuilder.Sql(
                "UPDATE [ExtractedDates] SET [PartialDate] = CONVERT(char(7), [ExtractedDate], 120) WHERE [ExtractedDate] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PartialDate",
                table: "ExtractedDates");
        }
    }
}

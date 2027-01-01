using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EasyLearn.Api.Migrations
{
    /// <inheritdoc />
    public partial class CountMistakeOccurrences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Occurrences",
                schema: "learning",
                table: "LearnerErrors",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddCheckConstraint(
                name: "CK_LearnerErrors_Occurrences",
                schema: "learning",
                table: "LearnerErrors",
                sql: "\"Occurrences\" BETWEEN 1 AND 1000000");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_LearnerErrors_Occurrences",
                schema: "learning",
                table: "LearnerErrors");

            migrationBuilder.DropColumn(
                name: "Occurrences",
                schema: "learning",
                table: "LearnerErrors");
        }
    }
}

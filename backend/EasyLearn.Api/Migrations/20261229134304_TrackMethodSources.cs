using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EasyLearn.Api.Migrations
{
    /// <inheritdoc />
    public partial class TrackMethodSources : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MethodSourcesJson",
                schema: "learning",
                table: "LearningProfiles",
                type: "text",
                nullable: false,
                defaultValue: "[]");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MethodSourcesJson",
                schema: "learning",
                table: "LearningProfiles");
        }
    }
}

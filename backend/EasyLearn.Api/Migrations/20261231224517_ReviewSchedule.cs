using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EasyLearn.Api.Migrations
{
    /// <inheritdoc />
    public partial class ReviewSchedule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ReviewStates",
                schema: "learning",
                columns: table => new
                {
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    CourseId = table.Column<Guid>(type: "uuid", nullable: false),
                    CardId = table.Column<Guid>(type: "uuid", nullable: false),
                    StateJson = table.Column<string>(type: "jsonb", nullable: false),
                    DueAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Algorithm = table.Column<string>(type: "text", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReviewStates", x => new { x.OwnerId, x.CourseId, x.CardId });
                    table.ForeignKey(
                        name: "FK_ReviewStates_Courses_OwnerId_CourseId",
                        columns: x => new { x.OwnerId, x.CourseId },
                        principalSchema: "learning",
                        principalTable: "Courses",
                        principalColumns: new[] { "OwnerId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ReviewLogs",
                schema: "learning",
                columns: table => new
                {
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    CourseId = table.Column<Guid>(type: "uuid", nullable: false),
                    CardId = table.Column<Guid>(type: "uuid", nullable: false),
                    Rating = table.Column<int>(type: "integer", nullable: false),
                    CardVersion = table.Column<long>(type: "bigint", nullable: false),
                    ReviewVersion = table.Column<long>(type: "bigint", nullable: false),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DueAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Algorithm = table.Column<string>(type: "text", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReviewLogs", x => new { x.OwnerId, x.EventId });
                    table.CheckConstraint("CK_ReviewLogs_Rating", "\"Rating\" BETWEEN 1 AND 4");
                    table.ForeignKey(
                        name: "FK_ReviewLogs_ReviewStates_OwnerId_CourseId_CardId",
                        columns: x => new { x.OwnerId, x.CourseId, x.CardId },
                        principalSchema: "learning",
                        principalTable: "ReviewStates",
                        principalColumns: new[] { "OwnerId", "CourseId", "CardId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReviewLogs_OwnerId_CourseId_CardId_ReviewVersion",
                schema: "learning",
                table: "ReviewLogs",
                columns: new[] { "OwnerId", "CourseId", "CardId", "ReviewVersion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReviewStates_OwnerId_DueAt",
                schema: "learning",
                table: "ReviewStates",
                columns: new[] { "OwnerId", "DueAt" });

            migrationBuilder.Sql("ALTER TABLE learning.\"ReviewStates\" ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE learning.\"ReviewLogs\" ENABLE ROW LEVEL SECURITY;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReviewLogs",
                schema: "learning");

            migrationBuilder.DropTable(
                name: "ReviewStates",
                schema: "learning");
        }
    }
}

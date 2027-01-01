using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EasyLearn.Api.Migrations
{
    /// <inheritdoc />
    public partial class SyncActivity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ActivityMarks",
                schema: "learning",
                columns: table => new
                {
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActivityMarks", x => new { x.OwnerId, x.ConversationId, x.Day });
                    table.ForeignKey(
                        name: "FK_ActivityMarks_Conversations_OwnerId_ConversationId",
                        columns: x => new { x.OwnerId, x.ConversationId },
                        principalSchema: "learning",
                        principalTable: "Conversations",
                        principalColumns: new[] { "OwnerId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CourseCovers",
                schema: "learning",
                columns: table => new
                {
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    CourseId = table.Column<Guid>(type: "uuid", nullable: false),
                    Cover = table.Column<string>(type: "text", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CourseCovers", x => new { x.OwnerId, x.CourseId });
                    table.ForeignKey(
                        name: "FK_CourseCovers_Courses_OwnerId_CourseId",
                        columns: x => new { x.OwnerId, x.CourseId },
                        principalSchema: "learning",
                        principalTable: "Courses",
                        principalColumns: new[] { "OwnerId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OwnerActivities",
                schema: "learning",
                columns: table => new
                {
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    EditVersion = table.Column<long>(type: "bigint", nullable: false),
                    RecentConversationId = table.Column<Guid>(type: "uuid", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnerActivities", x => x.OwnerId);
                    table.ForeignKey(
                        name: "FK_OwnerActivities_Conversations_OwnerId_RecentConversationId",
                        columns: x => new { x.OwnerId, x.RecentConversationId },
                        principalSchema: "learning",
                        principalTable: "Conversations",
                        principalColumns: new[] { "OwnerId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_OwnerActivities_OwnerId_RecentConversationId",
                schema: "learning",
                table: "OwnerActivities",
                columns: new[] { "OwnerId", "RecentConversationId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ActivityMarks",
                schema: "learning");

            migrationBuilder.DropTable(
                name: "CourseCovers",
                schema: "learning");

            migrationBuilder.DropTable(
                name: "OwnerActivities",
                schema: "learning");
        }
    }
}

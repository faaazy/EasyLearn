using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EasyLearn.Api.Migrations
{
    /// <inheritdoc />
    public partial class PersistAiUsage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AiUsageLogs",
                schema: "learning",
                columns: table => new
                {
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Model = table.Column<string>(type: "text", nullable: false),
                    Operation = table.Column<string>(type: "text", nullable: false),
                    DurationMs = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    InputTokens = table.Column<int>(type: "integer", nullable: true),
                    OutputTokens = table.Column<int>(type: "integer", nullable: true),
                    CostUsd = table.Column<decimal>(type: "numeric", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiUsageLogs", x => new { x.OwnerId, x.Id });
                    table.CheckConstraint("CK_AiUsageLogs_NonNegativeMetrics", "\"DurationMs\" >= 0 AND \"InputTokens\" >= 0 AND \"OutputTokens\" >= 0 AND \"CostUsd\" >= 0");
                    table.ForeignKey(
                        name: "FK_AiUsageLogs_Conversations_OwnerId_ConversationId",
                        columns: x => new { x.OwnerId, x.ConversationId },
                        principalSchema: "learning",
                        principalTable: "Conversations",
                        principalColumns: new[] { "OwnerId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AiUsageLogs_OwnerId_ConversationId_CreatedAt",
                schema: "learning",
                table: "AiUsageLogs",
                columns: new[] { "OwnerId", "ConversationId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AiUsageLogs",
                schema: "learning");
        }
    }
}

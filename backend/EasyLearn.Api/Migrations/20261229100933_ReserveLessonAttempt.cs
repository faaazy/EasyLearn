using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EasyLearn.Api.Migrations
{
    /// <inheritdoc />
    public partial class ReserveLessonAttempt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AttemptExpiresAt",
                schema: "learning",
                table: "ConversationStates",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AttemptId",
                schema: "learning",
                table: "ConversationStates",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AttemptExpiresAt",
                schema: "learning",
                table: "ConversationStates");

            migrationBuilder.DropColumn(
                name: "AttemptId",
                schema: "learning",
                table: "ConversationStates");
        }
    }
}

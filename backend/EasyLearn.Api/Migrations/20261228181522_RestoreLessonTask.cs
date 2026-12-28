using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EasyLearn.Api.Migrations
{
    /// <inheritdoc />
    public partial class RestoreLessonTask : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ClientRequestId",
                schema: "learning",
                table: "Courses",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TaskImportId",
                schema: "learning",
                table: "ConversationStates",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Courses_OwnerId_ClientRequestId",
                schema: "learning",
                table: "Courses",
                columns: new[] { "OwnerId", "ClientRequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ConversationStates_OwnerId_TaskImportId",
                schema: "learning",
                table: "ConversationStates",
                columns: new[] { "OwnerId", "TaskImportId" });

            migrationBuilder.AddForeignKey(
                name: "FK_ConversationStates_ChatImports_OwnerId_TaskImportId",
                schema: "learning",
                table: "ConversationStates",
                columns: new[] { "OwnerId", "TaskImportId" },
                principalSchema: "learning",
                principalTable: "ChatImports",
                principalColumns: new[] { "OwnerId", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ConversationStates_ChatImports_OwnerId_TaskImportId",
                schema: "learning",
                table: "ConversationStates");

            migrationBuilder.DropIndex(
                name: "IX_Courses_OwnerId_ClientRequestId",
                schema: "learning",
                table: "Courses");

            migrationBuilder.DropIndex(
                name: "IX_ConversationStates_OwnerId_TaskImportId",
                schema: "learning",
                table: "ConversationStates");

            migrationBuilder.DropColumn(
                name: "ClientRequestId",
                schema: "learning",
                table: "Courses");

            migrationBuilder.DropColumn(
                name: "TaskImportId",
                schema: "learning",
                table: "ConversationStates");
        }
    }
}

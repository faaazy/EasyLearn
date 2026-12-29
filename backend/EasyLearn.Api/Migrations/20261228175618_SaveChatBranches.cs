using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EasyLearn.Api.Migrations
{
    /// <inheritdoc />
    public partial class SaveChatBranches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChatImports",
                schema: "learning",
                columns: table => new
                {
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CourseId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExternalChatId = table.Column<string>(type: "text", nullable: false),
                    BranchId = table.Column<string>(type: "text", nullable: false),
                    Total = table.Column<int>(type: "integer", nullable: false),
                    NextOffset = table.Column<int>(type: "integer", nullable: false),
                    Incomplete = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatImports", x => new { x.OwnerId, x.Id });
                    table.UniqueConstraint("AK_ChatImports_OwnerId_CourseId_ExternalChatId_Id", x => new { x.OwnerId, x.CourseId, x.ExternalChatId, x.Id });
                    table.ForeignKey(
                        name: "FK_ChatImports_Courses_OwnerId_CourseId",
                        columns: x => new { x.OwnerId, x.CourseId },
                        principalSchema: "learning",
                        principalTable: "Courses",
                        principalColumns: new[] { "OwnerId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ImportedMessages",
                schema: "learning",
                columns: table => new
                {
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    CourseId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExternalChatId = table.Column<string>(type: "text", nullable: false),
                    ExternalMessageId = table.Column<string>(type: "text", nullable: false),
                    Role = table.Column<string>(type: "text", nullable: false),
                    Text = table.Column<string>(type: "text", nullable: false),
                    SourceText = table.Column<string>(type: "text", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportedMessages", x => new { x.OwnerId, x.CourseId, x.ExternalChatId, x.ExternalMessageId });
                    table.ForeignKey(
                        name: "FK_ImportedMessages_Courses_OwnerId_CourseId",
                        columns: x => new { x.OwnerId, x.CourseId },
                        principalSchema: "learning",
                        principalTable: "Courses",
                        principalColumns: new[] { "OwnerId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ImportEntries",
                schema: "learning",
                columns: table => new
                {
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    ImportId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    CourseId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExternalChatId = table.Column<string>(type: "text", nullable: false),
                    ExternalMessageId = table.Column<string>(type: "text", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportEntries", x => new { x.OwnerId, x.ImportId, x.Position });
                    table.ForeignKey(
                        name: "FK_ImportEntries_ChatImports_OwnerId_CourseId_ExternalChatId_I~",
                        columns: x => new { x.OwnerId, x.CourseId, x.ExternalChatId, x.ImportId },
                        principalSchema: "learning",
                        principalTable: "ChatImports",
                        principalColumns: new[] { "OwnerId", "CourseId", "ExternalChatId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ImportEntries_ImportedMessages_OwnerId_CourseId_ExternalCha~",
                        columns: x => new { x.OwnerId, x.CourseId, x.ExternalChatId, x.ExternalMessageId },
                        principalSchema: "learning",
                        principalTable: "ImportedMessages",
                        principalColumns: new[] { "OwnerId", "CourseId", "ExternalChatId", "ExternalMessageId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChatImports_OwnerId_CourseId_ExternalChatId_BranchId",
                schema: "learning",
                table: "ChatImports",
                columns: new[] { "OwnerId", "CourseId", "ExternalChatId", "BranchId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ImportEntries_OwnerId_CourseId_ExternalChatId_ExternalMessa~",
                schema: "learning",
                table: "ImportEntries",
                columns: new[] { "OwnerId", "CourseId", "ExternalChatId", "ExternalMessageId" });

            migrationBuilder.CreateIndex(
                name: "IX_ImportEntries_OwnerId_CourseId_ExternalChatId_ImportId",
                schema: "learning",
                table: "ImportEntries",
                columns: new[] { "OwnerId", "CourseId", "ExternalChatId", "ImportId" });

            migrationBuilder.CreateIndex(
                name: "IX_ImportEntries_OwnerId_ImportId_ExternalMessageId",
                schema: "learning",
                table: "ImportEntries",
                columns: new[] { "OwnerId", "ImportId", "ExternalMessageId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ImportEntries",
                schema: "learning");

            migrationBuilder.DropTable(
                name: "ChatImports",
                schema: "learning");

            migrationBuilder.DropTable(
                name: "ImportedMessages",
                schema: "learning");
        }
    }
}

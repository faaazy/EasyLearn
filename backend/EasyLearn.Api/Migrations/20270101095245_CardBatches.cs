using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EasyLearn.Api.Migrations
{
    /// <inheritdoc />
    public partial class CardBatches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CardBatches",
                schema: "learning",
                columns: table => new
                {
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    CourseId = table.Column<Guid>(type: "uuid", nullable: false),
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UndoneAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ArchivedCount = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CardBatches", x => new { x.OwnerId, x.CourseId, x.Id });
                    table.ForeignKey(
                        name: "FK_CardBatches_Courses_OwnerId_CourseId",
                        columns: x => new { x.OwnerId, x.CourseId },
                        principalSchema: "learning",
                        principalTable: "Courses",
                        principalColumns: new[] { "OwnerId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CardBatchItems",
                schema: "learning",
                columns: table => new
                {
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    CourseId = table.Column<Guid>(type: "uuid", nullable: false),
                    VocabularyId = table.Column<Guid>(type: "uuid", nullable: false),
                    BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    VocabularyVersion = table.Column<long>(type: "bigint", nullable: false),
                    CardId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CardBatchItems", x => new { x.OwnerId, x.CourseId, x.VocabularyId });
                    table.ForeignKey(
                        name: "FK_CardBatchItems_CardBatches_OwnerId_CourseId_BatchId",
                        columns: x => new { x.OwnerId, x.CourseId, x.BatchId },
                        principalSchema: "learning",
                        principalTable: "CardBatches",
                        principalColumns: new[] { "OwnerId", "CourseId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CardBatchItems_Flashcards_OwnerId_CourseId_CardId",
                        columns: x => new { x.OwnerId, x.CourseId, x.CardId },
                        principalSchema: "learning",
                        principalTable: "Flashcards",
                        principalColumns: new[] { "OwnerId", "CourseId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CardBatchItems_VocabularyItems_OwnerId_CourseId_VocabularyId",
                        columns: x => new { x.OwnerId, x.CourseId, x.VocabularyId },
                        principalSchema: "learning",
                        principalTable: "VocabularyItems",
                        principalColumns: new[] { "OwnerId", "CourseId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CardBatchItems_OwnerId_CourseId_BatchId",
                schema: "learning",
                table: "CardBatchItems",
                columns: new[] { "OwnerId", "CourseId", "BatchId" });

            migrationBuilder.CreateIndex(
                name: "IX_CardBatchItems_OwnerId_CourseId_CardId",
                schema: "learning",
                table: "CardBatchItems",
                columns: new[] { "OwnerId", "CourseId", "CardId" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE learning."CardBatches" ENABLE ROW LEVEL SECURITY;
                ALTER TABLE learning."CardBatchItems" ENABLE ROW LEVEL SECURITY;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CardBatchItems",
                schema: "learning");

            migrationBuilder.DropTable(
                name: "CardBatches",
                schema: "learning");
        }
    }
}

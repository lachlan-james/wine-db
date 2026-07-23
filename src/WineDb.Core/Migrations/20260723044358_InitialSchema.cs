using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WineDb.Core.Migrations
{
    /// <inheritdoc />
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BatchJobs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AnthropicBatchId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Phase = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    RequestCount = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Error = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BatchJobs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Videos",
                columns: table => new
                {
                    Id = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    DescriptionHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    DurationSeconds = table.Column<int>(type: "int", nullable: true),
                    PublishedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    TranscriptVtt = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    DetailsFetchedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DetailsFetchError = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ExtractionState = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ExtractedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ExtractionModel = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ExtractionError = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ListingPosition = table.Column<int>(type: "int", nullable: false),
                    FirstSeenAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastSyncedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Videos", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Wines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    VideoId = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    OrdinalInVideo = table.Column<int>(type: "int", nullable: false),
                    RawLabel = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    NormalizedKey = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    Producer = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Grape = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Region = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Country = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Vintage = table.Column<int>(type: "int", nullable: true),
                    Colour = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    PriceAud = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: true),
                    PriceConfidence = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    StartSeconds = table.Column<int>(type: "int", nullable: true),
                    EndSeconds = table.Column<int>(type: "int", nullable: true),
                    PurchaseUrl = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    TastingNotes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Descriptors = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Verdict = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    NotesExtractedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Wines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Wines_Videos_VideoId",
                        column: x => x.VideoId,
                        principalTable: "Videos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BatchJobs_AnthropicBatchId",
                table: "BatchJobs",
                column: "AnthropicBatchId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Videos_DetailsFetchedAt",
                table: "Videos",
                column: "DetailsFetchedAt");

            migrationBuilder.CreateIndex(
                name: "IX_Videos_ExtractionState",
                table: "Videos",
                column: "ExtractionState");

            migrationBuilder.CreateIndex(
                name: "IX_Wines_Country",
                table: "Wines",
                column: "Country");

            migrationBuilder.CreateIndex(
                name: "IX_Wines_Grape",
                table: "Wines",
                column: "Grape");

            migrationBuilder.CreateIndex(
                name: "IX_Wines_NormalizedKey",
                table: "Wines",
                column: "NormalizedKey");

            migrationBuilder.CreateIndex(
                name: "IX_Wines_VideoId_OrdinalInVideo",
                table: "Wines",
                columns: new[] { "VideoId", "OrdinalInVideo" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BatchJobs");

            migrationBuilder.DropTable(
                name: "Wines");

            migrationBuilder.DropTable(
                name: "Videos");
        }
    }
}

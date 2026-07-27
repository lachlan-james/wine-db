using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WineDb.Core.Migrations
{
    /// <inheritdoc />
    public partial class AddRetailListings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "RetailCheckedAt",
                table: "Wines",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RetailHandle",
                table: "Wines",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RetailInStock",
                table: "Wines",
                type: "bit",
                nullable: true);

            // "None", not EF's generated "": the column round-trips through a RetailMatch enum, and an
            // empty string would fail to convert back on read for every one of the existing rows.
            migrationBuilder.AddColumn<string>(
                name: "RetailMatch",
                table: "Wines",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "None");

            migrationBuilder.AddColumn<decimal>(
                name: "RetailPriceAud",
                table: "Wines",
                type: "decimal(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RetailVintage",
                table: "Wines",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "RetailListings",
                columns: table => new
                {
                    Handle = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Vendor = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    PriceAud = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: true),
                    InStock = table.Column<bool>(type: "bit", nullable: false),
                    Vintage = table.Column<int>(type: "int", nullable: true),
                    ProductType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    FetchedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RetailListings", x => x.Handle);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Wines_RetailInStock",
                table: "Wines",
                column: "RetailInStock");

            migrationBuilder.CreateIndex(
                name: "IX_Wines_RetailPriceAud",
                table: "Wines",
                column: "RetailPriceAud");

            migrationBuilder.CreateIndex(
                name: "IX_RetailListings_ProductType",
                table: "RetailListings",
                column: "ProductType");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RetailListings");

            migrationBuilder.DropIndex(
                name: "IX_Wines_RetailInStock",
                table: "Wines");

            migrationBuilder.DropIndex(
                name: "IX_Wines_RetailPriceAud",
                table: "Wines");

            migrationBuilder.DropColumn(
                name: "RetailCheckedAt",
                table: "Wines");

            migrationBuilder.DropColumn(
                name: "RetailHandle",
                table: "Wines");

            migrationBuilder.DropColumn(
                name: "RetailInStock",
                table: "Wines");

            migrationBuilder.DropColumn(
                name: "RetailMatch",
                table: "Wines");

            migrationBuilder.DropColumn(
                name: "RetailPriceAud",
                table: "Wines");

            migrationBuilder.DropColumn(
                name: "RetailVintage",
                table: "Wines");
        }
    }
}

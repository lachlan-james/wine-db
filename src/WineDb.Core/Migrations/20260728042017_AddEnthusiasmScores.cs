using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WineDb.Core.Migrations
{
    /// <inheritdoc />
    public partial class AddEnthusiasmScores : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Enthusiasm",
                table: "Wines",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EnthusiasmFlags",
                table: "Wines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "ScoredAt",
                table: "Wines",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Wines_Enthusiasm",
                table: "Wines",
                column: "Enthusiasm");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Wines_Enthusiasm",
                table: "Wines");

            migrationBuilder.DropColumn(
                name: "Enthusiasm",
                table: "Wines");

            migrationBuilder.DropColumn(
                name: "EnthusiasmFlags",
                table: "Wines");

            migrationBuilder.DropColumn(
                name: "ScoredAt",
                table: "Wines");
        }
    }
}

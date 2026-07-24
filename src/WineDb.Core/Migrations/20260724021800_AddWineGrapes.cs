using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WineDb.Core.Migrations
{
    /// <inheritdoc />
    public partial class AddWineGrapes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WineGrapes",
                columns: table => new
                {
                    WineId = table.Column<int>(type: "int", nullable: false),
                    Ordinal = table.Column<int>(type: "int", nullable: false),
                    Grape = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WineGrapes", x => new { x.WineId, x.Ordinal });
                    table.ForeignKey(
                        name: "FK_WineGrapes_Wines_WineId",
                        column: x => x.WineId,
                        principalTable: "Wines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WineGrapes_Grape",
                table: "WineGrapes",
                column: "Grape");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WineGrapes");
        }
    }
}

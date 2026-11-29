using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vyxum.Modules.Products.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class AddBarcodeAndLotTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Barcode",
                table: "prd_Products",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "LotTracking",
                table: "prd_Products",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_prd_Products_Barcode",
                table: "prd_Products",
                column: "Barcode");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_prd_Products_Barcode",
                table: "prd_Products");

            migrationBuilder.DropColumn(
                name: "Barcode",
                table: "prd_Products");

            migrationBuilder.DropColumn(
                name: "LotTracking",
                table: "prd_Products");
        }
    }
}

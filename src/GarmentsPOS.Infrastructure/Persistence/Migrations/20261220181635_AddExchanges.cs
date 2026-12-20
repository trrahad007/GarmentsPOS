using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GarmentsPOS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddExchanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ExchangeSaleId",
                table: "SalesReturns",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsInternal",
                table: "PaymentMethods",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturns_ExchangeSaleId",
                table: "SalesReturns",
                column: "ExchangeSaleId");

            migrationBuilder.AddForeignKey(
                name: "FK_SalesReturns_Sales_ExchangeSaleId",
                table: "SalesReturns",
                column: "ExchangeSaleId",
                principalTable: "Sales",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SalesReturns_Sales_ExchangeSaleId",
                table: "SalesReturns");

            migrationBuilder.DropIndex(
                name: "IX_SalesReturns_ExchangeSaleId",
                table: "SalesReturns");

            migrationBuilder.DropColumn(
                name: "ExchangeSaleId",
                table: "SalesReturns");

            migrationBuilder.DropColumn(
                name: "IsInternal",
                table: "PaymentMethods");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GarmentsPOS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SupplierOrderResponse : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SupplierRespondedById",
                table: "PurchaseOrders",
                type: "nvarchar(450)",
                maxLength: 450,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SupplierRespondedById",
                table: "PurchaseOrders");
        }
    }
}

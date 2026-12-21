using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GarmentsPOS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReportingIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_StockTransactions_OccurredAt",
                table: "StockTransactions",
                column: "OccurredAt");

            migrationBuilder.CreateIndex(
                name: "IX_StockAdjustments_ApprovedAt",
                table: "StockAdjustments",
                column: "ApprovedAt");

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturns_ApprovedAt",
                table: "SalesReturns",
                column: "ApprovedAt");

            migrationBuilder.CreateIndex(
                name: "IX_Sales_CancelledAt",
                table: "Sales",
                column: "CancelledAt");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturns_ApprovedAt",
                table: "PurchaseReturns",
                column: "ApprovedAt");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrders_OrderDate",
                table: "PurchaseOrders",
                column: "OrderDate");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_BusinessDate",
                table: "Payments",
                column: "BusinessDate");

            migrationBuilder.CreateIndex(
                name: "IX_GoodsReceipts_ReceivedAt",
                table: "GoodsReceipts",
                column: "ReceivedAt");

            migrationBuilder.CreateIndex(
                name: "IX_GoodsReceipts_ReceivedOn",
                table: "GoodsReceipts",
                column: "ReceivedOn");

            migrationBuilder.CreateIndex(
                name: "IX_CashRegisterSessions_ClosedAt",
                table: "CashRegisterSessions",
                column: "ClosedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StockTransactions_OccurredAt",
                table: "StockTransactions");

            migrationBuilder.DropIndex(
                name: "IX_StockAdjustments_ApprovedAt",
                table: "StockAdjustments");

            migrationBuilder.DropIndex(
                name: "IX_SalesReturns_ApprovedAt",
                table: "SalesReturns");

            migrationBuilder.DropIndex(
                name: "IX_Sales_CancelledAt",
                table: "Sales");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseReturns_ApprovedAt",
                table: "PurchaseReturns");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseOrders_OrderDate",
                table: "PurchaseOrders");

            migrationBuilder.DropIndex(
                name: "IX_Payments_BusinessDate",
                table: "Payments");

            migrationBuilder.DropIndex(
                name: "IX_GoodsReceipts_ReceivedAt",
                table: "GoodsReceipts");

            migrationBuilder.DropIndex(
                name: "IX_GoodsReceipts_ReceivedOn",
                table: "GoodsReceipts");

            migrationBuilder.DropIndex(
                name: "IX_CashRegisterSessions_ClosedAt",
                table: "CashRegisterSessions");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GarmentsPOS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSalesReturns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_PaymentAllocations_OneTarget",
                table: "PaymentAllocations");

            migrationBuilder.AddColumn<decimal>(
                name: "DueReducedByReturns",
                table: "Sales",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedAmount",
                table: "Sales",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "SalesReturnId",
                table: "PaymentAllocations",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SalesReturns",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ReturnNumber = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    SaleId = table.Column<int>(type: "int", nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: true),
                    WarehouseId = table.Column<int>(type: "int", nullable: false),
                    ReturnAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    RefundTotal = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    DueReduced = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    MoneyRefund = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    RefundPaid = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    RefundPaymentMethodId = table.Column<int>(type: "int", nullable: true),
                    RefundReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ProcessedById = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    ApprovedById = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    ApprovedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    RejectedById = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    RejectedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    RejectionReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Version = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedById = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedById = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesReturns", x => x.Id);
                    table.CheckConstraint("CK_SalesReturns_Amounts", "[RefundTotal] >= 0 AND [DueReduced] >= 0 AND [MoneyRefund] >= 0 AND [RefundPaid] >= 0");
                    table.CheckConstraint("CK_SalesReturns_Rejected", "[Status] <> 'Rejected' OR ([RejectedAt] IS NOT NULL AND [RejectionReason] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_SalesReturns_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SalesReturns_PaymentMethods_RefundPaymentMethodId",
                        column: x => x.RefundPaymentMethodId,
                        principalTable: "PaymentMethods",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SalesReturns_Sales_SaleId",
                        column: x => x.SaleId,
                        principalTable: "Sales",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SalesReturns_Warehouses_WarehouseId",
                        column: x => x.WarehouseId,
                        principalTable: "Warehouses",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SalesReturnLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SalesReturnId = table.Column<int>(type: "int", nullable: false),
                    SaleLineId = table.Column<int>(type: "int", nullable: false),
                    VariantId = table.Column<int>(type: "int", nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    Condition = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    RefundAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    UnitCost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    RejectionReasonId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesReturnLines", x => x.Id);
                    table.CheckConstraint("CK_SalesReturnLines_Damaged", "[Condition] <> 'Damaged' OR [RejectionReasonId] IS NOT NULL");
                    table.CheckConstraint("CK_SalesReturnLines_Quantity", "[Quantity] > 0");
                    table.CheckConstraint("CK_SalesReturnLines_Refund", "[RefundAmount] >= 0");
                    table.ForeignKey(
                        name: "FK_SalesReturnLines_ProductVariants_VariantId",
                        column: x => x.VariantId,
                        principalTable: "ProductVariants",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SalesReturnLines_RejectionReasons_RejectionReasonId",
                        column: x => x.RejectionReasonId,
                        principalTable: "RejectionReasons",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SalesReturnLines_SaleLines_SaleLineId",
                        column: x => x.SaleLineId,
                        principalTable: "SaleLines",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SalesReturnLines_SalesReturns_SalesReturnId",
                        column: x => x.SalesReturnId,
                        principalTable: "SalesReturns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Sales_Returned",
                table: "Sales",
                sql: "[ReturnedAmount] >= 0 AND [DueReducedByReturns] >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAllocations_SalesReturnId",
                table: "PaymentAllocations",
                column: "SalesReturnId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PaymentAllocations_OneTarget",
                table: "PaymentAllocations",
                sql: "(CASE WHEN [GoodsReceiptId] IS NULL THEN 0 ELSE 1 END) + (CASE WHEN [SaleId] IS NULL THEN 0 ELSE 1 END) + (CASE WHEN [SalesReturnId] IS NULL THEN 0 ELSE 1 END) = 1");

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturnLines_RejectionReasonId",
                table: "SalesReturnLines",
                column: "RejectionReasonId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturnLines_SaleLineId",
                table: "SalesReturnLines",
                column: "SaleLineId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturnLines_SalesReturnId",
                table: "SalesReturnLines",
                column: "SalesReturnId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturnLines_VariantId",
                table: "SalesReturnLines",
                column: "VariantId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturns_CustomerId",
                table: "SalesReturns",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturns_RefundPaymentMethodId",
                table: "SalesReturns",
                column: "RefundPaymentMethodId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturns_ReturnNumber",
                table: "SalesReturns",
                column: "ReturnNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturns_SaleId",
                table: "SalesReturns",
                column: "SaleId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturns_Status_ReturnAt",
                table: "SalesReturns",
                columns: new[] { "Status", "ReturnAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturns_WarehouseId",
                table: "SalesReturns",
                column: "WarehouseId");

            migrationBuilder.AddForeignKey(
                name: "FK_PaymentAllocations_SalesReturns_SalesReturnId",
                table: "PaymentAllocations",
                column: "SalesReturnId",
                principalTable: "SalesReturns",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PaymentAllocations_SalesReturns_SalesReturnId",
                table: "PaymentAllocations");

            migrationBuilder.DropTable(
                name: "SalesReturnLines");

            migrationBuilder.DropTable(
                name: "SalesReturns");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Sales_Returned",
                table: "Sales");

            migrationBuilder.DropIndex(
                name: "IX_PaymentAllocations_SalesReturnId",
                table: "PaymentAllocations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PaymentAllocations_OneTarget",
                table: "PaymentAllocations");

            migrationBuilder.DropColumn(
                name: "DueReducedByReturns",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "ReturnedAmount",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "SalesReturnId",
                table: "PaymentAllocations");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PaymentAllocations_OneTarget",
                table: "PaymentAllocations",
                sql: "(CASE WHEN [GoodsReceiptId] IS NULL THEN 0 ELSE 1 END) + (CASE WHEN [SaleId] IS NULL THEN 0 ELSE 1 END) = 1");
        }
    }
}

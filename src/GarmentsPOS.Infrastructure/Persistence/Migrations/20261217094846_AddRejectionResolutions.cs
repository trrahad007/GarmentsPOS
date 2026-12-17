using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GarmentsPOS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRejectionResolutions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "Version",
                table: "Rejections",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateTable(
                name: "RejectionResolutions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RejectionId = table.Column<int>(type: "int", nullable: false),
                    Disposition = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    UnitCost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ResolvedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    ResolvedById = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedById = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedById = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RejectionResolutions", x => x.Id);
                    table.CheckConstraint("CK_RejectionResolutions_Disposition", "[Disposition] <> 'Pending'");
                    table.CheckConstraint("CK_RejectionResolutions_Quantity", "[Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_RejectionResolutions_Rejections_RejectionId",
                        column: x => x.RejectionId,
                        principalTable: "Rejections",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_RejectionResolutions_Disposition_ResolvedAt",
                table: "RejectionResolutions",
                columns: new[] { "Disposition", "ResolvedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_RejectionResolutions_RejectionId",
                table: "RejectionResolutions",
                column: "RejectionId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RejectionResolutions");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "Rejections");
        }
    }
}

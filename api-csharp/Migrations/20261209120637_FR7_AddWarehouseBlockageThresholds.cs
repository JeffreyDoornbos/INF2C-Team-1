using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CargoHub.Api.Migrations
{
    /// <inheritdoc />
    public partial class FR7_AddWarehouseBlockageThresholds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "order_blockage_threshold_minutes",
                table: "warehouse",
                type: "integer",
                nullable: false,
                defaultValue: 15);

            migrationBuilder.AddColumn<int>(
                name: "shipment_blockage_threshold_minutes",
                table: "warehouse",
                type: "integer",
                nullable: false,
                defaultValue: 15);

            migrationBuilder.AddColumn<int>(
                name: "transfer_blockage_threshold_minutes",
                table: "warehouse",
                type: "integer",
                nullable: false,
                defaultValue: 15);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "order_blockage_threshold_minutes",
                table: "warehouse");

            migrationBuilder.DropColumn(
                name: "shipment_blockage_threshold_minutes",
                table: "warehouse");

            migrationBuilder.DropColumn(
                name: "transfer_blockage_threshold_minutes",
                table: "warehouse");
        }
    }
}

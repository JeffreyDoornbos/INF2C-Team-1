using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CargoHub.Api.Migrations
{
    /// <inheritdoc />
    public partial class FR7_AddBlockageEmailStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "email_attempts",
                table: "blockage_notification",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "email_sent_at",
                table: "blockage_notification",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "last_email_error",
                table: "blockage_notification",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "email_attempts",
                table: "blockage_notification");

            migrationBuilder.DropColumn(
                name: "email_sent_at",
                table: "blockage_notification");

            migrationBuilder.DropColumn(
                name: "last_email_error",
                table: "blockage_notification");
        }
    }
}

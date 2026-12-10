
using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CargoHub.Api.Migrations
{
    /// <inheritdoc />
    public partial class FR7_AddGlobalBlockageEmailSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "blockage_email_settings",
                columns: table => new
                {
                    id = table.Column<int>(
                        type: "integer",
                        nullable: false)
                        .Annotation(
                            "Npgsql:ValueGenerationStrategy",
                            NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),

                    enabled = table.Column<bool>(
                        type: "boolean",
                        nullable: false),

                    enabled_at = table.Column<DateTimeOffset>(
                        type: "timestamp with time zone",
                        nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey(
                        "PK_blockage_email_settings",
                        x => x.id);
                });

            // Standaard staat het versturen van blokkade-e-mails uit.
            migrationBuilder.InsertData(
                table: "blockage_email_settings",
                columns: new[] { "id", "enabled", "enabled_at" },
                values: new object[] { 1, false, null });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "blockage_email_settings");
        }
    }
}
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CargoHub.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddAccountPiiEncryption : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_account_email",
                table: "account");

            migrationBuilder.DropCheckConstraint(
                name: "ck_account_email",
                table: "account");

            migrationBuilder.DropCheckConstraint(
                name: "ck_account_name",
                table: "account");

            migrationBuilder.AlterColumn<string>(
                name: "name",
                table: "account",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(120)",
                oldMaxLength: 120);

            migrationBuilder.AlterColumn<string>(
                name: "email",
                table: "account",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(254)",
                oldMaxLength: 254);

            migrationBuilder.AddColumn<string>(
                name: "email_lookup_hash",
                table: "account",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_account_email",
                table: "account",
                column: "email",
                unique: true,
                filter: "email_lookup_hash IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_account_email_lookup_hash",
                table: "account",
                column: "email_lookup_hash",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_account_email",
                table: "account",
                sql: "(email_lookup_hash IS NULL AND email = lower(trim(email)) AND length(email) BETWEEN 1 AND 254) OR (email_lookup_hash IS NOT NULL AND email LIKE 'v1:%' AND email_lookup_hash ~ '^[0-9a-f]{64}$')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_account_name",
                table: "account",
                sql: "(email_lookup_hash IS NULL AND length(trim(name)) BETWEEN 1 AND 120) OR (email_lookup_hash IS NOT NULL AND name LIKE 'v1:%')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_account_email",
                table: "account");

            migrationBuilder.DropIndex(
                name: "IX_account_email_lookup_hash",
                table: "account");

            migrationBuilder.DropCheckConstraint(
                name: "ck_account_email",
                table: "account");

            migrationBuilder.DropCheckConstraint(
                name: "ck_account_name",
                table: "account");

            migrationBuilder.DropColumn(
                name: "email_lookup_hash",
                table: "account");

            migrationBuilder.AlterColumn<string>(
                name: "name",
                table: "account",
                type: "character varying(120)",
                maxLength: 120,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AlterColumn<string>(
                name: "email",
                table: "account",
                type: "character varying(254)",
                maxLength: 254,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.CreateIndex(
                name: "IX_account_email",
                table: "account",
                column: "email",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_account_email",
                table: "account",
                sql: "email = lower(trim(email)) AND length(email) > 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_account_name",
                table: "account",
                sql: "length(trim(name)) > 0");
        }
    }
}

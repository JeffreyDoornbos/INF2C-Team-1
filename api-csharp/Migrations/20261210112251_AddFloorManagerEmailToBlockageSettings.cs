using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CargoHub.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddFloorManagerEmailToBlockageSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "floor_manager_email",
                table: "blockage_email_settings",
                type: "text",
                nullable: true);

            // The production database already enforces PII protection. Protect the new nullable field there too.
            migrationBuilder.Sql("""
                DO $fr7$ BEGIN
                    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_pii_account_email') THEN
                        ALTER TABLE public.blockage_email_settings ADD CONSTRAINT ck_pii_blockage_email_settings_floor_manager_email
                            CHECK (floor_manager_email IS NULL OR floor_manager_email ~ '^v1:[A-Za-z0-9_-]{1,64}:[A-Za-z0-9+/]+={0,2}$');
                    END IF;
                END $fr7$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "floor_manager_email",
                table: "blockage_email_settings");
        }
    }
}

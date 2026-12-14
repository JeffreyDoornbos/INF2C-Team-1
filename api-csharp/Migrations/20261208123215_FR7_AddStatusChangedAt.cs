using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CargoHub.Api.Migrations
{
    /// <inheritdoc />
    public partial class FR7_AddStatusChangedAt : Migration
    {
        /// <inheritdoc />
        
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "status_changed_at",
                table: "transfer",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "status_changed_at",
                table: "shipment",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "status_changed_at",
                table: "order",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.Sql(
                "UPDATE public.transfer SET status_changed_at = created_at;");

            migrationBuilder.Sql(
                "UPDATE public.shipment SET status_changed_at = created_at;");

            migrationBuilder.Sql(
                "UPDATE public.\"order\" SET status_changed_at = created_at;");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "status_changed_at",
                table: "transfer",
                type: "timestamp with time zone",
                nullable: false,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "status_changed_at",
                table: "shipment",
                type: "timestamp with time zone",
                nullable: false,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "status_changed_at",
                table: "order",
                type: "timestamp with time zone",
                nullable: false,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);
            // Expand/contract compatibility: the old blue/green slot does not send this new column.
            migrationBuilder.Sql("""
                CREATE FUNCTION public.fr7_status_clock() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF (to_jsonb(NEW)->>TG_ARGV[0]) IS DISTINCT FROM (to_jsonb(OLD)->>TG_ARGV[0])
                       AND NEW.status_changed_at IS NOT DISTINCT FROM OLD.status_changed_at THEN
                        NEW.status_changed_at := clock_timestamp();
                    END IF;
                    RETURN NEW;
                END; $$;
                ALTER TABLE public.transfer ALTER COLUMN status_changed_at SET DEFAULT CURRENT_TIMESTAMP;
                ALTER TABLE public.shipment ALTER COLUMN status_changed_at SET DEFAULT CURRENT_TIMESTAMP;
                ALTER TABLE public."order" ALTER COLUMN status_changed_at SET DEFAULT CURRENT_TIMESTAMP;
                CREATE TRIGGER fr7_status_clock BEFORE UPDATE ON public.transfer FOR EACH ROW EXECUTE FUNCTION public.fr7_status_clock('transfer_status');
                CREATE TRIGGER fr7_status_clock BEFORE UPDATE ON public.shipment FOR EACH ROW EXECUTE FUNCTION public.fr7_status_clock('shipment_status');
                CREATE TRIGGER fr7_status_clock BEFORE UPDATE ON public."order" FOR EACH ROW EXECUTE FUNCTION public.fr7_status_clock('order_status');
                """);
        }


        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER fr7_status_clock ON public.transfer;
                DROP TRIGGER fr7_status_clock ON public.shipment;
                DROP TRIGGER fr7_status_clock ON public."order";
                DROP FUNCTION public.fr7_status_clock();
                """);
            migrationBuilder.DropColumn(
                name: "status_changed_at",
                table: "transfer");

            migrationBuilder.DropColumn(
                name: "status_changed_at",
                table: "shipment");

            migrationBuilder.DropColumn(
                name: "status_changed_at",
                table: "order");
        }
    }
}

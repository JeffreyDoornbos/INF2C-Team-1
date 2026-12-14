using CargoHub.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CargoHub.Api.Migrations;

/// <summary>Installeert de shim ook op ontwikkelbanken waar de oorspronkelijke FR-7-migratie al toegepast was.</summary>
[DbContext(typeof(CargoHubDbContext))]
[Migration("20261214070000_EnsureFr7ClockCompatibility")]
public sealed class EnsureFr7ClockCompatibility : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""

                CREATE OR REPLACE FUNCTION public.fr7_status_clock() RETURNS trigger LANGUAGE plpgsql AS $$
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
                CREATE OR REPLACE TRIGGER fr7_status_clock BEFORE UPDATE ON public.transfer FOR EACH ROW EXECUTE FUNCTION public.fr7_status_clock('transfer_status');
                CREATE OR REPLACE TRIGGER fr7_status_clock BEFORE UPDATE ON public.shipment FOR EACH ROW EXECUTE FUNCTION public.fr7_status_clock('shipment_status');
                CREATE OR REPLACE TRIGGER fr7_status_clock BEFORE UPDATE ON public."order" FOR EACH ROW EXECUTE FUNCTION public.fr7_status_clock('order_status');
        """);

    // Keep the shim while rolling back code. The original status migration removes it when dropping its columns.
    protected override void Down(MigrationBuilder migrationBuilder) { }
}

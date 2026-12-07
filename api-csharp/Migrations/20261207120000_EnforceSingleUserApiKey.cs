using CargoHub.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CargoHub.Api.Migrations;

/// <summary>FR-4: behoudt de nieuwste actieve user-key en bewaakt één actieve sleutel, ook bij directe databasewrites.</summary>
[DbContext(typeof(CargoHubDbContext))]
[Migration("20261207120000_EnforceSingleUserApiKey")]
public sealed class EnforceSingleUserApiKey : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        LOCK TABLE public.account, public.api_key IN SHARE ROW EXCLUSIVE MODE;
        WITH ranked AS (
            SELECT k.id, row_number() OVER (PARTITION BY k.account_id ORDER BY k.created_at DESC, k.id DESC) AS position
            FROM public.api_key k JOIN public.account a ON a.id = k.account_id
            WHERE a.role = 'user' AND k.is_active
        )
        UPDATE public.api_key SET is_active = false WHERE id IN (SELECT id FROM ranked WHERE position > 1);

        CREATE FUNCTION public.enforce_single_user_api_key() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE account_role text;
        BEGIN
            SELECT role INTO account_role FROM public.account WHERE id = NEW.account_id FOR UPDATE;
            IF NEW.is_active AND account_role = 'user' AND EXISTS (
                SELECT 1 FROM public.api_key WHERE account_id = NEW.account_id AND is_active AND id <> NEW.id
            ) THEN
                RAISE EXCEPTION 'A user may have only one active API key.' USING ERRCODE = '23505', CONSTRAINT = 'single_active_user_api_key';
            END IF;
            RETURN NEW;
        END;
        $$;
        CREATE TRIGGER single_active_user_api_key BEFORE INSERT OR UPDATE OF account_id, is_active ON public.api_key
        FOR EACH ROW EXECUTE FUNCTION public.enforce_single_user_api_key();
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TRIGGER single_active_user_api_key ON public.api_key;
        DROP FUNCTION public.enforce_single_user_api_key();
        -- Ingetrokken sleutels blijven ingetrokken: een rollback herstelt geen eerder verleende toegang.
        """);
}

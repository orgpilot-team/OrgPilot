using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.Configuration.Migrations;

[DbContext(typeof(ConfigurationDbContext))]
[Migration("20261203100000_FirstInstall")]
public sealed class FirstInstall : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE configuration.candidates DROP CONSTRAINT "CK_candidates_EffectiveDay";
        ALTER TABLE configuration.candidates ADD CONSTRAINT "CK_candidates_EffectiveDay" CHECK (
            ("SubmittedDay" >= 1 AND "EffectiveDay" = "SubmittedDay" + 1
                AND "CommandId" <> 'bootstrap:initial-organization')
            OR ("SubmittedDay" = 0 AND "EffectiveDay" = 1 AND "Kind" = 1
                AND "Key" = 'ORG' AND "CommandId" = 'bootstrap:initial-organization'));

        CREATE TABLE configuration.first_install (
            singleton boolean PRIMARY KEY DEFAULT true CHECK (singleton),
            operation_id uuid NOT NULL UNIQUE,
            provider_marker uuid NOT NULL UNIQUE,
            issuer text NOT NULL CHECK (length(issuer) BETWEEN 1 AND 512),
            administrator_subject text NOT NULL CHECK (length(administrator_subject) BETWEEN 1 AND 255),
            organization_name text NOT NULL CHECK (length(organization_name) BETWEEN 1 AND 200),
            manager_name text NOT NULL CHECK (length(manager_name) BETWEEN 1 AND 200),
            username text NOT NULL CHECK (length(username) BETWEEN 1 AND 100),
            manager_id text NOT NULL CHECK (length(manager_id) BETWEEN 1 AND 100),
            reservation_trace_id text NOT NULL,
            reserved_at timestamptz NOT NULL DEFAULT transaction_timestamp(),
            provider_subject text NULL CHECK (length(provider_subject) BETWEEN 1 AND 255
                AND provider_subject <> administrator_subject),
            candidate_id varchar(64) NULL REFERENCES configuration.candidates("Id"),
            bound_at timestamptz NULL,
            completed_at timestamptz NULL,
            CHECK ((provider_subject IS NULL AND candidate_id IS NULL AND bound_at IS NULL
                    AND completed_at IS NULL)
                OR (provider_subject IS NOT NULL AND candidate_id IS NOT NULL AND bound_at IS NOT NULL)),
            CHECK (bound_at IS NULL OR bound_at >= reserved_at),
            CHECK (completed_at IS NULL OR completed_at >= bound_at)
        );

        CREATE FUNCTION configuration.guard_first_install() RETURNS trigger
        LANGUAGE plpgsql AS $$
        BEGIN
            IF TG_OP = 'INSERT' THEN
                IF NEW.provider_subject IS NOT NULL OR NEW.completed_at IS NOT NULL THEN
                    RAISE EXCEPTION 'First-install must start with a reservation';
                END IF;
            ELSIF OLD.completed_at IS NOT NULL THEN
                RAISE EXCEPTION 'First-install completion is immutable';
            ELSIF OLD.provider_subject IS NULL THEN
                IF NEW.provider_subject IS NULL OR NEW.completed_at IS NOT NULL THEN
                    RAISE EXCEPTION 'First-install requires binding before completion';
                END IF;
            ELSIF NEW.provider_subject IS DISTINCT FROM OLD.provider_subject
                OR NEW.candidate_id IS DISTINCT FROM OLD.candidate_id
                OR NEW.bound_at IS DISTINCT FROM OLD.bound_at OR NEW.completed_at IS NULL THEN
                RAISE EXCEPTION 'First-install binding is immutable';
            END IF;
            RETURN NEW;
        END;
        $$;
        CREATE TRIGGER first_install_forward_only
            BEFORE INSERT OR UPDATE ON configuration.first_install
            FOR EACH ROW EXECUTE FUNCTION configuration.guard_first_install();
        REVOKE ALL ON configuration.first_install FROM PUBLIC;
        GRANT SELECT ON configuration.first_install TO orgpilot_api;
        GRANT INSERT (operation_id, provider_marker, issuer, administrator_subject, organization_name,
            manager_name, username, manager_id, reservation_trace_id)
            ON configuration.first_install TO orgpilot_api;
        GRANT UPDATE (provider_subject, candidate_id, bound_at, completed_at)
            ON configuration.first_install TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Restore a pre-bootstrap database backup to reverse first-install storage.");
}

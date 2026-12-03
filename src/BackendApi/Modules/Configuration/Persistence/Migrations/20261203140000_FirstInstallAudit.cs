using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.Configuration.Migrations;

[DbContext(typeof(ConfigurationDbContext))]
[Migration("20261203140000_FirstInstallAudit")]
public sealed class FirstInstallAudit : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE configuration.first_install_audit (
            attempt_id uuid NOT NULL,
            operation_id uuid NOT NULL,
            issuer text NOT NULL CHECK (length(issuer) BETWEEN 1 AND 512),
            administrator_subject text NOT NULL CHECK (length(administrator_subject) BETWEEN 1 AND 255),
            organization_id text NOT NULL CHECK (organization_id = 'ORG'),
            manager_id text NOT NULL CHECK (length(manager_id) BETWEEN 1 AND 100),
            confirmed boolean NOT NULL,
            outcome text NOT NULL CHECK (outcome IN
                ('requested', 'completed', 'invalid', 'forbidden', 'conflict', 'retry_required')),
            trace_id text NOT NULL CHECK (trace_id ~ '^[0-9a-f]{32}$'),
            recorded_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            PRIMARY KEY (attempt_id, outcome)
        );
        CREATE UNIQUE INDEX first_install_audit_terminal_once
            ON configuration.first_install_audit (attempt_id) WHERE outcome <> 'requested';
        REVOKE ALL ON configuration.first_install_audit FROM PUBLIC;
        GRANT INSERT (attempt_id, operation_id, issuer, administrator_subject, organization_id,
            manager_id, confirmed, outcome, trace_id) ON configuration.first_install_audit TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Restore a pre-audit database backup to reverse first-install audit storage.");
}

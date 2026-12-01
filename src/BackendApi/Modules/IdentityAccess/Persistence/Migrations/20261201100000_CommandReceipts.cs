using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.IdentityAccess.Migrations;

[DbContext(typeof(AccessDbContext))]
[Migration("20261201100000_CommandReceipts")]
public sealed class CommandReceipts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE scoped_evidence.command_receipts (
            command_record_id uuid PRIMARY KEY,
            manager_id text NOT NULL,
            snapshot_id text NOT NULL,
            organization_version text NOT NULL,
            policy_version text NOT NULL,
            command_kind text NOT NULL
                CHECK (command_kind IN ('manager-priority', 'kpi-threshold', 'organization-revision')),
            purpose text NOT NULL CHECK (purpose IN ('configure-management')),
            scope_id text NOT NULL,
            resource_id text NOT NULL,
            outcome text NOT NULL CHECK (outcome IN ('authorized', 'refused_out_of_scope')),
            command_id text NOT NULL,
            trace_id text NOT NULL,
            recorded_at timestamptz NOT NULL DEFAULT now()
        );
        CREATE INDEX command_receipts_command ON scoped_evidence.command_receipts (command_id);
        CREATE INDEX command_receipts_manager ON scoped_evidence.command_receipts (manager_id, recorded_at DESC);
        ALTER TABLE scoped_evidence.command_receipts ENABLE ROW LEVEL SECURITY;
        ALTER TABLE scoped_evidence.command_receipts FORCE ROW LEVEL SECURITY;
        CREATE POLICY command_receipt_scope ON scoped_evidence.command_receipts FOR SELECT
            USING (scoped_evidence.has_grant(snapshot_id, 'command-receipt', 'configure-management', scope_id));
        GRANT INSERT ON scoped_evidence.command_receipts TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TABLE scoped_evidence.command_receipts;
        """);
}

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.IdentityAccess.Migrations;

[DbContext(typeof(AccessDbContext))]
[Migration("20261201101000_AuditEvents")]
public sealed class AuditEvents : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE scoped_evidence.audit_events (
            audit_event_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
            event_kind text NOT NULL
                CHECK (event_kind IN ('evidence-read', 'command-decision', 'evidence-delivery')),
            manager_id text NOT NULL,
            snapshot_id text NOT NULL,
            organization_version text NOT NULL,
            policy_version text NOT NULL,
            resource text NOT NULL,
            purpose text NOT NULL,
            scope_id text NOT NULL,
            outcome text NOT NULL,
            result_hash text NOT NULL,
            command_id text NULL,
            question_id text NULL,
            validated_sql text NULL,
            trace_id text NOT NULL,
            parent_trace_id text NULL,
            recorded_at timestamptz NOT NULL DEFAULT now()
        );
        CREATE INDEX audit_events_trace ON scoped_evidence.audit_events (trace_id);
        CREATE INDEX audit_events_manager ON scoped_evidence.audit_events (manager_id, recorded_at DESC);
        CREATE INDEX audit_events_snapshot ON scoped_evidence.audit_events (snapshot_id, event_kind);
        ALTER TABLE scoped_evidence.audit_events ENABLE ROW LEVEL SECURITY;
        ALTER TABLE scoped_evidence.audit_events FORCE ROW LEVEL SECURITY;
        REVOKE ALL ON scoped_evidence.audit_events FROM PUBLIC;
        GRANT INSERT ON scoped_evidence.audit_events TO orgpilot_api;
        CREATE POLICY audit_event_append ON scoped_evidence.audit_events FOR INSERT WITH CHECK (true);
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TABLE scoped_evidence.audit_events;
        """);
}

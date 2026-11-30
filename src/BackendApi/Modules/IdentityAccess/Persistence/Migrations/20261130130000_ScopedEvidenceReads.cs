using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.IdentityAccess.Migrations;

[DbContext(typeof(AccessDbContext))]
[Migration("20261130130000_ScopedEvidenceReads")]
public sealed class ScopedEvidenceReads : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE SCHEMA scoped_evidence;
        CREATE TABLE scoped_evidence.projections (
            snapshot_id text PRIMARY KEY,
            policy_version text NOT NULL,
            organization_version text NOT NULL,
            cutoff date NOT NULL,
            organization jsonb NOT NULL,
            content_hash text NOT NULL,
            UNIQUE (snapshot_id, policy_version, organization_version)
        );
        CREATE TABLE scoped_evidence.request_grants (
            backend_pid integer NOT NULL DEFAULT pg_catalog.pg_backend_pid(),
            transaction_id xid8 NOT NULL DEFAULT pg_catalog.pg_current_xact_id(),
            snapshot_id text NOT NULL,
            policy_version text NOT NULL,
            organization_version text NOT NULL,
            manager_id text NOT NULL,
            resource text NOT NULL,
            purpose text NOT NULL,
            scope_id text NOT NULL,
            PRIMARY KEY (backend_pid, transaction_id),
            FOREIGN KEY (snapshot_id, policy_version, organization_version)
                REFERENCES scoped_evidence.projections (snapshot_id, policy_version, organization_version)
        );
        CREATE FUNCTION scoped_evidence.has_grant(row_snapshot text, row_resource text, row_purpose text, row_scope text)
        RETURNS boolean LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        RETURN EXISTS (
            SELECT 1 FROM scoped_evidence.request_grants g
            WHERE g.backend_pid = pg_catalog.pg_backend_pid()
              AND g.transaction_id = pg_catalog.pg_current_xact_id_if_assigned()
              AND g.snapshot_id = row_snapshot AND g.resource = row_resource
              AND g.purpose = row_purpose AND g.scope_id = row_scope
        );
        REVOKE ALL ON FUNCTION scoped_evidence.has_grant(text, text, text, text) FROM PUBLIC;

        CREATE TABLE scoped_evidence.metric_points (
            snapshot_id text NOT NULL REFERENCES scoped_evidence.projections (snapshot_id),
            resource text NOT NULL CHECK (resource IN ('metrics', 'sales-target', 'workload-totals')),
            scope_id text NOT NULL,
            period date NOT NULL,
            measure text NOT NULL,
            value numeric NOT NULL,
            source_query_id text,
            PRIMARY KEY (snapshot_id, resource, scope_id, period, measure)
        );
        CREATE TABLE scoped_evidence.workflow_stages (
            snapshot_id text NOT NULL REFERENCES scoped_evidence.projections (snapshot_id),
            scope_id text NOT NULL,
            workflow_id text NOT NULL,
            stage integer NOT NULL,
            period date NOT NULL,
            within_sla integer,
            sla_population integer,
            median_hours numeric,
            backlog integer,
            bottleneck boolean NOT NULL,
            PRIMARY KEY (snapshot_id, scope_id, workflow_id, stage)
        );
        CREATE TABLE scoped_evidence.member_workload (
            snapshot_id text NOT NULL REFERENCES scoped_evidence.projections (snapshot_id),
            scope_id text NOT NULL,
            member_id text NOT NULL,
            open_tasks integer NOT NULL CHECK (open_tasks >= 0),
            PRIMARY KEY (snapshot_id, scope_id, member_id)
        );

        ALTER TABLE scoped_evidence.metric_points ENABLE ROW LEVEL SECURITY;
        ALTER TABLE scoped_evidence.metric_points FORCE ROW LEVEL SECURITY;
        ALTER TABLE scoped_evidence.workflow_stages ENABLE ROW LEVEL SECURITY;
        ALTER TABLE scoped_evidence.workflow_stages FORCE ROW LEVEL SECURITY;
        ALTER TABLE scoped_evidence.member_workload ENABLE ROW LEVEL SECURITY;
        ALTER TABLE scoped_evidence.member_workload FORCE ROW LEVEL SECURITY;

        CREATE POLICY metric_scope ON scoped_evidence.metric_points FOR SELECT
            USING (scoped_evidence.has_grant(snapshot_id, resource, 'monitor-performance', scope_id));
        CREATE POLICY workflow_scope ON scoped_evidence.workflow_stages FOR SELECT
            USING (scoped_evidence.has_grant(snapshot_id, 'workflow', 'monitor-workflows', scope_id));
        CREATE POLICY workload_scope ON scoped_evidence.member_workload FOR SELECT
            USING (scoped_evidence.has_grant(snapshot_id, 'workload', 'manage-workload', scope_id));
        CREATE POLICY project_points ON scoped_evidence.metric_points FOR INSERT TO orgpilot_worker WITH CHECK (true);
        CREATE POLICY project_workflows ON scoped_evidence.workflow_stages FOR INSERT TO orgpilot_worker WITH CHECK (true);
        CREATE POLICY project_workload ON scoped_evidence.member_workload FOR INSERT TO orgpilot_worker WITH CHECK (true);

        CREATE VIEW scoped_evidence.metrics WITH (security_barrier = true) AS
            SELECT scope_id, period, measure, value, source_query_id
            FROM scoped_evidence.metric_points WHERE resource = 'metrics';
        CREATE VIEW scoped_evidence.sales_target WITH (security_barrier = true) AS
            SELECT scope_id, period, measure, value, source_query_id
            FROM scoped_evidence.metric_points WHERE resource = 'sales-target';
        CREATE VIEW scoped_evidence.workload_totals WITH (security_barrier = true) AS
            SELECT scope_id, period, measure, value
            FROM scoped_evidence.metric_points WHERE resource = 'workload-totals';
        CREATE VIEW scoped_evidence.workflows WITH (security_barrier = true) AS
            SELECT workflow_id, stage, period, within_sla, sla_population, median_hours, backlog, bottleneck
            FROM scoped_evidence.workflow_stages;
        CREATE VIEW scoped_evidence.workload WITH (security_barrier = true) AS
            SELECT member_id, open_tasks FROM scoped_evidence.member_workload;

        CREATE TABLE scoped_evidence.read_receipts (
            query_id uuid PRIMARY KEY,
            manager_id text NOT NULL,
            snapshot_id text NOT NULL,
            organization_version text NOT NULL,
            policy_version text NOT NULL,
            resource text NOT NULL,
            purpose text NOT NULL,
            scope_id text NOT NULL,
            measure text,
            outcome text NOT NULL CHECK (outcome IN ('available', 'data_unavailable', 'refused_out_of_scope')),
            result_hash text NOT NULL,
            trace_id text NOT NULL
        );
        GRANT USAGE ON SCHEMA scoped_evidence TO orgpilot_worker, orgpilot_api;
        GRANT SELECT (snapshot_id, content_hash), INSERT ON scoped_evidence.projections TO orgpilot_worker;
        GRANT INSERT ON scoped_evidence.metric_points, scoped_evidence.workflow_stages,
            scoped_evidence.member_workload TO orgpilot_worker;
        GRANT SELECT (snapshot_id, policy_version, organization_version, cutoff, organization)
            ON scoped_evidence.projections TO orgpilot_api;
        GRANT INSERT (snapshot_id, policy_version, organization_version, manager_id, resource, purpose, scope_id)
            ON scoped_evidence.request_grants TO orgpilot_api;
        GRANT INSERT ON scoped_evidence.read_receipts TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP VIEW scoped_evidence.metrics, scoped_evidence.sales_target, scoped_evidence.workload_totals,
            scoped_evidence.workflows, scoped_evidence.workload;
        DROP TABLE scoped_evidence.metric_points, scoped_evidence.workflow_stages, scoped_evidence.member_workload;
        DROP FUNCTION scoped_evidence.has_grant(text, text, text, text);
        DROP TABLE scoped_evidence.request_grants, scoped_evidence.projections, scoped_evidence.read_receipts;
        DROP SCHEMA scoped_evidence;
        """);
}

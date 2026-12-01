using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.IdentityAccess.Migrations;

[DbContext(typeof(AccessDbContext))]
[Migration("20261201091200_ScopedMetricHistory")]
public sealed class ScopedMetricHistory : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE scoped_evidence.metric_history_manifests (
            snapshot_id text PRIMARY KEY REFERENCES scoped_evidence.projections (snapshot_id),
            content_hash text NOT NULL
        );
        CREATE TABLE scoped_evidence.metric_history_points (
            snapshot_id text NOT NULL REFERENCES scoped_evidence.metric_history_manifests (snapshot_id),
            scope_id text NOT NULL,
            period date NOT NULL,
            measure text NOT NULL,
            dimension_type text NOT NULL CHECK (dimension_type IN ('', 'channel', 'category', 'city')),
            dimension_value text NOT NULL,
            value numeric NOT NULL,
            source_query_id text NOT NULL,
            CHECK ((dimension_type = '') = (dimension_value = '')),
            PRIMARY KEY (snapshot_id, scope_id, measure, period, dimension_type, dimension_value)
        );
        ALTER TABLE scoped_evidence.metric_history_points ENABLE ROW LEVEL SECURITY;
        ALTER TABLE scoped_evidence.metric_history_points FORCE ROW LEVEL SECURITY;
        CREATE POLICY metric_history_scope ON scoped_evidence.metric_history_points FOR SELECT
            USING (scoped_evidence.has_grant(snapshot_id, 'metrics', 'monitor-performance', scope_id));
        CREATE POLICY project_metric_history ON scoped_evidence.metric_history_points
            FOR INSERT TO orgpilot_worker WITH CHECK (true);

        CREATE VIEW scoped_evidence.metric_history WITH (security_barrier = true) AS
            SELECT scope_id, period, measure, NULLIF(dimension_type, '') AS dimension_type,
                NULLIF(dimension_value, '') AS dimension_value, value, source_query_id
            FROM scoped_evidence.metric_history_points;
        GRANT SELECT (snapshot_id, content_hash), INSERT
            ON scoped_evidence.metric_history_manifests TO orgpilot_worker;
        GRANT INSERT ON scoped_evidence.metric_history_points TO orgpilot_worker;
        DO $$
        BEGIN
            IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = 'orgpilot_scoped_evidence_reader') THEN
                GRANT SELECT ON scoped_evidence.metric_history TO orgpilot_scoped_evidence_reader;
            END IF;
        END $$;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP VIEW scoped_evidence.metric_history;
        DROP TABLE scoped_evidence.metric_history_points, scoped_evidence.metric_history_manifests;
        """);
}

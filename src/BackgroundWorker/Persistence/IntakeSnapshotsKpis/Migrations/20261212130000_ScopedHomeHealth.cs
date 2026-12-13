using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261212130000_ScopedHomeHealth")]
public sealed class ScopedHomeHealth : Migration
{
    // Keep the definition verifier private. Readers add their own grant and select only the fields they need.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(VerifiedDefinition + """

        REVOKE ALL ON FUNCTION kpi.read_verified_kpi_definition(text) FROM PUBLIC;
        CREATE OR REPLACE FUNCTION kpi.read_scoped_report_definition(requested_query text)
        RETURNS TABLE (definition_id text, kpi_id text, scope_id text, name_fa text, unit text,
            direction integer, rule text, target numeric, warn numeric, crit numeric,
            display_precision integer, dependencies text[])
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            SELECT d.*
            FROM kpi.query_runs q
            CROSS JOIN LATERAL kpi.read_verified_kpi_definition(q."Id") d
            WHERE q."Id" = requested_query
                AND scoped_evidence.has_grant(q."SnapshotId", 'metrics', 'monitor-performance', d.scope_id)
        $body$;

        CREATE FUNCTION kpi.read_scoped_home_health(p_snapshot text, p_scope text)
        RETURNS TABLE (catalog_count integer, distinct_kpis integer, healthy integer, warning integer, critical integer)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            WITH catalog AS (
                SELECT d.kpi_id,
                    CASE WHEN point."Status" = 'available' AND d.rule <> 'info' THEN
                        CASE WHEN support.query_id IS NOT NULL THEN support.status
                            WHEN d.rule = 'threshold' AND d.direction IN (-1,1)
                                AND d.target IS NOT NULL AND d.warn IS NOT NULL AND d.crit IS NOT NULL
                            THEN CASE WHEN d.direction * (point."Value" - d.crit) <= 0 THEN 'critical'
                                WHEN d.direction * (point."Value" - d.warn) <= 0 THEN 'warning'
                                ELSE 'normal' END
                        END
                    END AS status
                FROM scoped_evidence.projections p
                JOIN kpi.query_runs q ON q."SnapshotId" = p.snapshot_id
                JOIN kpi.definitions definition ON definition."Id" = q."DefinitionId"
                JOIN kpi.report_query_checks receipt ON receipt.query_id = q."Id" AND receipt.result_hash = q."ResultHash"
                CROSS JOIN LATERAL kpi.read_verified_kpi_definition(q."Id") d
                LEFT JOIN kpi.dashboard_support support ON support.query_id = q."Id"
                    AND support.result_hash = q."ResultHash"
                LEFT JOIN kpi.query_points point ON point."QueryId" = q."Id"
                    AND point."Date" = p.cutoff AND point."Dimension" IS NULL
                WHERE p.snapshot_id = p_snapshot AND d.scope_id = p_scope AND definition."Dimension" IS NULL
                    AND scoped_evidence.has_grant(p_snapshot, 'home-health', 'monitor-performance', p_scope)
                LIMIT 257
            )
            SELECT count(*)::integer, count(DISTINCT kpi_id)::integer,
                count(*) FILTER (WHERE status = 'normal')::integer,
                count(*) FILTER (WHERE status = 'warning')::integer,
                count(*) FILTER (WHERE status = 'critical')::integer
            FROM catalog
            HAVING scoped_evidence.has_grant(p_snapshot, 'home-health', 'monitor-performance', p_scope)
        $body$;
        REVOKE ALL ON FUNCTION kpi.read_scoped_home_health(text, text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.read_scoped_home_health(text, text) TO orgpilot_api;

        CREATE FUNCTION snapshots.read_home_health_label_sources(p_snapshot text, p_scope text)
        RETURNS TABLE (source_name text, sha256 text, object_size bigint)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            SELECT source.name, ref.value ->> 'Sha256', (ref.value ->> 'Size')::bigint
            FROM snapshots.snapshots s
            CROSS JOIN (VALUES ('Units'), ('Teams')) source(name)
            CROSS JOIN LATERAL (SELECT s."Payload" -> 'Versions' -> 'Sources' -> source.name AS value) ref
            WHERE s."Id" = p_snapshot
                AND scoped_evidence.has_grant(p_snapshot, 'home-health', 'monitor-performance', p_scope)
                AND s."Payload" #>> '{Versions,ProductRegistryOnly}' IS DISTINCT FROM 'true'
                AND ref.value ->> 'Sha256' ~ '^[0-9a-f]{64}$'
                AND ref.value ->> 'Size' ~ '^[0-9]{1,18}$'
        $body$;
        REVOKE ALL ON FUNCTION snapshots.read_home_health_label_sources(text, text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION snapshots.read_home_health_label_sources(text, text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        VerifiedDefinition
            .Replace("CREATE FUNCTION kpi.read_verified_kpi_definition", "CREATE OR REPLACE FUNCTION kpi.read_scoped_report_definition", StringComparison.Ordinal)
            .Replace("AND q.\"Precision\" IS NOT DISTINCT FROM d.\"Precision\"", """
                AND q."Precision" IS NOT DISTINCT FROM d."Precision"
                AND scoped_evidence.has_grant(q."SnapshotId", 'metrics', 'monitor-performance', d."EntityId")
                """, StringComparison.Ordinal) + """

        DROP FUNCTION snapshots.read_home_health_label_sources(text, text);
        DROP FUNCTION kpi.read_scoped_home_health(text, text);
        DROP FUNCTION kpi.read_verified_kpi_definition(text);
        """);

    private const string VerifiedDefinition = """
        CREATE FUNCTION kpi.read_verified_kpi_definition(requested_query text)
        RETURNS TABLE (definition_id text, kpi_id text, scope_id text, name_fa text, unit text,
            direction integer, rule text, target numeric, warn numeric, crit numeric,
            display_precision integer, dependencies text[])
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            SELECT d."Id"::text, d."KpiId"::text, d."EntityId"::text, d."Name"::text,
                d."Unit"::text, d."Direction", d."Rule", d."Target", d."Warn", d."Crit",
                d."Precision", d."Dependencies"
            FROM kpi.query_runs q
            JOIN kpi.definitions d ON d."Id" = q."DefinitionId"
            JOIN snapshots.snapshots s ON s."Id" = q."SnapshotId"
            WHERE q."Id" = requested_query
                AND q."KpiId" = d."KpiId" AND q."Unit" = d."Unit"
                AND q."Precision" IS NOT DISTINCT FROM d."Precision"
                AND (EXISTS (SELECT 1 FROM kpi.eligible_versions e WHERE e."DefinitionId" = d."Id")
                    OR EXISTS (
                        SELECT 1 FROM kpi.product_management_bases b
                        CROSS JOIN LATERAL jsonb_array_elements(s."Payload" -> 'Versions' -> 'ActiveConfiguration' -> 'KpiVersions') a
                        JOIN jsonb_array_elements(s."Payload" -> 'Versions' -> 'KpiVersions') v ON v = a
                        WHERE b."Id" = d."Id" AND a->>'DefinitionId' = d."Id"
                            AND a->'ThresholdProof'->>'CertifiedDefinitionId' = b."Id"
                            AND a->'ThresholdProof'->>'CertifiedReceiptId' = b."ReceiptId"
                            AND a->'ThresholdProof'->>'EntityId' = d."EntityId")
                    OR EXISTS (
                        SELECT 1
                        FROM jsonb_array_elements(s."Payload" -> 'Versions' -> 'ActiveConfiguration' -> 'KpiVersions') a
                        JOIN kpi.product_threshold_derivations proof ON proof."DefinitionId" = d."Id"
                            AND proof."KpiId" = d."KpiId" AND proof."EntityId" = d."EntityId"
                            AND proof."BaseDefinitionId" = a->'ThresholdProof'->>'CertifiedDefinitionId'
                            AND proof."BaseReceiptId" = a->'ThresholdProof'->>'CertifiedReceiptId'
                            AND proof."EntityId" = a->'ThresholdProof'->>'EntityId'
                        JOIN jsonb_array_elements(s."Payload" -> 'Versions' -> 'KpiVersions') v ON v = a
                        WHERE a->>'DefinitionId' = d."Id" AND a->>'KpiId' = d."KpiId"))
                AND EXISTS (
                    SELECT 1 FROM jsonb_array_elements(s."Payload" -> 'Versions' -> 'KpiVersions') v
                    WHERE v ->> 'DefinitionId' = d."Id" AND v ->> 'KpiId' = d."KpiId")
        $body$;
        """;
}

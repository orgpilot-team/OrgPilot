using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261201113000_ScopedArchiveReferences")]
public sealed class ScopedArchiveReferences : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION snapshots.read_evidence_reference(requested_snapshot text, reference_name text)
        RETURNS TABLE (sha256 text, object_size bigint)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            SELECT source.reference ->> 'Sha256', (source.reference ->> 'Size')::bigint
            FROM snapshots.snapshots snapshot
            CROSS JOIN LATERAL (
                SELECT snapshot."Payload" -> 'Versions' -> 'Sources' -> reference_name AS reference
            ) source
            WHERE snapshot."Id" = requested_snapshot
                AND reference_name IN ('Calendar', 'KpiDictionary', 'MonthlyTargets', 'ReferenceViews',
                    'EscalationRules', 'WorkflowDefinitions')
                AND scoped_evidence.has_grant(requested_snapshot, 'archive-reference', 'monitor-performance', 'ORG')
                AND source.reference ->> 'Sha256' ~ '^[0-9a-f]{64}$'
                AND source.reference ->> 'Size' ~ '^[0-9]{1,18}$'
        $body$;
        REVOKE ALL ON FUNCTION snapshots.read_evidence_reference(text, text) FROM PUBLIC;
        GRANT USAGE ON SCHEMA snapshots TO orgpilot_api;
        GRANT EXECUTE ON FUNCTION snapshots.read_evidence_reference(text, text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION snapshots.read_evidence_reference(text, text);
        REVOKE USAGE ON SCHEMA snapshots FROM orgpilot_api;
        """);
}

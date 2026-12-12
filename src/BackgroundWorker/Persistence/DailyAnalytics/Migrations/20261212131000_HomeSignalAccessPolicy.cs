using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.DailyAnalyticsMigrations;

[DbContext(typeof(DailyAnalyticsDbContext))]
[Migration("20261212131000_HomeSignalAccessPolicy")]
public sealed class HomeSignalAccessPolicy : Migration
{
    private const string OriginalPolicy = "p.policy_version=d.\"PolicyVersion\"";
    private const string GrantPolicy = "p.policy_version=g.policy_version AND p.organization_version=g.organization_version";

    // Daily result policy versions are analytics fingerprints. The bound grant carries the access policy version.
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(ReadSignals.Replace(OriginalPolicy, GrantPolicy, StringComparison.Ordinal));

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(ReadSignals);

    private const string ReadSignals = """
        CREATE OR REPLACE FUNCTION report_evidence.read_scoped_home_signals(p_snapshot text)
        RETURNS TABLE(cutoff date, candidate jsonb, evidence jsonb)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog AS $body$
            WITH candidates AS MATERIALIZED (
                SELECT r."ReportId"
                FROM scoped_evidence.request_grants g
                JOIN report_evidence.daily_results d ON d."SnapshotId"=g.snapshot_id
                JOIN scoped_evidence.projections p ON p.snapshot_id=d."SnapshotId"
                    AND p.cutoff=d."Cutoff" AND p.policy_version=d."PolicyVersion"
                JOIN report_evidence.internal_reports r ON r."ResultId"=d."Id"
                    AND r."ManagerId"=g.manager_id AND r."ScopeId"=g.scope_id
                    AND r."OrganizationVersion"=g.organization_version
                WHERE g.backend_pid=pg_backend_pid() AND g.transaction_id=pg_current_xact_id_if_assigned()
                    AND g.snapshot_id=p_snapshot AND g.resource='report-package' AND g.purpose='monitor-performance'
                LIMIT 2
            )
            SELECT s.cutoff, jsonb_build_object('Items',s.candidate->'Items','OpenItems',s.candidate->'OpenItems',
                'Numbers',s.candidate->'Numbers'), jsonb_build_object('Signals',s.evidence->'Signals',
                'RecipientContext',s.evidence->'RecipientContext')
            FROM candidates c CROSS JOIN LATERAL report_evidence.read_scoped_canonical(c."ReportId") s
            WHERE (SELECT count(*) FROM candidates)=1
                AND s.candidate->>'DataThrough'=s.cutoff::text
                AND jsonb_array_length(s.candidate->'Items')+jsonb_array_length(s.candidate->'OpenItems')<=4096
                AND jsonb_array_length(s.evidence->'Signals')<=4096
                AND jsonb_array_length(s.candidate->'Numbers')<=4096
        $body$;
        """;
}

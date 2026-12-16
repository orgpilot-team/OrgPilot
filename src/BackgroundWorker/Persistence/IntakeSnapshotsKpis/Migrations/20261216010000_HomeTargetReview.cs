using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261216010000_HomeTargetReview")]
public sealed class HomeTargetReview : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE OR REPLACE FUNCTION kpi.read_home_review(s text, area text, eligible_dates date[]) RETURNS jsonb
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog AS $$
        WITH bounds AS MATERIALIZED (
            SELECT cutoff, cutoff - ((extract(dow FROM cutoff)::int + 2) % 7) AS friday,
                scoped_evidence.has_grant(s,'metrics','monitor-performance',area) AS detail
            FROM scoped_evidence.projections
            WHERE snapshot_id=s AND (scoped_evidence.has_grant(s,'home-health','monitor-performance',area)
                OR scoped_evidence.has_grant(s,'metrics','monitor-performance',area))
        ), catalog AS MATERIALIZED (
            SELECT q."Id" AS id, d.*
            FROM kpi.query_runs q
            JOIN kpi.report_query_checks r ON r.query_id=q."Id" AND r.result_hash=q."ResultHash"
            JOIN kpi.definitions k ON k."Id"=q."DefinitionId" AND k."Dimension" IS NULL
            CROSS JOIN LATERAL kpi.read_verified_kpi_definition(q."Id") d
            WHERE q."SnapshotId"=s AND d.scope_id=area AND d.direction IN (-1,1)
              AND d.rule IN ('threshold','threshold_from_day8') AND d.target IS NOT NULL
              AND d.warn IS NOT NULL AND d.crit IS NOT NULL
        ), series AS (
            SELECT c.*, b.cutoff, b.friday, x.*
            FROM bounds b CROSS JOIN catalog c
            CROSS JOIN LATERAL (
                SELECT count(*) AS days, count(*) FILTER(WHERE c.direction*(pt."Value"-c.target)>=0) AS met,
                    count(*) FILTER(WHERE pt."Date"<=b.friday) AS week_days,
                    count(*) FILTER(WHERE pt."Date"<=b.friday AND c.direction*(pt."Value"-c.target)<0) AS misses,
                    max(pt."Value") FILTER(WHERE pt."Date"=b.cutoff) AS latest,
                    jsonb_agg(jsonb_build_object('date',pt."Date",'value',pt."Value"::text,
                        'met',c.direction*(pt."Value"-c.target)>=0) ORDER BY pt."Date") AS points
                FROM kpi.query_points pt WHERE pt."QueryId"=c.id AND pt."Dimension" IS NULL
                  AND pt."Status"='available' AND pt."Value" IS NOT NULL
                  AND pt."Date" BETWEEN b.friday-6 AND b.cutoff
                  AND (c.rule='threshold' OR pt."Date" = ANY(eligible_dates))
            ) x
        ), graded AS (
            SELECT *, CASE WHEN days=0 THEN NULL
                WHEN direction*(latest-crit)<=0 THEN 'critical'
                WHEN direction*(latest-warn)<=0 OR direction*(latest-target)<0 OR misses>=4 THEN 'warning'
                WHEN latest IS NULL THEN NULL
                ELSE 'healthy' END AS grade
            FROM series
        )
        SELECT jsonb_build_object('from',b.friday-6,'through',b.friday,
            'score',round(avg(100.0*g.met/nullif(g.days,0)),4),
            'healthy',count(*) FILTER(WHERE grade='healthy'),'warning',count(*) FILTER(WHERE grade='warning'),
            'critical',count(*) FILTER(WHERE grade='critical'),'catalog',count(g.id),
            'partial',count(*) FILTER(WHERE g.days < b.cutoff-b.friday+7),
            'metrics',CASE WHEN b.detail THEN coalesce(jsonb_agg(jsonb_build_object(
                'id',kpi_id,'label',name_fa,'unit',unit,'direction',direction,'target',target::text,
                'warn',warn::text,'crit',crit::text,'latest',latest::text,'weekDays',week_days,
                'misses',misses,'grade',grade,'points',coalesce(points,'[]'::jsonb))
                ORDER BY misses DESC,kpi_id) FILTER(WHERE g.id IS NOT NULL),'[]'::jsonb) END)
        FROM bounds b LEFT JOIN graded g ON true GROUP BY b.friday,b.cutoff,b.detail
        HAVING count(g.id)=count(DISTINCT g.kpi_id) AND count(g.id)<=256
        $$;
        REVOKE ALL ON FUNCTION kpi.read_home_review(text,text,date[]) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.read_home_review(text,text,date[]) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS kpi.read_home_review(text,text,date[])");
}

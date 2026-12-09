using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261209120000_ScopedExactPeriodRevenue")]
public sealed class ScopedExactPeriodRevenue : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "period_revenue",
            schema: "kpi",
            columns: table => new
            {
                query_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                result_hash = table.Column<string>(type: "text", nullable: false),
                amounts = table.Column<string>(type: "jsonb", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("period_revenue_pkey", row => row.query_id);
                table.ForeignKey(
                    name: "period_revenue_query_id_fkey",
                    column: row => row.query_id,
                    principalSchema: "kpi",
                    principalTable: "query_runs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.NoAction);
            });

        migrationBuilder.Sql("""
        REVOKE ALL ON kpi.period_revenue FROM PUBLIC;
        CREATE FUNCTION kpi.record_period_revenue(p_query text,p_hash text,p_amounts jsonb)
        RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
        BEGIN
            IF jsonb_typeof(p_amounts) IS DISTINCT FROM 'array' OR NOT EXISTS (
                SELECT 1 FROM kpi.query_runs q
                JOIN kpi.definitions d ON d."Id"=q."DefinitionId"
                WHERE q."Id"=p_query AND q."ResultHash"=p_hash
                    AND q."KpiId" IN ('K_ORG_NET_REV','K_SAL_B2C_REV','K_MKT_REV')
                    AND d."Dimension" IS NULL AND q."Sql"=d."PostgreSql"
            ) THEN RETURN false; END IF;
            IF jsonb_array_length(p_amounts)=0 OR
                jsonb_array_length(p_amounts) <> (
                    SELECT count(*) FROM kpi.query_points p WHERE p."QueryId"=p_query
                        AND p."Dimension" IS NULL AND p."Status"='available' AND p."Value" IS NOT NULL
                ) OR EXISTS (
                    SELECT 1 FROM jsonb_to_recordset(p_amounts) AS a("Date" date,"Value" numeric)
                    GROUP BY a."Date" HAVING count(*)<>1 OR a."Date" IS NULL
                ) OR EXISTS (
                    SELECT 1 FROM jsonb_to_recordset(p_amounts) AS a("Date" date,"Value" numeric)
                    WHERE a."Value" IS NULL OR NOT EXISTS (
                        SELECT 1 FROM kpi.query_points p WHERE p."QueryId"=p_query
                            AND p."Date"=a."Date" AND p."Dimension" IS NULL
                            AND p."Status"='available' AND p."Value"=round(a."Value"/1000000,1)
                    )
                ) THEN RETURN false; END IF;
            INSERT INTO kpi.period_revenue(query_id,result_hash,amounts)
                VALUES(p_query,p_hash,p_amounts) ON CONFLICT(query_id) DO NOTHING;
            RETURN EXISTS (SELECT 1 FROM kpi.period_revenue r WHERE r.query_id=p_query
                AND r.result_hash=p_hash AND r.amounts=p_amounts);
        END
        $body$;
        CREATE FUNCTION kpi.read_scoped_period_revenue(p_snapshot text,p_scope text,p_measure text,
            p_query text,p_from date,p_to date)
        RETURNS numeric LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            WITH verified AS (
                SELECT h.period,h.value,h.query_id
                FROM kpi.read_scoped_verified_metric_history(p_snapshot,p_scope,ARRAY[p_measure],
                    p_from,p_to,NULL,NULL,21) h
                WHERE h.query_id=p_query
            ), amounts AS (
                SELECT a."Date" AS period,a."Value" AS amount
                FROM kpi.period_revenue r
                JOIN kpi.query_runs q ON q."Id"=r.query_id AND q."ResultHash"=r.result_hash
                CROSS JOIN LATERAL jsonb_to_recordset(r.amounts) AS a("Date" date,"Value" numeric)
                WHERE r.query_id=p_query AND q."SnapshotId"=p_snapshot AND q."KpiId"=p_measure
                    AND p_measure IN ('K_ORG_NET_REV','K_SAL_B2C_REV','K_MKT_REV')
                    AND a."Date" BETWEEN p_from AND p_to
            )
            SELECT CASE WHEN p_to-p_from BETWEEN 0 AND 19
                AND count(*)=p_to-p_from+1 AND count(DISTINCT v.period)=p_to-p_from+1
                AND scoped_evidence.has_grant(p_snapshot,'metrics','monitor-performance',p_scope)
                THEN round(sum(a.amount)/1000000,1) END
            FROM verified v JOIN amounts a ON a.period=v.period AND round(a.amount/1000000,1)=v.value
        $body$;
        REVOKE ALL ON FUNCTION kpi.record_period_revenue(text,text,jsonb),
            kpi.read_scoped_period_revenue(text,text,text,text,date,date) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.record_period_revenue(text,text,jsonb) TO orgpilot_worker;
        GRANT EXECUTE ON FUNCTION kpi.read_scoped_period_revenue(text,text,text,text,date,date) TO orgpilot_api;
        """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
        DROP FUNCTION kpi.read_scoped_period_revenue(text,text,text,text,date,date);
        DROP FUNCTION kpi.record_period_revenue(text,text,jsonb);
        """);
        migrationBuilder.DropTable(name: "period_revenue", schema: "kpi");
    }

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildModel(modelBuilder);

    internal static void BuildModel(ModelBuilder modelBuilder)
    {
        ReportQueryCheckSchemaModel.BuildBaseline(modelBuilder);
        modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.StoredPeriodRevenueRow", entity =>
        {
            entity.ToTable("period_revenue", "kpi");
            entity.Property<string>("QueryId").HasColumnName("query_id")
                .HasColumnType("character varying(64)").HasMaxLength(64).ValueGeneratedNever();
            entity.Property<string>("ResultHash").HasColumnName("result_hash").HasColumnType("text").IsRequired();
            entity.Property<string>("Amounts").HasColumnName("amounts").HasColumnType("jsonb").IsRequired();
            entity.HasKey("QueryId").HasName("period_revenue_pkey");
            entity.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredKpiRun", null).WithOne()
                .HasForeignKey("OrgPilot.BackgroundWorker.Persistence.Models.StoredPeriodRevenueRow", "QueryId")
                .OnDelete(DeleteBehavior.NoAction).IsRequired().HasConstraintName("period_revenue_query_id_fkey");
        });
    }
}
